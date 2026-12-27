using System.Text.Json.Nodes;
using System.Windows;

namespace CrazyBirdMod.Core;

/// <summary>Something about a level its maker should know. Serious things keep it from being played properly.</summary>
public sealed record Finding(string Text, List<LevelObject> Which, bool Serious);

/// <summary>How birds fly. All of them leave the slingshot at the same speed and follow the same curve, which was measured in the running game.</summary>
public static class Flight
{
    public static double Speed => Game.Now.Speed; public static double Back => Game.Now.Back; public static double Height => Game.Now.Height; public static double Radius => Game.Now.Radius;
    /// <summary>Where a bird is some seconds after it was shot at an angle in degrees.</summary>
    public static Point At(Level l, double angle, double seconds)
    {
        double a = angle * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new(l.SlingX - Game.Now.Lean - Back * c + Speed * c * seconds, l.SlingY - Height + Back * s - Speed * s * seconds + l.Gravity * seconds * seconds / 2);
    }
    /// <summary>The flat and the steep way to hit a point, in degrees. Empty when it is too far away.</summary>
    public static List<double> Aim(Level l, double x, double y)
    {
        var found = new List<double>();
        foreach (bool high in new[] { false, true })
        {
            double a = high ? 1 : .5, v = Speed, g = l.Gravity; bool ok = true;
            for (int i = 0; i < 12; i++)
            {
                double dx = x - (l.SlingX - Game.Now.Lean - Back * Math.Cos(a)), up = l.SlingY - Height + Back * Math.Sin(a) - y; if (Math.Abs(g) < .02) { a = Math.Atan2(up, dx); if (high) ok = false; continue; }
                double root = Math.Pow(v, 4) - g * (g * dx * dx + 2 * up * v * v); if (root < 0) { ok = false; break; } a = Math.Atan2(v * v + (high ? 1 : -1) * Math.Sqrt(root), g * dx); if (a > Math.PI) a -= 2 * Math.PI;
            }
            if (ok) found.Add(a * 180 / Math.PI);
        }
        return found;
    }
    /// <summary>The first thing a bird touches when it is shot at this angle, and after how many seconds.</summary>
    public static (LevelObject Object, double Seconds) Hits(Level l, Func<LevelObject, Look> look, double angle)
    {
        var solid = new List<(LevelObject O, Point[] P, Rect B)>(); foreach (var o in l.Objects) if (look(o) is { Area: false, Veil: false, Info: { Ghost: false } } k && k.Info.Material is not ("sensor" or "missing" or "plant")) { var p = Shapes.Outline(k, o.X, o.Y, o.Angle); var b = Shapes.Bounds(p); b.Inflate(Radius, Radius); solid.Add((o, p, b)); }
        for (double t = .02; t < 12; t += .02)
        {
            var p = At(l, angle, t); if (l.Ground && p.Y > -Radius && t > .3 || p.Y > 20 || Math.Abs(p.X - l.SlingX) > 60) return (null, t);
            foreach (var (o, shape, b) in solid) if (b.Contains(p) && (Shapes.Contains(shape, p) || Shapes.EdgeDistance(shape, p) < Radius)) return (o, t);
        }
        return (null, 12);
    }
    /// <summary>The largest x where a bird can come down on the floor.</summary>
    public static double Furthest(Level l) => l.Gravity <= .02 ? double.PositiveInfinity : Enumerable.Range(20, 45).Max(a => { double t = 0; while (t < 20 && At(l, a, t).Y < 0) t += .01; return At(l, a, t).X; });
    public static bool Reaches(Level l, double x, double y) => l.Gravity <= .02 || Aim(l, x, y).Count > 0 || Aim(l, x + (x > l.SlingX ? -.25 : .25), y + .25).Count > 0;
}

/// <summary>Looks for mistakes in a level: nothing to shoot at, things inside each other, things that hang in the air.</summary>
public static class LevelCheck
{
    public static List<Finding> Run(Level l, Func<LevelObject, Look> look)
    {
        var found = new List<Finding>(); var all = l.Objects.Select(o => (O: o, L: look(o))).ToList(); string S(int n, string one, string many) => n == 1 ? one : $"{n} {many}";
        var missing = all.Where(x => x.L == null || x.L.Info.Material == "missing" || Catalog.Broken.Contains(x.O.Type)).Select(x => x.O).ToList();
        if (missing.Count > 0) found.Add(new(S(missing.Count, "1 thing doesn't exist any more", "things don't exist any more"), missing, true));
        if (l.Birds.Count == 0) found.Add(new("There are no birds to shoot", new(), true));
        if (!all.Any(x => x.L?.Info.Goal == true)) found.Add(new("It needs an enemy", new(), true));

        var alone = all.Where(x => x.L?.Info.Material == "portal").GroupBy(x => x.O.Type).Where(g => g.Count() == 1).Select(g => g.First().O).ToList();
        if (alone.Count > 0) found.Add(new(S(alone.Count, "1 portal leads nowhere. It needs a second one of the same colour", "portals lead nowhere. Each needs a second one of the same colour"), alone, false));

        // Everything that can bump into something, and which of it is tied together.
        var solid = all.Where(x => x.L != null && !x.L.Area && !x.L.Veil && !x.L.Info.Ghost && x.L.Info.Material is not ("sensor" or "missing")).Select(x => { var p = Shapes.Outline(x.L, x.O.X, x.O.Y, x.O.Angle); return (x.O, x.L, P: p, B: Shapes.Bounds(p)); }).OrderBy(x => x.B.X).ToList();
        var named = l.Named(); var root = new Dictionary<LevelObject, LevelObject>(); LevelObject Root(LevelObject o) { while (root.TryGetValue(o, out var up)) o = up; return o; }
        foreach (var j in l.Joints.OfType<JsonObject>()) if (named.TryGetValue(j.Text("end1", ""), out var a) && named.TryGetValue(j.Text("end2", ""), out var b) && j.Num("type", 0) != 5 && Root(a) != Root(b)) root[Root(a)] = Root(b);

        var inside = new HashSet<LevelObject>();
        static double Thin(Look k) => k.Round ? k.Radius * 2 : Math.Min(k.Outline.Max(p => p.X) - k.Outline.Min(p => p.X), k.Outline.Max(p => p.Y) - k.Outline.Min(p => p.Y));
        for (int i = 0; i < solid.Count; i++)
            for (int k = i + 1; k < solid.Count && solid[k].B.X < solid[i].B.Right; k++)
            {
                var (x, y) = (solid[i], solid[k]); if (x.L.Info.Fixed && y.L.Info.Fixed || !x.B.IntersectsWith(y.B) || Root(x.O) == Root(y.O)) continue;
                // The game pushes things apart gently when they only overlap a little. Its own levels do that all the time.
                if (x.L.Info.Material == "plant" || y.L.Info.Material == "plant") continue;
                if (Shapes.Overlap(x.P, y.P) > .7 * Math.Min(Thin(x.L), Thin(y.L))) { inside.Add(x.L.Info.Fixed ? y.O : x.O); inside.Add(y.L.Info.Fixed ? x.O : y.O); }
            }
        if (inside.Count > 0) found.Add(new(S(inside.Count, "1 thing is stuck inside another", "things are inside each other"), l.Objects.Where(inside.Contains).ToList(), false));

        if (l.Ground && l.Theme.StartsWith("theme_space")) found.Add(new("Space has no ground to see, so things seem to stand on nothing. Switch the solid floor off", new(), false));
        var under = solid.Where(x => l.Ground && !x.L.Info.Fixed && x.B.Bottom > .06 && x.B.Y < 5 && !inside.Contains(x.O)).Select(x => x.O).ToList(); if (under.Count > 0) found.Add(new(S(under.Count, "1 thing is under the ground", "things are under the ground"), under, false));

        if (l.Gravity <= 0 || all.Any(x => x.L is { Info.Material: "sensor", Info.Extras: { } e } && e["gravitationMaxForce"] != null)) return found; // things may well float in there
        var falling = new List<LevelObject>(); var lost = new List<LevelObject>();
        foreach (var part in solid.GroupBy(x => Root(x.O)))
        {
            if (part.Key == Level.FloorObject || named.ContainsKey("ground") && Root(Level.FloorObject) == part.Key || part.Any(x => x.L.Info.Fixed)) continue; double fall = l.Ground ? part.Min(x => Math.Max(0, -x.B.Bottom)) : double.PositiveInfinity;
            foreach (var x in part) { if (fall < .04) break; foreach (var y in solid) if (y.B.X < x.B.Right && y.B.Right > x.B.X && y.B.Bottom > x.B.Y && Root(y.O) != part.Key) fall = Math.Min(fall, Shapes.Overlap(x.P, y.P) > 0 ? 0 : Shapes.Gap(x.P, y.P)); }
            if (fall >= .04) (double.IsInfinity(fall) ? lost : falling).AddRange(part.Select(x => x.O));
        }
        if (lost.Count > 0) found.Add(new(S(lost.Count, "1 thing has nothing below it and falls out of the level", "things have nothing below them and fall out of the level"), lost, false));
        if (falling.Count > 0) found.Add(new(S(falling.Count, "1 thing will fall at the start", "things will fall at the start"), falling, false));
        return found;
    }
}
