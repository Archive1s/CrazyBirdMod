using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

public sealed class LevelObject
{
    public string Type, Name;
    public double X, Y, Angle;
    /// <summary>Settings copied from an original level that the editor doesn't show.</summary>
    public JsonObject Extra;
    public LevelObject Clone() => new() { Type = Type, Name = null, X = X, Y = Y, Angle = Angle, Extra = Extra?.DeepClone().AsObject() };
}

/// <summary>A level as mods store it. Units are the game's physics units, y points down and the ground is y = 0.</summary>
public sealed class Level
{
    public string Name = "New level", Side = "light", Theme = "theme_naboo_surface_2";
    public double Gravity = 1.7, SlingX, SlingY;
    /// <summary>Scores for two and three stars. Finishing the level always gives one.</summary>
    public int[] Stars = { 30000, 60000 };
    /// <summary>The solid floor at y = 0. Levels in space go without it.</summary>
    public bool Ground = true;
    /// <summary>Character ids, or bird:&lt;id&gt; for birds from mods, in shooting order.</summary>
    public List<string> Birds = new() { "QuiGon", "ObiWan", "Yoda" };
    public List<LevelObject> Objects = new();
    public JsonArray Joints = new();
    public JsonObject World;
    /// <summary>The original level this one started from. Boss fights and other special rules come from there.</summary>
    public string Source;
    /// <summary>A sound id, or null for the scenery's own music.</summary>
    public string Music;
    /// <summary>Lua that runs when the level starts.</summary>
    public string Script;
    /// <summary>What the script can ask for: a name, and the names of the objects that belong to it.</summary>
    public JsonObject Groups;

    /// <summary>The solid floor as an object, for joints that hold something in the air. It isn't in the list of objects.</summary>
    public static readonly LevelObject FloorObject = new() { Type = Floor, Name = "ground", X = 0, Y = 5 };
    /// <summary>Every object that joints can name.</summary>
    public Dictionary<string, LevelObject> Named() { var d = new Dictionary<string, LevelObject> { ["ground"] = FloorObject }; foreach (var o in Objects) if (o.Name != null) d.TryAdd(o.Name, o); return d; }
    /// <summary>Adds a joint between two objects. a can be null for the floor.</summary>
    public JsonObject Join(JsonObject joint, LevelObject a, LevelObject b)
    {
        joint["end1"] = a == null ? "ground" : Stamp.NameOf(this, a); joint["end2"] = Stamp.NameOf(this, b); joint["name"] = Stamp.JointName(this, joint.Text("end1"), joint.Text("end2")); Joints.Add(joint); return joint;
    }

    public static Level Load(string file) => FromJson(Json.ReadObject(file));
    public static Level FromJson(JsonObject o)
    {
        var l = new Level { Name = o.Text("name", "Level"), Side = o.Text("side", "light"), Theme = o.Text("theme", "theme_naboo_surface_2"), Gravity = o.Num("gravity", 1.7), World = o["world"]?.DeepClone() as JsonObject, Ground = o.Flag("ground", true), Source = o.Text("source"), Music = o.Text("music"), Script = o.Text("script"), Groups = o["groups"]?.DeepClone() as JsonObject };
        if (o["sling"] is JsonArray { Count: 2 } s) { l.SlingX = s[0].Number(); l.SlingY = s[1].Number(); }
        if (o["stars"] is JsonArray { Count: 2 } st) l.Stars = st.Select(x => (int)x.Number()).ToArray();
        l.Birds = (o["birds"] as JsonArray ?? []).Select(x => x.GetValue<string>()).ToList();
        foreach (var x in o["objects"] as JsonArray ?? [])
            if (x is JsonObject b && b.Text("type") is { } t)
                l.Objects.Add(new LevelObject { Type = t, Name = b.Text("name"), X = b.Num("x", 0), Y = b.Num("y", 0), Angle = b.Num("angle", 0), Extra = b["extra"]?.DeepClone() as JsonObject });
        l.Joints = o["joints"]?.DeepClone() as JsonArray ?? new JsonArray();
        return l;
    }
    static double R(double v) => Math.Round(v, 6);
    public JsonObject ToJson()
    {
        var used = Joints.OfType<JsonObject>().SelectMany(j => new[] { j.Text("end1"), j.Text("end2") }).ToHashSet();
        // Some objects set others off when they break and know them by name.
        void Names(JsonNode n) { if (n is JsonObject o) foreach (var (k, v) in o) { used.Add(k); Names(v); } else if (n is JsonArray a) foreach (var v in a) Names(v); else if (n is JsonValue s && s.TryGetValue(out string t)) used.Add(t); }
        foreach (var b in Objects) if (b.Extra?["triggerEvents"] is { } t) Names(t); if (Groups != null) Names(Groups);
        var o = new JsonObject
        {
            ["name"] = Name, ["side"] = Side, ["theme"] = Theme, ["ground"] = Ground, ["gravity"] = R(Gravity), ["sling"] = new JsonArray(R(SlingX), R(SlingY)),
            ["stars"] = new JsonArray(Stars.Select(x => (JsonNode)x).ToArray()), ["birds"] = new JsonArray(Birds.Select(x => (JsonNode)x).ToArray()),
        };
        if (World != null) o["world"] = World.DeepClone();
        if (Source != null) o["source"] = Source; if (Music != null) o["music"] = Music; if (Script != null) o["script"] = Script; if (Groups is { Count: > 0 }) o["groups"] = Groups.DeepClone();
        var list = new JsonArray();
        foreach (var b in Objects)
        {
            var x = new JsonObject { ["type"] = b.Type, ["x"] = R(b.X), ["y"] = R(b.Y) };
            if (Math.Abs(b.Angle) > 0.0005) x["angle"] = R(b.Angle);
            // Copies of originals keep every name, because the order in which the game creates pieces comes from them.
            if (b.Name != null && (Source != null || used.Contains(b.Name))) x["name"] = b.Name;
            if (b.Extra is { Count: > 0 }) x["extra"] = b.Extra.DeepClone();
            list.Add(x);
        }
        o["objects"] = list;
        if (Joints.Count > 0) o["joints"] = Joints.DeepClone();
        return o;
    }

    static readonly string[] Known = { "name", "definition", "x", "y", "angle", "startNumber" };
    /// <summary>Turns one of the game's own levels into an editable one.</summary>
    const string Floor = "GROUND_PLANE"; const double Far = 100;
    public static Level FromGame(byte[] file, string name, string source = null)
    {
        var g = Lua.ReadData(Rovio.DecodeScript(file));
        var l = new Level { Name = name, Side = g.Flag("isDarkSideLevel") ? "dark" : "light", Theme = g.Text("theme"), Gravity = g.Num("worldGravity", 0), Birds = new(), Ground = false, Source = source };
        var world = new JsonObject();
        foreach (var k in new[] { "gravityForceMultiplier", "waterForceMultiplier", "birdCameraData", "castleCameraData" }) if (g[k] != null) world[k] = g[k].DeepClone();
        l.World = world;
        var birds = new List<(double N, LevelObject O)>();
        foreach (var (key, v) in g["world"].AsObject())
        {
            if (v is not JsonObject o || o.Text("definition") is not { } def) continue;
            var x = new LevelObject { Type = def, Name = o.Text("name", key), X = o.Num("x", 0), Y = o.Num("y", 0), Angle = o.Num("angle", 0) };
            if (o["startNumber"] != null && Catalog.Blocks.TryGetValue(def, out var info) && info.Bird) { birds.Add((o.Num("startNumber", 1), x)); continue; }
            if (def == Floor && (x.Name == "ground" || x.X == 0 && x.Y == 5)) { l.Ground = true; continue; }
            var extra = new JsonObject();
            foreach (var (k, e) in o) if (!Known.Contains(k)) extra[k] = e?.DeepClone();
            if (extra.Count > 0) x.Extra = extra;
            l.Objects.Add(x);
        }
        birds.Sort((a, b) => a.N.CompareTo(b.N));
        if (birds.Count > 0) { l.SlingX = birds[0].O.X; l.SlingY = birds[0].O.Y + 0.39; }
        l.Birds.AddRange(birds.Select(b => Catalog.Characters.FirstOrDefault(c => c.Def == b.O.Type)?.Id ?? b.O.Type));
        foreach (var (_, j) in g["joints"] as JsonObject ?? new JsonObject()) if (j is JsonObject jo) l.Joints.Add(jo.DeepClone());
        return l;
    }

    /// <summary>Zoom and middle of the camera that shows everything that can be knocked over. size gives null for things that don't count.</summary>
    (double Zoom, double Middle) Fit(Func<LevelObject, (double W, double H)?> size)
    {
        double minX = 1e9, maxX = -1e9, minY = 1e9;
        foreach (var o in Objects) if (size(o) is { } s) { double r = Math.Max(s.W, s.H) / 2; minX = Math.Min(minX, o.X - r); maxX = Math.Max(maxX, o.X + r); minY = Math.Min(minY, o.Y - r); }
        if (minX > maxX) { minX = 3; maxX = 7; minY = -2; }
        double width = Math.Max(3, maxX - minX + 1.2), height = Math.Max(3, -minY + 1.9);
        return (Math.Clamp(Math.Min(1024 / (width * 20), 768 / (height * 20)), 3, 6.50747), (minX + maxX) / 2);
    }
    /// <summary>The part of the level that camera shows on a wide screen.</summary>
    public System.Windows.Rect View(Func<LevelObject, (double W, double H)?> size)
    {
        double x, y, zoom;
        if (World?["castleCameraData"]?["referenceCamera"] is JsonObject c) { x = c.Num("px", 100) / 20; y = c.Num("py", -38) / 20; zoom = c.Num("sx", 6.5); }
        else { (zoom, x) = Fit(size); y = 1.02 - 19.2 / zoom; }
        double h = 38.4 / zoom, w = h * 16 / 9; return new(x - w / 2, y - h / 2, w, h);
    }

    static JsonObject Camera(string name, double sx, double px, double bottom)
    {
        double w = 512 / sx, h = 384 / sx, py = bottom - h;
        JsonObject One() => new()
        {
            ["name"] = name, ["sx"] = sx, ["sy"] = sx, ["px"] = px, ["py"] = py, ["left"] = px - w, ["right"] = px + w, ["top"] = py - h, ["bottom"] = bottom,
            ["screenWidth"] = 1024, ["screenHeight"] = 768, ["forceCameraZoomLevel"] = false,
        };
        return new JsonObject { ["version"] = "0.02", ["ios"] = One(), ["referenceCamera"] = One() };
    }

    /// <summary>The level as the Lua the game loads. resolve turns "enemy:x" and character ids into object names, surface gives the texture of a piece of ground.</summary>
    public string ToLua(string id, Func<string, string> resolve, Func<string, (double W, double H)> size, Func<string, string> surface, List<string> problems)
    {
        var world = new JsonObject(); var counts = new Dictionary<string, int>(); var taken = Objects.Where(o => o.Name != null).Select(o => o.Name).ToHashSet();
        void Count(string def, string name)
        {
            var m = Regex.Match(name, @"^(.*)_(\d+)$");
            if (m.Success && int.TryParse(m.Groups[2].Value, out var n)) counts[m.Groups[1].Value] = Math.Max(counts.GetValueOrDefault(m.Groups[1].Value), n);
            counts.TryAdd(def, 1);
        }
        void Put(string type, string name, double x, double y, double angle, JsonObject extra, int bird)
        {
            var def = resolve(type);
            if (def == null) { problems.Add($"Level \"{Name}\": there is no object called {type}, so it was left out."); return; }
            if (Catalog.Broken.Contains(def)) { problems.Add($"Level \"{Name}\": {type} was left out. The game has no picture for it and would close."); return; }
            if (name == null) { int n = counts.GetValueOrDefault(def); do name = $"{def}_{++n}"; while (!taken.Add(name)); counts[def] = n; }
            Count(def, name);
            var o = extra?.DeepClone().AsObject() ?? new JsonObject();
            o["name"] = name; o["definition"] = def; o["x"] = x; o["y"] = y; o["angle"] = angle;
            Catalog.Blocks.TryGetValue(def, out var info);
            if (bird > 0) o["startNumber"] = bird;
            else
            {
                if (o["themeTexture"] == null && surface(def) is { } texture) o["themeTexture"] = texture;
                // Regions without a size or a strength stop the game while it loads.
                if (info is { Extras: { } normal, Material: "sensor" }) foreach (var (k, v) in normal) if (o[k] == null) o[k] = v.DeepClone();
                if (def.StartsWith("LEVELGOAL_", StringComparison.Ordinal)) o["useEmotionSensor"] = true;
            }
            world[name] = o;
        }
        for (int i = 0; i < Birds.Count; i++) Put(Birds[i], null, SlingX - 0.0332 - (i == 0 ? 0 : 0.05 + 0.345 * i), SlingY - (i == 0 ? 0.388 : 0.46), 0, null, i + 1);
        // The game looks for the floor by this name. Without a floor it is only there, far below, when something is pinned to it.
        var ties = Joints.DeepClone().AsArray(); bool pinned = ties.OfType<JsonObject>().Any(j => j.Text("end1") == "ground" || j.Text("end2") == "ground");
        if (Ground || pinned) { taken.Add("ground"); Put(Floor, "ground", 0, Ground ? 5 : 5 + Far, 0, null, 0); }
        if (!Ground) foreach (var j in ties.OfType<JsonObject>()) foreach (int n in new[] { 1, 2 }) if (j.Text("end" + n) == "ground") j["y" + n] = j.Num("y" + n, 0) - Far;
        foreach (var o in Objects) Put(o.Type, o.Name, o.X, o.Y, o.Angle, o.Extra, 0);
        if (Birds.Count == 0) problems.Add($"Level \"{Name}\" has no birds.");

        var joints = new JsonObject();
        foreach (var j in ties.OfType<JsonObject>())
            if (world.ContainsKey(j.Text("end1", "")) && world.ContainsKey(j.Text("end2", ""))) joints[j.Text("name")] = j.DeepClone();

        var (zoom, middle) = Fit(o =>
        {
            if (resolve(o.Type) is not { } def) return null;
            Catalog.Blocks.TryGetValue(def, out var info); bool scenery = info != null && (info.Strength <= 0 && !info.Goal || info.Material is "decoration" or "plant" or "staticGround");
            return scenery ? null : size(def);
        });
        var bird = World?["birdCameraData"]?.DeepClone() ?? Camera("bird", Math.Max(zoom, 4.2), (SlingX + 1.92) * 20, (SlingY + 1.0167) * 20);
        var castle = World?["castleCameraData"]?.DeepClone() ?? Camera("castle", zoom, middle * 20, 20.4);

        var b = new StringBuilder();
        void Set(string k, JsonNode v) => b.Append(k).Append(" = ").Append(Lua.From(v)).Append('\n');
        Set("theme", Theme); Set("worldGravity", Gravity); Set("physicsToWorld", 20);
        Set("gravityForceMultiplier", World?["gravityForceMultiplier"]?.DeepClone() ?? 2.5); Set("waterForceMultiplier", World?["waterForceMultiplier"]?.DeepClone() ?? 1.75);
        if (Side == "dark") Set("isDarkSideLevel", true);
        Set("birdCameraData", bird); Set("castleCameraData", castle);
        // One statement for each object keeps every table small enough for the game's Lua.
        b.Append("world = {}\n");
        foreach (var (k, v) in world) b.Append("world[").Append(Lua.Str(k)).Append("] = ").Append(Lua.From(v)).Append('\n');
        Set("joints", joints);
        Set("counts", new JsonObject(counts.Select(c => KeyValuePair.Create(c.Key, (JsonNode)c.Value))));
        Set("filename", id + ".lua");
        return b.ToString();
    }
}

/// <summary>The levels that come with the game.</summary>
public static class Originals
{
    static readonly Dictionary<string, string> Chapters = new() { ["chapter_1"] = "Naboo Invasion", ["chapter_2"] = "Escape to Tatooine", ["chapter_3"] = "Battle of Naboo", ["chapter_4"] = "Rise of the Clones", ["chapter_bonus"] = "Reward Chapter" };
    public static string Name(string id)
    {
        var n = Path.GetFileName(id); var m = Regex.Match(n, @"Level(\d+)(_alt)?$");
        return m.Success ? $"Level {m.Groups[1].Value}{(m.Groups[2].Success ? " (other)" : "")}" : Catalog.Pretty(Regex.Replace(n, "^ChapterB[LD]_(Bird|Pig)", ""));
    }
    /// <summary>Every level in the order of the game. Id is the file inside data/levels.</summary>
    public static IEnumerable<(string Id, string Name, string Chapter, string Side)> All => Catalog.Levels.OrderBy(l => l.Key.Replace("_dark", "2").Replace("_light", "1")).SelectMany(l => l.Value.Select(n => ($"{l.Key}/{n}", Name(n), $"{Chapters.GetValueOrDefault(l.Key[..l.Key.LastIndexOf('_')])}, {(l.Key.EndsWith("dark") ? "pork" : "bird")} side", l.Key.EndsWith("dark") ? "dark" : "light")));
    public static Level Read(string game, string id) => Level.FromGame(File.ReadAllBytes(Path.Combine(game, "data", "levels", id.Replace('/', '\\') + ".lua")), Name(id), Path.GetFileName(id));
}
