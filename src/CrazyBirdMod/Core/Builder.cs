using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

public sealed class BuildResult
{
    public List<string> Warnings { get; set; } = new();
    public string Summary { get; set; } = "";
    public string Signature { get; set; }
    /// <summary>The same for everything except what is inside the levels, and when the build began.</summary>
    public string Frame { get; set; }
    public DateTime Started { get; set; }
    public bool Reused;
    public double Seconds;
}

/// <summary>
/// Makes the modded copy of the game in the folder Play. Unchanged files are hard links to the installed game, so the
/// copy takes almost no space. A linked file is always deleted before a new one is written in its place, which keeps
/// the installed game untouched.
/// </summary>
public sealed class Builder(Profile profile, IReadOnlyList<Mod> enabled, Func<SpriteLibrary> spriteSource)
{
    public const string Marker = ".crazybirdmod.json";
    const string RuntimeVersion = "1.1";
    /// <summary>Files of the game's licence check. Mods may not replace these.</summary>
    static readonly string[] Protected = { "pc_drm.lua", "registrationdialog.lua", "registration_dialog.lua", "settingswrapper.lua", "game_settings_wrapper.lua", "trial_version_popup.lua" };

    /// <summary>The parts of the game script in the order they are loaded. The first one is only for games that are older than Star Wars II.</summary>
    static string[] Runtime => Game.Now == Game.StarWars ? ["core", "powers", "kit", "menu"] : ["classic", "core", "powers", "kit", "menu"];

    /// <summary>A level to try out. It becomes the first mod level, and startLevel can name it as "cbm_test".</summary>
    public Level Test { get; init; }
    /// <summary>The mod whose birds and pieces the test level means when it only says their names.</summary>
    public Mod TestOf { get; init; }
    /// <summary>Which copy of the game to build.</summary>
    public GameCopy Copy { get; init; } = GameCopy.Main;
    /// <summary>What a hidden copy should try out by itself, for Runtime/trial.lua.</summary>
    public JsonObject Trial { get; init; }
    readonly BuildResult result = new();
    readonly Dictionary<string, string> owner = new(StringComparer.OrdinalIgnoreCase);
    string play => Copy.Dir;
    readonly Dictionary<string, (double W, double H)> sizes = new();
    readonly Dictionary<string, string> objects = new(), bases = new(), grounds = new();
    readonly HashSet<string> replacedSprites = new();
    SpriteLibrary pictures;
    SpriteLibrary Pictures => pictures ??= spriteSource();
    readonly SheetWriter sheet = new(); int shapes;
    int birds, enemies, blocks, themes, levels, scripts, sounds, files;

    void Warn(string s) { if (!result.Warnings.Contains(s)) result.Warnings.Add(s); }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newFile, string existing, IntPtr security);

    // ---- entry points -------------------------------------------------------------------------

    public BuildResult Build(string startLevel = null, IProgress<string> progress = null)
    {
        var time = Stopwatch.StartNew();
        if (!GameFinder.IsGame(profile.GamePath)) throw new ModException($"Choose your {Game.Now.Name} folder in Settings first.");
        if (Copy.Running() != null) throw new ModException("The modded game is still running. Close it first.");
        result.Started = DateTime.UtcNow; result.Signature = Signature(startLevel); result.Frame = Signature(null, false);
        var marker = Path.Combine(play, Marker);
        if (File.Exists(marker))
        {
            try
            {
                var old = JsonSerializer.Deserialize<BuildResult>(File.ReadAllText(marker));
                if (old?.Signature == result.Signature) { old.Reused = true; old.Seconds = time.Elapsed.TotalSeconds; return old; }
            }
            catch (JsonException) { } // half-written marker: build again
        }
        progress?.Report("Preparing the game");
        Clear(); Link();
        var config = new JsonObject();
        var mods = new JsonArray();
        foreach (var m in enabled) RegisterNames(m);
        foreach (var m in enabled)
        {
            progress?.Report("Adding " + m.Name);
            CopyFiles(m);
            mods.Add(AddMod(m));
        }
        if (Test?.Music != null && TestOf != null && TestOf.Sounds.Any(s => ItemId(s) == ModStore.Slug(Test.Music))) Test.Music = $"{TestOf.Id}_{ModStore.Slug(Test.Music)}";
        if (Test != null) mods.Insert(0, new JsonObject { ["id"] = "cbm", ["name"] = "Test", ["levels"] = new JsonArray(AddLevel("cbm_test", Test, "Test", TestOf)) });
        config["mods"] = mods; if (Game.Now != Game.StarWars) AddGround();
        if (sheet.Count > 0)
        {
            progress?.Report("Packing pictures");
            config["sheets"] = new JsonArray(sheet.Write(Game.Now.PicturesIn(play), "CBM_SHEET").Select(s => (JsonNode)s).ToArray());
        }
        AddTools(config);
        if (Catalog.Same.Count > 0) config["same"] = new JsonObject(Catalog.Same.Where(s => Catalog.Blocks.ContainsKey(s.Value)).Select(s => KeyValuePair.Create(s.Key, (JsonNode)s.Value)));
        config["spriteGroups"] = new JsonObject(Catalog.SpriteGroups.Select(g => KeyValuePair.Create(g.Key, (JsonNode)g.Value)));
        if (startLevel != null) config["autoLevel"] = startLevel; if (Trial != null) config["trial"] = Trial.DeepClone();
        WriteRuntime(config);
        WriteGameConfig();

        void Add(List<string> l, int n, string one, string many) { if (n > 0) l.Add($"{n} {(n == 1 ? one : many)}"); }
        var parts = new List<string>();
        Add(parts, birds, "bird", "birds"); Add(parts, enemies, "enemy", "enemies"); Add(parts, blocks, "block", "blocks"); Add(parts, levels, "level", "levels"); Add(parts, themes, "theme", "themes");
        Add(parts, scripts, "script", "scripts"); Add(parts, sheet.Count - shapes, "picture", "pictures"); Add(parts, sounds, "sound", "sounds"); Add(parts, files, "game file", "game files");
        result.Summary = parts.Count == 0 ? "No mods switched on" : "Added " + string.Join(", ", parts);
        File.WriteAllText(marker, JsonSerializer.Serialize(result));
        result.Seconds = time.Elapsed.TotalSeconds;
        return result;
    }

    /// <summary>Rewrites the levels that changed since the last build while the game is running, and returns their new details.
    /// Null when something else has changed too, because then the game has to start again.</summary>
    public List<JsonObject> Relevel(List<string> warnings)
    {
        var marker = Path.Combine(play, Marker); BuildResult last; if (!File.Exists(marker)) return null;
        try { last = JsonSerializer.Deserialize<BuildResult>(File.ReadAllText(marker)); } catch (JsonException) { return null; }
        var now = DateTime.UtcNow; if (last?.Frame == null || last.Frame != Signature(null, false)) return null;
        foreach (var m in enabled) RegisterNames(m);
        var changed = new List<JsonObject>();
        foreach (var m in enabled)
            foreach (var f in m.Items("levels").Where(f => File.GetLastWriteTimeUtc(f) >= last.Started))
                if (ReadItem(m, f) is { } x)
                {
                    Level l; try { l = Level.FromJson(x); } catch (Exception e) when (e is InvalidOperationException or FormatException) { Warn($"{m.Name}: the level {Path.GetFileName(f)} is damaged. {e.Message}"); continue; }
                    if (l.Music != null && m.Sounds.Any(s => ItemId(s) == ModStore.Slug(l.Music))) l.Music = $"{m.Id}_{ModStore.Slug(l.Music)}";
                    changed.Add(AddLevel($"{m.Id}_{ItemId(f)}", l, m.Name, m));
                }
        // The rest of the copy still knows the old details, so the next full start builds it again.
        last.Started = now; last.Signature = ""; File.WriteAllText(marker, JsonSerializer.Serialize(last)); warnings.AddRange(result.Warnings); return changed;
    }

    /// <summary>Starts the modded copy made by Build.</summary>
    public static Process Launch() => HiddenGame.Begin(GameCopy.Main, Environment.GetEnvironmentVariable("CBM_ASIDE") == null ? 0 : 1);

    // ---- instance folder ----------------------------------------------------------------------

    string Signature(string startLevel, bool levels = true)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string s) => h.AppendData(Encoding.UTF8.GetBytes(s + "\n"));
        void Stat(string f) { var i = new FileInfo(f); Add($"{f}|{i.Length}|{i.LastWriteTimeUtc.Ticks}"); }
        Add(RuntimeVersion); if (levels) { Add(startLevel ?? ""); Add(Test?.ToJson().ToJsonString() ?? ""); Add(Trial?.ToJsonString() ?? ""); }
        foreach (var r in Runtime.Append("trial")) Add(Catalog.Resource(r + ".lua"));
        Stat(Path.Combine(profile.GamePath, GameFinder.Exe)); Stat(Path.Combine(profile.GamePath, "data", "scripts_common", "gamelogic.lua"));
        Add(JsonSerializer.Serialize(new { profile.Width, profile.Height, profile.Fullscreen, profile.MenuKey, profile.Hotkeys, profile.Features, profile.TuneBlocks, profile.TuneMaterials, profile.ModSettings }));
        foreach (var m in enabled)
        {
            Add("mod " + m.Id); var skip = Path.Combine(m.Dir, "levels") + Path.DirectorySeparatorChar;
            foreach (var f in Directory.EnumerateFiles(m.Dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)) if (!levels && f.StartsWith(skip, StringComparison.OrdinalIgnoreCase)) Add(f); else Stat(f);
        }
        return Convert.ToHexString(h.GetHashAndReset());
    }

    void Clear()
    {
        if (!Directory.Exists(play)) return;
        if (!File.Exists(Path.Combine(play, Marker)) && Directory.EnumerateFileSystemEntries(play).Any())
            throw new ModException($"{play} exists but wasn't made by CrazyBirdMod, so it was left alone. Move or rename it and try again.");
        Directory.Delete(play, true);
    }

    void Link()
    {
        var src = profile.GamePath;
        Directory.CreateDirectory(play);
        File.WriteAllText(Path.Combine(play, Marker), "{}"); // first, so an interrupted build can be cleared
        var list = Directory.EnumerateFiles(Path.Combine(src, "data"), "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(src).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll" && !Path.GetFileName(f).StartsWith("updater", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(f).ToLowerInvariant() is not ("crazybirdmod.exe" or "cbm.exe")))
            .Select(f => Path.GetRelativePath(src, f)).ToList();
        foreach (var d in list.Select(Path.GetDirectoryName).Distinct()) Directory.CreateDirectory(Path.Combine(play, d));
        Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 4 }, rel =>
        {
            string from = Path.Combine(src, rel), to = Path.Combine(play, rel);
            // Attributes are shared between hard links, so read-only files are copied to stay deletable.
            if ((File.GetAttributes(from) & FileAttributes.ReadOnly) != 0) { File.Copy(from, to); File.SetAttributes(to, FileAttributes.Normal); }
            else if (!CreateHardLinkW(to, from, IntPtr.Zero)) File.Copy(from, to);
        });
    }

    /// <summary>Writes a file of the modded copy. Deleting first breaks the link to the installed game.</summary>
    void Put(string rel, byte[] data)
    {
        var f = Path.Combine(play, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        File.Delete(f); File.WriteAllBytes(f, data);
    }

    // ---- mods ---------------------------------------------------------------------------------

    static readonly Dictionary<string, string> Prefix = new() { ["birds"] = "CBMBird_", ["enemies"] = "LEVELGOAL_CBM_", ["blocks"] = "CBM_BLOCK_", ["themes"] = "cbm_" };
    static string ItemId(string file) => ModStore.Slug(Path.GetFileNameWithoutExtension(file));
    /// <summary>What a bird, enemy or block of a mod is called inside the game.</summary>
    public static string DefOf(string kind, Mod m, string file) => Prefix[kind] + m.Id + "_" + ItemId(file);

    // Name, size and surface of everything a mod adds, before any level asks for them.
    void RegisterNames(Mod m)
    {
        foreach (var (kind, _) in Prefix)
            foreach (var f in m.Items(kind))
            {
                var def = objects[$"{kind}/{m.Id}/{ItemId(f)}"] = DefOf(kind, m, f); JsonObject x; try { x = Json.ReadObject(f); } catch (Exception e) when (e is JsonException or IOException) { continue; }
                var basis = x.Text("base", kind switch { "birds" => Game.Now.Bird, "enemies" => Game.Now.Enemy, "blocks" => Game.Now.Block, _ => Game.Now.Scenery }); basis = Game.Same(basis);
                if (kind == "themes") { grounds[def] = Catalog.Scenery.GetValueOrDefault(basis)?.Texture; continue; }
                basis = Catalog.Characters.FirstOrDefault(c => c.Id == basis)?.Def ?? basis; if (!Catalog.Blocks.TryGetValue(basis, out var b)) continue;
                double k = x.Num("size", 1); sizes[def] = (b.W * k, b.H * k); bases[def] = basis;
            }
    }
    /// <summary>The texture a piece of ground gets in a level. Null leaves it to the game.</summary>
    string Surface(string def, string theme)
    {
        if (!Catalog.Blocks.TryGetValue(bases.GetValueOrDefault(def, def), out var i) || !i.Themed) return null;
        return Catalog.PlainGround(i.Name) ? grounds.GetValueOrDefault(theme) ?? Catalog.Scenery.GetValueOrDefault(theme)?.Texture ?? i.ThemeTexture : i.ThemeTexture;
    }

    /// <summary>"enemy:slime" from the same mod, "enemy:other_mod/slime", a character id, or a real object name.</summary>
    string Resolve(Mod m, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (Catalog.Blocks.ContainsKey(id)) return id;
        if (Catalog.Characters.FirstOrDefault(c => c.Id == id) is { } ch) return ch.Def;
        if (Catalog.Same.TryGetValue(id, out var same)) return same == "" ? "" : Resolve(m, same);
        var x = Regex.Match(id, @"^(bird|enemy|block|theme):(?:([^/]+)/)?(.+)$");
        if (!x.Success) return null;
        var kind = x.Groups[1].Value switch { "bird" => "birds", "enemy" => "enemies", "block" => "blocks", _ => "themes" };
        return objects.GetValueOrDefault($"{kind}/{(x.Groups[2].Success ? x.Groups[2].Value : m?.Id)}/{ModStore.Slug(x.Groups[3].Value)}");
    }

    void CopyFiles(Mod m)
    {
        foreach (var f in m.RawFiles)
        {
            var rel = Path.GetRelativePath(Path.Combine(m.Dir, "files"), f);
            var name = Path.GetFileName(f).ToLowerInvariant();
            if (ModStore.IsBanned(f) || !rel.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { Warn($"{m.Name}: {rel} was skipped. Mods can only replace files inside the data folder."); continue; }
            if (Protected.Contains(name)) { Warn($"{m.Name}: {rel} was skipped because it is part of the game's licence check."); continue; }
            if (owner.TryGetValue(rel, out var other)) Warn($"{m.Name} and {other} both replace {rel}. {m.Name} wins because it is lower in the list.");
            owner[rel] = m.Name;
            var data = File.ReadAllBytes(f);
            if (name.EndsWith(".lua") && !Rovio.IsEncodedScript(data)) data = Rovio.EncodeScript(data, Path.GetFileName(f));
            Put(rel, data); files++;
        }
        foreach (var f in m.ReplacedSounds)
        {
            var id = Path.GetFileNameWithoutExtension(f);
            if (Catalog.Sounds.TryGetValue(id, out var path)) { Put(Path.Combine("data", path.Replace('/', '\\')), File.ReadAllBytes(f)); sounds++; }
            else Warn($"{m.Name}: the game has no sound called {id}.");
        }
        foreach (var f in m.ReplacedArt)
        {
            var id = Path.GetFileNameWithoutExtension(f);
            if (!Pictures.Has(id)) { Warn($"{m.Name}: the game has no picture called {id}."); continue; }
            if (LoadArt(m, f) is not { } img) continue;
            if (!replacedSprites.Add(id)) { Warn($"{m.Name}: another mod already replaces the picture {id}, so that one is used."); continue; }
            var b = Pictures.Bounds(id);
            int w = Math.Max(1, (int)Math.Round(b.Width)), h = Math.Max(1, (int)Math.Round(b.Height));
            sheet.Add(id, Imaging.Fit(img, w, h, true), (int)Math.Round(-b.X), (int)Math.Round(-b.Y));
        }
    }

    BitmapSource LoadArt(Mod m, string file)
    {
        var img = Imaging.TryLoad(file);
        if (img == null) Warn($"{m.Name}: {Path.GetFileName(file)} isn't a picture that can be read.");
        else if (img.PixelWidth > 4096 || img.PixelHeight > 4096) { Warn($"{m.Name}: {Path.GetFileName(file)} is larger than 4096 pixels, so it was skipped."); img = null; }
        return img;
    }

    JsonObject ReadItem(Mod m, string file)
    {
        try { return Json.ReadObject(file); }
        catch (Exception e) when (e is JsonException or IOException) { Warn($"{m.Name}: {Path.GetFileName(file)} can't be read. {e.Message}"); return null; }
    }

    /// <summary>The settings of one mod as the game script gets them.</summary>
    JsonObject AddMod(Mod m)
    {
        var o = new JsonObject { ["id"] = m.Id, ["name"] = m.Name };
        var soundIds = new HashSet<string>();
        var soundList = new JsonObject();
        foreach (var f in m.Sounds)
        {
            var id = ItemId(f); var file = $"{m.Id}_{id}{Path.GetExtension(f).ToLowerInvariant()}";
            Put(Path.Combine("data", "audio", "cbm", file), File.ReadAllBytes(f));
            soundIds.Add(id); soundList[$"{m.Id}_{id}"] = new JsonObject { ["path"] = "cbm/" + file }; sounds++;
        }
        o["sounds"] = soundList;
        string Sound(string s) => soundIds.Contains(ModStore.Slug(s ?? "")) ? $"{m.Id}_{ModStore.Slug(s)}" : s;

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Common(JsonObject x, string id, string kind)
        {
            x["id"] = $"{m.Id}_{id}";
            if (x["name"] == null) x["name"] = Catalog.Pretty(id);
            if (x["sounds"] is JsonObject s) foreach (var k in s.Select(k => k.Key).ToList()) if (s[k] is JsonValue v && v.TryGetValue(out string sv)) s[k] = Sound(sv);
            foreach (var b in (x["behaviours"] as JsonArray ?? []).ToList())
            {
                var type = b is JsonObject bo ? bo.Text("type") : b is JsonValue bv && bv.TryGetValue(out string bs) ? bs : null;
                if (Library.Own(m, kind).Any(l => l.Id == type)) { if (b is JsonObject own) own["type"] = $"{m.Id}_{type}"; else b.ReplaceWith($"{m.Id}_{type}"); }
                else if (Library.For(kind).All(l => l.Id != type)) Warn($"{m.Name}: {x.Text("name")} has the behaviour {type}, which doesn't exist.");
                if ((b as JsonObject)?.Text("what") is { } what && what != "current" && Resolve(m, what) == null) Warn($"{m.Name}: {x.Text("name")} uses {what}, which doesn't exist.");
            }
        }

        var list = new JsonArray();
        foreach (var f in m.Items("birds"))
        {
            if (ReadItem(m, f) is not { } x) continue;
            var id = ItemId(f);
            var from = Game.Same(x.Text("base", Game.Now.Bird)); var c = Catalog.Characters.FirstOrDefault(c => c.Id == from);
            if (c == null) { Warn($"{m.Name}: {id} is based on {x.Text("base")}, which isn't a character."); continue; }
            x["base"] = c.Id; Common(x, id, "birds");
            if (x.Text("ability") is { } mine && Library.Own(m, "birds").Any(p => p.Id == mine)) x["ability"] = $"{m.Id}_{mine}";
            else if (x.Text("ability") is { } a && a != "none" && Library.Powers.All(p => p.Id != a) && Catalog.Characters.All(k => k.Id != a)) { Warn($"{m.Name}: {id} uses the power {a}, which doesn't exist."); x.Remove("ability"); }
            AddBody(m, x, id, "BIRD", Catalog.Blocks[c.Def], used, false);
            if (x["sprites"] is JsonObject) AddButtons(m, x, id, c, used);
            list.Add(x); birds++;
        }
        o["characters"] = list; list = new JsonArray();
        foreach (var f in m.Items("enemies"))
        {
            if (ReadItem(m, f) is not { } x) continue;
            var id = ItemId(f); var b = Game.Same(x.Text("base", Game.Now.Enemy));
            if (!Catalog.Blocks.TryGetValue(b, out var info) || !info.Goal) { Warn($"{m.Name}: {id} is based on {b}, which isn't an enemy."); continue; }
            x["base"] = b; Common(x, id, "enemies"); AddBody(m, x, id, "ENEMY", info, used, false);
            list.Add(x); enemies++;
        }
        o["enemies"] = list; list = new JsonArray();
        foreach (var f in m.Items("blocks"))
        {
            if (ReadItem(m, f) is not { } x) continue;
            var id = ItemId(f); var b = Game.Same(x.Text("base", Game.Now.Block));
            if (!Catalog.Blocks.TryGetValue(b, out var info)) { Warn($"{m.Name}: {id} is based on {b}, which doesn't exist."); continue; }
            x["base"] = b; Common(x, id, "blocks"); AddBody(m, x, id, "BLOCK", info, used, true);
            if (Game.Now != Game.StarWars && info.Themed && x["sprites"] == null && x.Num("size", 1) is var big && big != 1)
            {
                var name = $"CBM_BLOCK_{m.Id}_{id}_GROUND".ToUpperInvariant(); sheet.Add(name, GroundShape(Math.Min(2000, info.W / info.Scale * 20 * big), Math.Min(2000, info.H / info.Scale * 20 * big))); x["sprites"] = new JsonObject { ["normal"] = name }; x["detail"] = big; // the shape already has the new size
            }
            list.Add(x); blocks++;
        }
        o["blocks"] = list; list = new JsonArray();
        foreach (var f in m.Items("themes"))
        {
            if (ReadItem(m, f) is not { } x) continue;
            var id = ItemId(f);
            x["id"] = objects[$"themes/{m.Id}/{id}"]; x["base"] = Catalog.Themes.Contains(x.Text("base", "")) ? x.Text("base") : Game.Now.Scenery;
            if (x.Text("music") is { } music) x["music"] = Sound(music);
            int n = 0;
            foreach (var l in (x["layers"] as JsonArray ?? []).OfType<JsonObject>())
                if (l.Text("image") is { } image)
                {
                    n++; l["sprite"] = SpriteName(m, image); l.Remove("image"); if (Game.Now == Game.StarWars) continue;
                    // In Seasons a layer stands on the ground line, so how high the picture hangs is part of the picture.
                    if (LoadArt(m, Path.Combine(m.Dir, "art", Path.GetFileName(image))) is not { } art) continue;
                    if (art.PixelWidth > 2040 || art.PixelHeight > 2040) art = Imaging.Fit(art, 2040, 2040, false); if (l.Num("alpha", 1) is < 1 and var alpha) art = Imaging.Faded(art, alpha);
                    var (scale, across, up) = Painter.Hung(l); var name = $"{l.Text("sprite")}_{id}_{n}".ToUpperInvariant(); sheet.Add(name, art, art.PixelWidth / 2, (int)Math.Round(art.PixelHeight / 2.0 + up)); l["sprite"] = name; l["scale"] = scale; l["offsetX"] = Math.Round(across);
                }
            list.Add(x); themes++;
        }
        o["themes"] = list; list = new JsonArray();
        foreach (var f in m.Items("levels"))
        {
            if (ReadItem(m, f) is not { } x) continue;
            var id = $"{m.Id}_{ItemId(f)}";
            Level level;
            try { level = Level.FromJson(x); }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { Warn($"{m.Name}: the level {Path.GetFileName(f)} is damaged. {e.Message}"); continue; }
            if (level.Music != null) level.Music = Sound(level.Music); list.Add(AddLevel(id, level, m.Name, m)); levels++;
        }
        o["levels"] = list; list = new JsonArray();
        foreach (var f in m.Scripts) if (LuaCheck.Problem(File.ReadAllText(f)) is { } bad) Warn($"{m.Name}: {Path.GetFileName(f)}, line {bad.Line}: {bad.Text}");
        foreach (var f in m.Scripts) { list.Add(new JsonObject { ["name"] = Path.GetFileName(f), ["code"] = File.ReadAllText(f) }); scripts++; }
        o["scripts"] = list;
        // Art that isn't the body of something is available to themes and scripts at its own size.
        foreach (var f in m.Art.Where(f => !used.Contains(Path.GetFullPath(f)))) if (LoadArt(m, f) is { } img) sheet.Add(SpriteName(m, f), img.PixelWidth > 2040 || img.PixelHeight > 2040 ? Imaging.Fit(img, 2040, 2040, false) : img);
        if (m.Info["patches"] is JsonObject patches) o["patches"] = patches.DeepClone();
        if (m.Info["text"] is JsonObject text) o["texts"] = text.DeepClone();
        var chosen = profile.ModSettings.GetValueOrDefault(m.Id);
        o["settings"] = new JsonObject(m.Settings.Select(s => KeyValuePair.Create(s.Id, (chosen?.GetValueOrDefault(s.Id) ?? s.Default)?.DeepClone())));
        o["options"] = new JsonArray(m.Settings.Select(s => (JsonNode)new JsonObject
        {
            ["id"] = s.Id, ["name"] = s.Name, ["kind"] = s.Type, ["min"] = s.Min, ["max"] = s.Max, ["step"] = s.Step, ["default"] = s.Default?.DeepClone(), ["choices"] = s.Choices.Length > 0 ? new JsonArray(s.Choices.Select(c => (JsonNode)c).ToArray()) : null,
        }).ToArray());
        return o;
    }

    JsonObject AddLevel(string id, Level level, string owner, Mod m)
    {
        if (level.Theme.StartsWith("theme:", StringComparison.Ordinal)) level.Theme = Resolve(m, level.Theme) ?? Game.Now.Scenery;
        else if (!Catalog.Themes.Contains(level.Theme)) { if (!level.Theme.StartsWith("theme")) Warn($"{owner}: {level.Name} uses the scenery {level.Theme}, which doesn't exist."); level.Theme = Game.Now.Scenery; }
        var problems = new List<string>();
        var lua = level.ToLua(id, t => Resolve(m, t), Size, d => Surface(d, level.Theme), problems);
        foreach (var p in problems) Warn($"{owner}: {p}");
        Put(Path.Combine("data", "levels", "cbm", id + ".lua"), Rovio.EncodeScript(lua, id + ".lua"));
        return new JsonObject { ["id"] = id, ["name"] = level.Name, ["side"] = level.Side, ["floor"] = level.Ground, ["stars"] = new JsonArray(level.Stars.Select(s => (JsonNode)s).ToArray()), ["from"] = level.Source, ["music"] = level.Music, ["script"] = level.Script, ["groups"] = level.Groups?.DeepClone() };
    }

    public static string SpriteName(Mod m, string file) => $"CBM_{m.Id}_{ModStore.Slug(Path.GetFileNameWithoutExtension(file))}".ToUpperInvariant();
    (double, double) Size(string def) => sizes.TryGetValue(def, out var s) ? s : Catalog.Blocks.TryGetValue(def, out var b) ? (b.W, b.H) : (0.4, 0.4);

    static readonly string[] States = { "normal", "flying", "action", "damaged", "blink" };
    static string StateFile(Mod m, JsonObject x, string id, string state)
    {
        var name = x["art"] is JsonObject a ? a.Text(state) : state == "normal" ? x.Text("art") : null;
        name ??= state == "normal" ? id + ".png" : $"{id}_{state}.png";
        var f = Path.GetFullPath(Path.Combine(m.Dir, "art", name));
        return f.StartsWith(Path.GetFullPath(m.Dir), StringComparison.OrdinalIgnoreCase) && File.Exists(f) ? f : null;
    }

    /// <summary>Seasons fills a shape with the ground of the scenery and never scales it, so there is one shape for every size of ground the loader uses.</summary>
    void AddGround()
    {
        foreach (var b in Catalog.Blocks.Values.Where(b => b.Plain && b.Name.StartsWith("BLOCK_STATIC_", StringComparison.Ordinal))) // the long ones lie
        {
            sheet.Add("CBM_GROUND_" + b.Name[13..], GroundShape(Math.Max(b.W, b.H) / b.Scale * 20, Math.Min(b.W, b.H) / b.Scale * 20)); shapes++;
        }
    }
    static BitmapSource GroundShape(double w, double h)
    {
        int x = (int)Math.Round(w), y = (int)Math.Round(h); double round = Math.Min(4, Math.Min(x, y) / 6.0);
        return Imaging.Compose(x, y, dc => dc.DrawRoundedRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, x, y), round, round));
    }

    /// <summary>Resizes a mod's own pictures to fit the thing they are based on and lists them as sprites.</summary>
    void AddBody(Mod m, JsonObject x, string id, string kind, BlockInfo info, HashSet<string> used, bool stretch)
    {
        var normal = StateFile(m, x, id, "normal");
        if (normal == null)
        {
            if (x["art"] != null) Warn($"{m.Name}: the picture for {x.Text("name")} is missing.");
            return;
        }
        var bounds = Pictures.Bounds(info.Sprite);
        if (bounds.IsEmpty) bounds = new System.Windows.Rect(0, 0, info.W / info.Scale * 20, info.H / info.Scale * 20);
        double k = stretch ? 1 : Math.Clamp(x.Num("artScale", 1), 0.2, 4);
        var sprites = new JsonObject();
        int detail = 0;
        foreach (var state in States)
        {
            var f = StateFile(m, x, id, state);
            if (f == null || LoadArt(m, f) is not { } img) continue;
            used.Add(f);
            // Large pictures are kept at up to 3 times the game's own resolution, for every state alike.
            if (detail == 0) detail = Math.Clamp((int)Math.Round(Math.Min(img.PixelWidth / bounds.Width, img.PixelHeight / bounds.Height)), 1, 3);
            var fit = Imaging.Fit(img, bounds.Width * k * detail, bounds.Height * k * detail, stretch);
            var name = $"CBM_{kind}_{m.Id}_{id}_{state}".ToUpperInvariant();
            sheet.Add(name, fit, (int)(fit.PixelWidth * (0.5 - x.Num("artX", 0))), (int)(fit.PixelHeight * (0.5 - x.Num("artY", 0))));
            sprites[state] = name;
        }
        if (detail == 0) return;
        if (detail > 1 && LoadArt(m, normal) is { } small) // the main menu draws birds at the game's own resolution
        {
            var name = $"CBM_{kind}_{m.Id}_{id}_menu".ToUpperInvariant();
            sheet.Add(name, Imaging.Fit(small, bounds.Width * k, bounds.Height * k, stretch)); sprites["menu"] = name;
        }
        x["sprites"] = sprites; x["detail"] = detail;
    }

    /// <summary>Menu button and portrait: the base character's frame with the new face in it.</summary>
    void AddButtons(Mod m, JsonObject x, string id, CharacterInfo c, HashSet<string> used)
    {
        var face = LoadArt(m, StateFile(m, x, id, "normal"));
        if (face == null) return;
        var icon = x.Text("icon") ?? Library.Powers.Concat(Library.Own(m, "birds").Select(p => p with { Id = $"{m.Id}_{p.Id}" })).FirstOrDefault(p => p.Id == x.Text("ability"))?.Icon;
        foreach (var (key, original) in new[] { ("button", c.Button), ("bigButton", c.BigButton), ("portrait", c.Portrait) })
        {
            var b = Pictures.Bounds(original);
            if (b.IsEmpty) continue;
            var own = StateFile(m, x, id, key == "bigButton" ? "button" : key);
            BitmapSource img;
            if (own != null && LoadArt(m, own) is { } drawn) { used.Add(own); img = Imaging.Fit(drawn, b.Width, b.Height, false); }
            else img = CharacterButton.Make(Pictures, original, face, icon);
            var name = $"CBM_{key}_{m.Id}_{id}".ToUpperInvariant();
            sheet.Add(name, img, (int)Math.Round(-b.X), (int)Math.Round(-b.Y));
            x[key] = name;
        }
    }

    // ---- tools and game script ----------------------------------------------------------------

    void AddTools(JsonObject config)
    {
        var values = new JsonObject(); var rows = new JsonArray();
        foreach (var f in Features.All)
        {
            var v = profile.Features.GetValueOrDefault(f.Id);
            values[f.Id] = v?.DeepClone() ?? Features.DefaultValue(f);
            var row = new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["group"] = f.Group, ["about"] = f.About, ["kind"] = f.IsToggle ? "toggle" : f.Choices != null ? "choice" : "slider", ["default"] = Features.DefaultValue(f) };
            if (f.Choices != null) { row["choices"] = new JsonArray(f.Choices.Select(c => (JsonNode)c).ToArray()); row["labels"] = new JsonObject(f.Choices.Select(c => KeyValuePair.Create(c, (JsonNode)f.LabelFor(c)))); }
            else if (!f.IsToggle) { row["min"] = f.Min; row["max"] = f.Max; row["step"] = f.Step; }
            rows.Add(row);
        }
        config["features"] = values; config["catalog"] = rows;
        config["actionList"] = new JsonArray(Features.Actions.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["name"] = a.Name, ["about"] = a.About, ["kind"] = "action", ["anywhere"] = a.Id == "coins" }).ToArray());
        config["menuKey"] = profile.MenuKey;
        config["hotkeys"] = new JsonObject(profile.Hotkeys.Select(h => KeyValuePair.Create(h.Key, (JsonNode)h.Value)));
        JsonObject Tune(Dictionary<string, Dictionary<string, double>> t) => new(t.Where(k => k.Value.Count > 0).Select(k => KeyValuePair.Create(k.Key, (JsonNode)new JsonObject(k.Value.Select(v => KeyValuePair.Create(v.Key, (JsonNode)v.Value))))));
        config["tuning"] = new JsonObject { ["blocks"] = Tune(profile.TuneBlocks), ["materials"] = Tune(profile.TuneMaterials) };
        config["spawnList"] = new JsonArray(SpawnList().Select(s => (JsonNode)new JsonObject { ["group"] = s.Group, ["name"] = s.Name, ["id"] = s.Id, ["kind"] = "spawn" }).ToArray());
        AddLists(config);
    }

    /// <summary>What scripts can choose from: every piece with its name and group, characters, sceneries, sounds and buildings.</summary>
    static void AddLists(JsonObject config)
    {
        static string Pairs(IEnumerable<(string Id, string Name)> l) => string.Join(";", l.Select(x => x.Id + "=" + x.Name.Replace(';', ',')));
        JsonObject List(string group, IEnumerable<(string, string)> l) => new() { ["group"] = group, ["list"] = Pairs(l) };
        var pieces = new JsonArray(List("Enemies", Names.Enemies.Where(b => !Catalog.OnlyAtStart.Contains(b.Name)).Select(b => (b.Name, Names.Of(b.Name)))));
        foreach (var g in Names.Blocks.GroupBy(Names.Group)) pieces.Add(List(g.Key, g.Select(b => (b.Name, Names.Of(b.Name)))));
        config["pieces"] = pieces;
        config["birdList"] = new JsonArray(Catalog.Characters.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["def"] = c.Def }).ToArray());
        config["themeList"] = Pairs(Catalog.Themes.Select(t => (t, Catalog.ThemeName(t)))); config["tuneList"] = Pairs(Names.Tunes.Select(t => (t, Names.Tune(t))));
        config["soundList"] = new JsonArray(Catalog.Sounds.Keys.Except(Names.Tunes).GroupBy(Names.SoundGroup).OrderBy(g => g.Key).Select(g => (JsonNode)List(g.Key, g.Order(StringComparer.Ordinal).Select(s => (s, Names.Sound(s))))).ToArray());
        config["materialList"] = Pairs(Catalog.Materials.Keys.Where(m => m is not ("levelgoal" or "sensor") && !m.StartsWith("materialBird") && !m.StartsWith("materialPig")).Select(m => (m, Catalog.Pretty(m))));
        static string N(double v) => Math.Round(v, 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
        config["buildings"] = new JsonArray(Architect.Kinds.Select(k => { var s = new Architect(new Random(3)).Build(k.Id); return (JsonNode)new JsonObject { ["id"] = k.Id, ["name"] = k.Name, ["parts"] = string.Join(";", s.Objects.Select(o => $"{o.Name ?? "-"} {o.Type} {N(o.X)} {N(o.Y)} {N(o.Angle)}")), ["joints"] = s.Joints.DeepClone() }; }).ToArray());
    }

    /// <summary>Built-in objects offered by the spawn lists.</summary>
    public static IEnumerable<(string Group, string Name, string Id)> SpawnList()
    {
        foreach (var t in new[] { "BLOCK_TNT_3X3", "BLOCK_TNT_4X4", "BLOCK_TNT_4X4_ARMORED" }.Select(Game.Same).Distinct()) yield return ("Explosives", Features.ObjectName(t), t);
        foreach (var mat in new[] { "WOOD", "LIGHT", "ROCK" })
            foreach (var s in new[] { "2X2", "4X4", "1X4", "1X10", "2X4", "ROUND_4X4", "TRIANGLE_E_4X4" })
                if (Game.Same($"BLOCK_{mat}_{s}_1") is var id && Catalog.Blocks.ContainsKey(id)) yield return ("Blocks", Features.ObjectName(id), id);
        foreach (var b in Catalog.Blocks.Values.Where(b => b.Goal && b.Type == "circle" && !b.Hidden && b.Sprite != null && (b.Name.StartsWith("LEVELGOAL_", StringComparison.Ordinal) || !Game.Now.Sides) && !Catalog.OnlyAtStart.Contains(b.Name))) yield return ("Enemies", Features.ObjectName(b.Name), b.Name);
        foreach (var c in Catalog.Characters) yield return ("Birds and pigs", c.Name, c.Def);
    }

    void WriteRuntime(JsonObject config)
    {
        void Script(string rel, string lua) => Put(rel, Rovio.EncodeScript(lua, Path.GetFileName(rel)));
        const string common = @"data\scripts_common\", cbm = @"data\scripts\cbm\";
        // The game's own script stays as it is under a new name; a small one that also starts the runtime takes its place.
        Put(common + "gamelogic_orig.lua", File.ReadAllBytes(Path.Combine(play, common + "gamelogic.lua")));
        bool star = Game.Now == Game.StarWars; string more = star ? ", false, false" : ""; var start = new StringBuilder($"loadLuaFile(commonScriptPath .. \"/gamelogic_orig.lua\", \"\"{more})\n");
        void Run(string part) => start.Append($"loadLuaFile(scriptPath .. \"/cbm/{part}.lua\", \"\"{more})\n");
        Run("config"); foreach (var r in Runtime) { Run(r); Script(cbm + r + ".lua", Catalog.Resource(r + ".lua")); }
        start.Append("CBM.startMods()\n"); if (Trial != null) { Run("trial"); Script(cbm + "trial.lua", Catalog.Resource("trial.lua")); } if (!star) start.Append("CBM_GAME.finish()\n");
        Script(common + "gamelogic.lua", start.ToString());
        // Written in small steps, because one Lua function can only hold so many different values. A line that starts
        // with a bracket would continue the line before it, so every statement ends with a semicolon.
        var b = new StringBuilder("CBM_CONFIG = { mods = {} };\n");
        foreach (var (k, v) in config)
        {
            if (k == "mods")
            {
                foreach (var m in v.AsArray().OfType<JsonObject>())
                {
                    b.Append("(function()\nlocal m = {};\nCBM_CONFIG.mods[#CBM_CONFIG.mods + 1] = m;\n");
                    foreach (var (mk, mv) in m)
                    {
                        if (mv is JsonArray list && list.Count > 0 && list[0] is JsonObject)
                        {
                            b.Append("m.").Append(mk).Append(" = {};\n");
                            foreach (var item in list) b.Append("(function() m.").Append(mk).Append("[#m.").Append(mk).Append(" + 1] = ").Append(Lua.From(item)).Append(" end)();\n");
                        }
                        else if (mv != null) b.Append("m.").Append(mk).Append(" = ").Append(Lua.From(mv)).Append(";\n");
                    }
                    b.Append("end)();\n");
                }
            }
            else b.Append("(function() CBM_CONFIG.").Append(k).Append(" = ").Append(Lua.From(v)).Append(" end)();\n");
        }
        Script(cbm + "config.lua", b.ToString());
    }

    void WriteGameConfig()
    {
        var text = File.ReadAllText(Path.Combine(profile.GamePath, "config.lua"));
        void Set(string key, string value) => text = Regex.IsMatch(text, $@"(?m)^\s*{key}\s*=") ? Regex.Replace(text, $@"(?m)^\s*{key}\s*=.*$", $"{key} = {value}") : text + $"\n{key} = {value}";
        Set("product", Lua.Str(Copy.SaveName)); if (Copy.Hidden) Set("singleton", "false"); // several of them may run next to each other
        Set("name", Lua.Str("CrazyBirdMod - " + Game.Now.Short));
        Set("width", profile.Width.ToString()); Set("height", profile.Height.ToString()); Set("fullscreen", profile.Fullscreen ? "true" : "false");
        Put("config.lua", new UTF8Encoding(false).GetBytes(text));
    }
}

/// <summary>Draws a character's menu button with a different face, keeping the frame and the power's badge.</summary>
public static class CharacterButton
{
    static bool IsFrame(string part) => part.StartsWith("BTN_", StringComparison.Ordinal) || part.StartsWith("BUTTON_", StringComparison.Ordinal);
    static bool IsBadge(string part) => part.StartsWith("ABILITY_", StringComparison.Ordinal);

    public static BitmapSource Make(SpriteLibrary lib, string original, BitmapSource face, string icon)
    {
        var b = lib.Bounds(original);
        var frame = System.Windows.Rect.Empty; Part badge = null;
        foreach (var p in lib.Composites.GetValueOrDefault(original) ?? new())
        {
            if (IsBadge(p.Sprite)) badge = p;
            else if (IsFrame(p.Sprite)) { var f = lib.Bounds(p.Sprite); f.Offset(p.X, p.Y); frame.Union(f); }
        }
        // A portrait has no frame, so the face may fill it.
        double room = frame.IsEmpty ? 1 : 0.74;
        if (frame.IsEmpty) frame = b;
        return Imaging.Compose((int)Math.Ceiling(b.Width), (int)Math.Ceiling(b.Height), dc =>
        {
            dc.PushTransform(new System.Windows.Media.TranslateTransform(-b.X, -b.Y));
            lib.Draw(dc, original, IsFrame);
            double k = Math.Min(frame.Width * room / face.PixelWidth, frame.Height * room / face.PixelHeight), w = face.PixelWidth * k, h = face.PixelHeight * k;
            dc.DrawImage(face, new System.Windows.Rect(frame.X + (frame.Width - w) / 2, frame.Y + (frame.Height - h) / 2, w, h));
            if (badge == null) return;
            var mark = badge.Sprite.EndsWith("_BIG", StringComparison.Ordinal) && lib.Has(icon + "_BIG") ? icon + "_BIG" : lib.Has(icon) ? icon : badge.Sprite;
            dc.PushTransform(new System.Windows.Media.TranslateTransform(badge.X, badge.Y));
            lib.Draw(dc, mark, _ => true);
        });
    }
}
