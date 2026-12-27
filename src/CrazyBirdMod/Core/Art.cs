using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

/// <summary>Gets pictures ready for a mod: trims, cuts out and recolours them.</summary>
public static class Art
{
    /// <summary>The pictures one bird, enemy or block can have, and which kinds use them.</summary>
    public static readonly (string Id, string Name, string Kinds)[] States =
    {
        ("normal", "Normal", "birds enemies blocks"), ("flying", "Flying", "birds"), ("action", "Power", "birds"), ("damaged", "Hurt", "birds enemies blocks"), ("blink", "Blinking", "birds enemies"), ("button", "Button", "birds"), ("portrait", "Portrait", "birds"),
    };

    /// <summary>The ones the current game has a use for. Seasons, for example, has no buttons or portraits of birds.</summary>
    public static IEnumerable<(string Id, string Name, string Kinds)> For(string kind) => States.Where(s => s.Kinds.Contains(kind) && (s.Id switch { "button" => Catalog.Characters.Any(c => c.Button != null), "portrait" => Catalog.Characters.Any(c => c.Portrait != null), _ => true }));

    /// <summary>Saves any picture as a .png the builder can use. trim removes empty edges, so the drawing fills the body.</summary>
    public static void Save(string from, string to, bool trim)
    {
        var b = Imaging.TryLoad(from) ?? throw new ModException($"{Path.GetFileName(from)} isn't a picture that can be read.");
        if (b.PixelWidth > 4000 || b.PixelHeight > 4000) b = Imaging.Fit(b, 2000, 2000, false);
        Directory.CreateDirectory(Path.GetDirectoryName(to)); Imaging.SavePng(trim ? Trim(b) : b, to);
    }
    static byte[] Pixels(BitmapSource b, out int w, out int h)
    {
        var s = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); w = s.PixelWidth; h = s.PixelHeight; var px = new byte[w * h * 4]; s.CopyPixels(px, w * 4, 0); return px;
    }
    static BitmapSource Trim(BitmapSource b)
    {
        var px = Pixels(b, out int w, out int h); int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 8) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        return x1 < x0 || x0 == 0 && y0 == 0 && x1 == w - 1 && y1 == h - 1 ? b : new CroppedBitmap(b, new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
    }
    /// <summary>Makes everything transparent that has the colour of the edges and touches them.</summary>
    public static BitmapSource CutOut(BitmapSource b)
    {
        var px = Pixels(b, out int w, out int h); var seen = new bool[w * h]; var todo = new Queue<int>();
        var edge = new List<int>(); for (int x = 0; x < w; x++) { edge.Add(x); edge.Add((h - 1) * w + x); } for (int y = 0; y < h; y++) { edge.Add(y * w); edge.Add(y * w + w - 1); }
        // The most common edge colour is the background.
        var back = edge.Where(i => px[i * 4 + 3] > 200).GroupBy(i => (px[i * 4] >> 4) << 8 | (px[i * 4 + 1] >> 4) << 4 | px[i * 4 + 2] >> 4).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (back == null) throw new ModException("This picture already has a see-through background.");
        double r = back.Average(i => px[i * 4 + 2]), g = back.Average(i => px[i * 4 + 1]), bl = back.Average(i => px[i * 4]);
        double Far(int i) => Math.Sqrt(Math.Pow(px[i * 4 + 2] - r, 2) + Math.Pow(px[i * 4 + 1] - g, 2) + Math.Pow(px[i * 4] - bl, 2));
        void Visit(int i) { if (!seen[i] && (px[i * 4 + 3] < 9 || Far(i) < 42)) { seen[i] = true; todo.Enqueue(i); } }
        foreach (var i in edge) Visit(i);
        while (todo.TryDequeue(out var i)) { int x = i % w; if (x > 0) Visit(i - 1); if (x < w - 1) Visit(i + 1); if (i >= w) Visit(i - w); if (i < (h - 1) * w) Visit(i + w); }
        for (int i = 0; i < w * h; i++)
        {
            if (seen[i]) { px[i * 4 + 3] = 0; continue; }
            // Half-mixed pixels along the outline fade out instead of leaving a fringe.
            bool next = i % w > 0 && seen[i - 1] || i % w < w - 1 && seen[i + 1] || i >= w && seen[i - w] || i < (h - 1) * w && seen[i + w];
            if (next) px[i * 4 + 3] = (byte)(px[i * 4 + 3] * Math.Clamp((Far(i) - 30) / 90, .15, 1));
        }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4); return Trim(o);
    }
    /// <summary>Turns the colours around the grey axis, which keeps shading and outlines as they are.</summary>
    public static BitmapSource Recolor(BitmapSource img, double hue, double saturation, double light)
    {
        if (img == null) return null;
        var src = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0); int w = src.PixelWidth, h = src.PixelHeight; var px = new byte[w * h * 4]; src.CopyPixels(px, w * 4, 0);
        double a = hue * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a), k = (1 - c) / 3, q = Math.Sqrt(1 / 3.0) * s;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] == 0) continue;
            double b = px[i], g = px[i + 1], r = px[i + 2];
            double nr = r * (c + k) + g * (k - q) + b * (k + q), ng = r * (k + q) + g * (c + k) + b * (k - q), nb = r * (k - q) + g * (k + q) + b * (c + k), grey = .299 * nr + .587 * ng + .114 * nb;
            byte Out(double v) => (byte)Math.Clamp((grey + (v - grey) * saturation) * light, 0, 255);
            px[i] = Out(nb); px[i + 1] = Out(ng); px[i + 2] = Out(nr);
        }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4); o.Freeze(); return o;
    }
    /// <summary>The middle of a picture, for icons.</summary>
    public static BitmapSource Square(BitmapSource b)
    {
        int s = Math.Min(b.PixelWidth, b.PixelHeight); var c = new CroppedBitmap(b, new Int32Rect((b.PixelWidth - s) / 2, (b.PixelHeight - s) / 2, s, s)); return s > 256 ? Imaging.Fit(c, 256, 256, false) : c;
    }
}
