using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CrazyBirdMod.Core;

/// <summary>
/// What is different from one Angry Birds game to the next. The rest of CrazyBirdMod asks Game.Now. One run of the program always
/// works with one game; choosing another one starts the program again.
/// </summary>
public sealed class Game
{
    /// <summary>Id: how a mod names the game in its mod.json. Short: how it is called on buttons.</summary>
    public string Id, Name, Short, Exe;
    /// <summary>The keys that the game's own scripts and saved games are packed with.</summary>
    public string ScriptKey, SaveKey;
    /// <summary>Where the list of the game's objects is, its pictures, and its folder below Play.</summary>
    public string Catalogue, Pictures, Folder;
    /// <summary>The name of the file with the settings for this game.</summary>
    public string Settings;
    /// <summary>How many of the game's own units make one unit of a level. Levels look alike in every game, a basic block is always .2 wide.</summary>
    public double Unit = 1;
    /// <summary>Normal gravity, and how a bird leaves the slingshot: its speed, how far back and how high above the ground it starts, and its size.</summary>
    public double Gravity, Speed, Back, Height, Radius, Lean;
    /// <summary>How the slingshot is drawn: the size of one pixel, and how far its middle is above the ground.</summary>
    public double SlingPixel, SlingUp;
    /// <summary>What new things are made from.</summary>
    public string Bird, Enemy, Block, Box, Scenery; public string[] Birds;
    /// <summary>True when there are levels for birds against pigs and for pigs against birds.</summary>
    public bool Sides;
    /// <summary>The lettering: its file, a second one with more letters, how many pixels of it make up the size, and how far letters go below their line.</summary>
    public string Font, MoreFont; public double FontSize, Foot;
    /// <summary>Particles for trails and what they look like.</summary>
    public (string Id, string Name)[] Trails;

    public string Process => Path.GetFileNameWithoutExtension(Exe);
    public string SaveName => "CrazyBirdMod " + (Id == "sw2" ? "SW2" : Folder);
    /// <summary>Where the pictures of the game are, inside its folder.</summary>
    public string PicturesIn(string game) => Path.Combine(game, "data", "images", Pictures);

    public static readonly Game StarWars = new()
    {
        Id = "sw2", Name = "Angry Birds Star Wars II", Short = "Star Wars II", Exe = "AngryBirdsStarWarsII.exe", Folder = "StarWarsII", Settings = "CrazyBirdMod.json", Catalogue = "catalog.json", Pictures = "pc",
        ScriptKey = "B0pm3TAlzkN9ghzoe2NizEllPdN0hQni", SaveKey = "taT3vigDoNlqd44yiPbt21biCpVma6nb",
        Gravity = 1.7, Speed = 4.06, Back = .45, Height = .91, Radius = .15, Lean = .03, SlingPixel = .0867 / 20, SlingUp = .39, Sides = true,
        Bird = "QuiGon", Enemy = "LEVELGOAL_PIG_BATTLEDROID", Block = "BLOCK_WOOD_2X2_1", Box = "BLOCK_WOOD_4X4_1", Scenery = "theme_naboo_surface_2", Birds = ["QuiGon", "ObiWan", "Yoda"],
        Font = @"pc\FONT_SPACE_BASIC", MoreFont = @"pc\FONT_SW_BIG_HEADLINE", FontSize = 61, Foot = 6,
        Trails =
        [
            ("smokeBuff", "Smoke"), ("explosionBuff", "Explosion bits"), ("iceExplosion", "Ice"), ("lightningSparks", "Lightning"), ("gravityBuff", "Gravity dust"), ("energySparkBuff", "Sparks"), ("coinBuff", "Coins"), ("leafExplosion_1", "Leaves"),
            ("snowBuff", "Snow"), ("waterSplash", "Water"), ("tatooineFire", "Fire"), ("bubblePopBuff", "Bubbles"), ("crystalBlueBuff", "Crystals"), ("levelCompleteStars1", "Stars"), ("telepodEffect1", "Teleport"),
        ],
    };
    public static readonly Game Seasons = new()
    {
        Id = "seasons", Name = "Angry Birds Seasons", Short = "Seasons", Exe = "AngryBirdsSeasons.exe", Folder = "Seasons", Settings = "CrazyBirdMod Seasons.json", Catalogue = "catalog_seasons.json", Pictures = "1024x768_pc",
        ScriptKey = "zePhest5faQuX2S2Apre@4reChAtEvUt", SaveKey = "brU4u=EbR4s_A3APu6U#7B!axAm*We#5",
        Unit = 10, Gravity = 2, Speed = 4.62, Back = .54, Height = .84, Radius = .085, SlingPixel = .1 / 20, SlingUp = .84,
        Bird = "Red", Enemy = "MediumPiglette", Block = "WoodBlock3", Box = "WoodBlock9", Scenery = "theme16", Birds = ["Red", "Chuck", "Bomb"],
        Font = @"1024x768\FONT_BASIC", FontSize = 35, Foot = 6,
        Trails =
        [
            ("smokeBuff", "Smoke"), ("explosionBuff", "Explosion bits"), ("snowBuff", "Snow"), ("lightBlockSparkle", "Sparkles"), ("starExplosion", "Stars"), ("bubblePop", "Bubbles"), ("money", "Coins"), ("portalTeleportation", "Teleport"),
        ],
    };
    /// <summary>Every game that mods can be made for.</summary>
    public static readonly Game[] All = [StarWars, Seasons];

    static Game now;
    /// <summary>The game this run of the program is about.</summary>
    public static Game Now => now ??= Pick();
    public static Game Find(string name) => All.FirstOrDefault(g => g.Id.Equals(name, StringComparison.OrdinalIgnoreCase) || Plain(g.Short) == Plain(name) || Plain(g.Name) == Plain(name)) ?? (Plain(name) is "starwars2" or "starwarsii" or "starwars" or "abstarwars2" or "angrybirdsstarwars2" ? StarWars : null);
    static string Plain(string s) => string.Concat((s ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>The game somebody asked for, the one used last time, or the one that is closest to the program.</summary>
    static Game Pick()
    {
        var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "--game"); var asked = at > 0 && at + 1 < args.Length ? args[at + 1] : args.FirstOrDefault(a => a.StartsWith("--game=", StringComparison.Ordinal))?[7..];
        return Find(asked ?? Environment.GetEnvironmentVariable("CBM_GAME")) ?? Saved() ?? GameFinder.Closest() ?? StarWars;
    }
    static string Main => Path.Combine(Profile.Root, StarWars.Settings);
    static Game Saved()
    {
        try { return File.Exists(Main) ? Find(Json.ReadObject(Main).Text("game")) ?? (GameFinder.IsGame(Json.ReadObject(Main).Text("gamePath"), StarWars) ? StarWars : null) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>The next start of the program will be about this game.</summary>
    public void Remember()
    {
        try { var o = File.Exists(Main) ? Json.ReadObject(Main) : new JsonObject(); if (o.Text("game") == Id) return; o["Game"] = Id; Json.Write(Main, o); }
        catch (JsonException) { } // the settings are damaged, and Profile.Load says so
    }

    /// <summary>What this game has in place of a thing from Star Wars II, so that buildings, simple levels and scripts work in every game. "" when there is nothing like it.</summary>
    public static string Same(string id) => id == null || Catalog.Blocks.ContainsKey(id) ? id : Catalog.Same.GetValueOrDefault(id, id);
}
