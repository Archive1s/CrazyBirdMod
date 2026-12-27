using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

public sealed record Sprite(string Name, string Sheet, string Image, int X, int Y, int W, int H, int PivotX, int PivotY);
public sealed record Part(string Sprite, double X, double Y, double ScaleX, double ScaleY, double Angle);

/// <summary>Reads every sprite sheet of an installed game and draws single or composite sprites from it.</summary>
public sealed class SpriteLibrary
{
    public readonly Dictionary<string, Sprite> Sprites = new();
    public readonly Dictionary<string, List<Part>> Composites = new();
    readonly Dictionary<string, BitmapSource> images = new();
    readonly Dictionary<string, BitmapSource> rendered = new();
    readonly string dir;
    readonly object gate = new(); // the window, its picture thread and the builder all share one library

    /// <summary>Sheets the game never loads. Some hold older pictures under names that other sheets use too.</summary>
    static readonly HashSet<string> Unused = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACHIEVEMENTS_SHEET_0", "ANIMATION_LEVEL_END_COMPOSPRITES", "LEADERBOARD_WP8_COMPOSPRITES", "LEADERBOARD_WP8_SHEET_1", "SHOP_SHEET_0", "THEME_COMMON_BG_1", "THEME_CORUSCANT_SHEET_0", "THEME_CORUSCANT_SHEET_3",
    };
    public SpriteLibrary(string gameDir)
    {
        dir = Game.Now.PicturesIn(gameDir); images0 = Path.GetDirectoryName(dir);
        foreach (var f in Directory.EnumerateFiles(dir, "*.dat").Where(f => Game.Now != Game.StarWars || !Unused.Contains(Path.GetFileNameWithoutExtension(f))))
            try { ReadFile(f); } catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or InvalidDataException) { }
        // Some games keep part of their lists in packed files. The catalogue knows what is in them.
        foreach (var s in Catalog.MoreSprites) Sprites.TryAdd(s.Name, s); foreach (var (n, p) in Catalog.MoreComposites) if (!Sprites.ContainsKey(n)) Composites[n] = p;
    }
    readonly string images0;
    /// <summary>A picture by its name in the game's own folder, or below data/images when it has a folder in front.</summary>
    string FileOf(string image) => Path.Combine(image.Contains('/') ? images0 : dir, image);

    sealed class Rd(byte[] d)
    {
        public int P;
        public int U16() { int v = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(P)); P += 2; return v; }
        public int S16() { int v = BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(P)); P += 2; return v; }
        public float F() { float v = BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(P)); P += 4; return v; }
        public string S() { int n = U16(); var s = Encoding.UTF8.GetString(d, P, n); P += n; return s; }
    }

    void ReadFile(string file)
    {
        var d = File.ReadAllBytes(file);
        if (d.Length < 18) return;
        string head = Encoding.ASCII.GetString(d, 0, 4), kind = Encoding.ASCII.GetString(d, 8, 4);
        var r = new Rd(d) { P = 16 };
        int ver = r.U16();
        if (kind == "SPRT")
        {
            string img = r.S(), sheet = Path.GetFileNameWithoutExtension(file);
            for (int n = r.U16(); n > 0; n--)
            {
                var name = r.S();
                Sprites[name] = new Sprite(name, sheet, img, r.U16(), r.U16(), r.U16(), r.U16(), r.S16(), r.S16());
            }
        }
        else if (kind == "COMP")
        {
            for (int n = r.U16(); n > 0; n--)
            {
                var name = r.S(); var parts = new List<Part>();
                for (int k = r.U16(); k > 0; k--)
                {
                    var s = r.S();
                    if (head == "KA3D") parts.Add(new Part(s, r.S16(), r.S16(), 1, 1, 0));
                    else { r.U16(); int x = r.S16(), y = r.S16(); float sx = r.F(), sy = r.F(), a = r.F(); int mirror = r.U16(); parts.Add(new Part(s, x, y, mirror > 255 ? -sx : sx, (mirror & 1) == 1 ? -sy : sy, a)); }
                }
                if (head == "KA3D" && ver == 2) r.U16();
                Composites[name] = parts;
            }
        }
    }

    public bool Has(string name) => name != null && (Sprites.ContainsKey(name) || Composites.ContainsKey(name));
    public IEnumerable<string> Names => Sprites.Keys.Concat(Composites.Keys);

    BitmapSource Sheet(string image)
    {
        if (images.TryGetValue(image, out var b)) return b;
        try
        {
            if (image.EndsWith(".pvr", StringComparison.OrdinalIgnoreCase)) return images[image] = Pvr(File.ReadAllBytes(FileOf(image)));
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(FileOf(image)); bi.EndInit(); b = Imaging.Reread(bi, PixelFormats.Pbgra32);
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException) { b = null; }
        return images[image] = b;
    }
    /// <summary>The game's few .pvr sheets are plain pixels with four bits for each colour.</summary>
    public static BitmapSource Pvr(byte[] d)
    {
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at)); int head = Int(0), h = Int(4), w = Int(8);
        if (head == 0x03525650) // the newer kind says what is in it, here red, green, blue and see-through with four bits each
        {
            h = Int(24); w = Int(28); head = 52 + Int(48); if (BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(8)) != 0x0404040461626772 || d.Length < head + w * h * 2) return null;
        }
        else if ((Int(16) & 255) != 0x10 || Int(24) != 16 || d.Length < head + w * h * 2) return null;
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { int v = d[head + i * 2] | d[head + i * 2 + 1] << 8; px[i * 4 + 2] = (byte)((v >> 12) * 17); px[i * 4 + 1] = (byte)((v >> 8 & 15) * 17); px[i * 4] = (byte)((v >> 4 & 15) * 17); px[i * 4 + 3] = (byte)((v & 15) * 17); }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4); b.Freeze(); return b;
    }

    /// <summary>A ground texture such as THEME_NABOO_COMMON_TEXTURE_1. These are pictures of their own rather than parts of a sheet.</summary>
    public BitmapSource Texture(string name)
    {
        // A few textures of Seasons only exist in its second folder of pictures.
        lock (gate) return new[] { name + ".png", "common_pc/" + name + ".png" }.FirstOrDefault(f => name != null && File.Exists(FileOf(f))) is { } file ? Sheet(file) : null;
    }
    public IEnumerable<string> Textures => Directory.EnumerateFiles(dir, Game.Now == Game.StarWars ? "THEME_*_TEXTURE_*.png" : "THEME_*_THEME_GROUND_*.png").Select(Path.GetFileNameWithoutExtension);

    /// <summary>Bounds of a sprite in pixels around its pivot.</summary>
    public Rect Bounds(string name)
    {
        if (name == null) return Rect.Empty;
        if (Sprites.TryGetValue(name, out var s)) return new Rect(-s.PivotX, -s.PivotY, s.W, s.H);
        var all = Rect.Empty;
        if (Composites.TryGetValue(name, out var c))
            foreach (var p in c)
                if (Sprites.TryGetValue(p.Sprite, out s)) all.Union(PartMatrixBounds(p, s));
        return all;
    }
    static Rect PartMatrixBounds(Part p, Sprite s) { var m = PartMatrix(p); return Rect.Transform(new Rect(-s.PivotX, -s.PivotY, s.W, s.H), m); }
    static Matrix PartMatrix(Part p) { var m = Matrix.Identity; m.Scale(p.ScaleX, p.ScaleY); m.Rotate(p.Angle); m.Translate(p.X, p.Y); return m; } // the files hold degrees

    /// <summary>The sprite as an image cropped to its bounds, or null if it can't be shown.</summary>
    public BitmapSource Render(string name)
    {
        if (name == null) return null;
        lock (gate) return rendered.TryGetValue(name, out var cached) ? cached : rendered[name] = RenderNow(name);
    }
    BitmapSource RenderNow(string name)
    {
        BitmapSource result = null;
        if (Sprites.TryGetValue(name, out var s)) result = Crop(s);
        else if (Composites.ContainsKey(name))
        {
            var b = Bounds(name);
            // A few clouds are thousands of pixels wide. They are soft anyway, so a smaller copy does.
            double k = Math.Max(b.Width, b.Height) > 4096 ? 2048 / Math.Max(b.Width, b.Height) : 1;
            if (!b.IsEmpty && b.Width >= 1 && b.Height >= 1)
                result = Imaging.Compose((int)Math.Ceiling(b.Width * k), (int)Math.Ceiling(b.Height * k), dc => { dc.PushTransform(new MatrixTransform(k, 0, 0, k, -b.X * k, -b.Y * k)); Draw(dc, name, _ => true); });
        }
        return result;
    }

    /// <summary>Draws the chosen parts of a sprite around its pivot at 0,0.</summary>
    public void Draw(DrawingContext dc, string name, Func<string, bool> include)
    {
        var parts = Composites.TryGetValue(name, out var c) ? c : new List<Part> { new(name, 0, 0, 1, 1, 0) };
        foreach (var p in parts)
            if (include(p.Sprite) && Sprites.TryGetValue(p.Sprite, out var s) && Crop(s) is { } img)
            {
                dc.PushTransform(new MatrixTransform(PartMatrix(p)));
                dc.DrawImage(img, new Rect(-s.PivotX, -s.PivotY, s.W, s.H));
                dc.Pop();
            }
    }

    BitmapSource Crop(Sprite s)
    {
        BitmapSource sheet; lock (gate) sheet = Sheet(s.Image);
        if (sheet == null || s.W < 1 || s.H < 1 || s.X + s.W > sheet.PixelWidth || s.Y + s.H > sheet.PixelHeight) return null;
        var c = new CroppedBitmap(sheet, new Int32Rect(s.X, s.Y, s.W, s.H)); c.Freeze(); return c;
    }
}

public static class Imaging
{
    /// <summary>The same bytes with another meaning. The game's sheets hold colours that are already multiplied by their
    /// transparency, which .png files normally don't, so they are read and written through this.</summary>
    public static BitmapSource Reread(BitmapSource b, PixelFormat meaning)
    {
        var from = meaning == PixelFormats.Pbgra32 ? PixelFormats.Bgra32 : PixelFormats.Pbgra32;
        if (b.Format != from) b = new FormatConvertedBitmap(b, from, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight; var px = new byte[w * h * 4]; b.CopyPixels(px, w * 4, 0);
        var o = BitmapSource.Create(w, h, 96, 96, meaning, null, px, w * 4); o.Freeze(); return o;
    }
    public static BitmapSource Rasterize(Visual v, int w, int h)
    {
        var t = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96, 96, PixelFormats.Pbgra32);
        t.Render(v); t.Freeze(); return t;
    }
    public static BitmapSource Load(string file)
    {
        var bi = new BitmapImage();
        using var s = File.OpenRead(file);
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bi.StreamSource = s; bi.EndInit(); bi.Freeze();
        return bi;
    }
    public static BitmapSource TryLoad(string file)
    {
        try { return File.Exists(file) ? Load(file) : null; }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException or ArgumentException) { return null; }
    }
    public static BitmapSource Compose(int w, int h, Action<DrawingContext> draw)
    {
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen()) draw(dc);
        return Rasterize(dv, w, h);
    }
    public static BitmapSource Faded(BitmapSource img, double alpha) => Compose(img.PixelWidth, img.PixelHeight, dc => { dc.PushOpacity(alpha); dc.DrawImage(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight)); dc.Pop(); });
    public static BitmapSource Fit(BitmapSource img, double w, double h, bool stretch)
    {
        double k = Math.Min(w / img.PixelWidth, h / img.PixelHeight);
        int nw = (int)Math.Max(1, Math.Round(stretch ? w : img.PixelWidth * k)), nh = (int)Math.Max(1, Math.Round(stretch ? h : img.PixelHeight * k));
        return Compose(nw, nh, dc => dc.DrawImage(img, new Rect(0, 0, nw, nh)));
    }
    public static void SavePng(BitmapSource img, string file)
    {
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(img));
        using var s = File.Create(file); e.Save(s);
    }
}

/// <summary>Packs images into sprite sheets the game can load next to its own.</summary>
public sealed class SheetWriter
{
    readonly List<(string Name, BitmapSource Img, int? Px, int? Py)> items = new();
    public int Count => items.Count;
    public void Add(string name, BitmapSource img, int? px = null, int? py = null) => items.Add((name, img, px, py));

    public List<string> Write(string dir, string baseName)
    {
        const int Max = 2048, Pad = 2;
        var files = new List<string>();
        var todo = items.OrderByDescending(i => i.Img.PixelHeight).ToList();
        while (todo.Count > 0)
        {
            int side = 256;
            long area = todo.Sum(i => (long)(i.Img.PixelWidth + Pad) * (i.Img.PixelHeight + Pad));
            int widest = todo.Max(i => Math.Max(i.Img.PixelWidth, i.Img.PixelHeight)) + Pad;
            while (side < Max && (side < widest || (long)side * side < area * 1.25)) side *= 2;
            var placed = new List<(string Name, BitmapSource Img, int X, int Y, int Px, int Py)>(); var rest = new List<(string, BitmapSource, int?, int?)>();
            int x = 0, y = 0, row = 0;
            foreach (var i in todo)
            {
                int w = i.Img.PixelWidth, h = i.Img.PixelHeight;
                if (w > Max || h > Max) throw new InvalidDataException($"Image {i.Name} is larger than {Max}x{Max}.");
                if (x + w > side) { x = 0; y += row + Pad; row = 0; }
                if (y + h > side) { rest.Add(i); continue; }
                placed.Add((i.Name, i.Img, x, y, i.Px ?? w / 2, i.Py ?? h / 2)); x += w + Pad; row = Math.Max(row, h);
            }
            string name = $"{baseName}_{files.Count + 1}";
            Imaging.SavePng(Imaging.Reread(Imaging.Compose(side, side, dc => { foreach (var p in placed) dc.DrawImage(p.Img, new Rect(p.X, p.Y, p.Img.PixelWidth, p.Img.PixelHeight)); }), PixelFormats.Bgra32), Path.Combine(dir, name + ".png"));
            using var ms = new MemoryStream();
            void U16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            void U32(int v) { U16(v >> 16); U16(v & 0xFFFF); }
            void S(string s) { var b = Encoding.UTF8.GetBytes(s); U16(b.Length); ms.Write(b); }
            U16(1); S(name + ".png"); U16(placed.Count);
            foreach (var p in placed) { S(p.Name); U16(p.X); U16(p.Y); U16(p.Img.PixelWidth); U16(p.Img.PixelHeight); U16(p.Px & 0xFFFF); U16(p.Py & 0xFFFF); }
            var body = ms.ToArray(); ms.SetLength(0);
            ms.Write("KA3D"u8); U32(body.Length + 8); ms.Write("SPRT"u8); U32(body.Length); ms.Write(body);
            File.WriteAllBytes(Path.Combine(dir, name + ".dat"), ms.ToArray());
            files.Add(name + ".dat");
            todo = rest;
        }
        return files;
    }
}
