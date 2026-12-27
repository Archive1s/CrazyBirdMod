using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;

namespace CrazyBirdMod.Core;

/// <summary>A piece of a level that can be put down again and again: one block, a whole tower, or something copied.</summary>
public sealed class Stamp
{
    public string Name; public List<LevelObject> Objects = new(); public JsonArray Joints = new();

    /// <summary>A new object with the settings it needs, such as the size of a region.</summary>
    public static LevelObject Make(string type, double x = 0, double y = 0, double angle = 0)
    {
        type = Game.Same(type); var info = Catalog.Blocks.GetValueOrDefault(type);
        return new LevelObject { Type = type, X = x, Y = y, Angle = angle, Extra = info is { Material: "sensor", Extras: { } e } ? e.DeepClone().AsObject() : null };
    }
    public static Stamp One(string type) => new() { Name = type, Objects = { Make(type) } };

    /// <summary>Copies objects together with whatever joins them. (x, y) becomes the stamp's middle.</summary>
    public static Stamp Copy(IEnumerable<LevelObject> objects, JsonArray joints, double x, double y)
    {
        var s = new Stamp(); var names = new Dictionary<string, string>();
        foreach (var o in objects) { var c = o.Clone(); c.X -= x; c.Y -= y; c.Extra?.Remove("triggerEvents"); if (o.Name != null) { c.Name = "p" + (names.Count + 1); names[o.Name] = c.Name; } s.Objects.Add(c); }
        foreach (var j in joints.OfType<JsonObject>())
        {
            string a = j.Text("end1", ""), b = j.Text("end2", ""); if (!names.ContainsKey(a) && !names.ContainsKey(b) || !names.ContainsKey(a) && a != Ground || !names.ContainsKey(b) && b != Ground) continue;
            var c = j.DeepClone().AsObject(); c["end1"] = a = names.GetValueOrDefault(a, a); c["end2"] = b = names.GetValueOrDefault(b, b); c["name"] = a + b; Shift(c, -x, -y); s.Joints.Add(c);
        }
        return s;
    }
    const string Ground = "ground";
    /// <summary>Pins in the background have their place in the level, so they move along with a copy.</summary>
    static void Shift(JsonObject j, double x, double y) { foreach (int n in new[] { 1, 2 }) if (j.Text("end" + n) == Ground) { j["x" + n] = Math.Round(j.Num("x" + n, 0) + x, 5); j["y" + n] = Math.Round(j.Num("y" + n, 0) + y, 5); } }
    /// <summary>Remembers how things are pinned to the background. Calling the result after they moved takes the pins along.</summary>
    public static Action Carry(Level l, IEnumerable<LevelObject> moving)
    {
        var names = new Dictionary<string, LevelObject>(); foreach (var o in moving) if (o.Name != null) names.TryAdd(o.Name, o); var pins = new List<(JsonObject J, int End, LevelObject O, Point Local)>();
        foreach (var j in l.Joints.OfType<JsonObject>()) foreach (int n in new[] { 1, 2 })
            if (j.Text("end" + n) == Ground && names.TryGetValue(j.Text("end" + (3 - n), ""), out var o)) { var m = Painter.Place(o.X, o.Y, o.Angle); m.Invert(); pins.Add((j, n, o, m.Transform(Joint.Where(j, n, Level.FloorObject)))); }
        return () => { foreach (var p in pins) Joint.Anchor(p.J, p.End, Level.FloorObject, Painter.Place(p.O.X, p.O.Y, p.O.Angle).Transform(p.Local)); };
    }
    /// <summary>Turns the whole thing around its middle, in radians.</summary>
    public void Turn(double angle)
    {
        double c = Math.Cos(angle), s = Math.Sin(angle), full = 2 * Math.PI;
        foreach (var o in Objects) { (o.X, o.Y) = (o.X * c - o.Y * s, o.X * s + o.Y * c); double a = (o.Angle + angle) % full; o.Angle = a < 0 ? a + full : a; }
        foreach (var j in Joints.OfType<JsonObject>())
        {
            foreach (int n in new[] { 1, 2 }) if (j.Text("end" + n) == Ground) { var f = Level.FloorObject; double x = j.Num("x" + n, 0) + f.X, y = j.Num("y" + n, 0) + f.Y; j["x" + n] = Math.Round(x * c - y * s - f.X, 5); j["y" + n] = Math.Round(x * s + y * c - f.Y, 5); }
            if (j["worldAxisX"] != null) { double x = j.Num("worldAxisX", 0), y = j.Num("worldAxisY", 1); j["worldAxisX"] = Math.Round(x * c - y * s, 5); j["worldAxisY"] = Math.Round(x * s + y * c, 5); }
        }
    }
    /// <summary>Adds the pieces to a level and returns them.</summary>
    public List<LevelObject> PutInto(Level l, double x, double y)
    {
        var taken = l.Objects.Where(o => o.Name != null).Select(o => o.Name).ToHashSet(); var names = new Dictionary<string, string>(); var added = new List<LevelObject>();
        foreach (var o in Objects)
        {
            var c = o.Clone(); c.X += x; c.Y += y; if (o.Name != null) names[o.Name] = c.Name = Fresh(taken, o.Type); l.Objects.Add(c); added.Add(c);
        }
        foreach (var j in Joints.OfType<JsonObject>())
        {
            string a = j.Text("end1", ""), b = j.Text("end2", "");
            var c = j.DeepClone().AsObject(); c["end1"] = a = names.GetValueOrDefault(a, a); c["end2"] = b = names.GetValueOrDefault(b, b); c["name"] = JointName(l, a, b); Shift(c, x, y); l.Joints.Add(c);
        }
        return added;
    }
    static string Fresh(HashSet<string> taken, string type) { var b = Regex.Replace(type, "[^A-Za-z0-9_]+", "_"); for (int i = 1; ; i++) if (taken.Add($"{b}_{i}")) return $"{b}_{i}"; }
    /// <summary>Joints know objects by name, so an object gets one when it is joined for the first time. The floor always has one.</summary>
    public static string NameOf(Level l, LevelObject o) => o.Name ??= Fresh(l.Objects.Where(x => x.Name != null).Select(x => x.Name).ToHashSet(), o.Type);
    public static string JointName(Level l, string a, string b) { var taken = l.Joints.OfType<JsonObject>().Select(j => j.Text("name")).ToHashSet(); var n = a + b; for (int i = 2; taken.Contains(n); i++) n = $"{a}{b}_{i}"; return n; }

    const string Flipped = "_HORFLIP";
    /// <summary>Turns objects into their mirror image around a vertical line, with everything that joins them.</summary>
    public static void Mirror(IReadOnlyList<LevelObject> objects, JsonArray joints, double middle, Func<LevelObject, Look> look)
    {
        var turn = new Dictionary<string, double>();
        foreach (var o in objects)
        {
            double extra = 0; var other = o.Type.EndsWith(Flipped, StringComparison.Ordinal) ? o.Type[..^Flipped.Length] : o.Type + Flipped;
            if (Catalog.Blocks.ContainsKey(other)) o.Type = other;
            else if (look(o) is { Round: false, Outline: { } p })
                // A slanted piece such as a ramp is its own mirror image after a quarter turn or two.
                foreach (double a in new[] { 0, Math.PI / 2, -Math.PI / 2, Math.PI })
                {
                    double c = Math.Cos(a), s = Math.Sin(a); if (p.All(q => p.Any(r => Math.Abs(r.X * c - r.Y * s + q.X) + Math.Abs(r.X * s + r.Y * c - q.Y) < .02))) { extra = a; break; }
                }
            o.X = 2 * middle - o.X; o.Angle = -o.Angle + extra; if (o.Extra?["forceAngle"] != null) o.Extra["forceAngle"] = -o.Extra.Num("forceAngle", 0) - extra; if (o.Name != null) turn[o.Name] = extra;
        }
        foreach (var j in joints.OfType<JsonObject>())
        {
            bool a = turn.ContainsKey(j.Text("end1", "")), b = turn.ContainsKey(j.Text("end2", "")); if (!a && !b) continue;
            void End(int n, double by) { double x = -j.Num("x" + n, 0), y = j.Num("y" + n, 0), c = Math.Cos(-by), s = Math.Sin(-by); j["x" + n] = x * c - y * s; j["y" + n] = x * s + y * c; }
            foreach (int n in new[] { 1, 2 }) if (j.Text("end" + n) == Ground) j["x" + n] = 2 * middle - j.Num("x" + n, 0);
            if (a) End(1, turn[j.Text("end1")]); if (b) End(2, turn[j.Text("end2")]); if (j["motorSpeed"] != null && j.Num("type", 0) == 3) j["motorSpeed"] = -j.Num("motorSpeed", 0);
            if (j.Num("type", 0) == 3 && j["lowerLimit"] != null) { double low = j.Num("lowerLimit", 0), high = j.Num("upperLimit", 0); j["lowerLimit"] = -high; j["upperLimit"] = -low; } if (j["worldAxisX"] != null) j["worldAxisX"] = -j.Num("worldAxisX", 0);
        }
    }
    /// <summary>A chain from one point to another. Its links are added to the level and hang between the two objects.</summary>
    public static List<LevelObject> Rope(Level l, LevelObject a, Point from, LevelObject b, Point to, string link = "ROPE_HEAVY")
    {
        double pitch = (Catalog.Blocks.GetValueOrDefault(Game.Same(link))?.H ?? .34) + .04; var d = to - from; int n = Math.Max(1, (int)Math.Round(d.Length / pitch)); var step = d / n; double angle = Math.Atan2(-d.X, d.Y); var added = new List<LevelObject>(); var last = a; var at = from;
        for (int i = 0; i < n; i++) { var c = Make(link, from.X + step.X * (i + .5), from.Y + step.Y * (i + .5), angle < 0 ? angle + Math.PI * 2 : angle); l.Objects.Add(c); added.Add(c); Tie(last, c, at); last = c; at = from + step * (i + 1); }
        if (b != null) Tie(last, b, to); return added;
        void Tie(LevelObject x, LevelObject y, Point p) => l.Join(Joint.Make(3, x, y, p), x, y);
    }

    public JsonObject ToJson() { var o = new Level { Objects = Objects, Joints = Joints }.ToJson(); return new JsonObject { ["structure"] = Name, ["objects"] = o["objects"].DeepClone(), ["joints"] = o["joints"]?.DeepClone() }; }
    public static Stamp FromJson(JsonObject o) { var l = Level.FromJson(o); return new Stamp { Name = o.Text("structure"), Objects = l.Objects, Joints = l.Joints }; }
    public static string Folder => Path.Combine(Profile.Root, "Structures");
}

/// <summary>Ready-made buildings, and whole levels made up on the spot.</summary>
public sealed class Architect(Random random)
{
    static double W(string t) => Catalog.Blocks[Game.Same(t)].W;
    static double H(string t) => Catalog.Blocks[Game.Same(t)].H is > 0 and var h ? h : .42; // roofs are as high as their picture
    static readonly string[] Stuff = { "WOOD", "LIGHT", "ROCK" };
    public string[] Enemies = { Game.Now.Enemy };
    string One(params string[] s) => s[random.Next(s.Length)];

    public static readonly (string Id, string Name)[] Kinds = { ("hut", "Hut"), ("tower", "Tower"), ("bridge", "Bridge"), ("pyramid", "Pyramid"), ("wall", "Wall"), ("castle", "Castle"), ("bomb", "Bomb tower"), ("dominoes", "Dominoes"), ("seesaw", "Seesaw"), ("wrecker", "Wrecking ball"), ("windmill", "Windmill"), ("lift", "Lift"), ("wagon", "Wagon"), ("random", "Surprise building") };

    /// <summary>A building that stands on y = 0 around x = 0.</summary>
    public Stamp Build(string kind)
    {
        var s = new Stamp { Name = kind };
        LevelObject Put(string type, double x, double y, double angle = 0) { var o = Stamp.Make(type, x, y, angle); s.Objects.Add(o); return o; }
        void Join(LevelObject a, LevelObject b, double x, double y, int type, Action<JsonObject> more = null)
        {
            string Name(LevelObject o) => o.Name ??= "p" + (s.Objects.IndexOf(o) + 1); var j = Joint.Make(type, a, b, new Point(x, y)); j["end1"] = Name(a); j["end2"] = Name(b); j["name"] = a.Name + b.Name; more?.Invoke(j); s.Joints.Add(j);
        }
        // One floor: two posts, a plank on top and maybe someone inside. Returns the height of the next floor.
        double Floor(double x, double y, string stuff, double wide, bool high, string inside)
        {
            string post = $"BLOCK_{stuff}_{(high ? "1X8" : "1X4")}_1", plank = $"BLOCK_{stuff}_{(wide > .9 ? "1X10" : "1X8")}_1"; double h = W(post), t = H(post), w = W(plank);
            Put(post, x - w / 2 + t, y - h / 2, Math.PI / 2); Put(post, x + w / 2 - t, y - h / 2, Math.PI / 2); Put(plank, x, y - h - H(plank) / 2);
            // The pigs of Seasons differ a lot in size, and a room must not be too low for the one in it.
            if (inside != null && !Game.Now.Sides && H(inside) > h - .012) inside = Enemies.Where(e => H(e) <= h - .012).DefaultIfEmpty(Game.Now.Enemy).First();
            if (inside != null) { var i = Catalog.Blocks.GetValueOrDefault(inside); Put(inside, x, y - (i?.H ?? .35) / 2 - .005); } return y - h - H(plank);
        }
        // How far above its floor the middle of an enemy is, and the sizes that most buildings are made of.
        double Up(string enemy) => (Catalog.Blocks.GetValueOrDefault(Game.Same(enemy))?.H ?? .35) / 2 + .005; double box = H("BLOCK_ROCK_4X4_1"), small = H("BLOCK_ROCK_2X2_1"), beam10 = H("BLOCK_WOOD_1X10_1"), tnt = H("BLOCK_TNT_3X3");
        string who = One(Enemies); double up = Up(who); void Someone(double x, double y) { var e = One(Enemies); Put(e, x, y - Up(e)); }
        switch (kind)
        {
            case "hut": { double y = Floor(0, 0, "WOOD", 1, true, who); Put("BLOCK_LIGHT_TRIANGLE_E_4X4_1", 0, y - H("BLOCK_LIGHT_TRIANGLE_E_4X4_1") / 2); break; }
            case "tower": { double y = 0; for (int i = 0; i < 4; i++) y = Floor(0, y, i % 2 == 0 ? "ROCK" : "WOOD", i < 2 ? 1 : .8, i == 0, i % 2 == 0 ? One(Enemies) : null); Put(who, 0, y - up); break; }
            case "bridge":
                foreach (double x in new[] { -1.35, 1.35 }) for (int i = 0; i < 3; i++) Put("BLOCK_ROCK_4X4_1", x, -box / 2 - box * i);
                { LevelObject last = s.Objects[2]; double x = -1.1, h = H("BLOCK_WOOD_2X4_1"), deck = -3 * box + h / 2; for (int i = 0; i < 6; i++, x += .44) { var p = Put("BLOCK_WOOD_2X4_1", x, deck); Join(last, p, x - .22, deck, 3); last = p; } Join(last, s.Objects[5], 1.35 - .2, deck, 3); Put(who, 0, deck - h / 2 - up); break; }
            case "pyramid": for (int row = 0; row < 5; row++) for (int i = 0; i < 5 - row; i++) Put(row == 4 ? "BLOCK_LIGHT_4X4_1" : row % 2 == 0 ? "BLOCK_WOOD_4X4_1" : "BLOCK_ROCK_4X4_1", (i - (4 - row) / 2.0) * box, -box / 2 - row * box); Put(who, 0, -5 * box - up); break;
            case "wall": { double w = W("BLOCK_WOOD_2X4_1"), h = H("BLOCK_WOOD_2X4_1"); for (int row = 0; row < 6; row++) { double off = row % 2 == 0 ? 0 : w / 2; for (int i = 0; i < 3; i++) Put($"BLOCK_{Stuff[(row + i) % 3]}_2X4_1", (i - 1) * w + off, -h / 2 - row * h); } break; }
            case "castle":
            {
                double y = Floor(0, 0, "ROCK", 1, true, One(Enemies)); y = Floor(0, y, "WOOD", 1, true, One(Enemies)); Put("BLOCK_ROCK_TRIANGLE_E_4X4_1", 0, y - H("BLOCK_ROCK_TRIANGLE_E_4X4_1") / 2);
                foreach (int side in new[] { -1, 1 }) { double x = side * 1.15, z = 0; for (int i = 0; i < 5; i++) { Put("BLOCK_ROCK_4X4_1", x, z - box / 2); z -= box; } Put("BLOCK_ROCK_2X2_1", x - small / 2, z - small / 2); Put("BLOCK_ROCK_2X2_1", x + small / 2, z - small / 2); Someone(x, z - small); }
                break;
            }
            case "bomb": { double y = Floor(0, 0, "ROCK", .8, false, "BLOCK_TNT_3X3"); y = Floor(0, y, "WOOD", .8, false, "BLOCK_TNT_3X3"); y = Floor(0, y, "LIGHT", .8, false, "BLOCK_TNT_3X3"); Put(who, 0, y - up); break; }
            case "dominoes": for (int i = 0; i < 8; i++) Put(i % 3 == 2 ? "BLOCK_LIGHT_1X8_1" : "BLOCK_WOOD_1X8_1", (i - 4) * .45, -W("BLOCK_WOOD_1X8_1") / 2, Math.PI / 2); Put(who, 4 * .45, -up); break;
            case "seesaw": { var foot = Put("BLOCK_ROCK_TRIANGLE_E_4X4_1", 0, -H("BLOCK_ROCK_TRIANGLE_E_4X4_1") / 2); double y = -H("BLOCK_ROCK_TRIANGLE_E_4X4_1") - beam10 / 2; var plank = Put("BLOCK_WOOD_1X10_1", 0, y); Join(foot, plank, 0, y + beam10 / 2, 3); Put(who, -.4, y - beam10 / 2 - up); Put("BLOCK_ROCK_2X2_1", .4, y - beam10 / 2 - small / 2); break; }
            case "wrecker":
            {
                for (int i = 0; i < 6; i++) Put("BLOCK_ROCK_4X4_1", 0, -box / 2 - box * i); double top = -6 * box; var beam = Put("BLOCK_WOOD_1X10_1", -.3, top - beam10 / 2); var hold = Put("BLOCK_ROCK_4X4_1", 0, top - beam10 - box / 2); Join(hold, beam, 0, top - beam10, 2);
                LevelObject last = beam; double y = top; for (int i = 0; i < 4; i++) { var r = Put("ROPE_HEAVY", -.7, y + .15); Join(last, r, -.7, y, 3); last = r; y += .3; } var ball = Put("BLOCK_ROCK_ROUND_4X4_1", -.7, y + .18); Join(last, ball, -.7, y, 3); break;
            }
            case "windmill":
            {
                // Both sails turn on the post, so neither of them bumps into it.
                var post = Put("BLOCK_STATIC_2X16", 0, -.35); var a = Put("BLOCK_WOOD_1X10_1", 0, -1.1); var b = Put("BLOCK_WOOD_1X10_1", 0, -1.1, Math.PI / 2); Join(a, b, 0, -1.1, 2); Join(post, b, 0, -1.1, 3);
                Join(post, a, 0, -1.1, 3, j => { j["motor"] = true; j["motorSpeed"] = 2; j["backAndForth"] = false; j["isDrawn"] = true; }); break;
            }
            case "lift": { var foot = Put("BLOCK_STATIC_4X4", 0, -.2); var plate = Put("BLOCK_ROCK_1X10_1", 0, -.5); Join(foot, plate, 0, -.5, 4, j => { j["motor"] = true; j["motorSpeed"] = .5; j["lowerLimit"] = -1.5; j["upperLimit"] = 0; j["worldAxisX"] = 0; j["worldAxisY"] = 1; }); Put(who, 0, -.5 - .05 - up); break; }
            case "wagon": { var bed = Put("BLOCK_WOOD_1X10_1", 0, -.3); foreach (double x in new[] { -.35, .35 }) { var w = Put("BLOCK_WOOD_ROUND_2X2_1", x, -.1); Join(bed, w, x, -.1, 3); } Put("BLOCK_TNT_3X3", -.25, -.3 - beam10 / 2 - tnt / 2); Put(who, .2, -.3 - beam10 / 2 - up); break; }
            default:
            {
                int floors = random.Next(1, 5); double y = 0, wide = random.Next(2) == 0 ? 1 : .8;
                for (int i = 0; i < floors; i++) y = Floor(0, y, Stuff[random.Next(3)], wide, random.Next(2) == 0, random.Next(4) switch { 0 => null, 1 => "BLOCK_TNT_3X3", _ => One(Enemies) });
                switch (random.Next(5)) { case 0: Someone(0, y); break; case 1: Put("BLOCK_TNT_4X4", 0, y - H("BLOCK_TNT_4X4") / 2); break; case 2: var tip = $"BLOCK_{Stuff[random.Next(3)]}_TRIANGLE_E_4X4_1"; Put(tip, 0, y - H(tip) / 2); break; case 3: Put("BLOCK_ROCK_ROUND_2X2_1", 0, y - H("BLOCK_ROCK_ROUND_2X2_1") / 2); break; }
                break;
            }
        }
        return s;
    }

    /// <summary>A whole level: a few buildings, coins, sometimes a hill, and birds to match.</summary>
    public Level Level(string name, string side)
    {
        var l = new Level { Name = name, Side = side }; bool dark = side == "dark";
        Enemies = dark ? new[] { "LEVELGOAL_BIRD_SHOCKTROOPER", "LEVELGOAL_BIRD_SOLDIER_RED", "LEVELGOAL_BIRD_SOLDIER_YELLOW", "LEVELGOAL_BIRD_GUNGAN" } : new[] { "LEVELGOAL_PIG_BATTLEDROID", "LEVELGOAL_PIG_BATTLEDROID", "LEVELGOAL_PIG_TUSKENRAIDER", "LEVELGOAL_PIG_GUNRAY" };
        Enemies = Enemies.Select(Game.Same).ToArray(); if (!Game.Now.Sides) l.Theme = One(Catalog.Themes.Where(t => t is not ("theme1" or "theme22" or "theme32")).ToArray());
        else l.Theme = One("theme_naboo_surface_2", "theme_naboo_grass_field_1", "theme_tatooine_crimson_1", "theme_tatooine_crimson_2", "theme_kamino", "theme_naboo_palace", "theme_trade_federation");
        double x = 3.6 + random.NextDouble(); int buildings = random.Next(3, 6);
        for (int i = 0; i < buildings; i++)
        {
            var b = Build(One("random", "random", "random", "hut", "tower", "pyramid", "castle", "bomb", "wall", "bridge", "wrecker")); double left = b.Objects.Min(o => o.X - Math.Max(Size(o.Type).W, Size(o.Type).H) / 2), right = b.Objects.Max(o => o.X + Math.Max(Size(o.Type).W, Size(o.Type).H) / 2), y = 0;
            if (random.Next(3) == 0) { int up = random.Next(1, 3); double wide = right - left + .3; for (double at = 0; at < wide; at += .8) for (int k = 0; k < up; k++) l.Objects.Add(Stamp.Make("BLOCK_STATIC_8X8", x + at + .4, -.4 - .8 * k)); y = -.8 * up; x += .15; }
            b.PutInto(l, x - left, y); if (random.Next(2) == 0 && Game.Same("BLOCK_COIN") != "") for (int k = 0; k < 3; k++) l.Objects.Add(Stamp.Make("BLOCK_COIN", x - left + (k - 1) * .4, y - 3.4 - (k == 1 ? .2 : 0)));
            x += right - left + .35 + random.NextDouble() * .8;
        }
        static bool Goal(LevelObject o) => Catalog.Blocks.GetValueOrDefault(o.Type)?.Goal == true; if (!l.Objects.Any(Goal)) Build("tower").PutInto(l, x + .6, 0);
        int enemies = l.Objects.Count(Goal); var team = Catalog.Characters.Where(c => c.Dark == dark && c.Id != "HanSoloCarbonite").ToList(); l.Birds = Enumerable.Range(0, Math.Clamp(2 + enemies / 2, 3, 6)).Select(_ => team[random.Next(team.Count)].Id).ToList();
        l.Stars = Scores(l); return l;
    }
    static (double W, double H) Size(string t) => Catalog.Blocks.TryGetValue(t, out var b) ? (b.W, b.H) : (.4, .4);

    /// <summary>Scores for two and three stars that suit what there is to knock over.</summary>
    public static int[] Scores(Level l)
    {
        double enemies = 0, blocks = 0; foreach (var o in l.Objects) { if (o.Type.StartsWith("enemy:")) enemies++; else if (Catalog.Blocks.TryGetValue(o.Type, out var b)) { if (b.Goal) enemies++; else if (!b.Fixed && !b.Ghost && b.Material != "sensor") blocks++; } }
        double all = enemies * 5000 + blocks * 420, spare = Math.Max(0, l.Birds.Count - 1) * 10000; int Round(double v) => (int)Math.Max(1000, Math.Round(v / 1000) * 1000); return new[] { Round(all * .62 + spare * .45), Round(all * .8 + spare * .7) };
    }
}

/// <summary>What holds two objects together.</summary>
public static class Joint
{
    public static readonly (int Type, string Name, string About)[] Kinds =
    {
        (2, "Glued", "They stay together like one piece."), (3, "Hinge", "They turn around one point. It can have a motor."), (4, "Slider", "One glides along a line. With a motor it becomes a moving platform."), (1, "Spring", "They bounce at the end of a spring."), (5, "Breaks along", "When one breaks, so does the other."),
    };
    /// <summary>A joint of the given kind that holds both objects at one point of the level.</summary>
    public static JsonObject Make(int type, LevelObject a, LevelObject b, Point at)
    {
        a ??= Level.FloorObject;
        var j = new JsonObject { ["type"] = type, ["coordType"] = 2, ["breakable"] = false, ["breakForce"] = 0 };
        if (type != 5) j["collideConnected"] = false; if (type is 2 or 3) j["isDrawn"] = false;
        if (type is 3 or 4) { j["motor"] = type == 4; j["motorSpeed"] = type == 4 ? .5 : 0; j["maxTorque"] = 10000; j["limit"] = type == 4; j["lowerLimit"] = type == 4 ? -1 : 0; j["upperLimit"] = type == 4 ? 1 : 3.1415; j["backAndForth"] = true; }
        if (type == 4) { j["worldAxisX"] = 0; j["worldAxisY"] = 1; }
        if (type == 1) { j["frequency"] = 4; j["dampingRatio"] = .5; }
        if (type == 5) { j["destroyTimer"] = 0; j["oneWayDestroy"] = false; }
        if (type == 4) { Anchor(j, 1, a, new Point(b.X, b.Y)); Anchor(j, 2, b, new Point(b.X, b.Y)); } else { Anchor(j, 1, a, at); Anchor(j, 2, b, at); } return j;
    }
    /// <summary>Where end 1 or 2 is tied, in the level.</summary>
    public static Point Where(JsonObject j, int end, LevelObject o) => Painter.Place(o.X, o.Y, o.Angle).Transform(new Point(j.Num("x" + end, 0), j.Num("y" + end, 0)));
    public static void Anchor(JsonObject j, int end, LevelObject o, Point at) { var m = Painter.Place(o.X, o.Y, o.Angle); m.Invert(); var p = m.Transform(at); j["x" + end] = Math.Round(p.X, 5); j["y" + end] = Math.Round(p.Y, 5); }
}
