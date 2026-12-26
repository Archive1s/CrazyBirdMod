using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace CrazyBirdMod.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonDocumentOptions Doc = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    public static JsonObject ReadObject(string file)
    {
        var n = JsonNode.Parse(File.ReadAllText(file), new JsonNodeOptions { PropertyNameCaseInsensitive = true }, Doc);
        return n as JsonObject ?? throw new JsonException("The file must contain a { } object.");
    }
    public static void Write(string file, JsonNode n)
    {
        var tmp = file + ".tmp"; File.WriteAllText(tmp, n.ToJsonString(Options)); File.Move(tmp, file, true);
    }
    public static double Number(this JsonNode n, double d = 0) => n is JsonValue v ? v.TryGetValue(out double x) ? x : v.TryGetValue(out int i) ? i : v.TryGetValue(out decimal m) ? (double)m : d : d;
    public static double Num(this JsonObject o, string k, double d) => Number(o?[k], d);
    public static string Text(this JsonObject o, string k, string d = null) => o?[k] is JsonValue v && v.TryGetValue(out string s) ? s : d;
    public static bool Flag(this JsonObject o, string k, bool d = false) => o?[k] is JsonValue v && v.TryGetValue(out bool b) ? b : d;
}

public sealed class BlockInfo
{
    public string Name, Type, Sprite, Material, Group, Ability, ThemeTexture;
    public double Width, Height, Radius, Scale, Strength, Z;
    public bool Goal, Bird, Themed, Explodes, Flip, Water;
    /// <summary>Fixed: never moves. Ghost: touches nothing.</summary>
    public bool Fixed, Ghost;
    public double[][] Verts;
    /// <summary>Settings such an object has in a level file, at their normal values: the size and pull of a region, the strength of an explosion.</summary>
    public JsonObject Extras; public int Patterns;
    public double W => Type == "circle" ? Radius * 2 : Width;
    public double H => Type == "circle" ? Radius * 2 : Height;
}
/// <summary>One picture of a scenery. Offsets count from the middle of a screen that is 768 high.</summary>
public sealed record SceneLayer(string Sprite, double Z, double ScaleX, double ScaleY, double X, double Y, double Alpha, bool Repeat, double[] Below, double[] Above = null, bool Tide = false);
/// <summary>Tide: moves with the water's surface. Floor: the far pictures move with the ground line. Without it they stay in the middle of the screen.</summary>
public sealed record SceneInfo(double[] Sky, List<SceneLayer> Back, List<SceneLayer> Front, string Texture, double TextureScale, string Music, bool Floor);
public sealed record CharacterInfo(string Id, string Def, string Name, string Button, string BigButton, string Portrait, bool Dark);

/// <summary>What ships in Angry Birds Star Wars II 1.5.1: objects, characters, sounds, themes, levels.</summary>
public static class Catalog
{
    public static readonly Dictionary<string, BlockInfo> Blocks = new();
    public static readonly Dictionary<string, Dictionary<string, double>> Materials = new();
    public static readonly List<CharacterInfo> Characters = new();
    public static readonly SortedDictionary<string, string> Sounds = new(StringComparer.Ordinal);
    public static readonly List<string> Themes = new();
    public static readonly SortedDictionary<string, List<string>> Levels = new(StringComparer.Ordinal);
    /// <summary>Sprites the game only has in memory with some sceneries: sheet group -> names separated by spaces.</summary>
    public static readonly Dictionary<string, string> SpriteGroups = new();
    /// <summary>The other pictures of a bird, enemy or block: definition -> flying, action, damaged, blink -> sprite.</summary>
    public static readonly Dictionary<string, Dictionary<string, string>> States = new();

    public static readonly Dictionary<string, SceneInfo> Scenery = new();

    static readonly Dictionary<string, string> CharacterNames = new()
    {
        ["C3PO"] = "C-3PO", ["SilverC3PO"] = "Silver C-3PO", ["R2D2"] = "R2-D2", ["QuiGon"] = "Qui-Gon Jinn", ["ObiWan"] = "Obi-Wan Kenobi", ["AnakinEp1"] = "Anakin (Episode I)", ["AnakinEp2"] = "Anakin (Episode II)",
        ["AnakinEp3"] = "Anakin (Episode III)", ["DarthGrievous"] = "General Grievous", ["TieFighterPilot"] = "TIE Pilot", ["DarthSidiousHologram"] = "Darth Sidious (hologram)", ["HanSoloCarbonite"] = "Han Solo (carbonite)",
        ["LukeEndor"] = "Luke (Endor)", ["LukeJedi"] = "Luke (Jedi)", ["LukePilot"] = "Luke (pilot)", ["Leia"] = "Princess Leia", ["Lando"] = "Lando Calrissian", ["Jabba"] = "Jabba the Hutt", ["JarJar"] = "Jar Jar Binks",
        ["Padme"] = "Padmé Amidala", ["Panaka"] = "Captain Panaka", ["Padawans"] = "Younglings", ["StormTrooper"] = "Stormtrooper", ["BattleDroidRed"] = "Battle Droid (red)", ["ShadowTrooper"] = "Shadow Trooper", ["ShockTrooper"] = "Shock Trooper",
    };

    static readonly Dictionary<string, string> ThemeNames = new()
    {
        ["theme_naboo_surface_2"] = "Naboo waterfalls", ["theme_naboo_palace"] = "Naboo palace", ["theme_naboo_grass_field_1"] = "Naboo plains", ["theme_naboo_grass_field_1_damage_1"] = "Naboo plains (battle)",
        ["theme_naboo_grass_field_1_damage_2"] = "Naboo plains (ruins)", ["theme_gungan_city"] = "Gungan city", ["theme_gungan_city_dark"] = "Gungan city (dark)", ["theme_tatooine_crimson_1"] = "Tatooine", ["theme_tatooine_crimson_2"] = "Tatooine canyon",
        ["theme_tatooine_crimson_1_BOSS"] = "Tatooine boss", ["theme_coruscant"] = "Coruscant", ["theme_coruscant_boss"] = "Coruscant boss", ["theme_kamino"] = "Kamino", ["theme_kamino_medwind"] = "Kamino (windy)", ["theme_kamino_maxwind"] = "Kamino (storm)",
        ["theme_kamino_oppwind"] = "Kamino (headwind)", ["theme_kamino_oppwind_strong"] = "Kamino (strong headwind)", ["theme_trade_federation"] = "Trade Federation ship", ["theme_space_1"] = "Space", ["theme_space_1_battle"] = "Space battle",
        ["theme_plasma_refinery"] = "Plasma refinery",
    };
    public static string ThemeName(string id) => ThemeNames.GetValueOrDefault(id) ?? Pretty(id);
    /// <summary>Objects whose picture isn't in any of the game's sheets. The game stops when one appears, so nobody gets to pick them.</summary>
    public static readonly HashSet<string> Broken = new("BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_1 BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_2 BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_3 BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_1_HORFLIP BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_2_HORFLIP BLOCKS_CORUSCANT_BRIDGE_BROKEN_PART_3_HORFLIP BLOCKS_CORUSCANT_BRIDGE_BASE LEVEL_SELECTION_NABOO_TREE_ROUND_TOP_1 BLOCK_COMING_SOON LEVEL_SELECTION_TATOOINE_HOUSE_2 LEVEL_SELECTION_TATOOINE_GROUND_3 BLOCK_LEVEL_STARS_3 LEVEL_SELECTION_NABOO_FOREST_1 LEVEL_SELECTION_NABOO_FOREST_2 NABOO_ROYAL_STARSHIP_TURBINE_FRONT_1 LEVEL_SELECTION_TATOOINE_VERTEBRAE_1".Split(' '));
    /// <summary>Things that only work together with the bird or the level that makes them, like a light saber without its owner. Alone they make the game report errors or stop.</summary>
    static readonly System.Text.RegularExpressions.Regex Helper = new("^(BLOCK_SENSOR_SWORD_.*|FORCE_LIGHTNING_.*|BLOCK_LIGHTNING_ROD_FORCE_LIGHTNING|BLOCK_LIGHTSABER_DARTHMAUL|BLOCK_LASER_SHOT_2|BLOCK_LAZER_SHOT_RED|BLOCK_BOSS_B3_DOOR_OPENER_COUNTER|BLOCK_MAP2|TATOOINE_LIGHT_PODRACER_TEST)$");
    /// <summary>Bosses that have to be there when their level starts. They work in levels, but can't be dropped into one while it is played.</summary>
    public static readonly HashSet<string> OnlyAtStart = new() { "BLOCK_BOSS_1", "BLOCK_BOSS_3_QUIGON", "LEVELGOAL_PIG_DROID_STARFIGHTER_BOSS" };
    /// <summary>Simple pieces of ground, which look like whatever scenery they are in.</summary>
    public static bool PlainGround(string block) => block.StartsWith("BLOCK_STATIC_", StringComparison.Ordinal) && !block.EndsWith("_NABOO", StringComparison.Ordinal);
    /// <summary>False for objects that make no sense in a level: menu buttons, planets, helpers.</summary>
    public static bool Placeable(BlockInfo b) => b.Sprite != null && !b.Bird && !Broken.Contains(b.Name) && !Helper.IsMatch(b.Name) && b.Name != "GROUND_PLANE" && b.Group is not ("menuObjects" or "levelSelectionDarkObjects" or "levelSelectionLightObjects" or "planetBlocks") && b.Scale > 0;

    static Catalog()
    {
        var root = (JsonObject)JsonNode.Parse(Resource("catalog.json"));
        foreach (var (n, v) in root["blocks"].AsObject())
        {
            var o = v.AsObject();
            Blocks[n] = new BlockInfo
            {
                Name = n, Type = o.Text("type", "box"), Sprite = o.Text("sprite"), Material = o.Text("material"), Group = o.Text("group", ""), Ability = o.Text("ability"), ThemeTexture = o.Text("themeTexture"),
                Width = o.Num("width", 0), Height = o.Num("height", 0), Radius = o.Num("radius", 0), Scale = o.Num("scale", 0.1), Strength = o.Num("strength", 0), Z = o.Num("z_order", 40),
                Goal = o.Flag("goal"), Bird = o.Flag("bird"), Themed = o.Flag("themed"), Explodes = o.Flag("explodes"), Flip = o.Flag("flip"), Water = o.Flag("water"), Fixed = o.Flag("fixed"), Ghost = o.Flag("ghost"), Extras = o["extras"] as JsonObject, Patterns = (int)o.Num("patterns", 0),
                Verts = o["verts"]?.AsArray().Select(p => p.AsArray().Select(x => x.GetValue<double>()).ToArray()).ToArray(),
            };
        }
        foreach (var (n, v) in root["materials"].AsObject()) Materials[n] = v.AsObject().ToDictionary(k => k.Key, k => k.Value.GetValue<double>());
        foreach (var (n, v) in root["characters"].AsObject())
        {
            var o = v.AsObject();
            Characters.Add(new CharacterInfo(n, o.Text("def"), CharacterNames.GetValueOrDefault(n) ?? Pretty(n), o.Text("button"), o.Text("bigButton"), o.Text("portrait"), o.Flag("isSith")));
        }
        Characters.Sort((a, b) => a.Dark != b.Dark ? a.Dark.CompareTo(b.Dark) : string.CompareOrdinal(a.Name, b.Name));
        foreach (var (n, v) in root["sounds"].AsObject()) Sounds[n] = v.GetValue<string>();
        Themes.AddRange(ThemeNames.Keys.Where(t => root["themes"].AsObject().ContainsKey(t)));
        foreach (var (n, v) in root["spriteGroups"].AsObject()) SpriteGroups[n] = v.GetValue<string>();
        foreach (var (n, v) in root["states"].AsObject()) States[n] = v.AsObject().ToDictionary(k => k.Key, k => k.Value.GetValue<string>());
        double[] Colour(JsonNode c) => c?.AsArray().Select(x => x.Number()).ToArray();
        List<SceneLayer> Layers(JsonNode l) => l.AsArray().OfType<JsonObject>().Select(x => new SceneLayer(x.Text("s"), x.Num("z", 0), x.Num("sx", 1), x.Num("sy", 1), x.Num("x", 0), x.Num("y", 0), x.Num("a", 1), x.Flag("r"), Colour(x["d"]), Colour(x["u"]), x.Flag("w"))).ToList();
        foreach (var (n, v) in root["scenery"].AsObject()) { var o = v.AsObject(); Scenery[n] = new(Colour(o["sky"]), Layers(o["back"]), Layers(o["front"]), o.Text("texture"), o.Num("textureScale", 1), o.Text("music"), o.Flag("floor")); }
        foreach (var (n, v) in root["levels"].AsObject()) Levels[n] = v.AsArray().Select(x => x.GetValue<string>()).ToList();
    }

    public static string Resource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        using var r = new StreamReader(s); return r.ReadToEnd();
    }

    /// <summary>"LEVELGOAL_PIG_BATTLEDROID" and "DarthSidious" become "Battledroid" and "Darth Sidious".</summary>
    public static string Pretty(string id)
    {
        foreach (var p in new[] { "LEVELGOAL_PIG_", "LEVELGOAL_BIRD_", "LEVELGOAL_", "materialPig", "materialBird", "material", "BLOCK_", "theme_" })
            if (id.StartsWith(p, StringComparison.Ordinal)) { id = id[p.Length..]; break; }
        if (id.Contains('_') || id.ToUpperInvariant() == id)
            return string.Join(' ', id.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpper(w[0]) + w[1..].ToLowerInvariant()));
        var b = new System.Text.StringBuilder();
        for (int i = 0; i < id.Length; i++)
        {
            if (i > 0 && char.IsUpper(id[i]) && (char.IsLower(id[i - 1]) || i + 1 < id.Length && char.IsLower(id[i + 1]) && !char.IsDigit(id[i - 1]))) b.Append(' ');
            b.Append(i == 0 ? char.ToUpper(id[i]) : id[i]);
        }
        return b.ToString();
    }
}

/// <summary>Everything the user has chosen, stored next to the program.</summary>
public sealed class Profile
{
    public string GamePath { get; set; }
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public bool Fullscreen { get; set; }
    public bool CloseOnLaunch { get; set; }
    public string MenuKey { get; set; } = "F1";
    public string Theme { get; set; } = "system";
    public Dictionary<string, string> Hotkeys { get; set; } = new();
    public List<string> Order { get; set; } = new();
    public List<string> Enabled { get; set; } = new();
    public Dictionary<string, JsonNode> Features { get; set; } = new();
    public Dictionary<string, Dictionary<string, JsonNode>> Presets { get; set; } = new();
    public Dictionary<string, Dictionary<string, double>> TuneBlocks { get; set; } = new();
    public Dictionary<string, Dictionary<string, double>> TuneMaterials { get; set; } = new();
    public Dictionary<string, Dictionary<string, JsonNode>> ModSettings { get; set; } = new();

    /// <summary>The folder of the program. The game is looked for here and right next to it.</summary>
    public static string Home { get; } = Environment.GetEnvironmentVariable("CBM_ROOT") is { Length: > 0 } r ? r : Path.GetDirectoryName(Environment.ProcessPath);
    /// <summary>Where settings, mods and the modded copy are kept: next to the program, or in the user's own folder when Windows protects that place, like Program Files.</summary>
    public static string Root { get; } = Writable(Home) ? Home : Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrazyBirdMod")).FullName;
    static bool Writable(string dir)
    {
        try { using var f = new FileStream(Path.Combine(dir, $"CrazyBirdMod {Environment.ProcessId}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    public static string FilePath => Path.Combine(Root, "CrazyBirdMod.json");
    public static string ModsDir => Path.Combine(Root, "Mods");
    public static string SaveDir => GameCopy.Main.SaveDir;

    public static Profile Load(out string warning)
    {
        warning = null;
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Profile>(File.ReadAllText(FilePath), Json.Options) ?? new(); }
        catch (JsonException e)
        {
            File.Copy(FilePath, FilePath + ".broken", true);
            warning = "Your settings file was damaged, so defaults were loaded. A copy was kept as CrazyBirdMod.json.broken.\n" + e.Message;
        }
        return new();
    }
    public void Save()
    {
        var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json.Options)); File.Move(tmp, FilePath, true);
    }
}

/// <summary>A copy of the game that mods are built into. Every copy has a save folder of its own, so trying out a level never touches the player's progress.</summary>
public sealed record GameCopy(string Dir, string SaveName)
{
    public static readonly GameCopy Main = new(Path.Combine(Profile.Root, "Play", "StarWarsII"), "CrazyBirdMod SW2");
    /// <summary>For trying out levels without anybody watching. Several of them can run at the same time.</summary>
    public static GameCopy Test(int n) => new(Path.Combine(Profile.Root, "Play", $"Test {n}"), $"CrazyBirdMod Test {n}");
    public bool Hidden => this != Main;
    public string SaveDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rovio", SaveName);
    /// <summary>Reserves this copy until the result is disposed. Null when somebody else has it. Its save folder is the same for every CrazyBirdMod on this computer, and so is the lock.</summary>
    public FileStream Hold()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Dir));
        try { return new FileStream(Path.Combine(Path.GetTempPath(), SaveName + ".lock"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public Process Running()
    {
        foreach (var p in Process.GetProcessesByName("AngryBirdsStarWarsII"))
        {
            try { if (string.Equals(Path.GetDirectoryName(p.MainModule?.FileName), Dir, StringComparison.OrdinalIgnoreCase)) return p; }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        return null;
    }
}

public static class GameFinder
{
    public const string Exe = "AngryBirdsStarWarsII.exe";
    public static bool IsGame(string dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Exe)) && File.Exists(Path.Combine(dir, "data", "scripts_common", "gamelogic.lua")) && !IsCopy(dir);
    /// <summary>The modded copy looks like a game too, but mods must never be built from it.</summary>
    static bool IsCopy(string dir) => File.Exists(Path.Combine(dir, Builder.Marker));

    /// <summary>The game in this folder or in one of the folders inside it. Null when there is none.</summary>
    static string In(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return null; if (IsGame(dir)) return dir;
        try { return Directory.EnumerateDirectories(dir).FirstOrDefault(IsGame); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>Looks where the program is, right next to it and around it, then where the game was installed.</summary>
    public static string Find() => In(Profile.Home) ?? In(Path.GetDirectoryName(Profile.Home)) ?? Installed().Select(In).FirstOrDefault(d => d != null);

    /// <summary>The folder of the game somebody means when they choose this one. The exe itself, a folder inside the game or the one around it are fine too.</summary>
    public static string Choose(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); if (File.Exists(path)) path = Path.GetDirectoryName(path);
        if (IsCopy(path)) throw new ModException("That is the modded copy that CrazyBirdMod makes for itself. Choose the folder of the original game.");
        return In(path) ?? (Path.GetDirectoryName(path) is { } up && IsGame(up) ? up : throw new ModException($"Angry Birds Star Wars II isn't in {path}. Choose the folder that holds {Exe}."));
    }

    /// <summary>Where the installer of the game says it put it, and where it usually goes.</summary>
    static IEnumerable<string> Installed()
    {
        var found = new List<string>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser }) foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view); using var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); if (list == null) continue;
                foreach (var name in list.GetSubKeyNames()) { using var k = list.OpenSubKey(name); if (k?.GetValue("DisplayName") is string n && n.StartsWith("Angry Birds Star Wars II", StringComparison.OrdinalIgnoreCase) && k.GetValue("InstallLocation") is string { Length: > 0 } at) found.Add(Path.TrimEndingDirectorySeparator(at.Trim('"'))); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        foreach (var p in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }) found.Add(Path.Combine(Environment.GetFolderPath(p), "Rovio Entertainment Ltd", "Angry Birds Star Wars II"));
        return found;
    }
    public static bool AnyRunning() => Process.GetProcessesByName("AngryBirdsStarWarsII").Length > 0;
}
