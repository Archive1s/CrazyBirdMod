using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

public sealed record Feature(string Id, string Name, string About, string Group, double Min = 0, double Max = 0, double Step = 0, double Default = 0, string[] Choices = null, Func<string, string> Label = null)
{
    public bool IsToggle => Step == 0 && Choices == null;
    public string LabelFor(string choice) => Label?.Invoke(choice) ?? Catalog.Pretty(choice);
}
public sealed record GameAction(string Id, string Name, string About);

public static class Features
{
    static readonly string[] Trails = { "none", "smokeBuff", "explosionBuff", "iceExplosion", "lightningSparks", "gravityBuff", "energySparkBuff", "coinBuff", "leafExplosion_1", "snowBuff", "waterSplash", "tatooineFire", "bubblePopBuff", "crystalBlueBuff", "levelCompleteStars1", "telepodEffect1" };
    public static string TrailName(string p) => p switch
    {
        "none" => "None", "smokeBuff" => "Smoke", "explosionBuff" => "Explosion bits", "iceExplosion" => "Ice", "lightningSparks" => "Lightning", "gravityBuff" => "Gravity dust", "energySparkBuff" => "Sparks", "coinBuff" => "Coins",
        "leafExplosion_1" => "Leaves", "snowBuff" => "Snow", "waterSplash" => "Water", "tatooineFire" => "Fire", "bubblePopBuff" => "Bubbles", "crystalBlueBuff" => "Crystals", "levelCompleteStars1" => "Stars", "telepodEffect1" => "Teleport", _ => Catalog.Pretty(p),
    };
    public static string[] TrailChoices => Trails;
    public static string ObjectName(string id) => Names.Of(id);

    static Feature T(string g, string id, string n, string a) => new(id, n, a, g);
    static Feature S(string g, string id, string n, string a, double min, double max, double step, double def) => new(id, n, a, g, min, max, step, def);

    public static readonly string[] Groups = { "Birds", "Enemies", "World", "Explosions", "Chaos", "Cheats", "Mouse and keys", "Display", "Sound" };

    public static readonly Feature[] All =
    {
        S("Birds", "launch_power", "Launch power", "How hard the slingshot throws.", .2, 4, .1, 1),
        S("Birds", "bird_size", "Bird size", "Scales every bird on the slingshot.", .4, 4, .1, 1),
        S("Birds", "bird_weight", "Bird weight", "Heavier birds push through more.", .2, 10, .2, 1),
        S("Birds", "bird_bounce", "Extra bird bounce", "Added to each bird's own bounce.", 0, 1, .05, 0),
        S("Birds", "multishot", "Birds per shot", "Fires extra copies in a fan.", 1, 9, 1, 1),
        S("Birds", "homing", "Homing", "Birds curve toward the nearest enemy.", 0, 1, .05, 0),
        S("Birds", "aim_length", "Aim line length", "Length of the predicted path.", .2, 5, .1, 1),
        T("Birds", "infinite_birds", "Infinite birds", "The slingshot never runs out."),
        T("Birds", "endless_ability", "Endless ability", "Use a bird's power as often as you like in one flight."),
        T("Birds", "explosive_birds", "Explosive birds", "Birds blow up on their first hit."),
        T("Birds", "random_birds", "Random birds", "Shuffles which birds each level gives you."),
        T("Birds", "fly_mode", "Free flight", "Steer the launched bird with the arrow keys."),
        S("Birds", "fly_speed", "Free flight speed", "Speed used by Free flight.", 1, 4.5, .25, 4),
        T("Birds", "bird_magnet", "Magnet birds", "Flying birds drag loose blocks along."),
        T("Birds", "bomb_trail", "Bomb trail", "Birds drop small blasts while flying."),
        new("bird_trail", "Trail", "What flying birds leave behind.", "Birds", Choices: Trails, Label: TrailName),
        S("Birds", "bird_spin", "Spin", "Makes birds spin in the air.", -40, 40, 5, 0),
        new("extra_power", "Extra power", "Added on top of every bird's own power.", "Birds", Choices: Library.Powers.Select(p => p.Id).Prepend("none").ToArray(), Label: id => Library.Name(Library.Powers, id)),
        S("Birds", "power_strength", "Power strength", "Strength of ready-made powers.", .25, 4, .25, 1),

        S("Enemies", "enemy_size", "Enemy size", "Scales every round enemy.", .4, 3, .1, 1),
        S("Enemies", "enemy_toughness", "Enemy toughness", "How much damage enemies can take.", .1, 20, .1, 1),
        S("Enemies", "enemy_weight", "Enemy weight", "Heavier enemies are harder to push.", .1, 10, .1, 1),
        S("Enemies", "enemy_bounce", "Extra enemy bounce", "Added to each enemy's own bounce.", 0, 1, .05, 0),
        S("Enemies", "enemy_score", "Enemy score", "Points for each enemy.", 0, 20, .5, 1),
        S("Enemies", "enemy_copies", "Extra copies", "Drops this many clones of every enemy.", 0, 5, 1, 0),
        T("Enemies", "one_hit", "One-hit enemies", "Any touch defeats them."),
        T("Enemies", "explosive_enemies", "Explosive enemies", "Enemies blow up when defeated."),
        T("Enemies", "random_enemies", "Random enemies", "Swaps enemies for other kinds, add-ons included."),
        T("Enemies", "enemy_hop", "Hopping enemies", "Enemies jump around every few seconds."),
        T("Enemies", "enemy_float", "Floating enemies", "Enemies drift upward as if weightless."),
        new("enemy_behaviour", "Give every enemy", "A behaviour added to all enemies.", "Enemies", Choices: Library.Enemies.Select(p => p.Id).Prepend("none").ToArray(), Label: id => Library.Name(Library.Enemies, id)),

        S("World", "gravity", "Gravity", "Below zero, everything falls up.", -2, 4, .1, 1),
        S("World", "wind", "Wind", "Constant sideways pull on everything.", -3, 3, .1, 0),
        S("World", "game_speed", "Game speed", "Runs the whole game faster or slower.", .1, 3, .05, 1),
        S("World", "world_friction", "Block grip", "Low values turn everything to ice.", 0, 4, .1, 1),
        S("World", "world_bounce", "Block bounce", "Added to every block's own bounce.", 0, 1, .05, 0),
        S("World", "block_weight", "Block weight", "Density of wood, glass, stone and metal.", .1, 8, .1, 1),
        S("World", "block_toughness", "Block toughness", "Damage blocks take before breaking.", .05, 10, .05, 1),
        S("World", "block_armor", "Block armour", "Hits weaker than this are ignored.", 0, 5, .1, 1),
        new("block_effect", "Give every block", "A behaviour added to wood, glass and stone.", "World", Choices: Library.Blocks.Where(p => p.Id != "portal").Select(p => p.Id).Prepend("none").ToArray(), Label: id => Library.Name(Library.Blocks, id)),
        new("force_theme", "Scenery", "Shows every level in this place.", "World", Choices: Catalog.Themes.Prepend("own").ToArray(), Label: t => t == "own" ? "Each level's own" : Catalog.ThemeName(t)),
        S("World", "score_multiplier", "Score multiplier", "Applies to every point you earn.", 0, 20, .5, 1),

        S("Explosions", "explosion_power", "Explosion power", "Force and damage of every blast.", .1, 10, .1, 1),
        S("Explosions", "explosion_radius", "Explosion size", "Reach of every blast.", .2, 5, .1, 1),
        T("Explosions", "impact_slowmo", "Slow motion on impact", "Time slows for a moment on a bird's first hit."),

        T("Chaos", "random_gravity", "Unstable gravity", "Gravity changes every six seconds."),
        T("Chaos", "tnt_rain", "TNT rain", "Crates of TNT fall on the enemies."),
        T("Chaos", "rock_rain", "Rock rain", "Boulders fall across the level."),
        T("Chaos", "enemy_rain", "Enemy rain", "A new enemy drops in every five seconds."),
        T("Chaos", "earthquake", "Earthquakes", "The ground jolts every few seconds."),
        T("Chaos", "tornado", "Tornado", "A whirlwind sweeps through the level."),
        T("Chaos", "popping_blocks", "Popping blocks", "Broken blocks fire off small blasts."),
        T("Chaos", "disco", "Disco", "Coloured light washes over the level."),

        T("Cheats", "all_characters", "All characters", "Every bird and pig can be used in the slingshot."),
        T("Cheats", "both_sides", "Mix both sides", "Use dark side characters in light side levels, and the reverse."),
        T("Cheats", "never_fail", "Never fail", "The level keeps going when you run out of birds."),
        T("Cheats", "skip_tutorials", "Skip tutorials", "No how-to cards when a new bird appears."),
        T("Cheats", "no_offers", "Hide \"Stuck?\" offers", "Stops the pop-up that sells you a character mid-level."),

        T("Mouse and keys", "click_explode", "Right-click explodes", "Sets off a blast under the cursor."),
        T("Mouse and keys", "click_spawn", "Middle-click spawns", "Drops the object chosen below."),
        new("spawn_object", "Object to spawn", "Used by middle-click.", "Mouse and keys", Choices: new[] { "BLOCK_TNT_3X3", "BLOCK_TNT_4X4", "BLOCK_ROCK_ROUND_4X4_1", "BLOCK_WOOD_4X4_1", "BLOCK_LIGHT_4X4_1", "BLOCK_ROCK_4X4_1", "BLOCK_WOOD_1X10_1", "LEVELGOAL_PIG_BATTLEDROID", "BirdYoda", "BirdObiWan" }, Label: ObjectName),
        T("Mouse and keys", "grab_key", "Hold G to grab", "Drag any loose object with the cursor."),
        T("Mouse and keys", "delete_key", "X removes", "Deletes the object under the cursor."),
        T("Mouse and keys", "clone_key", "C copies", "Clones the object under the cursor."),
        T("Mouse and keys", "pull_key", "Hold B for a black hole", "Pulls everything toward the cursor."),
        T("Mouse and keys", "push_key", "Hold V to repel", "Pushes everything away from the cursor."),
        T("Mouse and keys", "teleport_key", "Y teleports", "Moves the flying bird to the cursor."),
        T("Mouse and keys", "brake_key", "Z stops motion", "Freezes the speed of every object once."),
        T("Mouse and keys", "slowmo_key", "Hold Shift for slow motion", "Time slows while held."),
        S("Mouse and keys", "slowmo_amount", "Slow motion speed", "Used by both slow motion tools.", .05, .9, .05, .25),
        T("Mouse and keys", "freeze_key", "T freezes time", "Press again to resume."),

        T("Display", "health_bars", "Enemy health bars", "Shows how much each enemy has left."),
        T("Display", "hitboxes", "Hitboxes", "Outlines the real shape of round and square objects."),
        T("Display", "show_counters", "Level counters", "Enemies left, shots fired and time."),
        T("Display", "show_speed", "Bird speed", "Speed of the bird in flight."),
        T("Display", "show_fps", "FPS counter", "Frames per second."),
        S("Display", "shake_amount", "Camera shake", "0 turns it off.", 0, 5, .25, 1),
        S("Display", "particle_amount", "Particles", "How many bits fly around.", 0, 5, .25, 1),
        T("Display", "cinema_bars", "Cinema bars", "Black bars above and below."),
        S("Display", "tint_strength", "Colour filter", "Strength of the filter over the level.", 0, .8, .05, 0),
        S("Display", "tint_red", "Filter red", "", 0, 1, .05, 0),
        S("Display", "tint_green", "Filter green", "", 0, 1, .05, 0),
        S("Display", "tint_blue", "Filter blue", "", 0, 1, .05, 0),

        S("Sound", "music_volume", "Music volume", "", 0, 1, .05, 1),
        S("Sound", "effects_volume", "Effects volume", "", 0, 1, .05, 1),
    };

    public static readonly GameAction[] Actions =
    {
        new("win", "Win level", "Defeats every enemy"), new("restart", "Restart level", "Reloads the level"),
        new("boom_all", "Blast enemies", "An explosion on every enemy"), new("bird_refill", "Add a bird", "One more shot"),
        new("shake", "Shake", "Jolts every loose object"), new("clear_blocks", "Clear blocks", "Removes wood, glass and stone"),
        new("flip_gravity", "Flip gravity", "Up becomes down"), new("coins", "Add 10,000 coins", "In-game coins"),
        new("tnt_drop", "Drop TNT", "One crate over every enemy"), new("clone_enemies", "Clone enemies", "Doubles every enemy"),
        new("freeze_all", "Stop motion", "Everything loses its speed"), new("launch_all", "Launch everything", "Throws every object upward"),
        new("ice_all", "Freeze blocks", "Turns every block to ice"),
    };

    public static readonly Feature[] BirdTuning =
    {
        new("size", "Size", "", "", .4, 4, .1, 1), new("power", "Launch power", "", "", .2, 4, .1, 1), new("density", "Weight", "", "", .1, 10, .1, 1),
        new("restitution", "Bounce", "", "", 0, 3, .1, 1), new("friction", "Grip", "", "", 0, 4, .1, 1),
    };
    public static readonly Feature[] EnemyTuning =
    {
        new("size", "Size", "", "", .4, 3, .1, 1), new("strength", "Toughness", "", "", .1, 20, .1, 1), new("defence", "Armour", "", "", 0, 5, .1, 1), new("density", "Weight", "", "", .1, 10, .1, 1), new("destroyedScoreInc", "Score", "", "", 0, 20, .5, 1),
    };
    public static readonly Feature[] MaterialTuning =
    {
        new("strength", "Toughness", "", "", .05, 10, .05, 1), new("defence", "Armour", "", "", 0, 5, .1, 1), new("density", "Weight", "", "", .1, 8, .1, 1), new("friction", "Grip", "", "", 0, 4, .1, 1), new("restitution", "Bounce", "", "", 0, 4, .1, 1),
    };

    public static JsonNode DefaultValue(Feature f) => f.Choices != null ? f.Choices[0] : f.IsToggle ? false : f.Default;
}

/// <summary>A ready-made bird power, enemy behaviour or block behaviour from Runtime\powers.lua.</summary>
public sealed record Behaviour(string Id, string Name, string About, string Icon, IReadOnlyList<BehaviourSetting> Settings);
/// <summary>A number with a range, or the name of an object (Step is 0). A decimal point in the declaration means it moves in tenths.</summary>
public sealed record BehaviourSetting(string Id, string Label, string Default, double Min, double Max, double Step)
{
    public bool IsNumber => Step > 0;
    public double Number => double.Parse(Default, CultureInfo.InvariantCulture);
}
public static class Library
{
    public static readonly IReadOnlyList<Behaviour> Powers, Enemies, Blocks;
    static Library()
    {
        var src = Catalog.Resource("powers.lua");
        Powers = Read(src, "power"); Enemies = Read(src, "enemy"); Blocks = Read(src, "block");
    }
    public static string Name(IReadOnlyList<Behaviour> list, string id) => id == "none" ? "Nothing" : list.FirstOrDefault(b => b.Id == id)?.Name ?? id;
    public static IReadOnlyList<Behaviour> For(string kind) => kind switch { "enemies" => Enemies, "blocks" => Blocks, _ => Powers };
    /// <summary>The powers or behaviours that a mod's own scripts add. kind is birds, enemies or blocks.</summary>
    public static IReadOnlyList<Behaviour> Own(Mod m, string kind)
    {
        var list = new List<Behaviour>(); if (m == null) return list;
        foreach (var f in m.Scripts) try { list.AddRange(Read(File.ReadAllText(f), kind switch { "enemies" => "CBM.addEnemyBehaviour", "blocks" => "CBM.addBlockBehaviour", _ => "CBM.addPower" })); } catch (IOException) { }
        return list;
    }

    static List<Behaviour> Read(string src, string kind)
    {
        var list = new List<Behaviour>();
        foreach (Match m in Regex.Matches(src, $"^\\s*{Regex.Escape(kind)}\\(\"(\\w+)\", \"([^\"]+)\", \"([^\"]+)\", \"([^\"]*)\"(?:, \"([^\"]*)\")?", RegexOptions.Multiline))
        {
            var settings = new List<BehaviourSetting>();
            bool power = kind is "power" or "CBM.addPower";
            if (!power)
                foreach (var part in m.Groups[4].Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var s = Regex.Match(part, @"^(\w+)=(\S+)\s+(.*)$");
                    string value = s.Groups[2].Value; var v = value.Split(':');
                    double min = 0, max = 0, step = 0;
                    if (v.Length == 3)
                    {
                        min = double.Parse(v[1], CultureInfo.InvariantCulture); max = double.Parse(v[2], CultureInfo.InvariantCulture);
                        step = value.Contains('.') ? .1 : max - min > 1000 ? 500 : max - min > 100 ? 5 : 1;
                    }
                    settings.Add(new(s.Groups[1].Value, s.Groups[3].Value, v[0], min, max, step));
                }
            list.Add(new(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, power ? m.Groups[5].Value : null, settings));
        }
        return list.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
