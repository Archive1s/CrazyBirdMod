using System.Windows;

namespace CrazyBirdMod.Core;

/// <summary>Outlines of the things in a level, for clicking, snapping, dropping and finding what overlaps. Every shape in the game is convex.</summary>
public static class Shapes
{
    /// <summary>The corners of an object where it stands. Circles become 24 corners.</summary>
    public static Point[] Outline(Look l, double x, double y, double angle)
    {
        Point[] p;
        if (l.Round) { p = new Point[24]; for (int i = 0; i < 24; i++) p[i] = new(x + l.Radius * Math.Cos(i * Math.PI / 12), y + l.Radius * Math.Sin(i * Math.PI / 12)); return p; }
        var b = l.Box; p = l.Outline ?? new[] { b.TopLeft, b.TopRight, b.BottomRight, b.BottomLeft }; double c = Math.Cos(angle), s = Math.Sin(angle);
        return p.Select(q => new Point(x + q.X * c - q.Y * s, y + q.X * s + q.Y * c)).ToArray();
    }
    /// <summary>The part of a shape above a level line. Empty when all of it is below.</summary>
    public static Point[] Above(Point[] p, double y)
    {
        if (p.All(q => q.Y <= y + 1e-9)) return p; var r = new List<Point>();
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            bool a = p[j].Y <= y, b = p[i].Y <= y; if (a != b) r.Add(p[j] + (p[i] - p[j]) * ((y - p[j].Y) / (p[i].Y - p[j].Y))); if (b) r.Add(p[i]);
        }
        return r.ToArray();
    }
    public static Rect Bounds(IEnumerable<Point> p) { var r = Rect.Empty; foreach (var q in p) r.Union(q); return r; }

    public static bool Contains(Point[] p, Point q)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++) if (p[i].Y > q.Y != p[j].Y > q.Y && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }
    /// <summary>How far a point is from the edge of a shape.</summary>
    public static double EdgeDistance(Point[] p, Point q)
    {
        double best = double.MaxValue;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            var d = p[i] - p[j]; double t = d.LengthSquared < 1e-12 ? 0 : Math.Clamp((q - p[j]) * d / d.LengthSquared, 0, 1); best = Math.Min(best, (q - (p[j] + d * t)).Length);
        }
        return best;
    }
    /// <summary>How deep two shapes are inside each other, 0 when they don't touch.</summary>
    public static double Overlap(Point[] a, Point[] b)
    {
        double least = double.MaxValue;
        foreach (var s in new[] { a, b })
            for (int i = 0, j = s.Length - 1; i < s.Length; j = i++)
            {
                var n = new Vector(s[i].Y - s[j].Y, s[j].X - s[i].X); if (n.LengthSquared < 1e-12) continue; n.Normalize();
                double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
                foreach (var p in a) { double v = p.X * n.X + p.Y * n.Y; a0 = Math.Min(a0, v); a1 = Math.Max(a1, v); }
                foreach (var p in b) { double v = p.X * n.X + p.Y * n.Y; b0 = Math.Min(b0, v); b1 = Math.Max(b1, v); }
                double d = Math.Min(a1 - b0, b1 - a0); if (d <= 0) return 0; least = Math.Min(least, d);
            }
        return least == double.MaxValue ? 0 : least;
    }
    /// <summary>Where two shapes are closest, and how far apart they are there.</summary>
    public static (double Distance, Point At) Touch(Point[] a, Point[] b)
    {
        var near = new List<(double D, Point P)>();
        void Side(Point[] from, Point[] to)
        {
            foreach (var p in from)
                for (int i = 0, j = to.Length - 1; i < to.Length; j = i++)
                {
                    var d = to[i] - to[j]; double t = d.LengthSquared < 1e-12 ? 0 : Math.Clamp((p - to[j]) * d / d.LengthSquared, 0, 1); var q = to[j] + d * t; near.Add(((p - q).Length, p + (q - p) / 2));
                }
        }
        Side(a, b); Side(b, a); double best = near.Min(n => n.D); var all = near.Where(n => n.D < best + .012).ToList(); // two sides that lie on each other touch in more than one place
        return (Overlap(a, b) > 0 ? 0 : best, new Point(all.Average(n => n.P.X), all.Average(n => n.P.Y)));
    }
    /// <summary>How far a can fall before it lands on b. Infinity when it falls past.</summary>
    public static double Gap(Point[] a, Point[] b)
    {
        double best = double.PositiveInfinity;
        // Straight down from the corners of a onto the edges of b, and straight up from the corners of b.
        static void Rays(Point[] from, Point[] to, double way, ref double best)
        {
            foreach (var p in from)
                for (int i = 0, j = to.Length - 1; i < to.Length; j = i++)
                {
                    double x0 = Math.Min(to[i].X, to[j].X), x1 = Math.Max(to[i].X, to[j].X); if (p.X <= x0 + 1e-6 || p.X >= x1 - 1e-6) continue;
                    double y = to[j].Y + (to[i].Y - to[j].Y) * (p.X - to[j].X) / (to[i].X - to[j].X), d = (y - p.Y) * way; if (d > -.02 && d < best) best = Math.Max(0, d);
                }
        }
        Rays(a, b, 1, ref best); Rays(b, a, -1, ref best);
        // Shapes that are exactly as wide have no corner between the other's ends.
        var ra = Bounds(a); var rb = Bounds(b); if (Math.Abs(ra.X - rb.X) < 1e-4 && Math.Abs(ra.Width - rb.Width) < 1e-4 && rb.Y - ra.Bottom > -.02) best = Math.Min(best, Math.Max(0, rb.Y - ra.Bottom)); return best;
    }
}
