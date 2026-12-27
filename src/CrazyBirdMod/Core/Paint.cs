using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

/// <summary>How an object looks and what shape it really has, in a level's units around its own middle.</summary>
public sealed class Look
{
    public BlockInfo Info; public BitmapSource Image; public Rect Box; public double Radius; public Point[] Outline;
    /// <summary>A region such as water or a pull of gravity, drawn as a tint instead of a picture. Unseen: the game shows nothing there.</summary>
    public bool Area, Unseen; public Color Tint;
    /// <summary>Veil: a see-through picture in front of the objects, such as an air bubble. Under is its other half behind them.</summary>
    public bool Veil; public BitmapSource Under; public Rect UnderBox;
    public double Z => Info.Z; public bool Round => Radius > 0;
    /// <summary>Things without strength are scenery or solid ground, so they don't decide where the camera looks.</summary>
    public bool Counts => (Info.Strength > 0 || Info.Goal) && Info.Material is not ("decoration" or "plant" or "staticGround");
}

/// <summary>A scenery with its pictures loaded.</summary>
public sealed class Scene
{
    public Color Sky = Colors.Black, Ground = Colors.Black; public string Texture = Game.Now == Game.StarWars ? "THEME_NABOO_COMMON_TEXTURE_1" : null; public double TextureScale = 1; public bool Floor;
    public readonly List<(BitmapSource Image, Rect Box, SceneLayer L)> Back = new(), Front = new();
}

/// <summary>Draws sceneries, objects and whole levels the way the game shows them. folderOf finds the folder of another mod.</summary>
public sealed class Painter(SpriteLibrary lib, string folder, Func<string, string> folderOf)
{
    public const double Unit = 20; // the game's world units in one unit of a level
    readonly Dictionary<string, Look> looks = new(); readonly Dictionary<string, Scene> scenes = new(); readonly Dictionary<string, BitmapSource> files = new();
    readonly object gate = new(); // the level editor gets its pictures ready on another thread

    BitmapSource Picture(string file) => files.TryGetValue(file, out var b) ? b : files[file] = Imaging.TryLoad(file);
    /// <summary>"enemy:slime" and "enemy:other_mod/slime" to the .json file.</summary>
    string FileOf(string id)
    {
        int at = id.IndexOf(':'); var kind = id[..at] switch { "bird" => "birds", "enemy" => "enemies", "block" => "blocks", _ => "themes" };
        var path = id[(at + 1)..].Split('/'); var dir = path.Length == 2 ? folderOf(path[0]) : folder;
        return dir == null ? null : Path.Combine(dir, kind, ModStore.Slug(path[^1]) + ".json");
    }
    static JsonObject Read(string file) { try { return file != null && File.Exists(file) ? Json.ReadObject(file) : null; } catch (Exception e) when (e is JsonException or IOException) { return null; } }

    // ---- sceneries --------------------------------------------------------------------------------

    public Scene GetScene(string id)
    {
        id ??= Game.Now.Scenery;
        lock (gate) return scenes.TryGetValue(id, out var s) ? s : scenes[id] = id.StartsWith("theme:", StringComparison.Ordinal) ? GetScene(Read(FileOf(id)) ?? new JsonObject()) : BuiltIn(id);
    }
    Scene BuiltIn(string id)
    {
        var s = new Scene(); if (!Catalog.Scenery.TryGetValue(id, out var i)) return s;
        s.Sky = Color.FromRgb((byte)i.Sky[0], (byte)i.Sky[1], (byte)i.Sky[2]); s.Texture = i.Texture; s.TextureScale = i.TextureScale; s.Floor = i.Floor; if (i.Ground != null) s.Ground = Color.FromRgb((byte)i.Ground[0], (byte)i.Ground[1], (byte)i.Ground[2]);
        foreach (var (from, to) in new[] { (i.Back, s.Back), (i.Front, s.Front) }) foreach (var l in from) if (lib.Render(l.Sprite) is { } b) to.Add((b, lib.Bounds(l.Sprite), l));
        return s;
    }
    /// <summary>The scenery described by a mod's file, saved or not.</summary>
    public Scene GetScene(JsonObject o)
    {
        var s = BuiltIn(o.Text("base", Game.Now.Scenery));
        if (o["sky"] is JsonArray { Count: 3 } c) s.Sky = Color.FromRgb((byte)c[0].Number(), (byte)c[1].Number(), (byte)c[2].Number());
        if (!o.Flag("keepFront", true)) s.Front.Clear();
        if (o["layers"] is not JsonArray layers) return s;
        s.Back.Clear();
        foreach (var x in layers.OfType<JsonObject>())
        {
            BitmapSource b; Rect box;
            if (x.Text("image") is { } image) { b = Picture(Path.Combine(folder, "art", Path.GetFileName(image))); box = b == null ? Rect.Empty : new Rect(-b.PixelWidth / 2, -b.PixelHeight / 2, b.PixelWidth, b.PixelHeight); }
            else { b = lib.Render(x.Text("sprite")); box = lib.Bounds(x.Text("sprite")); }
            if (b == null) continue;
            double k = x.Num("scale", 1); bool repeat = x["flags"] is not JsonArray f || f.Any(v => v?.ToString() == "H_REPEAT");
            if (Game.Now != Game.StarWars)
            {
                double across = x.Num("offsetX", 0); if (x["image"] != null) { double up; (k, across, up) = Hung(x); box.Y -= up; }
                s.Back.Add((b, box, new SceneLayer(null, Math.Clamp(x.Num("zDistance", .8), .02, 1), k, k, across, 0, x["image"] != null ? x.Num("alpha", 1) : 1, repeat, null))); continue;
            }
            s.Back.Add((b, box, new SceneLayer(null, Math.Clamp(x.Num("zDistance", .8), .02, 1), x.Num("scaleX", k), x.Num("scaleY", k), x.Num("offsetX", 0), x.Num("offsetY", 0), x.Num("alpha", 1), repeat, null)));
        }
        return s;
    }

    /// <summary>A mod says where a picture of its scenery is by the middle of a screen that is 768 high. In Seasons the pictures stand on the ground line of the level instead. This is how large, how far to the right and how high they are there, in their own pixels, to look the same at the usual zoom.</summary>
    public static (double Scale, double Across, double Up) Hung(JsonObject layer)
    {
        const double zoom = .65, middle = 252, half = 683, sling = 434; double s = Math.Max(.01, layer.Num("scale", 1)), near = 1 - Math.Clamp(layer.Num("zDistance", .8), .02, 1);
        return (s / zoom, (half - near * sling + layer.Num("offsetX", 0)) / s, (middle - layer.Num("offsetY", 0)) / s);
    }

    /// <summary>Fills frame with the scenery as the whole-level view shows it. floor is where the ground line runs, and tide
    /// how far below that the water's surface is. Near pictures always move with the ground line, far ones only in some sceneries.
    /// clip carries the picture on beyond the frame.</summary>
    /// world is for games whose sceneries stand in the level itself: how many pixels one unit of the level has, and where its x of 0 is.
    public static void DrawBack(DrawingContext dc, Scene s, Rect frame, double floor, double tide = 0, Rect? clip = null, (double Unit, double Zero)? world = null)
    {
        if (Game.Now != Game.StarWars) { var c = clip ?? frame; var color = new SolidColorBrush(s.Sky); color.Freeze(); dc.DrawRectangle(color, null, c); Standing(dc, s.Back, frame, c, floor, tide, world); return; }
        var sky = new SolidColorBrush(s.Sky); sky.Freeze(); dc.DrawRectangle(sky, null, clip ?? frame); Layers(dc, s.Back, frame, clip ?? frame, s.Floor ? floor : null, tide);
    }
    public static void DrawFront(DrawingContext dc, Scene s, Rect frame, double floor, double tide = 0, Rect? clip = null, (double Unit, double Zero)? world = null)
    {
        if (Game.Now == Game.StarWars) { Layers(dc, s.Front, frame, clip ?? frame, floor, tide); return; }
        var c = clip ?? frame; double k = (world?.Unit ?? frame.Height / 5.92) * .005, low = s.Front.Count == 0 ? floor : s.Front.Where(l => !l.L.Tide).Select(l => floor + (l.Box.Bottom + l.L.Y) * l.L.ScaleY * k).DefaultIfEmpty(double.MaxValue).Max() - k;
        if (low < c.Bottom) { var ground = new SolidColorBrush(s.Ground); ground.Freeze(); dc.DrawRectangle(ground, null, new Rect(c.X, low, c.Width, c.Bottom - low)); } Standing(dc, s.Front, frame, c, floor, tide, world);
    }
    /// <summary>The sceneries of Seasons: every layer stands on the ground line and grows with the level. Going sideways, far ones move less, counted from the left edge. Measured in photos of the game.</summary>
    static void Standing(DrawingContext dc, List<(BitmapSource Image, Rect Box, SceneLayer L)> layers, Rect frame, Rect clip, double floor, double tide, (double Unit, double Zero)? world)
    {
        double unit = world?.Unit ?? frame.Height / 5.92, zero = world?.Zero ?? frame.X + frame.Width * .318, k = unit * .005; dc.PushClip(new RectangleGeometry(clip));
        foreach (var (image, box, l) in layers)
        {
            double w = box.Width * l.ScaleX * k, h = box.Height * l.ScaleY * k, x = frame.X + (1 - l.Z) * (zero - frame.X) + (box.X + l.X) * l.ScaleX * k, y = floor + (box.Y + l.Y) * l.ScaleY * k + (l.Tide ? tide : 0); if (w <= 0 || h <= 0 || l.Tide && double.IsNaN(tide)) continue;
            if (l.Alpha < 1) dc.PushOpacity(l.Alpha);
            if (l.Repeat && w > 2 * k) for (double at = x - Math.Ceiling((x - clip.X) / w) * w; at < clip.Right; at += w) dc.DrawImage(image, new Rect(at, y, w + .5 * k, h));
            else dc.DrawImage(image, new Rect(x, y, w, h));
            if (l.Below != null && y + h < clip.Bottom) { var below = new SolidColorBrush(Color.FromRgb((byte)l.Below[0], (byte)l.Below[1], (byte)l.Below[2])); below.Freeze(); double from = Math.Max(clip.Y, y + h - k); dc.DrawRectangle(below, null, new Rect(clip.X, from, clip.Width, clip.Bottom - from)); }
            if (l.Alpha < 1) dc.Pop();
        }
        dc.Pop();
    }
    static void Layers(DrawingContext dc, List<(BitmapSource Image, Rect Box, SceneLayer L)> layers, Rect frame, Rect clip, double? floor, double tide)
    {
        double k = frame.Height / 768, cx = frame.X + frame.Width / 2, cy = frame.Y + frame.Height / 2;
        void Fill(double[] c, double from, double to) { if (c != null && to > from) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)c[0], (byte)c[1], (byte)c[2])), null, new Rect(clip.X, from, clip.Width, to - from)); }
        dc.PushClip(new RectangleGeometry(clip)); double low = 0; BitmapSource lowest = null;
        foreach (var (image, box, l) in layers) // the list's order counts, not the distance
        {
            // A layer grows around the middle of its picture. The game counts that in whole pixels, so a picture one pixel wide grows to the right only.
            static double Start(double at, double size, double scale) => (Math.Floor(size / 2) + at) * (1 - scale) + at * scale;
            double w = box.Width * l.ScaleX * k, h = box.Height * l.ScaleY * k, x = cx + (l.X + Start(box.X, box.Width, l.ScaleX)) * k, y = cy + (floor is { } f ? (f - cy) * (1 - l.Z) : 0) + (l.Y + Start(box.Y, box.Height, l.ScaleY)) * k + (l.Tide ? tide : 0);
            if (w <= 0 || h <= 0) continue;
            if (l.Alpha < 1) dc.PushOpacity(l.Alpha);
            if (l.Repeat && w > 2 * k) for (double at = x - Math.Ceiling((x - clip.X) / w) * w; at < clip.Right; at += w) dc.DrawImage(image, new Rect(at, y, w + .5 * k, h));
            else dc.DrawImage(image, new Rect(x, y, w, h));
            Fill(l.Below, y + h - k, clip.Bottom); Fill(l.Above, clip.Y, y + k);
            if (l.Alpha < 1) dc.Pop(); else if (l.Repeat && floor != null && (lowest == null || y + h > low)) { low = y + h; lowest = image; }
        }
        // Far below the picture the game's camera never looks. The level editor does, so the last row goes on there.
        if (lowest != null && clip != frame && low < clip.Bottom)
        {
            var px = new byte[4]; lowest.CopyPixels(new Int32Rect(lowest.PixelWidth / 2, lowest.PixelHeight - 1, 1, 1), px, 4, 0); if (px[3] > 250) Fill(new double[] { px[2], px[1], px[0] }, low - 1, clip.Bottom);
        }
        dc.Pop();
    }

    // ---- objects ----------------------------------------------------------------------------------

    static readonly Color Water = Color.FromArgb(135, 34, 204, 253), Pull = Color.FromArgb(60, 160, 110, 255), Deadly = Color.FromArgb(60, 240, 60, 40);
    public Look GetLook(LevelObject o, Scene scene = null) { lock (gate) return Find(o, scene); }
    Look Find(LevelObject o, Scene scene)
    {
        var l = Find(o.Type, o.Extra.Text("themeTexture"), scene); if (l == null || o.Type.Contains(':')) return l;
        // Regions carry their size with them.
        double w = o.Extra.Num("width", 0), h = o.Extra.Num("height", 0), r = o.Extra.Num("radius", 0); if (w <= 0 && r <= 0 && !l.Area) return l;
        var key = $"{o.Type}|{w}|{h}|{r}"; if (looks.TryGetValue(key, out var a)) return a;
        a = new Look { Info = l.Info, Area = true, Unseen = !l.Info.Water || o.Type == Sea, Tint = l.Info.Water ? Water : o.Type.Contains("KILLBOX") ? Deadly : Pull };
        if (l.Info.Type == "circle")
        {
            a.Radius = r = r > 0 ? r : l.Radius; a.Box = new Rect(-r, -r, r * 2, r * 2);
            if (o.Type.EndsWith("_BUBBLE", StringComparison.Ordinal) && lib.Render("GUNGAN_BUBBLE_EFFECT") is { } top)
            {
                Rect At(string n) { var b = lib.Bounds(n); double k = r * .11 / Unit; return new Rect(b.X * k, b.Y * k, b.Width * k, b.Height * k); }
                a.Image = top; a.Box = At("GUNGAN_BUBBLE_EFFECT"); a.Under = lib.Render("BUBBLE_SIDE_EFFECT"); a.UnderBox = At("BUBBLE_SIDE_EFFECT"); a.Veil = true; a.Area = a.Unseen = false;
            }
            else if (!l.Info.Water && Dome() is { } dome) { double k = r * .988 * DomeSize / DomeRadius / 2; a.Image = dome; a.Box = new Rect(-k, -k, k * 2, k * 2); a.Veil = true; a.Area = a.Unseen = false; }
        }
        else { w = w > 0 ? w : l.Info.W; h = h > 0 ? h : l.Info.H; a.Box = new Rect(-w / 2, -h / 2, w, h); a.Outline = new Point[] { new(-w / 2, -h / 2), new(w / 2, -h / 2), new(w / 2, h / 2), new(-w / 2, h / 2) }; }
        return looks[key] = a;
    }
    public const string Sea = "BLOCK_SENSOR_BOX_WATER_MASSIVE";
    const double DomeRadius = 344, DomeSize = 2 * (DomeRadius + 46); BitmapSource domed;
    /// <summary>The edge of a pull of gravity: eight pictures of an arc, side by side.</summary>
    BitmapSource Dome()
    {
        if (domed != null || lib.Render("THEME_1_GRAVITY_SLICE") is not { } arc) return domed;
        return domed = Imaging.Compose((int)DomeSize, (int)DomeSize, dc =>
        {
            for (int i = 0; i < 8; i++) { dc.PushTransform(new RotateTransform(i * 45, DomeSize / 2, DomeSize / 2)); dc.DrawImage(arc, new Rect(0, DomeSize / 2 - arc.PixelHeight / 2.0, arc.PixelWidth, arc.PixelHeight)); dc.Pop(); }
        });
    }
    /// <summary>type is an object of the game, a character, or something from a mod. Null when it doesn't exist.</summary>
    public Look GetLook(string type, string texture = null, Scene scene = null) { lock (gate) return Find(type, texture, scene); }
    Look Find(string type, string texture, Scene scene)
    {
        type = Game.Same(type); var name = Catalog.Characters.FirstOrDefault(c => c.Id == type)?.Def ?? type; JsonObject own = null; string file = null;
        if (name.Contains(':')) { file = FileOf(name); own = Read(file); if (own == null) return null; name = Game.Same(own.Text("base") ?? (type.StartsWith("bird") ? Game.Now.Bird : type.StartsWith("enemy") ? Game.Now.Enemy : Game.Now.Block)); name = Catalog.Characters.FirstOrDefault(c => c.Id == name)?.Def ?? name; }
        if (!Catalog.Blocks.TryGetValue(name, out var info)) return null;
        // Plain pieces of ground take on the surface of whatever scenery the level has.
        if (!info.Themed) texture = null;
        else if (texture == null && Catalog.PlainGround(name)) texture = scene?.Texture ?? info.ThemeTexture;
        else texture ??= info.ThemeTexture ?? scene?.Texture;
        double tile = scene?.TextureScale ?? 1; var key = $"{type}|{texture}|{tile}"; if (looks.TryGetValue(key, out var l)) return l;

        double size = own?.Num("size", 1) ?? 1, px = info.Scale / Unit * size; var b = lib.Bounds(info.Sprite); if (b.IsEmpty) b = new Rect(-info.W / 2 / px, -info.H / 2 / px, info.W / px, info.H / px);
        l = new Look { Info = info, Image = lib.Render(info.Sprite), Box = new Rect(b.X * px, b.Y * px, b.Width * px, b.Height * px), Area = info.Material == "sensor" && info.Group == "sensorBlocks" && info.Sprite.StartsWith("GRAVITY_SENSOR") || info.Water };
        if (info.Plain && info.Width > 0) l.Box = new Rect(-info.Width * size / 2, -info.Height * size / 2, info.Width * size, info.Height * size); // stretched from a few real pieces
        if (info.Flip && l.Image is { } im) { var f = new TransformedBitmap(im, new ScaleTransform(-1, 1)); f.Freeze(); l.Image = f; l.Box = new Rect(-l.Box.Right, l.Box.Y, l.Box.Width, l.Box.Height); }
        if (info.Type == "circle") l.Radius = info.Radius * size;
        else
        {
            double w = (info.Width > 0 ? info.Width * size : l.Box.Width), h = (info.Height > 0 ? info.Height * size : l.Box.Height);
            l.Outline = (info.Verts ?? new[] { new[] { 0.0, 0 }, new[] { 1.0, 0 }, new[] { 1.0, 1 }, new[] { 0.0, 1 } }).Select(v => new Point(v[0] * w - w / 2, v[1] * h - h / 2)).ToArray();
        }
        if (own != null && Art(file, own) is { } art)
        {
            bool stretch = type.StartsWith("block"); double k = stretch ? 1 : Math.Clamp(own.Num("artScale", 1), .2, 4), fw = b.Width * k, fh = b.Height * k, fit = Math.Min(fw / art.PixelWidth, fh / art.PixelHeight);
            if (!stretch) { fw = art.PixelWidth * fit; fh = art.PixelHeight * fit; }
            l.Image = art; l.Box = new Rect(-fw * (.5 - own.Num("artX", 0)) * px, -fh * (.5 - own.Num("artY", 0)) * px, fw * px, fh * px);
        }
        else if (texture != null && lib.Texture(texture) is { } t && l.Image != null) l.Image = Surface(l, t, tile, info.Plain && info.Hidden);
        return looks[key] = l;
    }
    BitmapSource Art(string file, JsonObject o)
    {
        var name = (o["art"] is JsonObject a ? a.Text("normal") : o.Text("art")) ?? Path.GetFileNameWithoutExtension(file) + ".png";
        return Picture(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(file)), "art", Path.GetFileName(name)));
    }
    /// <summary>Ground pieces are plain shapes that the game fills with the scenery's texture. Ours: the loader brings the shape along, see Builder.AddGround.</summary>
    static BitmapSource Surface(Look l, BitmapSource texture, double scale, bool ours)
    {
        double k = Math.Min(220, 900 / Math.Max(l.Box.Width, l.Box.Height)), w = l.Box.Width * k, h = l.Box.Height * k, tile = texture.PixelWidth * scale * Game.Now.SlingPixel * k;
        var fill = new ImageBrush(texture) { TileMode = TileMode.Tile, Viewport = new Rect(w / 2, h / 2, tile, tile), ViewportUnits = BrushMappingMode.Absolute };
        return Imaging.Compose((int)Math.Ceiling(w), (int)Math.Ceiling(h), dc => { if (ours) { double r = .02 * k; dc.DrawRoundedRectangle(fill, null, new Rect(0, 0, w, h), r, r); return; } dc.PushOpacityMask(new ImageBrush(l.Image)); dc.DrawRectangle(fill, null, new Rect(0, 0, w, h)); dc.Pop(); });
    }
    public static void Draw(DrawingContext dc, Look l, double x, double y, double angle)
    {
        dc.PushTransform(new MatrixTransform(Place(x, y, angle)));
        if (l.Area)
        {
            var b = new SolidColorBrush(l.Tint); b.Freeze(); if (l.Round) dc.DrawEllipse(b, null, new Point(), l.Radius, l.Radius); else dc.DrawRectangle(b, null, l.Box);
        }
        else if (l.Image != null) dc.DrawImage(l.Image, l.Box);
        dc.Pop();
    }
    public static Matrix Place(double x, double y, double angle) { var m = Matrix.Identity; m.Rotate(angle * 180 / Math.PI); m.Translate(x, y); return m; }

    // ---- levels -----------------------------------------------------------------------------------

    /// <summary>What the camera shows of a level when it looks at everything, for a wide screen.</summary>
    /// <summary>What the player sees first: the slingshot and what is right of it.</summary>
    public Rect StartView(Level l) => l.View(o => GetLook(o) is { Counts: true } k ? (k.Radius > 0 ? k.Radius * 2 : k.Info.W, k.Radius > 0 ? k.Radius * 2 : k.Info.H) : null, true);
    public Rect View(Level l) => l.View(o => GetLook(o) is { Counts: true } k ? (k.Radius > 0 ? k.Radius * 2 : k.Info.W, k.Radius > 0 ? k.Radius * 2 : k.Info.H) : null);

    public void DrawSling(DrawingContext dc, Level l, bool front)
    {
        var n = (l.Side == "dark" ? "SLING_SHOT_DARK_01_" : "SLING_SHOT_01_") + (front ? "FRONT" : "BACK"); if (lib.Render(n) is not { } b || !lib.Sprites.TryGetValue(n, out var s)) return;
        // Both halves share the point the rubber band is tied to.
        double k = Game.Now.SlingPixel; dc.DrawImage(b, new Rect(l.SlingX - s.PivotX * k, l.SlingY - Game.Now.SlingUp - s.PivotY * k, s.W * k, s.H * k));
    }
    public void DrawBirds(DrawingContext dc, Level l)
    {
        if (Game.Now != Game.StarWars)
        {
            // The first one is drawn where it is shot from, the others where they wait.
            foreach (var (type, x, y, n) in l.Waiting(d => GetLook(d) is { } k ? (k.Box.Width, k.Box.Height) : (.2, .2), t => t)) if (GetLook(type) is { } b) Draw(dc, b, x, n == 1 ? l.SlingY - Game.Now.Height : y, 0);
            return;
        }
        for (int i = 0; i < l.Birds.Count; i++)
            if (GetLook(l.Birds[i]) is { } b) Draw(dc, b, l.SlingX - .0332 - (i == 0 ? 0 : .05 + .345 * i), i == 0 ? l.SlingY - .388 : l.SlingY - b.Radius, 0);
    }
    /// <summary>Everything between the far and the near pictures, in the order the game draws it.</summary>
    public void DrawObjects(DrawingContext dc, Level l, Scene scene, bool pieces = false)
    {
        var all = l.Objects.Select(o => (O: o, Look: GetLook(o, scene))).Where(x => x.Look != null && (pieces || !x.Look.Unseen)).OrderBy(x => x.Look.Z).ToList();
        void Depth(double from, double to) { foreach (var (o, look) in all) if (!look.Veil && look.Z >= from && look.Z < to) Draw(dc, look, o.X, o.Y, o.Angle); }
        Depth(double.MinValue, 1); foreach (var (o, look) in all) if (look.Under != null) dc.DrawImage(look.Under, Rect.Offset(look.UnderBox, o.X, o.Y));
        if (!pieces) { DrawSling(dc, l, false); DrawBirds(dc, l); }
        Depth(1, 60); if (!pieces) DrawSling(dc, l, true); DrawJoints(dc, l);
        foreach (var (o, look) in all) if (look.Veil) Draw(dc, look, o.X, o.Y, o.Angle);
        Depth(60, double.MaxValue);
    }
    /// <summary>The small ropes and screws where two objects are held together.</summary>
    public void DrawJoints(DrawingContext dc, Level l)
    {
        Dictionary<string, LevelObject> named = null;
        foreach (var j in l.Joints.OfType<JsonObject>())
        {
            int type = (int)j.Num("type", 0); if (!j.Flag("isDrawn") || type is not (2 or 3)) continue;
            named ??= l.Named();
            if (!named.TryGetValue(j.Text("end1", ""), out var a) || !named.TryGetValue(j.Text("end2", ""), out var b)) continue;
            var p = Place(a.X, a.Y, a.Angle).Transform(new Point(j.Num("x1", 0), j.Num("y1", 0))); var q = Place(b.X, b.Y, b.Angle).Transform(new Point(j.Num("x2", 0), j.Num("y2", 0)));
            var n = type == 2 ? "BLOCK_WOOD_COMBINE_1" : "BLOCK_SCREW_1"; if (lib.Render(n) is not { } mark) continue;
            double k = Game.Now.SlingPixel; var m = lib.Bounds(n); dc.PushTransform(new MatrixTransform(Place((p.X + q.X) / 2, (p.Y + q.Y) / 2, Math.Atan2(p.Y - q.Y, p.X - q.X)))); dc.DrawImage(mark, new Rect(m.X * k, m.Y * k, m.Width * k, m.Height * k)); dc.Pop();
        }
    }
    /// <summary>How far below the ground line the water's surface is. The highest big water box decides.</summary>
    /// <summary>How far below the ground line the water starts, so it is below 0 when the water is higher. In Seasons it belongs to the level and there may be none.</summary>
    public static double Tide(Level l) => Game.Now != Game.StarWars ? l.Water is { } w ? -w : double.NaN : l.Objects.Where(o => o.Type == Sea).Select(o => o.Y - o.Extra.Num("height", 4) / 2).Append(0).Min();
    /// <summary>A few objects on their own, as large as they fit.</summary>
    public BitmapSource Sketch(Stamp s, int w, int h)
    {
        var box = Rect.Empty; foreach (var o in s.Objects) if (GetLook(o) is { } l) box.Union(Shapes.Bounds(Shapes.Outline(l, o.X, o.Y, o.Angle)));
        if (box.IsEmpty) return null; double k = Math.Min(Math.Min((w - 6) / box.Width, (h - 6) / box.Height), 110);
        return Imaging.Compose(w, h, dc => { dc.PushTransform(new MatrixTransform(k, 0, 0, k, w / 2.0 - (box.X + box.Width / 2) * k, h / 2.0 - (box.Y + box.Height / 2) * k)); DrawObjects(dc, new Level { Objects = s.Objects, Joints = s.Joints }, null, true); dc.Pop(); });
    }
    public BitmapSource ScenePicture(string id, int w, int h) => Picture(new Level { Theme = id, Birds = new(), Objects = new() }, w, h);
    /// <summary>A picture of the whole level, or of the part in at.</summary>
    public BitmapSource Picture(Level l, int w, int h, Rect? at = null) => Picture(l, w, h, at, false, false);
    /// <summary>grid adds lines with numbers and shows invisible regions. pieces leaves out the scenery.</summary>
    public BitmapSource Picture(Level l, int w, int h, Rect? at, bool grid, bool pieces, IReadOnlyList<double> shots = null, bool sling = false)
    {
        sling |= grid || pieces;
        var view = at ?? View(l); var scene = GetScene(l.Theme); double k = h / view.Height; var frame = new Rect(0, 0, w, h);
        return Imaging.Compose(w, h, dc =>
        {
            double tide = Tide(l) * k; if (pieces) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(226, 232, 240)), null, frame); if (l.Ground && view.Bottom > 0) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(148, 163, 184)), null, new Rect(0, Math.Max(0, -view.Y * k), w, view.Bottom * k)); } else DrawBack(dc, scene, frame, -view.Y * k, tide, null, (k, w / 2.0 - (view.X + view.Width / 2) * k));
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, w / 2.0 - (view.X + view.Width / 2) * k, -view.Y * k)); if (sling) { DrawSling(dc, l, false); DrawBirds(dc, l); }
            DrawObjects(dc, l, scene, pieces || grid); if (sling) DrawSling(dc, l, true); dc.Pop();
            if (!pieces) DrawFront(dc, scene, frame, -view.Y * k, tide, null, (k, w / 2.0 - (view.X + view.Width / 2) * k)); if (grid) Grid(dc, view, k, w, h);
            foreach (var angle in shots ?? []) Arc(dc, l, scene, angle, view, k);
        });
    }
    /// <summary>A line for every unit, with its number at the edge. x counts to the right, heights upwards.</summary>
    /// <summary>The way a bird flies when nothing uses its power: a dotted line up to the first thing it hits.</summary>
    void Arc(DrawingContext dc, Level l, Scene scene, double angle, Rect view, double k)
    {
        var (hit, end) = Flight.Hits(l, o => GetLook(o, scene), angle); var light = new SolidColorBrush(Color.FromRgb(255, 255, 255)); var dark = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)); Point P(double t) { var p = Flight.At(l, angle, t); return new((p.X - view.X) * k, (p.Y - view.Y) * k); }
        for (double t = .05; t < end; t += .08) { dc.DrawEllipse(light, new Pen(dark, 1), P(t), 3, 3); } var last = P(end); if (hit != null) dc.DrawEllipse(null, new Pen(light, 2), last, Flight.Radius * k, Flight.Radius * k);
        var text = new FormattedText($"{angle:0.#}\u00b0", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 14, light, 1); var top = Enumerable.Range(1, (int)(end / .05)).Select(i => P(i * .05)).DefaultIfEmpty(last).MinBy(p => p.Y); dc.DrawRoundedRectangle(dark, null, new Rect(top.X - text.Width / 2 - 5, top.Y - 28, text.Width + 10, 20), 4, 4); dc.DrawText(text, new Point(top.X - text.Width / 2, top.Y - 28));
    }
    static void Grid(DrawingContext dc, Rect view, double k, int w, int h)
    {
        Pen P(byte a, double t) { var p = new Pen(new SolidColorBrush(Color.FromArgb(a, 0, 0, 0)), t); p.Freeze(); return p; } Pen thin = P(45, 1), thick = P(120, 1), zero = P(220, 2); double step = k >= 45 ? .5 : k >= 14 ? 1 : 5;
        void Label(string s, double x, double y) { var t = new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 13, Brushes.White, 1); dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), null, new Rect(x, y, t.Width + 8, t.Height + 2)); dc.DrawText(t, new Point(x + 4, y + 1)); }
        for (double v = Math.Ceiling(view.Left / step) * step; v < view.Right; v += step) { double x = Math.Round((v - view.Left) * k) + .5; bool full = Math.Abs(v - Math.Round(v)) < 1e-6; dc.DrawLine(Math.Abs(v) < 1e-6 ? zero : full ? thick : thin, new Point(x, 0), new Point(x, h)); }
        for (double v = Math.Ceiling(view.Top / step) * step; v < view.Bottom; v += step) { double y = Math.Round((v - view.Top) * k) + .5; bool full = Math.Abs(v - Math.Round(v)) < 1e-6; dc.DrawLine(Math.Abs(v) < 1e-6 ? zero : full ? thick : thin, new Point(0, y), new Point(w, y)); }
        double label = Math.Max(1, step); for (double v = Math.Ceiling(view.Left / label) * label; v < view.Right; v += label) Label($"{v:0}", (v - view.Left) * k + 2, h - 20); for (double v = Math.Ceiling(view.Top / label) * label; v < view.Bottom - .2; v += label) Label($"{Math.Abs(v) * -Math.Sign(v):0}", 2, (v - view.Top) * k + 1);
    }
}
