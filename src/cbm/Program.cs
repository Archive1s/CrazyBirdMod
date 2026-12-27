using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrazyBirdMod.Core;
using Out = System.Console;

namespace CrazyBirdMod.Commands;

/// <summary>Something is wrong with how a command was written, so its usage is shown too.</summary>
sealed class UsageException(string message) : Exception(message);

/// <summary>What was typed after a command: plain words, and options that start with two dashes.</summary>
sealed class Args
{
    public readonly List<string> Words = new(); readonly Dictionary<string, string> options = new(StringComparer.OrdinalIgnoreCase); int at;
    /// <summary>options lists what the command knows. A name that ends with = takes a value.</summary>
    public Args(IEnumerable<string> typed, string options)
    {
        var known = (options + " json").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(o => o.TrimEnd('='), o => o.EndsWith('='), StringComparer.OrdinalIgnoreCase); var all = typed.ToList();
        for (int i = 0; i < all.Count; i++)
        {
            var w = all[i]; if (!w.StartsWith("--") || w.Length < 3) { Words.Add(w); continue; } var parts = w[2..].Split('=', 2);
            if (!known.TryGetValue(parts[0], out var value)) throw new UsageException($"There is no option --{parts[0]}.");
            if (!value) this.options[parts[0]] = parts.Length > 1 ? parts[1] : "true"; else if (parts.Length > 1) this.options[parts[0]] = parts[1]; else if (i + 1 < all.Count) this.options[parts[0]] = all[++i]; else throw new UsageException($"--{parts[0]} needs a value.");
        }
    }
    public string this[string option] => options.GetValueOrDefault(option);
    public bool Has(string option) => options.TryGetValue(option, out var v) && v != "false";
    public bool Json => Has("json");
    public double Number(string option, double normal) => this[option] is { } s ? double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new UsageException($"--{option} must be a number.") : normal;
    public string Next(string what) => at < Words.Count ? Words[at++] : throw new UsageException($"Something is missing: {what}.");
    public string Maybe() => at < Words.Count ? Words[at++] : null;
    public List<string> Rest() { var r = Words.Skip(at).ToList(); at = Words.Count; return r; }
    public void Done() { if (at < Words.Count) throw new UsageException($"I don't know what to do with \"{Words[at]}\"."); }
}

sealed record Command(string Group, string Name, string Use, string About, string Options, Func<Args, int> Run, string More = null);

static class Program
{
    public static readonly List<Command> Commands = new[] { LevelCommands.All, ModCommands.All, GameCommands.All, LookCommands.All }.SelectMany(c => c).ToList();

    [STAThread]
    static int Main(string[] args)
    {
        Out.OutputEncoding = new UTF8Encoding(false); if (Out.IsInputRedirected) Out.InputEncoding = new UTF8Encoding(false); CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; return Run(args);
    }
    /// <summary>Everything except --game and its value, which Game reads by itself. It may stand anywhere.</summary>
    static IReadOnlyList<string> WithoutGame(IReadOnlyList<string> args)
    {
        var rest = new List<string>(); for (int i = 0; i < args.Count; i++) if (args[i] == "--game") { if (i + 1 >= args.Count || Game.Find(args[++i]) == null) throw new UsageException($"--game needs the name of a game: {string.Join(" or ", Game.All.Select(g => g.Id))}."); } else if (args[i].StartsWith("--game=", StringComparison.Ordinal)) { if (Game.Find(args[i][7..]) == null) throw new UsageException($"The games are {string.Join(" and ", Game.All.Select(g => g.Id))}."); } else rest.Add(args[i]); return rest;
    }
    public static int Run(IReadOnlyList<string> args)
    {
        try { args = WithoutGame(args); } catch (UsageException e) { return Fail(e.Message, args.Contains("--json"), 2); }
        if (args.Count == 0 || args[0].ToLowerInvariant() is "help" or "--help" or "-h" or "/?" or "-?") return Help(args.Skip(1).FirstOrDefault());
        // A mod folder dropped on cbm.exe gets compiled, a mod file gets added.
        if (args.Count == 1 && (File.Exists(Path.Combine(args[0], "mod.json")) && Path.IsPathRooted(args[0]) || File.Exists(args[0]) && Path.GetExtension(args[0]).ToLowerInvariant() == ".cbm"))
        {
            int done = Run([Directory.Exists(args[0]) ? "compile" : "import", args[0]]); if (!Out.IsInputRedirected && !Out.IsOutputRedirected) { Out.WriteLine("\nPress any key to close this window."); Out.ReadKey(true); } return done;
        }
        var name = args[0].ToLowerInvariant(); var c = Commands.FirstOrDefault(x => x.Name == name); bool json = args.Contains("--json");
        if (c == null) { var like = Commands.Where(x => x.Name.StartsWith(name[..Math.Min(2, name.Length)])).Select(x => x.Name).ToList(); return Fail($"There is no command called {args[0]}.{(like.Count > 0 ? $" Did you mean {string.Join(" or ", like)}?" : "")} Type \"cbm help\" for all of them.", json, 2); }
        if (args.Skip(1).Any(a => a is "--help" or "-h" or "/?")) return Help(name);
        try { return c.Run(new Args(args.Skip(1), c.Options)); }
        catch (UsageException e) { return Fail($"{e.Message}\nHow to use it: cbm {c.Name} {c.Use}{(c.More == null ? "" : $"\nMore about it: cbm help {c.Name}")}", json, 2); }
        catch (Exception e) when (e is ModException or IOException or UnauthorizedAccessException or JsonException) { return Fail(e.Message, json, 1); }
    }
    static int Fail(string message, bool json, int code) { if (json) Print(new JsonObject { ["ok"] = false, ["error"] = message }); else Out.Error.WriteLine(message); return code; }
    public static void Print(JsonNode n) => Out.WriteLine(n.ToJsonString(Json.Options));

    static int Help(string name)
    {
        if (name != null && Commands.FirstOrDefault(c => c.Name == name.ToLowerInvariant()) is { } one) { Out.WriteLine($"cbm {one.Name} {one.Use}\n\n{one.About}{(one.More == null ? "" : "\n\n" + one.More.Trim('\n'))}"); return 0; }
        if (name != null) return Fail($"There is no command called {name}.", false, 2);
        Out.WriteLine("CrazyBirdMod for the command line. It makes and tests levels, birds and mods for Angry Birds games.\nRight now it works with " + Game.Now.Name + ". To change that: cbm game " + string.Join(" or cbm game ", Game.All.Where(g => g != Game.Now).Select(g => g.Id)) + "\n");
        foreach (var g in Commands.GroupBy(c => c.Group)) { Out.WriteLine(g.Key); foreach (var c in g) Out.WriteLine($"  {c.Name + " " + c.Use,-52} {c.About}"); Out.WriteLine(); }
        Out.WriteLine("New here?  cbm guide          a tour in one page, also for AI helpers\n           cbm help <command>  everything about one command\nAdd --json to a command to get an answer that programs can read."); return 0;
    }
}

/// <summary>What the commands share: settings, mods, pictures.</summary>
static class Shared
{
    static Profile profile; static List<Mod> mods; static SpriteLibrary sprites;
    public static Profile Profile
    {
        get
        {
            if (profile != null) return profile; var p = Profile.Load(out var warning); if (warning != null) Out.Error.WriteLine(warning);
            if (!GameFinder.IsGame(p.GamePath) && GameFinder.Find() is { } found) { p.GamePath = found; p.Save(); } return profile = p;
        }
    }
    public static string GameDir => GameFinder.IsGame(Profile.GamePath) ? Profile.GamePath : throw new ModException($"I can't find {Game.Now.Name}. Tell me where it is: cbm game \"C:\\folder of the game\"");
    public static List<Mod> Mods => mods ??= ModStore.LoadAll(Profile);
    public static void Reload() => mods = null;
    public static SpriteLibrary Sprites => sprites ??= new SpriteLibrary(GameDir);
    public static Painter Painter(Mod self) { var all = Mods; return new(Sprites, self?.Dir, id => all.FirstOrDefault(m => m.Id == id)?.Dir); }
    public static Finder Finder(Mod self) => new(Mods, self);

    public static Mod Mod(string name)
    {
        var slug = ModStore.Slug(name); var m = Mods.FirstOrDefault(m => m.Id.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Mods.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Mods.FirstOrDefault(m => m.Id == slug); if (m != null) return m;
        throw new ModException(Mods.Count == 0 ? $"There are no mods yet. Make one: cbm new \"{name}\"" : $"There is no mod called {name}. There {(Mods.Count == 1 ? "is" : "are")} {string.Join(", ", Mods.Select(m => m.Id))}. To make a new one: cbm new \"{name}\"");
    }
    /// <summary>A file of a mod, such as a level or an enemy, by its file name or by the name players see.</summary>
    public static string Item(Mod m, string kind, string name, string one)
    {
        var slug = ModStore.Slug(Path.GetFileNameWithoutExtension(name)); var files = m.Items(kind).ToList(); var f = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(slug, StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault(f => Title(f).Equals(name, StringComparison.OrdinalIgnoreCase)); if (f != null) return f;
        throw new ModException($"{m.Name} has no {one} called {name}.{(files.Count == 0 ? "" : $" It has {string.Join(", ", files.Select(Path.GetFileNameWithoutExtension))}.")}");
    }
    public static string Title(string file) { try { return Json.ReadObject(file).Text("name") ?? Path.GetFileNameWithoutExtension(file); } catch (Exception e) when (e is JsonException or IOException) { return Path.GetFileNameWithoutExtension(file); } }

    public static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
    public static string N(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
    /// <summary>A text file, or what is piped in when the name is a dash.</summary>
    public static string ReadText(string file)
    {
        if (file == "-") return Out.In.ReadToEnd(); if (!File.Exists(file)) throw new ModException($"There is no file {file}."); 
        using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var reader = new StreamReader(open); return reader.ReadToEnd(); // an editor may still hold it
    }
}
