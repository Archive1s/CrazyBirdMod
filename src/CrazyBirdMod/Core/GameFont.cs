using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

/// <summary>
/// The lettering of the game as a font that Windows can use. The game keeps its letters as pictures, so their outlines are traced
/// and written into TrueType files in the Play folder. That happens on this computer, from the player's own game: CrazyBirdMod
/// itself comes without the font.
/// </summary>
public static class GameFont
{
    public const string Family = "CrazyBirdMod Game";
    // Counts up when the way the font is made changes, so everybody gets new files.
    const int Version = 1;
    const int Em = 2048;
    // How many pixels of the letter sheet make up the font size.
    const double PixelsPerEm = 61, Capital = 50;

    readonly record struct Dot(double X, double Y);
    sealed record Letter(double Advance, List<List<Dot>> Lines);

    /// <summary>The folder with the font files, made on first use. Null when the letters of this game can't be read.</summary>
    public static string Folder(string game)
    {
        try
        {
            var from = Path.Combine(game, "data", "fonts"); var main = Path.Combine(from, Game.Now.Font); var more = Game.Now.MoreFont == null ? null : Path.Combine(from, Game.Now.MoreFont);
            if (!File.Exists(main + ".dat") || Picture(main) is not { } letters) return null;
            var id = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(main + ".dat").Concat(File.ReadAllBytes(letters)).Append((byte)Version).ToArray()))[..10].ToLowerInvariant();
            var dir = Path.Combine(Profile.Root, "Play", "Font " + id); string normal = Path.Combine(dir, "normal.ttf"), bold = Path.Combine(dir, "bold.ttf");
            if (File.Exists(normal) && File.Exists(bold)) return dir;
            Directory.CreateDirectory(dir); var sheet = new Sheet(main); var gold = more != null && File.Exists(more + ".dat") && Picture(more) != null ? new Sheet(more) : null;
            Save(normal, Make(Letters(sheet, gold, false), false)); Save(bold, Make(Letters(sheet, gold, true), true));
            return dir;
        }
        catch (Exception) { return null; } // only looks are at stake, and the font of Windows always works
    }
    static string Picture(string file) => new[] { file + ".png", file + ".pvr" }.FirstOrDefault(File.Exists);
    static void Save(string file, byte[] data) { File.WriteAllBytes(file + ".tmp", data); File.Move(file + ".tmp", file, true); }

    // ---- the game's letters --------------------------------------------------------------------

    /// <summary>One of the game's letter sheets: a picture and a table that says where each letter is.</summary>
    sealed class Sheet
    {
        readonly byte[] px; readonly int width, height;
        public readonly int Tracking;
        public readonly Dictionary<char, (int X, int Y, int W, int H, int Up)> Boxes = new();
        public Sheet(string file)
        {
            var b = File.ReadAllBytes(file + ".dat"); int at = 16; int Next() { var v = BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(at)); at += 2; return v; }
            Next(); int name = Next(); at += name; Next(); Tracking = Next(); int count = Next();
            for (int i = 0; i < count; i++) { var c = (char)Next(); int x = Next(), y = Next(), w = Next(), h = Next(), up = Next(); Boxes[c] = (x, y, w, h, up); }
            BitmapSource p = Picture(file) is var picture && picture.EndsWith(".pvr") ? SpriteLibrary.Pvr(File.ReadAllBytes(picture)) : Imaging.Load(picture); if (p.Format != PixelFormats.Bgra32) p = new FormatConvertedBitmap(p, PixelFormats.Bgra32, null, 0);
            width = p.PixelWidth; height = p.PixelHeight; px = new byte[width * height * 4]; p.CopyPixels(px, width * 4, 0);
        }
        /// <summary>How bright a pixel is, 0 to 255. The letters are light, their edges and shadows dark.</summary>
        public int Light(int x, int y) { if (x < 0 || y < 0 || x >= width || y >= height) return 0; int i = (y * width + x) * 4; return Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])); }
    }

    static Dictionary<char, Letter> Letters(Sheet sheet, Sheet gold, bool bold)
    {
        var all = new Dictionary<char, Letter>();
        // The game sets its letters large and close together. Small text needs a little more room, and so do thicker letters.
        double more = bold ? 1.1 : 0, room = bold ? 3.4 : 1, size = PixelsPerEm / Game.Now.FontSize;
        // foot: letters end this far below the point that the game calls their base
        Letter Read(Sheet s, char c, double foot, double scale, double dark, double bright, double extra)
        {
            var (x, y, w, h, up) = s.Boxes[c]; const int edge = 3; int W = w + 2 * edge, H = h + 2 * edge; var ink = new double[W, H];
            for (int i = 0; i < w; i++) for (int j = 0; j < h; j++) ink[i + edge, j + edge] = Math.Clamp((s.Light(x + i, y + j) - dark) / (bright - dark), 0, 1);
            var lines = Trace(extra > 0 ? Thicken(ink, W, H, extra) : ink, W, H).Select(l => l.Select(p => new Dot((p.X - edge) * scale + room / 2, (up + foot - (p.Y - edge)) * scale)).ToList()).ToList();
            return new((w + s.Tracking) * scale + room, lines);
        }
        foreach (var c in sheet.Boxes.Keys) all[c] = Read(sheet, c, Game.Now.Foot, size, 0, 255, more / size);
        // The big golden letters are drawn in the same hand and know a few more characters. They are fatter, so they never need to be thickened.
        if (gold != null) foreach (var c in gold.Boxes.Keys) if (!all.ContainsKey(c)) all[c] = Read(gold, c, 16, Capital / 60, 60, 130, 0);
        foreach (var l in all.Values) l.Lines.RemoveAll(x => Math.Abs(Area(x)) < 3);

        // What neither of them has is put together from what is there.
        void Put(char c, char from, double dx = 0, double dy = 0, double sx = 1, double sy = 1, double wider = 0, int times = 1)
        {
            if (all.ContainsKey(c) || !all.TryGetValue(from, out var l)) return; var step = l.Advance * sx + wider;
            all[c] = new(step * times, Enumerable.Range(0, times).SelectMany(n => l.Lines.Select(x => x.Select(p => new Dot(p.X * sx + dx + n * step, p.Y * sy + dy)).ToList())).ToList());
        }
        Put('\u00B7', '.', dy: 17, wider: 2, dx: 1); Put('\u2022', '.', dy: 15, sx: 1.3, sy: 1.3, wider: 2, dx: 1); Put('\u2026', '.', times: 3, wider: -1); Put('\u2013', '-', sx: 1.15); Put('\u2014', '-', sx: 1.7);
        Put('\u2018', '\''); Put('\u2019', '\''); Put('\u201C', '"'); Put('\u201D', '"'); Put('\u201E', ',', times: 2, wider: -3); Put('\u00D7', 'x', dy: 6, sx: .8, sy: .8); Put('\u00A0', ' '); Put('\u2212', '-');
        return all;
    }

    // ---- outlines ------------------------------------------------------------------------------

    /// <summary>Makes strokes fatter by about this many pixels on every side, without making them blurry.</summary>
    static double[,] Thicken(double[,] a, int w, int h, double by)
    {
        // Each pixel takes the strongest ink within reach; ink further away counts less, which keeps the edge smooth.
        var o = new double[w, h]; int r = (int)Math.Ceiling(by) + 1;
        for (int x = 0; x < w; x++) for (int y = 0; y < h; y++)
        {
            double best = a[x, y];
            for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
            {
                int u = x + i, v = y + j; if (u < 0 || v < 0 || u >= w || v >= h || a[u, v] <= best) continue;
                best = Math.Max(best, Math.Min(a[u, v], by + a[u, v] - Math.Sqrt(i * i + j * j)));
            }
            o[x, y] = best;
        }
        return o;
    }

    /// <summary>The lines around everything that is more than half covered, clockwise on the outside and the other way round for holes.</summary>
    static List<List<Dot>> Trace(double[,] a, int w, int h)
    {
        const double half = .5; var next = new Dictionary<int, int>(); int Flat(int x, int y) => 2 * (y * w + x); int Tall(int x, int y) => 2 * (y * w + x) + 1;
        Span<int> edge = stackalloc int[4]; Span<bool> on = stackalloc bool[4];
        for (int y = 0; y < h - 1; y++) for (int x = 0; x < w - 1; x++)
        {
            on[0] = a[x, y] > half; on[1] = a[x + 1, y] > half; on[2] = a[x + 1, y + 1] > half; on[3] = a[x, y + 1] > half;
            if (on[0] == on[1] && on[1] == on[2] && on[2] == on[3]) continue;
            edge[0] = Flat(x, y); edge[1] = Tall(x + 1, y); edge[2] = Flat(x, y + 1); edge[3] = Tall(x, y);
            bool cross = on[0] == on[2] && on[1] == on[3], full = (a[x, y] + a[x + 1, y] + a[x + 1, y + 1] + a[x, y + 1]) / 4 > half;
            for (int k = 0; k < 4; k++)
            {
                if (!on[k] || on[(k + 1) % 4]) continue; // the line starts where ink ends, going round the square
                int way = cross && !full ? 3 : 1, m = (k + way) % 4; while (on[m] || !on[(m + 1) % 4]) m = (m + way) % 4;
                next[edge[k]] = edge[m];
            }
        }
        Dot At(int e)
        {
            int n = e / 2, x = n % w, y = n / w; bool tall = e % 2 == 1; double p = a[x, y], q = tall ? a[x, y + 1] : a[x + 1, y], t = (half - p) / (q - p);
            return tall ? new(x + .5, y + .5 + t) : new(x + .5 + t, y + .5);
        }
        var all = new List<List<Dot>>();
        while (next.Count > 0)
        {
            int first = next.Keys.First(), e = first; var line = new List<Dot>();
            do { line.Add(At(e)); if (!next.Remove(e, out e)) break; } while (e != first);
            if (line.Count > 3 && Fewer(line, .16) is { Count: > 2 } simple) all.Add(simple);
        }
        return all;
    }
    static double Area(List<Dot> l) { double s = 0; for (int i = 0; i < l.Count; i++) { var (p, q) = (l[i], l[(i + 1) % l.Count]); s += p.X * q.Y - q.X * p.Y; } return s / 2; }

    /// <summary>Leaves out points as long as the line stays within this distance of all of them.</summary>
    static List<Dot> Fewer(List<Dot> l, double off)
    {
        int far = 0; double most = -1; for (int i = 1; i < l.Count; i++) { double d = Square(l[i], l[0]); if (d > most) (most, far) = (d, i); }
        var ring = l.Append(l[0]).ToList(); var keep = new bool[ring.Count]; keep[0] = keep[far] = true; Split(0, far); Split(far, ring.Count - 1);
        return Enumerable.Range(0, l.Count).Where(i => keep[i]).Select(i => l[i]).ToList();
        static double Square(Dot a, Dot b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
        void Split(int from, int to)
        {
            if (to - from < 2) return; Dot a = ring[from], b = ring[to]; double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy), worst = 0; int at = -1;
            for (int i = from + 1; i < to; i++) { double d = len < 1e-9 ? Math.Sqrt(Square(ring[i], a)) : Math.Abs(dx * (ring[i].Y - a.Y) - dy * (ring[i].X - a.X)) / len; if (d > worst) (worst, at) = (d, i); }
            if (worst <= off) return; keep[at] = true; Split(from, at); Split(at, to);
        }
    }

    // ---- the TrueType file ---------------------------------------------------------------------

    /// <summary>Numbers the way font files want them: the big end first.</summary>
    sealed class Bytes
    {
        readonly MemoryStream s = new();
        public int Length => (int)s.Length;
        public Bytes U8(params int[] v) { foreach (var x in v) s.WriteByte((byte)x); return this; }
        public Bytes U16(params int[] v) { foreach (var x in v) U8(x >> 8, x); return this; }
        public Bytes U32(params long[] v) { foreach (var x in v) U16((int)(x >> 16), (int)x); return this; }
        public Bytes Add(byte[] b) { s.Write(b); return this; }
        public Bytes Even(int to) { while (s.Length % to != 0) s.WriteByte(0); return this; }
        public byte[] Done() => s.ToArray();
    }

    static byte[] Make(Dictionary<char, Letter> letters, bool bold)
    {
        double unit = Em / PixelsPerEm; int up = (int)(1.02 * Em), down = (int)(.31 * Em), thick = (int)(3 * unit);
        // The first glyph stands for characters that the font doesn't have. Windows takes those from another font, so it stays empty.
        var codes = letters.Keys.Order().ToList(); var glyphs = new List<(int Advance, List<List<(int X, int Y)>> Lines)> { (Em / 2, []) };
        foreach (var c in codes)
        {
            var l = letters[c]; var lines = new List<List<(int, int)>>();
            foreach (var x in l.Lines)
            {
                var line = new List<(int, int)>(); foreach (var p in x) { var q = ((int)Math.Round(p.X * unit), (int)Math.Round(p.Y * unit)); if (line.Count == 0 || line[^1] != q) line.Add(q); }
                if (line.Count > 1 && line[0] == line[^1]) line.RemoveAt(line.Count - 1); if (line.Count > 2) lines.Add(line);
            }
            glyphs.Add(((int)Math.Round(l.Advance * unit), lines));
        }

        Bytes glyf = new(), loca = new(), hmtx = new(); int left = 0, low = 0, right = 0, high = 0, dots = 0, rings = 0, widest = 0, leastLeft = 0, leastRight = 0;
        foreach (var (advance, lines) in glyphs)
        {
            loca.U32(glyf.Length); widest = Math.Max(widest, advance); if (lines.Count == 0) { hmtx.U16(advance, 0); continue; }
            var p = lines.SelectMany(l => l).ToList(); int x0 = p.Min(q => q.X), y0 = p.Min(q => q.Y), x1 = p.Max(q => q.X), y1 = p.Max(q => q.Y);
            (left, low, right, high) = (Math.Min(left, x0), Math.Min(low, y0), Math.Max(right, x1), Math.Max(high, y1)); (dots, rings) = (Math.Max(dots, p.Count), Math.Max(rings, lines.Count)); (leastLeft, leastRight) = (Math.Min(leastLeft, x0), Math.Min(leastRight, advance - x1));
            hmtx.U16(advance, x0); glyf.U16(lines.Count, x0, y0, x1, y1); int end = -1; foreach (var l in lines) glyf.U16(end += l.Count);
            glyf.U16(0); foreach (var _ in p) glyf.U8(1); int last = 0; foreach (var q in p) { glyf.U16(q.X - last); last = q.X; } last = 0; foreach (var q in p) { glyf.U16(q.Y - last); last = q.Y; } glyf.Even(4);
        }
        loca.U32(glyf.Length);

        // Characters that follow each other share one line of the table.
        var runs = new List<(int From, int To, int Glyph)>(); for (int i = 0; i < codes.Count; i++) if (runs.Count > 0 && runs[^1].To == codes[i] - 1) runs[^1] = runs[^1] with { To = codes[i] }; else runs.Add((codes[i], codes[i], i + 1));
        runs.Add((0xFFFF, 0xFFFF, 0x10000)); int n = runs.Count, bits = (int)Math.Floor(Math.Log2(n)), search = 2 << bits;
        var map = new Bytes().U16(0, 1, 3, 1).U32(12).U16(4, 16 + 8 * n, 0, 2 * n, search, bits, 2 * n - search); foreach (var r in runs) map.U16(r.To); map.U16(0); foreach (var r in runs) map.U16(r.From); foreach (var r in runs) map.U16(r.Glyph - r.From); foreach (var _ in runs) map.U16(0);

        var style = bold ? "Bold" : "Regular"; var words = new[] { (1, Family), (2, style), (3, $"{Family} {style} {Version}"), (4, bold ? $"{Family} Bold" : Family), (5, $"Version {Version}.0"), (6, $"CrazyBirdMod-Game-{style}") };
        Bytes text = new(), name = new Bytes().U16(0, words.Length, 6 + 12 * words.Length); foreach (var (id, s) in words) { name.U16(3, 1, 0x409, id, s.Length * 2, text.Length); text.Add(Encoding.BigEndianUnicode.GetBytes(s)); } name.Add(text.Done());

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = new Bytes().U32(0x10000, Version * 0x10000L, 0, 0x5F0F3CF5).U16(3, Em).U32(0, 0, 0, 0).U16(left, low, right, high, bold ? 1 : 0, 8, 2, 1, 0).Done(),
            ["hhea"] = new Bytes().U32(0x10000).U16(up, -down, 0, widest, leastLeft, leastRight, right, 1, 0, 0, 0, 0, 0, 0, 0, glyphs.Count).Done(),
            ["maxp"] = new Bytes().U32(0x10000).U16(glyphs.Count, dots, rings, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0).Done(),
            ["OS/2"] = new Bytes().U16(4, (int)glyphs.Average(g => g.Advance), bold ? 700 : 400, 5, 0, Em / 2, Em / 2, 0, Em / 8, Em / 2, Em / 2, 0, Em / 3, thick, (int)(20 * unit), 0).U8(new int[10]).U32(7, 0, 0, 0).U8('C', 'B', 'M', ' ')
                .U16(bold ? 0x20 : 0x40, codes[0], Math.Min(0xFFFF, (int)codes[^1]), up, -down, 0, up, down).U32(1, 0).U16((int)(40 * unit), (int)(Capital * unit), 0, 32, 1).Done(),
            ["cmap"] = map.Done(), ["name"] = name.Done(), ["glyf"] = glyf.Done(), ["loca"] = loca.Done(), ["hmtx"] = hmtx.Done(),
            ["post"] = new Bytes().U32(0x30000, 0).U16(-Em / 10, thick).U32(0, 0, 0, 0, 0).Done(),
            ["gasp"] = new Bytes().U16(1, 1, 0xFFFF, 10).Done(), // smooth in both directions at every size
        };
        int count = tables.Count, b2 = (int)Math.Floor(Math.Log2(count)), s2 = 16 << b2; var file = new Bytes().U32(0x10000).U16(count, s2, b2, 16 * count - s2); int at = 12 + 16 * count;
        static uint Sum(byte[] b) { uint s = 0; for (int i = 0; i < b.Length; i++) s += (uint)b[i] << 8 * (3 - i % 4); return s; }
        foreach (var (tag, data) in tables) { file.U8(tag.Select(c => (int)c).ToArray()).U32(Sum(data), at, data.Length); at += (data.Length + 3) / 4 * 4; }
        int head = 0; foreach (var (tag, data) in tables) { if (tag == "head") head = file.Length; file.Add(data).Even(4); }
        var all = file.Done(); BinaryPrimitives.WriteUInt32BigEndian(all.AsSpan(head + 8), 0xB1B0AFBA - Sum(all)); return all;
    }
}
