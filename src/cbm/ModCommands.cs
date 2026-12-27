using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CrazyBirdMod.Core;
using CrazyBirdMod.UI;
using Out = System.Console;
using static CrazyBirdMod.Commands.Shared;

namespace CrazyBirdMod.Commands;

/// <summary>Making and managing mods: birds, enemies, blocks, sceneries, scripts, pictures, sounds.</summary>
static class ModCommands
{
    /// <summary>What can be set on a bird, enemy, block or scenery. Key is the name in the file, Words are the names people may type.</summary>
    sealed record Field(string Words, string Key, string About, string Type = "number", double Min = 0, double Max = 0);

    static readonly Field Name = new("name", "name", "the name players see", "text"), Size = new("size", "size", "1 is as large as the original", Min: .4, Max: 4), Weight = new("weight", "weight", "1 is normal", Min: .1, Max: 12);
    static readonly Field Bounce = new("bounce", "bounce", "0 stops dead, 1 bounces like rubber", Min: 0, Max: 1.4), Grip = new("grip friction", "friction", "0 slides like ice", Min: 0, Max: 10), Raw = new("override", "override", "raw values for the game's own object table, as {json}", "json");
    static readonly Dictionary<string, Field[]> Fields = new()
    {
        ["birds"] = new[]
        {
            Name, new("base like", "base", "the bird it moves and sounds like: cbm list birds", "bird"), new("side", "side", "both, light or dark", "side"), new("power ability", "ability", "a ready-made power, one of this mod's scripts, another bird's own, or none: cbm list powers", "power"), new("strength abilitypower", "abilityPower", "how strong a ready-made power is", Min: .25, Max: 4),
            Size, Weight, new("launch speed", "power", "launch power, 1 is normal", Min: .3, Max: 4), new("gravity", "gravity", "0 flies straight, below 0 falls up", Min: -1, Max: 3), new("homing", "homing", "how much it curves toward enemies", Min: 0, Max: 1), new("shots", "shots", "birds per shot", Min: 1, Max: 9), Bounce, Grip,
            new("damage", "damage", "how hard it hits every material", Min: .1, Max: 10), new("explode explodeonhit", "explodeOnHit", "explodes on its first hit, 0 is off", Min: 0, Max: 4), new("trail", "trail", "what it leaves behind: " + string.Join(", ", Features.TrailChoices.Select(t => Features.TrailName(t).ToLowerInvariant())), "trail"), new("badge icon", "icon", "the small sign above the bird, such as speeder or gravity", "badge"),
            new("sound.launch", "sounds.launch", "a sound of this mod or of the game", "sound"), new("sound.power sound.special", "sounds.special", "", "sound"), new("sound.hit sound.collision", "sounds.collision", "", "sound"), new("sound.waiting sound.idle", "sounds.idle", "", "sound"), new("sound.gone sound.destroy", "sounds.destroy", "", "sound"), Raw,
        },
        ["enemies"] = new[]
        {
            Name, new("base like", "base", "the enemy it is made from: cbm list enemies", "enemy"), Size, new("toughness", "toughness", "how much it can take", Min: .1, Max: 40), Weight, Bounce, Grip, new("points score", "score", "for defeating it", Min: 0, Max: 50000),
            new("does behaviour behaviours", "behaviours", "what it does, may be written several times: does=\"shooter every=3\". cbm list behaviours", "does"), new("visits chance", "spawn.chance", "how likely it drops into the game's own levels", Min: 0, Max: 1), new("visitors count", "spawn.count", "how many drop in there", Min: 1, Max: 8), Raw,
        },
        ["blocks"] = new[]
        {
            Name, new("base like", "base", "the block it is made from: cbm list blocks", "block"), Size, new("toughness", "toughness", "how much it can take", Min: .05, Max: 20), Weight, Bounce, Grip, new("damage", "damage", "how much it hurts what it falls on", Min: .1, Max: 10),
            new("does behaviour behaviours", "behaviours", "what it does, may be written several times. cbm list behaviours", "does"), Raw,
        },
        ["themes"] = new[]
        {
            Name, new("base like", "base", "where its ground and foreground come from: cbm list scenery", "scenery"), new("sky", "sky", "a colour such as #203060", "colour"), new("music", "music", "cbm list music", "music"), new("front keepfront", "keepFront", "yes keeps the ground picture of the base, no removes it", "yes"),
            new("layer layers", "layers", "a picture in the background, may be written several times, from far to near: layer=\"moon.png distance=0.9 scale=1 x=200 y=-150\". Also alpha=, drift= and repeat=yes. layer=none leaves only the sky", "layer"),
        },
    };
    static string Near(string name, IEnumerable<string> all) => CrazyBirdMod.Core.Finder.Near(name, all);
    static readonly string[] Looks = Art.States.Select(s => s.Id).ToArray();

    static string Bird => Core.Game.Now.Sides ? "Luke pilot" : "Chuck"; static string Enemy => Core.Game.Now.Sides ? "battle droid" : "helmet pig";
    static string FieldHelp(string kind) => string.Join("\n", Fields[kind].Where(f => f.About != "" && (f.Key != "side" || Core.Game.Now.Sides)).Select(f => $"  {f.Words.Split(' ')[0] + (f.Type == "number" ? $"={N(f.Min)}..{N(f.Max)}" : "="),-20} {f.About}"));
    static string PictureHelp(string kind) => $"  picture=<file>       its picture{(kind == "blocks" ? "" : ", drawn looking " + (kind == "birds" ? "right" : "left"))}. Empty edges are trimmed\n  {string.Join(" ", Art.For(kind).Where(s => s.Id != "normal").Select(s => s.Id + "="))}   more pictures for other moments\n  cutout=yes           makes the background of these pictures see-through\n  recolour=\"120\"       instead of a picture: the original in other colours. Turn (-180 to 180), strength, brightness: \"120 1.2 0.9\"";

    public static readonly Command[] All =
    {
        new("Mods", "mods", "", "Lists your mods", "", List),
        new("Mods", "mod", "<mod>", "Shows everything inside a mod, and mistakes in its scripts", "", Show),
        new("Mods", "new", "<name>", "Makes an empty mod and switches it on", "author= about=", New),
        new("Mods", "add", "<what> <mod> <name> [key=value ...]", "Adds a bird, enemy, block, scenery, script, sound, picture, text or setting. Changes it if it is already there", "replace= cutout code=", Add,
            $"""
            A new bird, enemy, block or scenery starts as a copy of its base, and every key changes one thing. An empty value (size=) goes back to the base.

            cbm add bird <mod> "Night Owl" base="{Bird}" power=meteors size=1.2 picture=owl.png
            {FieldHelp("birds")}
            {PictureHelp("birds")}

            cbm add enemy <mod> "Shield Droid" base="{Enemy}" does=shield does="shooter every=4"
            {FieldHelp("enemies")}
            {PictureHelp("enemies")}

            cbm add block <mod> "Trampoline" base="wood 1x4" does=trampoline
            {FieldHelp("blocks")}
            {PictureHelp("blocks")}

            cbm add scenery <mod> "Red Night" base="Tatooine canyon" sky=#401020
            {FieldHelp("themes")}

            cbm add script  <mod> <name> <file.lua>             or - to pipe it in, or --code "..."
            cbm add sound   <mod> <file> [name]                 or --replace <game sound>: cbm list sounds
            cbm add picture <mod> <file> [name] [--cutout]      or --replace <game picture>
            cbm add text    <mod> "<what the game says>" "<new text>"
            cbm add setting <mod> <id> name="Speed" type=slider min=1 max=9 step=1 default=3 about="..."
                type is toggle, slider or choice (choices=red,green,blue). Scripts read it with CBM.setting

            Levels have their own commands: cbm help make
            """),
        new("Mods", "delete", "<what> <mod> <name>", "Moves one thing of a mod to the Recycle Bin", "", Delete, "What: bird, enemy, block, scenery, level, script, sound, picture, text or setting."),
        new("Mods", "edit", "<mod> key=value ...", "Changes a mod's name, author, version, about, icon, games, requires or conflicts", "", Edit, "cbm edit my_mod name=\"My mod\" version=1.1 about=\"Five new birds\" icon=icon.png requires=other_mod\ncbm edit my_mod games=\"sw2 seasons\"     the games it was tried in, or games=all\nThe folder keeps its name, because levels and other mods use it."),
        new("Mods", "on", "<mod> ...", "Switches mods on", "", a => Switch(a, true)),
        new("Mods", "off", "<mod> ...", "Switches mods off", "", a => Switch(a, false)),
        new("Mods", "import", "<file or folder>", "Adds a mod from a .cbm or .zip file or a folder", "replace", Import, "--replace  overwrites the mod if it is already there"),
        new("Mods", "compile", "<mod or mod folder> [file.cbm]", "The mod compiler: checks a mod and turns it into one file for other people", "test anyway", Compile, """
            Every file of the mod is checked first. Mistakes come with the file and the line, and stop it.
            The finished file lands in the folder "Compiled mods" unless you name another one. Others add it with
            cbm import, or drop it into the CrazyBirdMod window.
              --test     also starts the game out of sight and reports what the scripts do wrong there
              --anyway   writes the file in spite of mistakes in scripts, pictures and sounds
            """),
        new("Mods", "export", "<mod> [file.cbm]", "Packs a mod's folder into one file, without checking it", "", Export),
        new("Mods", "copy", "<mod>", "Makes a copy of a mod", "", Copy),
        new("Mods", "remove", "<mod>", "Moves a whole mod to the Recycle Bin", "", Remove),
        new("Trying it out", "try", "<mod>/<bird, enemy, block or scenery>", "Tries one thing in a small level, in the background", "photos= shots= tries= watch", Try, """
              --photos <folder>  photos from the real game
              --shots "35 50"    the angles to shoot at
              --tries 2          how often the little level is played
              --watch            opens the game instead, so that you can play it yourself
            """),
    };

    static string Kind(string s) => s.ToLowerInvariant() switch
    {
        "bird" or "birds" or "character" => "birds", "enemy" or "enemies" => "enemies", "block" or "blocks" => "blocks", "scenery" or "sceneries" or "theme" or "themes" => "themes", "level" or "levels" => "levels", "script" or "scripts" => "scripts",
        "sound" or "sounds" => "sounds", "picture" or "pictures" or "art" => "pictures", "text" or "texts" => "texts", "setting" or "settings" => "settings",
        _ => throw new UsageException($"I don't know what {s} is. There are bird, enemy, block, scenery, level, script, sound, picture, text and setting."),
    };
    static string One(string kind) => kind switch { "birds" => "bird", "enemies" => "enemy", "blocks" => "block", "themes" => "scenery", _ => kind.TrimEnd('s') };
    static bool IsOn(Mod m) => Shared.Profile.Enabled.Contains(m.Id);
    static int Said(Args a, string text, JsonObject more = null) { if (a.Json) { var o = new JsonObject { ["ok"] = true, ["message"] = text }; foreach (var (k, v) in more ?? new()) o[k] = v?.DeepClone(); Program.Print(o); } else Out.WriteLine(text); return 0; }

    // ---- looking ----------------------------------------------------------------------------------

    static int List(Args a)
    {
        a.Done(); var clashes = ModStore.Clashes(Mods.Where(IsOn).ToList()).ToList();
        if (a.Json) { Program.Print(new JsonObject { ["ok"] = true, ["folder"] = CrazyBirdMod.Core.Profile.ModsDir, ["mods"] = new JsonArray(Mods.Select(m => (JsonNode)new JsonObject { ["id"] = m.Id, ["name"] = m.Name, ["version"] = m.Version, ["author"] = m.Author, ["on"] = IsOn(m), ["contents"] = m.Contents, ["folder"] = m.Dir }).ToArray()), ["problems"] = new JsonArray(clashes.Select(c => (JsonNode)c).ToArray()) }); return 0; }
        if (Mods.Count == 0) { Out.WriteLine("There are no mods yet. Make one: cbm new \"My first mod\""); return 0; } int wide = Mods.Max(m => m.Id.Length);
        foreach (var m in Mods) Out.WriteLine($"{(IsOn(m) ? "on " : "off")}  {m.Id.PadRight(wide)}  {m.Name} {m.Version}{(string.IsNullOrEmpty(m.Author) ? "" : $" by {m.Author}")}: {char.ToLowerInvariant(m.Contents[0])}{m.Contents[1..]}"); foreach (var c in clashes) Out.WriteLine("Problem: " + c); return 0;
    }
    static int Show(Args a)
    {
        var m = Mod(a.Next("the mod")); a.Done(); var bad = Problems(m); string Id(string f) => Path.GetFileNameWithoutExtension(f);
        var groups = new List<(string Name, List<(string Id, string About)> Items)>();
        foreach (var (kind, name) in new[] { ("birds", "Birds"), ("enemies", "Enemies"), ("blocks", "Blocks"), ("levels", "Levels"), ("themes", "Sceneries") }) groups.Add((name, m.Items(kind).Select(f => (Id(f), About(kind, f))).ToList()));
        groups.Add(("Scripts", m.Scripts.Select(f => (Id(f), Count(File.ReadLines(f).Count(), "line", "lines"))).ToList())); groups.Add(("Sounds", m.Sounds.Select(f => (Id(f), "")).Concat(m.ReplacedSounds.Select(f => (Id(f), "replaces the game's"))).ToList()));
        groups.Add(("Pictures", m.Loose().Select(f => (Id(f), "")).Concat(m.ReplacedArt.Select(f => (Id(f), "replaces the game's"))).ToList())); groups.Add(("Texts", (m.Info["text"] as JsonObject ?? new()).Select(t => (t.Key, t.Value?.ToString())).ToList()));
        groups.Add(("Settings", m.Settings.Select(s => (s.Id, $"{s.Name} ({s.Type}, normally {s.Default?.ToJsonString().Trim('"')})")).ToList())); groups.Add(("Game files", m.RawFiles.Select(f => (Path.GetRelativePath(Path.Combine(m.Dir, "files"), f), "")).ToList()));
        if (a.Json)
        {
            var o = new JsonObject { ["ok"] = bad.Count == 0, ["id"] = m.Id, ["name"] = m.Name, ["version"] = m.Version, ["author"] = m.Author, ["about"] = m.About, ["on"] = IsOn(m), ["folder"] = m.Dir }; foreach (var (n, items) in groups) o[n.ToLowerInvariant()] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["about"] = i.About }).ToArray());
            o["problems"] = new JsonArray(bad.Select(b => (JsonNode)b).ToArray()); Program.Print(o); return bad.Count == 0 ? 0 : 1;
        }
        Out.WriteLine($"{m.Name} {m.Version}{(string.IsNullOrEmpty(m.Author) ? "" : $" by {m.Author}")} ({(IsOn(m) ? "on" : "off")})\n{(string.IsNullOrEmpty(m.About) ? "" : m.About + "\n")}{m.Dir}");
        foreach (var (n, items) in groups.Where(g => g.Items.Count > 0)) { int wide = Math.Min(36, items.Max(i => i.Id.Length)); Out.WriteLine(n); foreach (var (id, about) in items) Out.WriteLine($"  {id.PadRight(wide)}  {about}".TrimEnd()); }
        if (groups.All(g => g.Items.Count == 0)) Out.WriteLine($"It is still empty. For example: cbm add bird {m.Id} \"My bird\" power=meteors"); foreach (var b in bad) Out.WriteLine("Problem: " + b); return bad.Count == 0 ? 0 : 1;
    }
    /// <summary>One line about a bird, level and so on.</summary>
    static string About(string kind, string file)
    {
        JsonObject o; try { o = Json.ReadObject(file); } catch (Exception e) when (e is JsonException or IOException) { return "can't be read"; } var name = o.Text("name") ?? Catalog.Pretty(Path.GetFileNameWithoutExtension(file)); var basis = o.Text("base");
        if (kind == "levels") { var l = Level.FromJson(o); return $"{name}: {Count(l.Objects.Count, "piece", "pieces")}, {Count(l.Birds.Count, "bird", "birds")}"; }
        var from = basis == null ? "" : kind switch { "birds" => Catalog.Characters.FirstOrDefault(c => c.Id == basis)?.Name ?? basis, "themes" => Catalog.ThemeName(basis), _ => Names.Of(basis).ToLowerInvariant() }; var extra = new List<string>(); if (from != "") extra.Add("from " + from); if (o.Text("ability") is { } p) extra.Add("power " + p);
        if (o["behaviours"] is JsonArray b && b.Count > 0) extra.Add("does " + string.Join(", ", b.Select(x => x is JsonObject y ? y.Text("type") : x?.ToString()))); return extra.Count == 0 ? name : $"{name}: {string.Join(", ", extra)}";
    }
    static List<string> Problems(Mod m)
    {
        var bad = m.Problems.ToList(); foreach (var f in m.Scripts) if (LuaCheck.Problem(File.ReadAllText(f)) is { } p) bad.Add($"{Path.GetFileName(f)}, line {p.Line}: {p.Text}");
        foreach (var k in CrazyBirdMod.Core.Mod.Kinds) foreach (var f in m.Items(k)) try { Json.ReadObject(f); } catch (Exception e) when (e is JsonException or IOException) { bad.Add($"{Path.GetFileName(f)} can't be read: {e.Message}"); } return bad;
    }

    // ---- whole mods -------------------------------------------------------------------------------

    static int New(Args a)
    {
        var name = string.Join(" ", a.Rest()).Trim(); if (name == "") throw new UsageException("Something is missing: the name."); if (Mods.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } old) throw new ModException($"There already is a mod called {old.Name}: {old.Id}");
        var made = ModStore.Create(name, a["author"] ?? Mods.Select(m => m.Author).LastOrDefault(x => !string.IsNullOrEmpty(x))); if (a["about"] is { } about) { made.Info["about"] = about; made.SaveInfo(); } Shared.Profile.Enabled.Add(made.Id); Reload(); _ = Mods; Shared.Profile.Save();
        return Said(a, $"Made {made.Name}. Its name for commands is {made.Id}, its folder is {made.Dir}", new() { ["id"] = made.Id, ["folder"] = made.Dir });
    }
    static int Switch(Args a, bool on)
    {
        var names = a.Rest(); if (names.Count == 0) throw new UsageException("Something is missing: the mod."); var mods = names.Select(Mod).ToList();
        foreach (var m in mods) if (on) { if (!IsOn(m)) Shared.Profile.Enabled.Add(m.Id); } else Shared.Profile.Enabled.Remove(m.Id); Shared.Profile.Save(); var text = $"{string.Join(", ", mods.Select(m => m.Name))} {(mods.Count == 1 ? "is" : "are")} {(on ? "on" : "off")}.";
        var clash = on ? ModStore.Clashes(Mods.Where(IsOn).ToList()).ToList() : new(); return Said(a, text + string.Concat(clash.Select(c => "\nProblem: " + c)));
    }
    static int Import(Args a)
    {
        var from = a.Next("the file"); a.Done(); if (!File.Exists(from) && !Directory.Exists(from)) throw new ModException($"There is no file {from}."); Mod there = null;
        var m = ModStore.Import(Path.GetFullPath(from), (old, _) => { there = old; return a.Has("replace"); }); if (m == null) throw new ModException($"{there.Name} {there.Version} is already there. --replace overwrites it."); if (!IsOn(m)) Shared.Profile.Enabled.Add(m.Id); Reload(); _ = Mods; Shared.Profile.Save();
        return Said(a, $"Added {m.Name} {m.Version}: {char.ToLowerInvariant(m.Contents[0])}{m.Contents[1..]}. It is on.", new() { ["id"] = m.Id });
    }
    static int Compile(Args a)
    {
        var name = a.Next("the mod"); var to = a.Maybe(); a.Done(); var m = File.Exists(Path.Combine(name, "mod.json")) ? Core.Mod.Read(Path.GetFullPath(name)) : Mod(name);
        to = to == null ? Path.Combine(Compiler.OutputDir, Compiler.FileName(m)) : Path.GetFullPath(to); if (Directory.Exists(to)) to = Path.Combine(to, Compiler.FileName(m)); if (Path.GetExtension(to).ToLowerInvariant() != ".cbm") to += ".cbm";
        var r = Compiler.Compile(m, to, Shared.Profile, Mods, a.Has("test"), a.Has("anyway")); int bad = r.Mistakes.Count();
        if (a.Json) Program.Print(new JsonObject { ["ok"] = r.File != null, ["file"] = r.File, ["size"] = r.Size, ["files"] = r.Files, ["findings"] = new JsonArray(r.Findings.Select(f => (JsonNode)new JsonObject { ["mistake"] = f.Mistake, ["file"] = f.Where, ["line"] = f.Line, ["text"] = f.Text }).ToArray()) });
        else
        {
            foreach (var f in r.Findings.OrderBy(f => !f.Mistake)) Out.WriteLine((f.Mistake ? "Mistake: " : "Good to know: ") + f);
            Out.WriteLine(r.File == null ? $"{m.Name} wasn't compiled. Fix the {(bad == 1 ? "mistake" : $"{bad} mistakes")} above first." : $"{m.Name} {m.Version} is compiled: {r.File} ({Math.Max(1, r.Size / 1024)} KB, {r.Files} files, {r.Seconds:0.0} seconds).\nOthers add it with: cbm import \"{Path.GetFileName(r.File)}\", or drop it into the CrazyBirdMod window.");
        }
        return r.File == null ? 1 : 0;
    }
    static int Export(Args a)
    {
        var m = Mod(a.Next("the mod")); var to = Path.GetFullPath(a.Maybe() ?? m.Id + ".cbm"); a.Done(); if (Directory.Exists(to)) to = Path.Combine(to, m.Id + ".cbm"); if (Path.GetExtension(to).ToLowerInvariant() is not (".cbm" or ".zip")) to += ".cbm"; Directory.CreateDirectory(Path.GetDirectoryName(to)); ModStore.Export(m, to);
        return Said(a, $"{m.Name} is packed in {to} ({new FileInfo(to).Length / 1024.0:#,0} KB).", new() { ["file"] = to });
    }
    static int Copy(Args a) { var m = Mod(a.Next("the mod")); a.Done(); var c = ModStore.Copy(m); Reload(); _ = Mods; Shared.Profile.Save(); return Said(a, $"Made {c.Name}. Its name for commands is {c.Id}. It is off.", new() { ["id"] = c.Id }); }
    static int Remove(Args a) { var m = Mod(a.Next("the mod")); a.Done(); ModStore.Delete(m); Shared.Profile.Enabled.Remove(m.Id); Reload(); _ = Mods; Shared.Profile.Save(); return Said(a, $"{m.Name} is in the Recycle Bin now."); }
    static int Edit(Args a)
    {
        var m = Mod(a.Next("the mod")); var pairs = Pairs(a.Rest()); if (pairs.Count == 0) throw new UsageException("Something is missing: what to change, such as version=1.1.");
        foreach (var (k, v) in pairs)
            switch (k)
            {
                case "name" or "author" or "version" or "about": if (v == "" && k == "name") throw new UsageException("The name can't be empty."); m.Info[k] = v; break;
                case "requires" or "conflicts": { var l = v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries); foreach (var x in l) if (Mods.All(y => y.Id != x)) Out.Error.WriteLine($"Good to know: there is no mod called {x} here."); if (l.Length == 0) m.Info.Remove(k); else m.Info[k] = new JsonArray(l.Select(x => (JsonNode)x).ToArray()); break; }
                case "games": { var l = v.Equals("all", StringComparison.OrdinalIgnoreCase) ? Core.Game.All.ToList() : v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Core.Game.Find(x) ?? throw new UsageException($"There is no game called {x}. Known are: {string.Join(", ", Core.Game.All.Select(g => g.Id))}.")).Distinct().ToList(); if (l.Count == 0) throw new UsageException("Name at least one game."); m.Info["games"] = new JsonArray(l.Select(g => (JsonNode)g.Id).ToArray()); break; }
                case "icon": Imaging.SavePng(Art.Square(Imaging.TryLoad(Path.GetFullPath(v)) ?? throw new ModException($"{v} isn't a picture that can be read.")), Path.Combine(m.Dir, "icon.png")); break;
                default: throw new UsageException($"A mod has name, author, version, about, icon, games, requires and conflicts, but no {k}.");
            }
        m.SaveInfo(); return Said(a, $"Changed {string.Join(", ", pairs.Select(p => p.Key))} of {m.Info.Text("name", m.Id)}.");
    }

    // ---- adding things ----------------------------------------------------------------------------

    static List<(string Key, string Value)> Pairs(IEnumerable<string> words) => words.Select(w => { int at = w.IndexOf('='); return at > 0 ? (w[..at].Trim().ToLowerInvariant(), w[(at + 1)..].Trim()) : throw new UsageException($"\"{w}\" should look like key=value. Put values with spaces in quotes: name=\"Night Owl\""); }).ToList();

    static int Add(Args a)
    {
        var kind = Kind(a.Next("what to add: bird, enemy, block, scenery, script, sound, picture, text or setting")); if (kind == "levels") throw new UsageException("Levels are made from a text file: cbm make <mod> level.txt. More about it: cbm guide level"); var m = Mod(a.Next("the mod"));
        return kind switch { "scripts" => AddScript(a, m), "sounds" => AddSound(a, m), "pictures" => AddPicture(a, m), "texts" => AddText(a, m), "settings" => AddSetting(a, m), _ => AddItem(a, m, kind) };
    }

    static int AddItem(Args a, Mod m, string kind)
    {
        var name = a.Next("its name"); if (Regex.IsMatch(name, @"^\w+=")) throw new UsageException("The name comes first, then what to change."); var pairs = Pairs(a.Rest()); var one = One(kind); var find = Finder(m); var notes = new List<string>();
        var file = m.Items(kind).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(ModStore.Slug(name), StringComparison.OrdinalIgnoreCase)) ?? m.Items(kind).FirstOrDefault(f => Title(f).Equals(name, StringComparison.OrdinalIgnoreCase)); bool fresh = file == null;
        file ??= Path.Combine(m.Dir, kind, ModStore.Slug(name) + ".json"); var o = fresh ? new JsonObject { ["name"] = name, ["base"] = kind switch { "birds" => Game.Now.Bird, "enemies" => Game.Now.Enemy, "blocks" => Game.Now.Box, _ => Game.Now.Scenery } } : Json.ReadObject(file);
        var pictures = new Dictionary<string, string>(); double[] recolour = null; bool cut = a.Has("cutout"); var cleared = new HashSet<string>();
        foreach (var (key, value) in pairs)
        {
            if (kind != "themes" && (key == "picture" || Looks.Contains(key) && Art.States.First(s => s.Id == key).Kinds.Contains(kind))) { pictures[key == "picture" ? "normal" : key] = value; continue; }
            if (key == "cutout") { cut = Yes(value); continue; } if (key is "recolour" or "recolor" && kind != "themes") { recolour = value.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, out var d) ? d : throw new UsageException("Recolouring takes numbers: recolour=\"120 1.2 0.9\"")).ToArray(); continue; }
            var all = Fields[kind]; var f = all.FirstOrDefault(f => f.Words.Split(' ').Contains(key));
            // power=2 is the launch power, power=meteors the ability: both are called power.
            if (kind == "birds" && key == "power" && double.TryParse(value, out _)) f = all.First(f => f.Key == "power");
            if (f == null) throw new UsageException($"{(one == "enemy" ? "An" : "A")} {one} has no {key}. It has {string.Join(", ", all.Select(f => f.Words.Split(' ')[0]))}{(kind == "themes" ? "" : ", picture and recolour")}.");
            if (value == "" || value.Equals("normal", StringComparison.OrdinalIgnoreCase)) { Put(o, f.Key, null); continue; }
            Put(o, f.Key, Read(f, value, m, kind, find, o, cleared, notes));
        }
        if (o["spawn"] is JsonObject s && s["chance"] == null) s["chance"] = .35; if (o["spawn"] is JsonObject s0 && s0.Num("chance", 0) <= 0) o.Remove("spawn");
        var id = Path.GetFileNameWithoutExtension(file); string To(string state) => Path.Combine(m.Dir, "art", id + (state == "normal" ? "" : "_" + state) + ".png");
        if (recolour != null) Recolour(kind, o, recolour, To); // before the other pictures, so those win
        foreach (var (state, from) in pictures) { Art.Save(Path.GetFullPath(from), To(state), true); if (cut) Imaging.SavePng(Art.CutOut(Imaging.Load(To(state))), To(state)); }
        if (pictures.Count > 0 && !File.Exists(To("normal"))) notes.Add("The other pictures only count next to a normal one: picture=<file>"); Directory.CreateDirectory(Path.GetDirectoryName(file)); Json.Write(file, o); foreach (var n in notes) Out.Error.WriteLine("Good to know: " + n);
        var use = kind switch { "birds" => $"birds: {name}", "enemies" or "blocks" => $"{name.ToLowerInvariant()} at 5", _ => $"scenery: {name}" };
        return Said(a, $"{(fresh ? "Added" : "Changed")} the {one} {o.Text("name", name)} ({m.Id}/{id}).{(fresh ? $" In this mod's levels: {use}\nTry it: cbm try {m.Id}/{id}" : "")}", new() { ["id"] = id, ["file"] = file, ["data"] = o, ["notes"] = new JsonArray(notes.Select(n => (JsonNode)n).ToArray()) });
    }
    /// <summary>Sets a value, also inside another one: "sounds.launch". null takes it away.</summary>
    static void Put(JsonObject o, string key, JsonNode value)
    {
        int dot = key.IndexOf('.'); if (dot < 0) { if (value == null) o.Remove(key); else o[key] = value; return; }
        var outer = key[..dot]; if (o[outer] is not JsonObject inner) { if (value == null) return; o[outer] = inner = new JsonObject(); } Put(inner, key[(dot + 1)..], value); if (inner.Count == 0) o.Remove(outer);
    }
    static bool Yes(string v) => v.ToLowerInvariant() switch { "yes" or "true" or "on" or "1" => true, "no" or "false" or "off" or "0" => false, _ => throw new UsageException($"\"{v}\" should be yes or no.") };

    static JsonNode Read(Field f, string v, Mod m, string kind, Finder find, JsonObject now, HashSet<string> cleared, List<string> notes)
    {
        string What() => f.Words.Split(' ')[0]; bool Is(string x) => x != null && x.Equals(v, StringComparison.OrdinalIgnoreCase);
        switch (f.Type)
        {
            case "text": return v;
            case "yes": return Yes(v);
            case "json": try { return JsonNode.Parse(v) as JsonObject ?? throw new UsageException($"{What()} takes {{json}}."); } catch (JsonException e) { throw new UsageException($"{What()} isn't valid JSON: {e.Message}"); }
            case "number":
                if (!double.TryParse(v, out var d) || !double.IsFinite(d)) throw new UsageException($"{What()} takes a number from {N(f.Min)} to {N(f.Max)}."); if (d < f.Min || d > f.Max) notes.Add($"{What()} usually goes from {N(f.Min)} to {N(f.Max)}. The game may not cope well with {N(d)}."); return d;
            case "side": return v.ToLowerInvariant() switch { "both" => "both", "light" or "bird" or "birds" => "light", "dark" or "pork" or "pigs" => "dark", _ => throw new UsageException("side is both, light or dark.") };
            case "bird": { var id = find.Bird(v); return id != null && !id.Contains(':') ? id : throw new ModException($"There is no bird called {v} in the game.{find.Like("bird", v)}"); }
            case "enemy": { var id = find.Piece(v); return id != null && !id.Contains(':') && Catalog.Blocks.TryGetValue(id, out var b) && b.Goal ? id : throw new ModException($"There is no enemy called {v} in the game.{Near(v, Names.Enemies.Select(e => Names.Of(e.Name)))} See cbm list enemies"); }
            case "block": { var id = find.Piece(v); return id != null && !id.Contains(':') && Catalog.Blocks.TryGetValue(id, out var b) && !b.Goal ? id : throw new ModException($"There is no block called {v} in the game.{find.Like("piece", v)}"); }
            case "scenery": { var id = find.Scenery(v); return id != null && !id.Contains(':') ? id : throw new ModException($"There is no scenery called {v} in the game.{find.Like("scenery", v)}"); }
            case "music": return find.Music(v) ?? (Catalog.Sounds.ContainsKey(v) ? v : throw new ModException($"There is no music called {v}.{find.Like("music", v)}"));
            case "power":
            {
                if (Is("none")) return "none"; var p = Library.Own(m, "birds").Concat(Library.Powers).FirstOrDefault(p => Is(p.Id) || Is(p.Name)); if (p != null) return p.Id; var id = find.Bird(v); if (id != null && !id.Contains(':')) return id;
                throw new ModException($"There is no power called {v}.{Near(v, Library.Own(m, "birds").Concat(Library.Powers).SelectMany(p => new[] { p.Id, p.Name }))} See cbm list powers. A bird's name takes that bird's own power.");
            }
            case "trail": return Features.TrailChoices.FirstOrDefault(t => Is(t) || Is(Features.TrailName(t))) ?? throw new ModException($"There is no trail called {v}.{Near(v, Features.TrailChoices.Select(Features.TrailName))} There are {string.Join(", ", Features.TrailChoices.Select(t => Features.TrailName(t).ToLowerInvariant()))}.");
            case "badge": { string Bare(string n) => Regex.Replace(n.ToUpperInvariant().Replace(' ', '_'), "^ABILITY_|_(LIGHT|DARK|BIG)$", ""); var hits = Sprites.Names.Where(n => n.StartsWith("ABILITY_") && !n.EndsWith("_BIG")).Order().ToList(); return hits.FirstOrDefault(n => Is(n)) ?? hits.FirstOrDefault(n => Bare(n) == Bare(v)) ?? throw new ModException($"There is no badge called {v}. There are {string.Join(", ", hits.Select(h => Bare(h).ToLowerInvariant()).Distinct())}."); }
            case "sound": return m.Sounds.Select(Path.GetFileNameWithoutExtension).FirstOrDefault(s => Is(s) || ModStore.Slug(s) == ModStore.Slug(v)) is { } own ? ModStore.Slug(own) : Catalog.Sounds.Keys.FirstOrDefault(k => Is(k)) ?? throw new ModException($"There is no sound called {v}.{Near(v, Catalog.Sounds.Keys)} See cbm list sounds, or add your own: cbm add sound {m.Id} <file>");
            case "colour":
            {
                var hex = Regex.Match(v, "^#?([0-9a-fA-F]{6})$"); var c = hex.Success ? Enumerable.Range(0, 3).Select(i => Convert.ToInt32(hex.Groups[1].Value.Substring(i * 2, 2), 16)).ToArray() : v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) && n is >= 0 and <= 255 ? n : -1).ToArray();
                return c.Length == 3 && c.All(x => x >= 0) ? new JsonArray(c.Select(x => (JsonNode)x).ToArray()) : throw new UsageException("A colour looks like #203060 or 32,48,96.");
            }
            case "does":
            {
                if (cleared.Add("does")) now.Remove(f.Key); var list = (now[f.Key] as JsonArray)?.DeepClone().AsArray() ?? new JsonArray(); if (!Is("none")) list.Add(Does(v, m, kind, find)); return list.Count == 0 ? null : list;
            }
            case "layer":
            {
                if (cleared.Add("layer")) now[f.Key] = new JsonArray(); var list = now[f.Key].DeepClone().AsArray(); if (!Is("none")) list.Add(LayerOf(v, m)); return list;
            }
            default: throw new InvalidOperationException(f.Type);
        }
    }
    /// <summary>"shooter every=3 what=tusken raider": a name, then settings whose values may have spaces.</summary>
    static (string Name, List<(string Key, string Value)> Set) Split(string v)
    {
        var parts = Regex.Split(v.Trim(), @"\s+(?=\w+=)"); bool named = !Regex.IsMatch(parts[0], @"^\w+="); return (named ? parts[0].Trim() : "", parts.Skip(named ? 1 : 0).Select(p => { int at = p.IndexOf('='); return (p[..at].ToLowerInvariant(), p[(at + 1)..].Trim()); }).ToList());
    }
    static JsonObject Does(string v, Mod m, string kind, Finder find)
    {
        var (name, set) = Split(v); var b = Library.Own(m, kind).Concat(Library.For(kind)).FirstOrDefault(b => b.Id.Equals(name, StringComparison.OrdinalIgnoreCase) || b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ModException($"There is no behaviour called {name}.{Near(name, Library.Own(m, kind).Concat(Library.For(kind)).SelectMany(p => new[] { p.Id, p.Name }))} See cbm list behaviours");
        var o = new JsonObject { ["type"] = b.Id };
        foreach (var (k, x) in set)
        {
            var s = b.Settings.FirstOrDefault(s => s.Id.Equals(k, StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException(b.Settings.Count == 0 ? $"{b.Name} has no settings." : $"{b.Name} has {string.Join(", ", b.Settings.Select(s => s.Id))}, but no {k}.");
            if (s.IsNumber) o[s.Id] = double.TryParse(x, out var d) ? d : throw new UsageException($"{s.Id} takes a number from {N(s.Min)} to {N(s.Max)}.");
            else o[s.Id] = s.Id != "what" || x == "current" ? x : find.Piece(x) ?? (find.Bird(x) is { } bird ? bird : null) ?? throw new ModException($"There is nothing called {x}.{find.Like("piece", x)}");
        }
        return o;
    }
    static JsonObject LayerOf(string v, Mod m)
    {
        var (name, set) = Split(v); var o = new JsonObject();
        if (File.Exists(name)) { var to = Path.Combine(m.Dir, "art", ModStore.Slug(Path.GetFileNameWithoutExtension(name)) + ".png"); if (!Path.GetFullPath(name).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) Art.Save(name, to, false); o["image"] = Path.GetFileName(to); }
        else if (m.Art.FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } own) o["image"] = Path.GetFileName(own);
        else o["sprite"] = Sprites.Names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ModException($"There is no picture {name}, neither as a file, nor in the mod, nor in the game.");
        o["zDistance"] = .7; bool repeat = false;
        foreach (var (k, x) in set)
        {
            if (k == "repeat") { repeat = Yes(x); continue; } var key = k switch { "distance" or "zdistance" => "zDistance", "scale" or "size" => "scale", "x" or "offsetx" => "offsetX", "y" or "offsety" => "offsetY", "alpha" => "alpha", "drift" or "velx" => "velX", _ => throw new UsageException($"A layer has distance, scale, x, y, alpha, drift and repeat, but no {k}.") };
            o[key] = double.TryParse(x, out var d) ? d : throw new UsageException($"{k} takes a number.");
        }
        o["flags"] = repeat ? new JsonArray("", "H_REPEAT") : new JsonArray("", ""); return o;
    }
    static void Recolour(string kind, JsonObject o, double[] c, Func<string, string> to)
    {
        var basis = o.Text("base"); var def = kind == "birds" ? Catalog.Characters.First(x => x.Id == basis).Def : basis; var states = Catalog.States.GetValueOrDefault(def) ?? new() { ["normal"] = Catalog.Blocks[def].Sprite }; bool any = false;
        foreach (var (state, sprite) in states) if (Art.States.Any(s => s.Id == state && s.Kinds.Contains(kind)) && Sprites.Render(sprite) is { } b) { Directory.CreateDirectory(Path.GetDirectoryName(to(state))); Imaging.SavePng(Art.Recolor(b, c.ElementAtOrDefault(0), c.Length > 1 ? c[1] : 1, c.Length > 2 ? c[2] : 1), to(state)); any = true; }
        if (!any) throw new ModException("The base has no picture that can be recoloured.");
    }

    static int AddScript(Args a, Mod m)
    {
        var name = a.Next("its name"); var code = a["code"] ?? ReadText(a.Next("the .lua file, or - to pipe it in")); a.Done(); if (LuaCheck.Problem(code) is { } bad) throw new ModException($"Line {bad.Line}: {bad.Text}\nThe script was not saved.");
        var file = Path.Combine(m.Dir, "scripts", ModStore.Slug(Path.GetFileNameWithoutExtension(name)) + ".lua"); bool fresh = !File.Exists(file); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, code.Replace("\r\n", "\n"));
        var adds = new[] { ("birds", "power"), ("enemies", "enemy behaviour"), ("blocks", "block behaviour") }.SelectMany(k => Library.Own(m, k.Item1).Where(b => code.Contains($"\"{b.Id}\"")).Select(b => $"{k.Item2} {b.Id}")).ToList();
        return Said(a, $"{(fresh ? "Added" : "Changed")} the script {Path.GetFileName(file)}.{(adds.Count == 0 ? "" : $" It adds the {string.Join(", ", adds)}.")}", new() { ["file"] = file });
    }
    static int AddSound(Args a, Mod m)
    {
        var from = a.Next("the sound file"); var name = a.Maybe(); a.Done(); if (!File.Exists(from)) throw new ModException($"There is no file {from}."); string to;
        if (a["replace"] is { } game) { var id = Catalog.Sounds.Keys.FirstOrDefault(k => k.Equals(game, StringComparison.OrdinalIgnoreCase)) ?? throw new ModException($"The game has no sound called {game}. See cbm list sounds"); to = Path.Combine(m.Dir, "sounds", "replace", id + ".mp3"); }
        else to = Path.Combine(m.Dir, "sounds", ModStore.Slug(name ?? Path.GetFileNameWithoutExtension(from)) + ".mp3"); Audio.ToMp3(Path.GetFullPath(from), to); var made = Path.GetFileNameWithoutExtension(to);
        return Said(a, a["replace"] != null ? $"The game plays yours instead of {made} now." : $"Added the sound {made}. A bird uses it with sound.launch={made}, a script with CBM.play(\"{made}\").", new() { ["id"] = made, ["file"] = to });
    }
    static int AddPicture(Args a, Mod m)
    {
        var from = a.Next("the picture file"); var name = a.Maybe(); a.Done(); if (!File.Exists(from)) throw new ModException($"There is no file {from}."); string to;
        if (a["replace"] is { } game) { var id = Sprites.Names.FirstOrDefault(n => n.Equals(game, StringComparison.OrdinalIgnoreCase)) ?? throw new ModException($"The game has no picture called {game}."); to = Path.Combine(m.Dir, "art", "replace", id + ".png"); }
        else to = Path.Combine(m.Dir, "art", ModStore.Slug(name ?? Path.GetFileNameWithoutExtension(from)) + ".png"); Art.Save(Path.GetFullPath(from), to, false); if (a.Has("cutout")) Imaging.SavePng(Art.CutOut(Imaging.Load(to)), to);
        return Said(a, a["replace"] != null ? $"The game shows yours instead of {Path.GetFileNameWithoutExtension(to)} now." : $"Added the picture {Path.GetFileName(to)}. Its name in scripts is {Builder.SpriteName(m, to)}.", new() { ["file"] = to, ["sprite"] = Builder.SpriteName(m, to) });
    }
    static int AddText(Args a, Mod m)
    {
        var old = a.Next("what the game says now"); var text = a.Next("the new text"); a.Done(); var all = GameTexts.Of(GameDir); var ids = all.ContainsKey(old) ? new List<string> { old } : all.Where(t => t.Value.Trim().Equals(old.Trim(), StringComparison.OrdinalIgnoreCase)).Select(t => t.Key).ToList();
        if (ids.Count == 0) { var near = all.Where(t => t.Value.Contains(old, StringComparison.OrdinalIgnoreCase)).Take(8).Select(t => $"\n  {t.Key}: {t.Value.ReplaceLineEndings(" ")}"); throw new ModException($"The game never says exactly \"{old}\".{(near.Any() ? " Close:" + string.Concat(near) : "")}"); }
        if (m.Info["text"] is not JsonObject texts) m.Info["text"] = texts = new JsonObject(); foreach (var id in ids) texts[id] = text; m.SaveInfo(); return Said(a, $"The game says \"{text}\" instead of \"{all[ids[0]]}\" now ({string.Join(", ", ids)}).");
    }
    static int AddSetting(Args a, Mod m)
    {
        var id = ModStore.Slug(a.Next("its id")); var pairs = Pairs(a.Rest()); if (m.Info["settings"] is not JsonArray all) m.Info["settings"] = all = new JsonArray(); var o = all.OfType<JsonObject>().FirstOrDefault(s => s.Text("id") == id); bool fresh = o == null; if (fresh) all.Add(o = new JsonObject { ["id"] = id, ["name"] = Catalog.Pretty(id) });
        foreach (var (k, v) in pairs)
            switch (k)
            {
                case "name" or "about": o[k] = v; break;
                case "type": o[k] = v.ToLowerInvariant() switch { "toggle" or "switch" => "toggle", "slider" or "number" => "slider", "choice" or "list" => "choice", _ => throw new UsageException("type is toggle, slider or choice.") }; break;
                case "min" or "max" or "step": o[k] = double.TryParse(v, out var d) ? d : throw new UsageException($"{k} takes a number."); break;
                case "choices": o[k] = new JsonArray(v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => (JsonNode)x).ToArray()); break;
                case "default": o[k] = double.TryParse(v, out var n) ? n : v.ToLowerInvariant() switch { "yes" or "on" or "true" => true, "no" or "off" or "false" => false, _ => v }; break;
                default: throw new UsageException($"A setting has name, about, type, min, max, step, default and choices, but no {k}.");
            }
        if (o.Text("type") == "choice" && o["choices"] is not JsonArray { Count: > 0 }) throw new UsageException("A choice needs choices=red,green,blue."); if (o["choices"] is JsonArray) o["type"] = "choice"; m.SaveInfo();
        return Said(a, $"{(fresh ? "Added" : "Changed")} the setting {id}. Scripts read it with CBM.setting(\"{m.Id}\", \"{id}\").");
    }
    static int Delete(Args a)
    {
        var kind = Kind(a.Next("what to delete")); var m = Mod(a.Next("the mod")); var name = a.Next("its name"); a.Done(); var one = One(kind); var files = new List<string>(); bool Same(string f) => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(f) == ModStore.Slug(name);
        if (kind == "texts") { if (m.Info["text"] is not JsonObject t || !t.Remove(name)) throw new ModException($"{m.Name} doesn't change {name}."); if (t.Count == 0) m.Info.Remove("text"); m.SaveInfo(); return Said(a, $"The game says its own text for {name} again."); }
        if (kind == "settings") { if (m.Info["settings"] is not JsonArray s || s.OfType<JsonObject>().FirstOrDefault(x => x.Text("id") == name) is not { } x) throw new ModException($"{m.Name} has no setting {name}."); s.Remove(x); if (s.Count == 0) m.Info.Remove("settings"); m.SaveInfo(); return Said(a, $"The setting {name} is gone."); }
        if (kind == "scripts") files.AddRange(m.Scripts.Where(Same)); else if (kind == "sounds") files.AddRange(m.Sounds.Concat(m.ReplacedSounds).Where(Same)); else if (kind == "pictures") files.AddRange(m.Loose().Concat(m.ReplacedArt).Where(Same)); else { var f = Item(m, kind, name, one); files.Add(f); if (kind is not ("levels" or "themes")) files.AddRange(m.ArtOf(f)); }
        if (files.Count == 0) throw new ModException($"{m.Name} has no {one} called {name}."); ModStore.Recycle(files); return Said(a, $"The {one} {name} is in the Recycle Bin now{(files.Count > 1 ? $", with {Count(files.Count - 1, "picture", "pictures")}" : "")}.");
    }

    // ---- trying -----------------------------------------------------------------------------------

    static int Try(Args a)
    {
        var name = a.Next("what to try, such as my_mod/night_owl"); a.Done(); int at = name.IndexOfAny(new[] { '/', '\\' }); if (at < 0) throw new UsageException("Write it as <mod>/<name>."); var m = Mod(name[..at]); name = name[(at + 1)..]; string kind = null, file = null;
        foreach (var k in new[] { "birds", "enemies", "blocks", "themes" }) if ((file = m.Items(k).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(ModStore.Slug(name), StringComparison.OrdinalIgnoreCase) || Title(f).Equals(name, StringComparison.OrdinalIgnoreCase))) != null) { kind = k; break; }
        if (file == null) throw new ModException($"{m.Name} has no bird, enemy, block or scenery called {name}."); var o = Json.ReadObject(file); var info = Catalog.Blocks.GetValueOrDefault(o.Text("base", "")); double size = o.Num("size", 1); var id = $"{(kind == "themes" ? "theme" : One(kind))}:{m.Id}/{Path.GetFileNameWithoutExtension(file)}";
        var level = kind == "themes" ? Arena.For(kind, null, theme: id) : Arena.For(kind, id, (info?.W ?? .4) * size, (info?.H ?? .4) * size);
        if (a.Has("watch")) return GameCommands.Watch(a, m, level);
        return GameCommands.TryIt(a, m, level, o.Text("name", name), kind);
    }
}
