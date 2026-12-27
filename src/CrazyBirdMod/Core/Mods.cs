using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

/// <summary>A choice a mod offers its players: a switch, a slider or a list.</summary>
public sealed record ModSetting(string Id, string Name, string About, string Type, double Min, double Max, double Step, string[] Choices, JsonNode Default);

public sealed class ModException(string message) : Exception(message);

/// <summary>One folder in Mods with a mod.json in it.</summary>
public sealed class Mod
{
    /// <summary>The kinds of thing a mod can add, each a folder of .json files.</summary>
    public static readonly string[] Kinds = { "birds", "enemies", "blocks", "levels", "themes" };

    public string Dir, Id, Name, Author, Version, About, IconFile;
    public JsonObject Info;
    public string[] Requires = [], Conflicts = [];
    /// <summary>The games a mod says it works with. Mods from the time when there was only one game don't say anything.</summary>
    public List<Game> Games = [Game.StarWars]; public bool Fits(Game g = null) => Games.Contains(g ?? Game.Now);
    public string GameNames => string.Join(" and ", Games.Select(g => g.Short));
    public List<ModSetting> Settings = new();
    public List<string> Problems = new();

    public IEnumerable<string> Items(string kind) => FilesIn(kind, "*.json");
    public IEnumerable<string> Scripts => FilesIn("scripts", "*.lua");
    public IEnumerable<string> Art => FilesIn("art", "*.png");
    public IEnumerable<string> ReplacedArt => FilesIn(Path.Combine("art", "replace"), "*.png");
    public IEnumerable<string> Sounds => FilesIn("sounds", "*.mp3").Concat(FilesIn("sounds", "*.wav"));
    public IEnumerable<string> ReplacedSounds => FilesIn(Path.Combine("sounds", "replace"), "*.mp3");
    public IEnumerable<string> RawFiles
    {
        get { var d = Path.Combine(Dir, "files"); return Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal) : []; }
    }
    IEnumerable<string> FilesIn(string sub, string pattern)
    {
        var d = Path.Combine(Dir, sub);
        return Directory.Exists(d) ? Directory.EnumerateFiles(d, pattern).Order(StringComparer.Ordinal) : [];
    }

    /// <summary>The pictures that belong to one bird, enemy or block.</summary>
    public List<string> ArtOf(string file) => Core.Art.States.Select(s => Path.Combine(Dir, "art", Path.GetFileNameWithoutExtension(file) + (s.Id == "normal" ? "" : "_" + s.Id) + ".png")).Where(File.Exists).ToList();
    /// <summary>Pictures that belong to nobody, for sceneries and scripts.</summary>
    public IEnumerable<string> Loose()
    {
        var ids = new[] { "birds", "enemies", "blocks" }.SelectMany(Items).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Art.Where(f => { var n = Path.GetFileNameWithoutExtension(f); int cut = n.LastIndexOf('_'); return !ids.Contains(n) && !(cut > 0 && ids.Contains(n[..cut])); });
    }

    /// <summary>"3 birds, 2 levels, 1 script" for the mod list.</summary>
    public string Contents
    {
        get
        {
            var parts = new List<string>();
            void Add(int n, string one, string many) { if (n > 0) parts.Add($"{n} {(n == 1 ? one : many)}"); }
            Add(Items("birds").Count(), "bird", "birds"); Add(Items("enemies").Count(), "enemy", "enemies"); Add(Items("blocks").Count(), "block", "blocks");
            Add(Items("levels").Count(), "level", "levels"); Add(Items("themes").Count(), "theme", "themes"); Add(Scripts.Count(), "script", "scripts");
            Add(ReplacedArt.Count(), "new picture", "new pictures"); Add(Sounds.Count() + ReplacedSounds.Count(), "sound", "sounds"); Add(RawFiles.Count(), "game file", "game files");
            return parts.Count == 0 ? "Empty" : string.Join(", ", parts);
        }
    }

    public static Mod Read(string dir)
    {
        var m = new Mod { Dir = dir, Id = Path.GetFileName(dir), Name = Path.GetFileName(dir) };
        try
        {
            m.Info = Json.ReadObject(Path.Combine(dir, "mod.json"));
            m.Name = m.Info.Text("name", m.Id); m.Author = m.Info.Text("author", ""); m.Version = m.Info.Text("version", "1.0"); m.About = m.Info.Text("about", "");
            m.Requires = Strings(m.Info["requires"]); m.Conflicts = Strings(m.Info["conflicts"]);
            foreach (var s in m.Info["settings"] as JsonArray ?? [])
            {
                if (s is not JsonObject o || o.Text("id") is not { } id) continue;
                var choices = Strings(o["choices"]);
                var type = choices.Length > 0 ? "choice" : o.Text("type", o["max"] != null ? "slider" : "toggle");
                var def = o["default"]?.DeepClone() ?? (type == "choice" ? choices[0] : type == "slider" ? o.Num("min", 0) : false);
                m.Settings.Add(new ModSetting(id, o.Text("name", id), o.Text("about", ""), type, o.Num("min", 0), o.Num("max", 1), o.Num("step", 0.1), choices, def));
            }
            var games = Strings(m.Info["games"]); if (games.Length == 0 && m.Info.Text("game") is { Length: > 0 } single) games = [single];
            if (games.Length > 0) { m.Games = games.Select(Game.Find).Where(g => g != null).Distinct().ToList(); if (m.Games.Count == 0) m.Problems.Add($"It is made for {string.Join(" and ", games)}, which this version of CrazyBirdMod doesn't know."); }
        }
        catch (Exception e) when (e is JsonException or IOException) { m.Info ??= new JsonObject(); m.Problems.Add("mod.json can't be read: " + e.Message); }
        var icon = Path.Combine(dir, "icon.png"); if (File.Exists(icon)) m.IconFile = icon;
        return m;
    }
    static string[] Strings(JsonNode n) => n is JsonArray a ? a.Where(x => x is JsonValue v && v.TryGetValue(out string _)).Select(x => x.GetValue<string>()).ToArray() : [];

    public void SaveInfo() => Json.Write(Path.Combine(Dir, "mod.json"), Info);
}

/// <summary>Finds, imports, exports and creates mods.</summary>
public static class ModStore
{
    const long MaxSize = 2L << 30;
    const int MaxFiles = 30000;
    static readonly HashSet<string> Banned = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".bat", ".cmd", ".com", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".msi", ".scr", ".lnk", ".url", ".reg", ".jar", ".cpl", ".sys", ".pif" };
    public static bool IsBanned(string file) => Banned.Contains(Path.GetExtension(file));

    /// <summary>The installed mods that work with this game, in the player's order.</summary>
    public static List<Mod> LoadAll(Profile p)
    {
        var mods = Installed().Where(m => m.Fits() || m.Games.Count == 0).ToList();
        p.Order.RemoveAll(id => mods.All(m => m.Id != id));
        p.Order.AddRange(mods.Select(m => m.Id).Except(p.Order).Order(StringComparer.Ordinal).ToList());
        return mods.OrderBy(m => p.Order.IndexOf(m.Id)).ToList();
    }

    /// <summary>Every installed mod, whatever game it is for.</summary>
    public static List<Mod> Installed()
    {
        Directory.CreateDirectory(Profile.ModsDir); return Directory.EnumerateDirectories(Profile.ModsDir).Where(d => File.Exists(Path.Combine(d, "mod.json")) && !Path.GetFileName(d).StartsWith('.')).Select(Mod.Read).ToList();
    }

    public static string Slug(string s)
    {
        s = Regex.Replace((s ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
        return s.Length == 0 ? "mod" : s.Length > 40 ? s[..40].Trim('_') : s;
    }
    static string FreeDir(string slug)
    {
        var d = Path.Combine(Profile.ModsDir, slug);
        for (int i = 2; Directory.Exists(d); i++) d = Path.Combine(Profile.ModsDir, $"{slug}_{i}");
        return d;
    }

    public static Mod Create(string name, string author)
    {
        var dir = FreeDir(Slug(name));
        Directory.CreateDirectory(dir);
        Json.Write(Path.Combine(dir, "mod.json"), new JsonObject { ["name"] = name, ["author"] = author ?? "", ["version"] = "1.0", ["about"] = "", ["games"] = new JsonArray(Game.Now.Id) });
        return Mod.Read(dir);
    }

    /// <summary>Adds a mod from a .cbm or .zip file or a folder. replace is asked when the mod is already installed.</summary>
    public static Mod Import(string path, Func<Mod, Mod, bool> replace)
    {
        Directory.CreateDirectory(Profile.ModsDir);
        var temp = Path.Combine(Profile.ModsDir, ".import-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (Directory.Exists(path)) CopyDir(path, temp); else { Extract(path, temp); Compiler.Verify(temp); }
            var info = Directory.EnumerateFiles(temp, "mod.json", SearchOption.AllDirectories).OrderBy(f => f.Length).FirstOrDefault();
            string name = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/')), root;
            if (info != null) root = Path.GetDirectoryName(info);
            else
            {
                // Loose game files: anything holding a "data" folder becomes a mod that replaces those files.
                var data = Directory.EnumerateDirectories(temp, "data", SearchOption.AllDirectories).OrderBy(d => d.Length).FirstOrDefault()
                    ?? throw new ModException("There is no mod in this file. A mod has a mod.json, or a data folder with replacement game files.");
                root = Path.Combine(temp, ".wrapped");
                Directory.CreateDirectory(Path.Combine(root, "files"));
                Directory.Move(data, Path.Combine(root, "files", "data"));
                Json.Write(Path.Combine(root, "mod.json"), new JsonObject { ["name"] = name, ["version"] = "1.0", ["about"] = "Replacement game files.", ["games"] = new JsonArray(Game.Now.Id) });
            }
            var incoming = Mod.Read(root);
            if (incoming.Problems.Count > 0) throw new ModException($"{incoming.Name} can't be added. {incoming.Problems[0]}");
            // The folder name is the mod's identity, so a zip made from the folder and one made by Export agree.
            var id = Slug(incoming.Info.Text("id") ?? (root == temp || info == null ? incoming.Name : Path.GetFileName(root)));
            var target = Path.Combine(Profile.ModsDir, id);
            string old = null;
            if (Directory.Exists(target))
            {
                if (!replace(Mod.Read(target), incoming)) return null;
                old = target + ".old-" + Guid.NewGuid().ToString("N")[..8];
                Directory.Move(target, old);
            }
            try { Directory.Move(root, target); }
            catch { if (old != null) Directory.Move(old, target); throw; }
            if (old != null) Directory.Delete(old, true);
            return Mod.Read(target);
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    static void Extract(string file, string dir)
    {
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(file); }
        catch (InvalidDataException) { throw new ModException("This isn't a .cbm or .zip file, or it is damaged."); }
        using (zip)
        {
            if (zip.Entries.Count > MaxFiles) throw new ModException("This file holds too many files to be a mod.");
            var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            long left = MaxSize;
            Directory.CreateDirectory(dir);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                if (IsBanned(e.FullName)) throw new ModException($"{e.FullName} is a program. Mods can't contain programs, so nothing was added.");
                var to = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ModException("This file tries to write outside the Mods folder, so nothing was added.");
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                // Counts what really comes out rather than trusting the sizes written in the zip.
                using var src = e.Open(); using var dst = File.Create(to);
                var buf = new byte[81920];
                for (int n; (n = src.Read(buf)) > 0; dst.Write(buf, 0, n)) if ((left -= n) < 0) throw new ModException("This file is too large to be a mod.");
            }
        }
    }
    static void CopyDir(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            if (IsBanned(f)) throw new ModException($"{Path.GetFileName(f)} is a program. Mods can't contain programs, so nothing was added.");
            var t = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t)); File.Copy(f, t);
        }
        Directory.CreateDirectory(to);
    }

    public static void Export(Mod m, string file)
    {
        var tmp = file + ".tmp"; File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            foreach (var f in Directory.EnumerateFiles(m.Dir, "*", SearchOption.AllDirectories))
                zip.CreateEntryFromFile(f, m.Id + "/" + Path.GetRelativePath(m.Dir, f).Replace('\\', '/'), CompressionLevel.Optimal);
        File.Move(tmp, file, true);
    }

    public static Mod Copy(Mod m)
    {
        var dir = FreeDir(m.Id); CopyDir(m.Dir, dir);
        var c = Mod.Read(dir); c.Info["name"] = m.Name + " copy"; c.SaveInfo(); return Mod.Read(dir);
    }

    public static void Recycle(IEnumerable<string> files) { foreach (var f in files) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
    /// <summary>Moves the mod's folder to the Recycle Bin.</summary>
    public static void Delete(Mod m) => Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(m.Dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    /// <summary>What stops the switched-on mods from working together.</summary>
    public static IEnumerable<string> Clashes(IReadOnlyList<Mod> on)
    {
        foreach (var m in on)
        {
            foreach (var p in m.Problems) yield return $"{m.Name}: {p}";
            foreach (var r in m.Requires.Where(r => on.All(x => x.Id != r))) yield return $"{m.Name} needs the mod \"{r}\", which isn't switched on.";
            foreach (var c in m.Conflicts) if (on.FirstOrDefault(x => x.Id == c) is { } other) yield return $"{m.Name} doesn't work together with {other.Name}.";
        }
    }
}
