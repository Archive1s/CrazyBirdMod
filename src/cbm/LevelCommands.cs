using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using CrazyBirdMod.Core;
using Out = System.Console;
using static CrazyBirdMod.Commands.Shared;

namespace CrazyBirdMod.Commands;

/// <summary>A level someone named on the command line: a text file, a level of a mod, or one of the game's own.</summary>
sealed class Chosen
{
    public Level Level; public Mod Mod; public string File, Label; public LevelText Text; public Painter Painter; public string TextSource;
    public string Line(LevelObject o) => Text?.LineOf(o) is > 0 and var n ? $"line {n}: " : "";
    /// <summary>What a piece is called in messages: "wood 1x10 at 5.2 1.4".</summary>
    public string Describe(LevelObject o)
    {
        var k = Painter.GetLook(o); double up = k == null ? -o.Y : -Shapes.Bounds(Shapes.Outline(k, 0, o.Y, o.Angle)).Bottom; var name = o.Type.Contains(':') ? Title(o.Type) : Names.Of(o.Type).ToLowerInvariant(); return $"{Line(o)}{name} at {N(o.X)} {N(up)}";
    }
    string Title(string id) { var p = id[(id.IndexOf(':') + 1)..].Split('/'); return Catalog.Pretty(p[^1]).ToLowerInvariant(); }
}

static class LevelCommands
{
    public static readonly Command[] All =
    {
        new("Levels", "make", "<mod> <text file>", "Makes a level from text and puts it into a mod", "as= picture= replace force", Make, """
            The text file explains the level line by line. "cbm guide level" shows how. Use - instead of a file to type or pipe the text in.
              --as <name>        file name of the level in the mod (normally made from its name)
              --picture <file>   also draws the level into a .png
              --force            saves the level even when some lines couldn't be understood
              --replace          replaces a level that was changed in the editor since
            """),
        new("Levels", "check", "<level>", "Looks for mistakes without saving anything", "mod=", Check, Which),
        new("Levels", "picture", "<level> <file.png>", "Draws a level", "mod= size= view= shots= grid pieces", Picture, Which + """

              --shots "35 60"        also draws how birds fly at these angles, up to the first thing they hit
              --size 1280x720        how large the picture is
              --view "3 9 0 4"       only shows x from 3 to 9 and heights from 0 to 4
              --view start           shows what the player sees first
              --grid                 adds lines and numbers, to see where things are
              --pieces               only the pieces, without the scenery
            """),
        new("Levels", "aim", "<level> [x height]", "Says at which angles each enemy can be hit, or a point", "mod=", Aim, Which + "\nEvery bird flies the same curve from the slingshot, so the angles are exact up to the first thing it hits."),
        new("Levels", "text", "<level>", "Shows any level as text, to learn from it or change it", "mod= out=", Text, Which + "\n  --out <file>       writes the text into a file instead"),
        new("Levels", "surprise", "[file]", "Makes up a level and shows it as text", "seed= side= name=", Surprise, "Every --seed gives another level. --side is light or dark."),
    };
    public const string Which = """
        A level can be a text file, <mod>/<level> for a level in a mod, - for text that is piped in, or one of the game's own ("cbm list levels").
          --mod <mod>        lets a text file use the enemies, blocks and birds of this mod
        """;

    public static Chosen Open(string name, string mod = null)
    {
        var self = mod == null ? null : Mod(mod); bool file = name == "-" || File.Exists(name);
        if (file && Path.GetExtension(name).ToLowerInvariant() == ".json") { var c = new Chosen { Level = Level.Load(name), Mod = self, File = name, Label = Path.GetFileNameWithoutExtension(name), Painter = Painter(self) }; return c; }
        if (file)
        {
            var text = ReadText(name); var p = Painter(self); var t = LevelText.Read(text, Finder(self), p); return new Chosen { Level = t.Level, Text = t, TextSource = text, Mod = self, File = name, Label = t.Level.Name, Painter = p };
        }
        int at = name.IndexOf('/'); if (at < 0) at = name.IndexOf('\\');
        if (at > 0 && Mods.FirstOrDefault(m => m.Id.Equals(name[..at], StringComparison.OrdinalIgnoreCase) || m.Name.Equals(name[..at], StringComparison.OrdinalIgnoreCase)) is { } owner)
        {
            var f = Item(owner, "levels", name[(at + 1)..], "level"); var p = Painter(owner); var c = new Chosen { Level = Level.Load(f), Mod = owner, File = f, Label = $"{owner.Id}/{Path.GetFileNameWithoutExtension(f)}", Painter = p };
            // The text next to it is still right when the level wasn't changed by hand since.
            var source = Path.ChangeExtension(f, ".txt"); if (Fresh(f)) { c.TextSource = File.ReadAllText(source); var t = LevelText.Read(c.TextSource, Finder(owner), p); if (t.Problems.Count == 0 && t.Level.Objects.Count == c.Level.Objects.Count) { c.Text = t; c.Level = t.Level; } } return c;
        }
        if (Original(name) is { } id) return new Chosen { Level = Originals.Read(GameDir, id), Label = Path.GetFileName(id), Painter = Painter(self), Mod = self };
        if (at > 0) throw new ModException($"There is no file {name} here, and no mod called {name[..at]}.{(Mods.Count > 0 ? " Your mods: " + string.Join(", ", Mods.Select(m => m.Id)) + "." : "")}"); throw new ModException($"There is no level or file called {name}. Write <mod>/<level>, the name of a text file, or one of the game's levels.");
    }
    static string Original(string name)
    {
        var all = Originals.All.ToList(); var m = System.Text.RegularExpressions.Regex.Match(name, @"^([1-4b])\s*([ld])\s*[- ]\s*(\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) { var key = $"chapter_{(m.Groups[1].Value.ToLowerInvariant() == "b" ? "bonus" : m.Groups[1].Value)}_{(m.Groups[2].Value.ToLowerInvariant() == "l" ? "light" : "dark")}/"; return all.Where(l => l.Id.StartsWith(key)).ElementAtOrDefault(int.Parse(m.Groups[3].Value) - 1).Id; }
        return all.FirstOrDefault(l => Path.GetFileName(l.Id).Equals(Path.GetFileName(name), StringComparison.OrdinalIgnoreCase)).Id ?? all.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || $"{l.Chapter} {l.Name}".Equals(name, StringComparison.OrdinalIgnoreCase) || Short(l.Chapter, l.Name).Equals(name, StringComparison.OrdinalIgnoreCase)).Id;
    }
    /// <summary>Halloween 1-3 instead of Halloween Level 1-3.</summary>
    public static string Short(string chapter, string name) => $"{chapter} {(name.StartsWith("Level ") ? name[6..] : name)}";
    const string MadeFrom = "madeFromText";
    /// <summary>True when the level is still exactly what its text made of it.</summary>
    static bool Fresh(string file) { var source = Path.ChangeExtension(file, ".txt"); return File.Exists(source) && Json.ReadObject(file).Text(MadeFrom) == Seal(file); }
    static string Seal(string file) { var o = Json.ReadObject(file); o.Remove(MadeFrom); return Hash(o.ToJsonString() + File.ReadAllText(Path.ChangeExtension(file, ".txt"))); }
    static string Hash(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];

    // ---- what is there ----------------------------------------------------------------------------

    static JsonObject Facts(Chosen c, List<Finding> found)
    {
        var l = c.Level; int enemies = l.Objects.Count(o => c.Painter.GetLook(o)?.Info.Goal == true);
        return new JsonObject
        {
            ["name"] = l.Name, ["side"] = l.Side, ["scenery"] = l.Theme, ["pieces"] = l.Objects.Count, ["enemies"] = enemies, ["birds"] = l.Birds.Count, ["joints"] = l.Joints.Count, ["stars"] = new JsonArray(l.Stars.Select(s => (JsonNode)s).ToArray()),
            ["problems"] = new JsonArray((c.Text?.Problems ?? []).Select(p => (JsonNode)new JsonObject { ["line"] = p.Line, ["text"] = p.Text }).ToArray()),
            ["findings"] = new JsonArray(found.Select(f => (JsonNode)new JsonObject { ["text"] = f.Text, ["serious"] = f.Serious, ["pieces"] = new JsonArray(f.Which.Take(20).Select(o => (JsonNode)c.Describe(o)).ToArray()) }).ToArray()),
            ["outOfDirectReach"] = new JsonArray(Far(c).Select(o => (JsonNode)c.Describe(o)).ToArray()), ["birdsLandAtMostAtX"] = l.Gravity > .02 ? Math.Round(Flight.Furthest(l), 2) : null,
        };
    }
    static string Summary(Level l, int enemies) => $"{Count(l.Objects.Count, "piece", "pieces")}, {Count(enemies, "enemy", "enemies")}, {Count(l.Birds.Count, "bird", "birds")}{(l.Joints.Count > 0 ? $", {Count(l.Joints.Count, "joint", "joints")}" : "")}. Stars at {l.Stars[0]:#,0} and {l.Stars[1]:#,0} points.";
    static void Say(Chosen c, List<Finding> found)
    {
        foreach (var f in found) { Out.WriteLine($"{(f.Serious ? "Problem" : "Worth a look")}: {f.Text}."); foreach (var o in f.Which.Take(8)) Out.WriteLine("  " + c.Describe(o)); if (f.Which.Count > 8) Out.WriteLine($"  and {f.Which.Count - 8} more"); }
        if (Far(c) is { Count: > 0 } far) { Out.WriteLine($"Good to know: {(far.Count == 1 ? "1 enemy is" : $"{far.Count} enemies are")} too far away for a direct hit. Birds land at x {N(Flight.Furthest(c.Level))} at most."); foreach (var o in far.Take(6)) Out.WriteLine("  " + c.Describe(o)); }
    }
    /// <summary>Enemies no bird can fly to directly. That may be meant, so it is only a hint.</summary>
    static List<LevelObject> Far(Chosen c) => c.Level.Objects.Where(o => c.Painter.GetLook(o)?.Info.Goal == true && !Flight.Reaches(c.Level, o.X, o.Y)).ToList();
    static void Mistakes(Chosen c) { foreach (var p in c.Text?.Problems ?? []) Out.Error.WriteLine(p); }

    static int Check(Args a)
    {
        var c = Open(a.Next("the level"), a["mod"]); a.Done(); var found = LevelCheck.Run(c.Level, o => c.Painter.GetLook(o)); var facts = Facts(c, found); bool ok = !(c.Text?.Problems.Count > 0) && !found.Any(f => f.Serious);
        if (a.Json) { facts["ok"] = ok; Program.Print(facts); return ok ? 0 : 1; }
        Mistakes(c); Out.WriteLine($"{c.Level.Name}: {Summary(c.Level, (int)facts.Num("enemies", 0))}"); Say(c, found); if (ok && found.Count == 0) Out.WriteLine("Nothing wrong found."); return ok ? 0 : 1;
    }

    static int Make(Args a)
    {
        var mod = Mod(a.Next("the mod")); var name = a.Next("the text file"); a.Done(); if (name != "-" && Path.GetExtension(name).ToLowerInvariant() == ".json") throw new UsageException("This makes levels from text. A finished level (.json) can simply be copied into the mod's levels folder.");
        var c = Open(name, mod.Id); var found = LevelCheck.Run(c.Level, o => c.Painter.GetLook(o)); var facts = Facts(c, found); bool ok = c.Text.Problems.Count == 0 || a.Has("force");
        if (!ok) { if (a.Json) { facts["ok"] = false; Program.Print(facts); } else { Mistakes(c); Out.Error.WriteLine($"Nothing was saved. {(c.Text.Problems.Count == 1 ? "This line needs" : "These lines need")} another look."); } return 1; }
        var id = ModStore.Slug(a["as"] ?? c.Level.Name); var file = Path.Combine(mod.Dir, "levels", id + ".json"); bool there = File.Exists(file);
        if (there && !Fresh(file) && !a.Has("replace")) throw new ModException($"{mod.Name} already has a level {id} that was made or changed in the editor. Add --replace to write over it, or --as with another name.");
        Directory.CreateDirectory(Path.GetDirectoryName(file)); var o = c.Level.ToJson(); Json.Write(file, o); File.WriteAllText(Path.ChangeExtension(file, ".txt"), c.TextSource.Replace("\r", "").TrimEnd() + "\n"); o[MadeFrom] = Seal(file); Json.Write(file, o);
        string picture = a["picture"]; if (picture != null) Draw(c, picture, 1280, 720, null, false, false);
        if (a.Json) { facts["ok"] = true; facts["level"] = $"{mod.Id}/{id}"; facts["file"] = file; if (picture != null) facts["picture"] = Path.GetFullPath(picture); Program.Print(facts); return 0; }
        Mistakes(c); Out.WriteLine($"{(there ? "Updated" : "Made")} {mod.Id}/{id}: {Summary(c.Level, (int)facts.Num("enemies", 0))}"); Say(c, found); if (picture != null) Out.WriteLine($"Picture: {Path.GetFullPath(picture)}"); return 0;
    }

    /// <summary>Writes new scores for two and three stars into the text and the level it belongs to.</summary>
    public static string SetStars(Chosen c, int[] stars)
    {
        var line = $"stars: {stars[0]} {stars[1]}"; string New(string text) { var r = new System.Text.RegularExpressions.Regex(@"(?im)^[ \t]*stars[ \t]*:.*$"); if (r.IsMatch(text)) return r.Replace(text, line, 1); var name = System.Text.RegularExpressions.Regex.Match(text, @"(?im)^[ \t]*name[ \t]*:.*$"); return name.Success ? text.Insert(name.Index + name.Length, "\n" + line) : line + "\n" + text; }
        if (c.File == null || c.File == "-") return $"There is no file to write the stars into. Add this line yourself: {line}";
        if (Path.GetExtension(c.File).ToLowerInvariant() != ".json") { File.WriteAllText(c.File, New(c.TextSource)); return $"The stars are now at {stars[0]:#,0} and {stars[1]:#,0} points, in {Path.GetFileName(c.File)}."; }
        bool fresh = c.Mod != null && Fresh(c.File); var source = Path.ChangeExtension(c.File, ".txt"); if (fresh) File.WriteAllText(source, New(File.ReadAllText(source))); var o = Json.ReadObject(c.File); o["stars"] = new JsonArray(stars[0], stars[1]); Json.Write(c.File, o); if (fresh) { o[MadeFrom] = Seal(c.File); Json.Write(c.File, o); } return $"The stars are now at {stars[0]:#,0} and {stars[1]:#,0} points.";
    }

    static int Text(Args a)
    {
        var c = Open(a.Next("the level"), a["mod"]); a.Done(); var text = c.TextSource != null && (c.Text != null || c.File == "-") ? c.TextSource : LevelText.Write(c.Level, Finder(c.Mod), c.Painter);
        if (a["out"] is { } f) { File.WriteAllText(f, text); if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["file"] = Path.GetFullPath(f) }); else Out.WriteLine($"Written to {Path.GetFullPath(f)}"); } else if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["text"] = text }); else Out.Write(text); return 0;
    }

    static int Surprise(Args a)
    {
        int seed = a["seed"] != null ? (int)a.Number("seed", 0) : Random.Shared.Next(1, 100000); var side = a["side"] ?? (seed % 2 == 0 || !Game.Now.Sides ? "light" : "dark"); if (side is not ("light" or "dark")) throw new UsageException("--side is light or dark.");
        var l = new Architect(new Random(seed)).Level(a["name"] ?? $"Surprise {seed}", side); var text = $"# Made up by CrazyBirdMod with --seed {seed}\n" + LevelText.Write(l, Finder(null), Painter(null)); var f = a.Maybe(); a.Done();
        if (f != null) { File.WriteAllText(f, text); Out.WriteLine($"Written to {Path.GetFullPath(f)}"); } else Out.Write(text); return 0;
    }

    static int Aim(Args a)
    {
        var c = Open(a.Next("the level"), a["mod"]); var l = c.Level; var all = new JsonArray(); var looks = new Dictionary<LevelObject, Look>(); Look Look(LevelObject o) => looks.TryGetValue(o, out var k) ? k : looks[o] = c.Painter.GetLook(o);
        void One(string what, double x, double y, LevelObject goal)
        {
            var ways = Flight.Aim(l, x, y).Distinct().Select(g => { var (hit, t) = Flight.Hits(l, Look, g); var p = Flight.At(l, g, t); return (Angle: g, Hit: hit, Free: goal != null ? hit == goal : hit == null || (p - new Point(x, y)).Length < .4); }).ToList();
            if (a.Json) { all.Add(new JsonObject { ["target"] = what, ["ways"] = new JsonArray(ways.Select(w => (JsonNode)new JsonObject { ["angle"] = Math.Round(w.Angle, 1), ["free"] = w.Free, ["hitsFirst"] = w.Hit == null ? null : c.Describe(w.Hit) }).ToArray()) }); return; }
            Out.WriteLine($"{what}: {(ways.Count == 0 ? "too far away" : string.Join(", or ", ways.Select(w => $"{w.Angle:0.0} degrees{(w.Free ? "" : w.Hit == null ? " (falls short)" : $" (hits {c.Describe(w.Hit)} first)")}")))}");
        }
        if (a.Maybe() is { } sx) { if (!double.TryParse(sx, out var x) || !double.TryParse(a.Next("the height"), out var h)) throw new UsageException("Write the point as two numbers, x and height."); a.Done(); One($"{N(x)} {N(h)}", x, -h, null); }
        else foreach (var o in l.Objects.Where(o => Look(o)?.Info.Goal == true).OrderBy(o => o.X)) One(c.Describe(o), o.X, o.Y, o);
        if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["targets"] = all }); return 0;
    }

    // ---- pictures ---------------------------------------------------------------------------------

    static int Picture(Args a)
    {
        var c = Open(a.Next("the level"), a["mod"]); var file = a.Next("the picture file"); a.Done(); int w = 1280, h = 720; Rect? view = null;
        if (a["size"] is { } s) { var p = s.ToLowerInvariant().Split('x'); if (p.Length != 2 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h) || w is < 64 or > 8000 || h is < 64 or > 8000) throw new UsageException("Write the size like 1280x720."); }
        if (a["view"] == "start") view = c.Painter.StartView(c.Level);
        else if (a["view"] is { } v)
        {
            var n = v.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, out var d) ? d : double.NaN).ToArray(); if (n.Length != 4 || n.Any(double.IsNaN) || n[1] <= n[0] || n[3] <= n[2]) throw new UsageException("Write the view as x from, x to, height from, height to: --view \"3 9 0 4\"."); view = new Rect(n[0], -n[3], n[1] - n[0], n[3] - n[2]);
        }
        var shots = (a["shots"] ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, out var d) ? d : throw new UsageException("Write the angles as numbers: --shots \"35 60\"")).ToList();
        Mistakes(c); var seen = Draw(c, file, w, h, view, a.Has("grid"), a.Has("pieces"), shots); var about = $"x from {N(seen.Left)} to {N(seen.Right)}, heights from {N(-seen.Bottom)} to {N(-seen.Top)}";
        if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["file"] = Path.GetFullPath(file), ["left"] = seen.Left, ["right"] = seen.Right, ["bottom"] = -seen.Bottom, ["top"] = -seen.Top, ["pixelsPerUnit"] = Math.Round(w / seen.Width, 2) }); else Out.WriteLine($"{Path.GetFullPath(file)}\nIt shows {about}. One unit is {N(w / seen.Width)} pixels."); return 0;
    }
    /// <summary>Draws the level and says which part of it the picture shows.</summary>
    static Rect Draw(Chosen c, string file, int w, int h, Rect? at, bool grid, bool pieces, List<double> shots = null)
    {
        if (Path.GetExtension(file).ToLowerInvariant() != ".png") throw new UsageException("The picture must be a .png file."); if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } d) Directory.CreateDirectory(d);
        var view = at ?? c.Painter.View(c.Level); double k = Math.Min(w / view.Width, h / view.Height); if (at == null) k = h / view.Height; view = new Rect(view.X + view.Width / 2 - w / k / 2, view.Y + view.Height / 2 - h / k / 2, w / k, h / k); Imaging.SavePng(c.Painter.Picture(c.Level, w, h, view, grid, pieces, shots, true), file); return view;
    }
}
