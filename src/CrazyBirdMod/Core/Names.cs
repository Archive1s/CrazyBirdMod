using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

/// <summary>What the game's own things are called in CrazyBirdMod.</summary>
public static class Names
{
    /// <summary>Coins, and places that do something to whatever is inside them.</summary>
    public static readonly (string Id, string Name, string About)[] Special =
    {
        ("BLOCK_COIN", "Coin", "A bird collects it by flying through."), ("BLOCK_SENSOR_GRAVITATION", "Planet gravity", "Pulls everything towards its middle, like a planet in space."), ("BLOCK_SENSOR_GRAVITATION_BOX", "Wind", "Pushes everything inside it one way."),
        ("BLOCK_SENSOR_BOX_WATER", "Water", "Things float in it or sink."), (Painter.Sea, "Sea", "Water that the scenery's waves belong to. Make it wider than the level."), ("BLOCK_SENSOR_POINT_WATER_BUBBLE", "Air bubble", "Keeps the water out. Things inside it fall as if they were on land."), ("BLOCK_SENSOR_POINT_WATER", "Ball of water", "Water that pulls things towards its middle."),
        ("BLOCK_SENSOR_QUICKSAND", "Slow zone", "Slows down whatever is inside."), ("BLOCK_SENSOR_KILLBOX", "Destroyer", "Destroys everything that touches it."), ("BLOCK_SENSOR_LEVELGOAL_KILLBOX", "Enemy trap", "Destroys enemies that touch it."),
        ("BLOCK_SENSOR_LAZER_EMITTER_PISTOL_1", "Laser pistol", "Shoots lasers all the time."), ("BLOCK_SENSOR_LAZER_EMITTER_PISTOL_2", "Laser pistol 2", "Shoots lasers all the time."), ("BLOCK_SENSOR_LAZER_EMITTER_STAP", "Laser cannon", "Shoots lasers all the time."), ("BLOCK_SENSOR_LAZER_EMITTER_STAP_HORFLIP", "Laser cannon (mirrored)", "Shoots lasers all the time."),
    };
    static readonly Dictionary<string, string> Own = new()
    {
        ["BLOCK_TNT_3X3"] = "TNT", ["BLOCK_TNT_4X4"] = "Big TNT", ["BLOCK_TNT_3X3_ARMORED"] = "Armoured TNT", ["BLOCK_TNT_4X4_ARMORED"] = "Big armoured TNT", ["BLOCK_TNT_3X3_ARMORED_NEW"] = "Armoured TNT 2", ["BLOCK_TNT_3X3_CONVEYOR"] = "Conveyor TNT",
        ["LEVELGOAL_PIG_BATTLEDROID"] = "Battle droid", ["LEVELGOAL_PIG_TUSKENRAIDER"] = "Tusken Raider", ["LEVELGOAL_PIG_TUSKENRAIDER_SMALL"] = "Small Tusken Raider", ["LEVELGOAL_PIG_GUNRAY"] = "Nute Gunray", ["LEVELGOAL_PIG_HAAKO"] = "Rune Haako", ["LEVELGOAL_PIG_ZAMWESELL"] = "Zam Wesell pig", ["LEVELGOAL_PIG_SEBULBA_NORMAL"] = "Sebulba",
        ["LEVELGOAL_PIG_DROID_STARFIGHTER"] = "Droid starfighter", ["LEVELGOAL_PIG_DROID_STARFIGHTER_STANDING"] = "Walking starfighter", ["LEVELGOAL_PIG_DROID_STARFIGHTER_BOSS"] = "Boss starfighter", ["TARGET_JAWA"] = "Jawa", ["TATOOINE_LIGHT_PODRACER_SEBULBA"] = "Sebulba's podracer",
        ["LEVELGOAL_BIRD_SHOCKTROOPER"] = "Clone trooper bird", ["LEVELGOAL_BIRD_SOLDIER_RED"] = "Red soldier", ["LEVELGOAL_BIRD_SOLDIER_RED_SMALL"] = "Small red soldier", ["LEVELGOAL_BIRD_SOLDIER_YELLOW"] = "Yellow soldier", ["LEVELGOAL_BIRD_SOLDIER_YELLOW_SMALL"] = "Small yellow soldier", ["LEVELGOAL_BIRD_SECURITY_OFFICER"] = "Security officer", ["LEVELGOAL_BIRD_OBIWAN"] = "Obi-Wan bird",
        ["BLOCK_NABOO2_AAT_1"] = "Tank", ["BLOCK_NABOO2_AERIAL_PLATFORM_1"] = "Flying platform", ["BLOCK_BOSS_1"] = "Darth Maul boss", ["BLOCK_BOSS_QUIGON"] = "Qui-Gon boss", ["BLOCK_BOSS_3_QUIGON"] = "Qui-Gon boss 2", ["BLOCK_BOSS_OBIWAN"] = "Obi-Wan boss", ["BLOCK_BOSS_OBIWAN_CH4"] = "Obi-Wan boss 2", ["BLOCK_BOSS_B4_VEHICLE_WESELL"] = "Zam Wesell's speeder",
        ["BLOCK_MAP"] = "Star map", ["ROPE_HEAVY"] = "Chain link", ["ROPE_HEAVY_SMALL"] = "Small chain link", ["ROPE_LIGHT"] = "Rope piece", ["BLOCK_COMBINE_NORMAL"] = "Wooden joint",
    };
    static readonly Dictionary<string, string> cache = new();
    /// <summary>Friendly name of a built-in object such as BLOCK_LIGHT_4X4_1 ("Glass 4x4").</summary>
    public static string Of(string id) { lock (cache) return cache.TryGetValue(id, out var n) ? n : cache[id] = Make(id); }
    static string Make(string id)
    {
        if (Catalog.Blocks.TryGetValue(id, out var known) && known.Title != null) return known.Title;
        if (Catalog.Characters.FirstOrDefault(c => c.Def == id) is { } bird) return bird.Name;
        if (Special.FirstOrDefault(s => s.Id == id).Name is { } special) return special; if (Own.TryGetValue(id, out var own)) return own;
        if (id.EndsWith("_HORFLIP", StringComparison.Ordinal)) return Of(id[..^8]) + " (mirrored)";
        var n = Regex.Replace(id, "^(BLOCKS?|LEVELGOAL_PIG|LEVELGOAL_BIRD|LEVELGOAL)_", ""); n = Regex.Replace(n, "_1$", ""); n = Regex.Replace(n, "(\\d+)X(\\d+)", "$1x$2");
        n = Regex.Replace(n, "^LIGHT_(?=\\d|ROUND|TRI)", "GLASS_"); n = Regex.Replace(n, "^ROCK_(?=\\d|ROUND|TRI)", "STONE_"); n = Regex.Replace(n, "^STATIC_", "GROUND_"); n = Regex.Replace(n, "^LEVEL_SELECTION_", "MINI_"); n = Regex.Replace(n, "^SILVER_3CPO", "SILVER_C-3PO"); n = Regex.Replace(n, "^3CPO", "C-3PO");
        n = n.Replace("TRIANGLE_E_", "ROOF_").Replace("TRIANGLE_R_", "RAMP_").Replace("GROUND_TRIANGLE", "GROUND_RAMP"); n = Regex.Replace(n, "^(WOOD|GLASS|STONE|GROUND)_ROUND", "$1_BALL");
        return Catalog.Pretty(n + "_").Trim().Replace("C-3po", "C-3PO");
    }

    public static readonly string[] Groups = Catalog.Categories.Count > 0 ? Catalog.Categories.ToArray() : new[] { "Wood", "Glass", "Stone", "Explosives", "Ground", "Naboo and Gungan city", "Naboo palace and plains", "Tatooine", "Coruscant and Kamino", "Bosses and vehicles", "Plants and scenery", "Other" };
    public static string Group(BlockInfo b) =>
        b.Category != null ? b.Category : b.Name.Contains("TNT") ? "Explosives" : b.Group switch
        {
            "woodBlocks" => "Wood", "glassBlocks" => "Glass", "stoneBlocks" => "Stone", "staticBlocks" => "Ground", "bossBlocks" => "Bosses and vehicles",
            _ => b.Material is "plant" or "decoration" or "commonTree" ? "Plants and scenery" : b.Group switch
            {
                "blocks_chapter_1_light" or "blocks_chapter_1_dark" => "Naboo and Gungan city", "blocks_chapter_2_light" or "blocks_chapter_2_dark" => "Tatooine", "blocks_chapter_3_light" or "blocks_chapter_3_dark" => "Naboo palace and plains",
                "blocks_chapter_4_light" or "blocks_chapter_4_dark" => "Coruscant and Kamino", _ => "Other",
            },
        };
    public static IEnumerable<BlockInfo> Enemies => Catalog.Blocks.Values.Where(b => b.Goal && Catalog.Placeable(b)).OrderBy(b => b.Name.StartsWith("BLOCK_BOSS")).ThenBy(b => Of(b.Name));
    /// <summary>Whether an enemy is a boss, a pig or a bird.</summary>
    public static string Kind(BlockInfo b) => b.Name.StartsWith("BLOCK_BOSS") ? "Bosses" : !Game.Now.Sides || b.Name.Contains("_PIG_") ? "Pigs" : "Birds";
    public static IEnumerable<BlockInfo> Blocks => Catalog.Blocks.Values.Where(b => Catalog.Placeable(b) && !b.Goal && b.Group != "sensorBlocks").OrderBy(b => Array.IndexOf(Groups, Group(b))).ThenBy(b => Of(b.Name), StringComparer.CurrentCultureIgnoreCase);

    public static string Sound(string id) => Regex.Replace(id, "^(birds|pigs|weapons|menu|ambience|music)_", "").Replace('_', ' ');
    public static string SoundGroup(string id) => id.Split('_', ' ')[0].ToLowerInvariant() switch { "birds" or "bird" => "Birds", "pigs" or "piglette" or "pig" => "Pigs", "weapons" or "lightsaber" or "laser" => "Weapons", "ambience" => "Ambience", "wood" or "ice" or "light" or "rock" or "stone" or "metal" or "tnt" => "Blocks", "menu" or "button" => "Menus", _ => "Other" };
    /// <summary>What can play in the background of a level.</summary>
    public static IEnumerable<string> Tunes => Catalog.Tunes.Count > 0 ? Catalog.Tunes.OrderBy(t => t.Value, StringComparer.CurrentCultureIgnoreCase).Select(t => t.Key) : Catalog.Sounds.Keys.Where(s => s.StartsWith("music") || s.StartsWith("ambience") || s is "title_theme" or "tutorial_music").Order(StringComparer.Ordinal);
    public static string Tune(string id) => Catalog.Tunes.TryGetValue(id, out var name) ? name : id switch { "title_theme" => "Title music", "tutorial_music" => "Tutorial music", _ => (id.StartsWith("music") ? "Music: " : "Ambience: ") + Regex.Replace(Sound(id), @"\b0?1$", "").Trim() };
}

/// <summary>Finds things by the names people use for them, in the game and in every installed mod. Capitals, spaces and dashes don't matter.</summary>
public sealed class Finder
{
    readonly IReadOnlyList<Mod> mods; readonly Mod self; readonly Dictionary<string, (string Id, string Name)> pieces = new(), birds = new(), sceneries = new(), tunes = new();
    static readonly Dictionary<string, string> Same = new() { ["rock"] = "stone", ["light"] = "glass", ["ice"] = "glass", ["static"] = "ground", ["armored"] = "armoured", ["round"] = "ball", ["triangle"] = "roof", ["wooden"] = "wood", ["droid"] = "droid", ["flipped"] = "mirrored" };
    readonly Dictionary<string, string> bags = new(), saved = new();
    static string Bag(string s) => string.Join(' ', Regex.Matches((s ?? "").ToLowerInvariant(), "[a-z0-9]+").Select(m => Same.GetValueOrDefault(m.Value, m.Value)).Order(StringComparer.Ordinal));
    /// <summary>A building that was saved in the level editor.</summary>
    public Func<Stamp> Building(string name) => saved.TryGetValue(Key(name), out var f) ? () => Stamp.FromJson(Json.ReadObject(f)) : null;
    static string Key(string s) => string.Concat(Regex.Matches((s ?? "").Normalize(System.Text.NormalizationForm.FormD).ToLowerInvariant().Replace("'", ""), "[a-z]+|[0-9]+").Select(m => Same.GetValueOrDefault(m.Value, m.Value)));

    /// <summary>self is the mod whose own things have no mod name in front.</summary>
    public Finder(IReadOnlyList<Mod> mods, Mod self)
    {
        this.mods = mods; this.self = self;
        static void Add(Dictionary<string, (string, string)> d, string name, string id, string shown = null) { var k = Key(name); if (k != "") d.TryAdd(k, (id, shown ?? name)); }
        // The mod's own things win over other mods, and those over the game.
        foreach (var m in mods.OrderBy(m => m.Id == self?.Id ? 0 : 1))
            foreach (var (kind, one, to) in new[] { ("enemies", "enemy", pieces), ("blocks", "block", pieces), ("birds", "bird", birds), ("themes", "theme", sceneries) })
                foreach (var f in m.Items(kind))
                {
                    string file = Path.GetFileNameWithoutExtension(f), id = m.Id == self?.Id ? $"{one}:{file}" : $"{one}:{m.Id}/{file}", name = Title(f); Add(to, name, id); Add(to, file, id, name); Add(to, id, id, name);
                }
        foreach (var s in Names.Special) if (Catalog.Blocks.ContainsKey(s.Id)) Add(pieces, s.Name, s.Id); foreach (var b in Names.Enemies) Add(pieces, Names.Of(b.Name), b.Name); foreach (var b in Names.Blocks) Add(pieces, Names.Of(b.Name), b.Name);
        // The game's own words for things work too, and so do words in another order.
        foreach (var b in Names.Enemies.Concat(Names.Blocks)) Add(pieces, Regex.Replace(Regex.Replace(b.Name, "^(BLOCKS?|LEVELGOAL_PIG|LEVELGOAL_BIRD|LEVELGOAL)_", ""), "_1$", ""), b.Name, Names.Of(b.Name));
        foreach (var b in Catalog.Blocks.Values) if (b.Plain && b.Hidden) Add(pieces, Names.Of(b.Name), b.Name); // ground in more sizes than the lists show
        foreach (var (theirs, ours) in Catalog.Same) if (Catalog.Blocks.ContainsKey(ours)) Add(pieces, Regex.Replace(Regex.Replace(theirs, "^(BLOCK|LEVELGOAL_PIG|LEVELGOAL_BIRD)_", ""), "_1$", ""), ours, Names.Of(ours));
        foreach (var g in pieces.Values.Distinct().GroupBy(p => Bag(p.Name)).Where(g => g.Count() == 1)) bags[g.Key] = g.First().Id;
        if (Directory.Exists(Stamp.Folder)) foreach (var f in Directory.EnumerateFiles(Stamp.Folder, "*.json").Order(StringComparer.OrdinalIgnoreCase)) { saved.TryAdd(Key(Path.GetFileNameWithoutExtension(f)), f); try { saved.TryAdd(Key(Json.ReadObject(f).Text("structure", "")), f); } catch (Exception e) when (e is JsonException or IOException) { } }
        foreach (var c in Catalog.Characters) { Add(birds, c.Name, c.Id); Add(birds, c.Id, c.Id, c.Name); }
        foreach (var t in Catalog.Themes) { Add(sceneries, Catalog.ThemeName(t), t); Add(sceneries, t, t, Catalog.ThemeName(t)); }
        if (self != null) foreach (var f in self.Sounds) { var n = Path.GetFileNameWithoutExtension(f); Add(tunes, n, ModStore.Slug(n)); }
        foreach (var t in Names.Tunes) { Add(tunes, Names.Tune(t), t); Add(tunes, Regex.Replace(Names.Tune(t), "^.*: ", ""), t, Names.Tune(t)); Add(tunes, t, t, Names.Tune(t)); }
    }
    static string Title(string file) { try { return Json.ReadObject(file).Text("name") ?? Catalog.Pretty(Path.GetFileNameWithoutExtension(file)); } catch (Exception e) when (e is JsonException or IOException) { return Catalog.Pretty(Path.GetFileNameWithoutExtension(file)); } }

    /// <summary>An enemy, a block or a special region. The words "enemy" and "block" in front are optional.</summary>
    public string Piece(string name)
    {
        if (Catalog.Blocks.TryGetValue(name.Trim().ToUpperInvariant(), out var b) && !Catalog.Broken.Contains(b.Name)) return b.Name; if (pieces.TryGetValue(Key(name), out var p)) return p.Id;
        var bare = Regex.Replace(name.Trim(), "^(enemy|enemies|block|pig|piece|object)\\s+", "", RegexOptions.IgnoreCase); return bare != name.Trim() && pieces.TryGetValue(Key(bare), out p) ? p.Id : bags.GetValueOrDefault(Bag(name));
    }
    public string Bird(string name) => birds.TryGetValue(Key(Regex.Replace(name.Trim(), "^(bird|pig)\\s+", "", RegexOptions.IgnoreCase)), out var p) || birds.TryGetValue(Key(name), out p) ? p.Id : null;
    public string Scenery(string name) => Get(sceneries, name);
    public string Music(string name) => Get(tunes, name);
    /// <summary>One s too many or too few at the end doesn't matter.</summary>
    static string Get(Dictionary<string, (string Id, string Name)> all, string name) { var k = Key(name); return all.TryGetValue(k, out var p) || all.TryGetValue(k + "s", out p) || k.EndsWith('s') && all.TryGetValue(k[..^1], out p) ? p.Id : null; }

    /// <summary>The shortest way to write a piece that is still understood.</summary>
    public string Write(string id)
    {
        if (id.Contains(':')) { var n = pieces.Values.FirstOrDefault(p => p.Id == id).Name; return n != null && Piece(n) == id ? n.ToLowerInvariant() : id; }
        var name = Names.Of(id); return Piece(name) == id ? name.ToLowerInvariant() : id;
    }
    public string WriteBird(string id) { var n = birds.Values.FirstOrDefault(p => p.Id == id).Name; return n != null && !n.Contains(',') && Bird(n) == id ? n : id; }
    public string WriteScenery(string id) { var n = sceneries.Values.FirstOrDefault(p => p.Id == id).Name; return n != null && Scenery(n) == id ? n : id; }
    public string WriteMusic(string id) { var n = tunes.Values.FirstOrDefault(p => p.Id == id).Name; return n != null && Music(n) == id ? n : id; }

    /// <summary>Did you mean ...?</summary>
    public string Like(string kind, string name, IEnumerable<string> more = null)
    {
        var all = (kind switch { "bird" => birds, "scenery" => sceneries, "music" => tunes, _ => pieces }).Values.Select(p => p.Name).Concat(more ?? []).Distinct();
        return Near(name, all, kind == "piece");
    }
    /// <summary>The same for any list of names.</summary>
    public static string Near(string name, IEnumerable<string> all, bool lower = false)
    {
        var k = Key(name); var best = all.Select(n => (N: n, D: Key(n) is var q && k.Length > 2 && (q.Contains(k) || k.Contains(q) && q.Length > 3) ? .6 + Math.Abs(q.Length - k.Length) * .05 : Distance(k, q))).Where(x => x.D <= Math.Max(2, k.Length / 3)).OrderBy(x => x.D).ThenBy(x => x.N.Length).DistinctBy(x => x.N.ToLowerInvariant()).Take(3).Select(x => char.IsUpper(x.N, 0) && lower ? char.ToLower(x.N[0]) + x.N[1..] : x.N).ToList();
        return best.Count == 0 ? "" : " Did you mean " + string.Join(" or ", best) + "?";
    }
    static int Distance(string a, string b)
    {
        var d = new int[b.Length + 1]; for (int j = 0; j <= b.Length; j++) d[j] = j;
        for (int i = 1; i <= a.Length; i++) { int up = d[0]; d[0] = i; for (int j = 1; j <= b.Length; j++) { int old = d[j]; d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), up + (a[i - 1] == b[j - 1] ? 0 : 1)); up = old; } }
        return d[b.Length];
    }
}
