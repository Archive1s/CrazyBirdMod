using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CrazyBirdMod.Core;

/// <summary>One thing the compiler has to say about a file of the mod. Line is 0 when it is about the whole file.</summary>
public sealed record ModNote(bool Mistake, string Where, int Line, string Text)
{
    public override string ToString() => (Where.Length == 0 ? "" : Where + (Line > 0 ? $", line {Line}" : "") + ": ") + Text;
}

public sealed class CompileResult
{
    public List<ModNote> Findings = new();
    /// <summary>The finished mod file, or null when mistakes stopped it.</summary>
    public string File;
    public long Size;
    public int Files;
    public double Seconds;
    public IEnumerable<ModNote> Mistakes => Findings.Where(f => f.Mistake);
}

/// <summary>Turns a mod folder into one .cbm file that anybody can add to CrazyBirdMod.</summary>
public static class Compiler
{
    const int Format = 1;
    const string Label = "cbm.json";
    static readonly (string Folder, string[] Kinds)[] Places =
    {
        ("birds", [".json"]), ("enemies", [".json"]), ("blocks", [".json"]), ("levels", [".json"]), ("themes", [".json"]), ("art", [".png"]), ("art/replace", [".png"]),
        ("sounds", [".mp3", ".wav"]), ("sounds/replace", [".mp3"]), ("scripts", [".lua"]),
    };

    /// <summary>The files that belong into the compiled mod, with their paths inside it. Drafts and other left-overs stay out.</summary>
    static List<(string Path, string Full)> Contents(Mod m, List<string> leftOut)
    {
        var list = new List<(string, string)>();
        foreach (var f in Directory.EnumerateFiles(m.Dir, "*", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(m.Dir, f).Replace('\\', '/'); var folder = path.Contains('/') ? path[..path.LastIndexOf('/')] : ""; var kind = Path.GetExtension(f).ToLowerInvariant(); var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            bool wanted = folder == "" ? path is "mod.json" or "icon.png" || kind is ".txt" or ".md" && (name.StartsWith("readme") || name.StartsWith("licen") || name.StartsWith("credits") || name.StartsWith("changes"))
                : path.StartsWith("files/data/", StringComparison.OrdinalIgnoreCase) || Places.Any(p => p.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) && p.Kinds.Contains(kind));
            if (wanted || ModStore.IsBanned(f)) list.Add((path, f)); else leftOut?.Add(path);
        }
        return list.OrderBy(x => x.Item1, StringComparer.Ordinal).ToList();
    }

    /// <summary>Looks through every file of a mod. With a game, the mod is also built the way the game would load it.</summary>
    public static List<ModNote> Check(Mod m, Profile profile, IReadOnlyList<Mod> others, IProgress<string> progress = null)
    {
        var all = new List<ModNote>(); void Say(bool mistake, string where, int line, string text) { if (!all.Any(f => f.Where == where && f.Text == text)) all.Add(new(mistake, where, line, text)); }
        progress?.Report("Reading the files"); m = Mod.Read(m.Dir);
        foreach (var p in m.Problems) Say(true, "mod.json", 0, p.Replace("mod.json can't be read: ", ""));
        if (string.IsNullOrWhiteSpace(m.Info.Text("name"))) Say(true, "mod.json", 0, "The mod needs a name.");
        if (string.IsNullOrWhiteSpace(m.Info.Text("version"))) Say(true, "mod.json", 0, "The mod needs a version, such as 1.0.");
        if (string.IsNullOrWhiteSpace(m.Author)) Say(false, "mod.json", 0, "Nobody is named as the author.");
        if (string.IsNullOrWhiteSpace(m.About)) Say(false, "mod.json", 0, "There is no description. Players see it in their mod list.");
        var leftOut = new List<string>(); var files = Contents(m, leftOut);
        if (files.All(f => f.Path is "mod.json" or "icon.png" || !f.Path.Contains('/'))) Say(true, "", 0, "The mod is still empty.");
        foreach (var (path, full) in files)
        {
            if (ModStore.IsBanned(full)) { Say(true, path, 0, "This is a program. Mods can't contain programs."); continue; }
            try
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && path != "mod.json" && !path.StartsWith("files/"))
                    try { if (JsonNode.Parse(File.ReadAllText(full)) is not JsonObject) Say(true, path, 0, "This has to be one { ... } object."); } catch (JsonException e) { Say(true, path, (int)(e.LineNumber ?? -1) + 1, Plain(e.Message)); }
                else if (path.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase)) { if (LuaCheck.Problem(File.ReadAllText(full)) is { } bad) Say(true, path, bad.Line, bad.Text); }
                else if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && Imaging.TryLoad(full) == null) Say(true, path, 0, "This isn't a picture that can be read.");
                else if (new FileInfo(full).Length == 0) Say(true, path, 0, "This file is empty.");
            }
            catch (IOException e) { Say(true, path, 0, e.Message); }
        }
        foreach (var x in leftOut) Say(false, x, 0, "Mods don't use this file, so it stays out of the mod file.");
        if (all.Any(f => f.Mistake)) return all;
        if (!GameFinder.IsGame(profile.GamePath)) { Say(false, "", 0, "The game folder isn't set, so the mod wasn't built for a test."); return all; }

        progress?.Report("Building it like the game would load it");
        var with = Needed(m, others, x => Say(false, "mod.json", 0, $"It needs the mod \"{x}\", which isn't here. Players have to add that one too."));
        using var spot = Spot(out var copy); var quiet = new Profile { GamePath = profile.GamePath, Width = 1280, Height = 720 };
        try { foreach (var w in new Builder(quiet, with, () => new SpriteLibrary(quiet.GamePath)) { Copy = copy }.Build().Warnings.Where(w => w.StartsWith(m.Name + ": ") || w.StartsWith(m.Name + "/"))) Say(false, "", 0, w[(w.IndexOf(": ", StringComparison.Ordinal) + 2)..]); }
        catch (ModException e) { Say(true, "", 0, e.Message); }
        return all;
    }
    static string Plain(string json) { int cut = json.IndexOf(" LineNumber:", StringComparison.Ordinal); if (cut > 0) json = json[..cut]; cut = json.IndexOf(" Path:", StringComparison.Ordinal); return cut > 0 ? json[..cut] : json; }

    /// <summary>The mod together with the mods it needs, in the order they load.</summary>
    static List<Mod> Needed(Mod m, IReadOnlyList<Mod> others, Action<string> missing)
    {
        var list = new List<Mod>(); void Add(Mod x) { if (list.Any(y => y.Id == x.Id)) return; foreach (var id in x.Requires) if (others.FirstOrDefault(o => o.Id == id) is { } o) { if (o.Id != m.Id) Add(o); } else missing(id); list.Add(x); }
        Add(m); return list;
    }
    /// <summary>A hidden copy of the game that nobody else is using right now.</summary>
    static FileStream Spot(out GameCopy copy)
    {
        for (int n = 1; n < 40; n++) { copy = GameCopy.Test(n); if (copy.Hold() is { } hold) return hold; }
        throw new ModException("Too many tests are running already. Wait until one has ended.");
    }

    /// <summary>Starts the game out of sight with the mod in it and plays a small level. Whatever the mod's scripts do wrong there ends up in the list.</summary>
    public static List<ModNote> TryInGame(Mod m, Profile profile, IReadOnlyList<Mod> others, double seconds = 12, IProgress<string> progress = null)
    {
        var all = new List<ModNote>(); progress?.Report("Trying it in the game"); using var spot = Spot(out var copy); var quiet = new Profile { GamePath = profile.GamePath, Width = 1280, Height = 720 };
        foreach (var id in new[] { "skip_tutorials", "no_offers" }) quiet.Features[id] = true; foreach (var id in new[] { "music_volume", "effects_volume" }) quiet.Features[id] = 0.0;
        new Builder(quiet, Needed(m, others, _ => { }), () => new SpriteLibrary(quiet.GamePath)) { Copy = copy, Test = new Architect(new Random(7)).Level("Test", "light") }.Build("cbm_test");
        using var game = new HiddenGame(copy); var clock = Stopwatch.StartNew(); double began = -1;
        while (clock.Elapsed.TotalSeconds < 45 && (began < 0 || clock.Elapsed.TotalSeconds < began + seconds))
        {
            Thread.Sleep(90); if (!game.Running) { all.Add(new(true, "", 0, $"The game closed by itself {(began < 0 ? "before the level had started" : "while playing")}.")); break; }
            foreach (var line in game.Poll())
            {
                if (line.StartsWith("loading level")) began = clock.Elapsed.TotalSeconds; if (!line.StartsWith("ERROR ")) continue;
                var bad = System.Text.RegularExpressions.Regex.Match(line, System.Text.RegularExpressions.Regex.Escape(m.Id) + @"/([\w\-. ]+):(\d+): (.*)", System.Text.RegularExpressions.RegexOptions.Singleline);
                all.Add(bad.Success ? new(true, $"scripts/{bad.Groups[1].Value}.lua".Replace(".lua.lua", ".lua"), int.Parse(bad.Groups[2].Value), bad.Groups[3].Value) : new(true, "", 0, line[6..]));
            }
            if (game.Complaint() is { Length: > 0 } box) { all.Add(new(true, "", 0, "The game stopped with a message: " + box)); break; }
        }
        if (began < 0 && all.Count == 0) all.Add(new(true, "", 0, "The test level never started.")); return all;
    }

    /// <summary>Checks a mod and writes it into one file. anyway writes it even when there are mistakes.</summary>
    public static CompileResult Compile(Mod m, string file, Profile profile, IReadOnlyList<Mod> others, bool tryIt = false, bool anyway = false, IProgress<string> progress = null)
    {
        var time = Stopwatch.StartNew(); var r = new CompileResult { Findings = Check(m, profile, others, progress) }; m = Mod.Read(m.Dir);
        if (tryIt && !r.Mistakes.Any() && GameFinder.IsGame(profile.GamePath)) r.Findings.AddRange(TryInGame(m, profile, others, progress: progress));
        if (r.Mistakes.Any(f => !anyway || f.Where == "mod.json" || f.Text.StartsWith("This is a program"))) { r.Seconds = time.Elapsed.TotalSeconds; return r; }
        progress?.Report("Writing the mod file"); var files = Contents(m, null); r.Files = files.Count; Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
        var label = new JsonObject { ["format"] = Format, ["id"] = m.Id, ["name"] = m.Name, ["version"] = m.Version, ["author"] = m.Author ?? "", ["about"] = m.About ?? "", ["contents"] = m.Contents, ["files"] = files.Count, ["hash"] = Hash(files) };
        // The same mod always gives the same file, so two people can compare theirs.
        var tmp = file + ".tmp"; var date = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero); File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            void Put(string name, byte[] data, bool packed) { var e = zip.CreateEntry(name, packed ? CompressionLevel.SmallestSize : CompressionLevel.NoCompression); e.LastWriteTime = date; using var s = e.Open(); s.Write(data); }
            Put(Label, Encoding.UTF8.GetBytes(label.ToJsonString(Json.Options)), true);
            foreach (var (path, full) in files) Put(m.Id + "/" + path, File.ReadAllBytes(full), Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".mp3"));
        }
        File.Move(tmp, file, true); r.File = Path.GetFullPath(file); r.Size = new FileInfo(file).Length; r.Seconds = time.Elapsed.TotalSeconds; return r;
    }
    static string Hash(IEnumerable<(string Path, string Full)> files)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[81920];
        foreach (var (path, full) in files) { h.AppendData(Encoding.UTF8.GetBytes(path + "\n" + new FileInfo(full).Length + "\n")); using var s = File.OpenRead(full); for (int n; (n = s.Read(buffer)) > 0;) h.AppendData(buffer, 0, n); }
        return Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>What a good name for the mod file would be.</summary>
    public static string FileName(Mod m) { var n = $"{m.Name} {m.Version}".Trim() + ".cbm"; foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '-'); return n; }
    public static string OutputDir => Path.Combine(Profile.Root, "Compiled mods");

    /// <summary>Makes sure that an unpacked mod file is complete and nobody changed it. Files without a label, such as plain zips, are fine too.</summary>
    public static void Verify(string unpacked)
    {
        var label = Path.Combine(unpacked, Label); if (!File.Exists(label)) return; JsonObject o; try { o = Json.ReadObject(label); } catch (Exception e) when (e is JsonException or IOException) { throw new ModException("This mod file is damaged. Ask for a new copy of it."); }
        if (o.Num("format", 1) > Format) throw new ModException("This mod was made with a newer CrazyBirdMod. Update CrazyBirdMod to add it.");
        var id = o.Text("id", ""); var dir = Path.Combine(unpacked, id); if (id.Length == 0 || id.IndexOfAny(['/', '\\', ':']) >= 0 || !Directory.Exists(dir)) throw new ModException("This mod file is damaged. Ask for a new copy of it.");
        var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => (Path.GetRelativePath(dir, f).Replace('\\', '/'), f)).OrderBy(x => x.Item1, StringComparer.Ordinal);
        if (Hash(files) != o.Text("hash")) throw new ModException("This mod file is damaged or was changed after it was compiled. Ask for a new copy of it.");
    }
}
