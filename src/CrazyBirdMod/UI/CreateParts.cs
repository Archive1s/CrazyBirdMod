using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrazyBirdMod.Core;
using Microsoft.Win32;

namespace CrazyBirdMod.UI;

/// <summary>One tile for every picture of a bird, enemy or block. Click or drop a file to change it.</summary>
public sealed class Pics : StackPanel
{
    readonly Mod mod; readonly string id, kind, definition; readonly Action changed; readonly WrapPanel tiles = new();

    public Pics(Mod mod, string file, string kind, string definition, Action changed, Button tryIt)
    {
        this.mod = mod; id = Path.GetFileNameWithoutExtension(file); this.kind = kind; this.definition = definition; this.changed = changed;
        Children.Add(tiles);
        var buttons = Ui.H(6, tryIt, Ui.Button("Recolour the original", () => { if (Recolor.Show(definition, FileFor)) Redraw(); }, null, "\uE790"));
        Children.Add(buttons.Pad(0, 12, 0, 14)); Draw();
        void Back(object s, EventArgs e) => Draw(); // a picture may have been changed in a paint program meanwhile
        Loaded += (_, _) => Application.Current.MainWindow.Activated += Back; Unloaded += (_, _) => Application.Current.MainWindow.Activated -= Back;
    }
    string FileFor(string state) => Path.Combine(mod.Dir, "art", id + (state == "normal" ? "" : "_" + state) + ".png");
    string Original(string state)
    {
        var info = Catalog.Blocks[definition]; var c = Catalog.Characters.FirstOrDefault(c => c.Def == definition);
        return state switch { "normal" => info.Sprite, "button" => c?.Button, "portrait" => c?.Portrait, _ => Catalog.States.GetValueOrDefault(definition)?.GetValueOrDefault(state) };
    }
    void Redraw() { Draw(); changed(); }
    void Draw()
    {
        tiles.Children.Clear();
        foreach (var (state, name, _) in Art.For(kind))
        {
            bool own = File.Exists(FileFor(state)); var size = state == "normal" ? 104.0 : 68;
            var pic = Thumbs.FileOr(own ? FileFor(state) : null, Original(state), size - 16, size - 16); pic.Opacity = own || state == "normal" ? 1 : .38;
            var label = Ui.Text(kind == "blocks" && state == "damaged" ? "Cracked" : name, 11.5, soft: !own); label.TextAlignment = TextAlignment.Center;
            var box = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(9), Child = pic }.Use(Border.BackgroundProperty, "Side");
            var b = new Button { Style = (Style)Application.Current.FindResource("Ghost"), Content = Ui.V(5, box, label), Padding = new Thickness(4, 5, 4, 5), VerticalAlignment = VerticalAlignment.Bottom, AllowDrop = true }.Name(name + " picture").Tip(own ? "Click for more, or drop another picture here" : "Click or drop a picture here");
            b.Click += (_, _) => { var m = Menu(state, own); m.PlacementTarget = b; m.IsOpen = true; }; b.ContextMenu = Menu(state, own);
            b.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 && CreatePage.IsPicture(f[0])) { e.Handled = true; Ui.Guard(() => Use(state, f[0])); } };
            tiles.Children.Add(b);
        }
    }
    ContextMenu Menu(string state, bool own)
    {
        var c = new ContextMenu(); void Add(string n, Action a) { var i = new MenuItem { Header = n }; i.Click += (_, _) => Ui.Guard(a); c.Items.Add(i); }
        Add(own ? "Choose another picture" : "Choose a picture", () => { if (Ask() is { } f) Use(state, f); });
        if (own) Add("Cut out the background", () => { Imaging.SavePng(Art.CutOut(Imaging.Load(FileFor(state))), FileFor(state)); Redraw(); });
        Add("Edit in Paint", () => { if (!own) SaveOriginal(state); Redraw(); Process.Start(new ProcessStartInfo("mspaint.exe", $"\"{FileFor(state)}\"") { UseShellExecute = true }); });
        if (own) Add("Remove", () => { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(FileFor(state), Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); Redraw(); });
        return c;
    }
    void SaveOriginal(string state)
    {
        if (State.Sprites.Render(Original(state) ?? Original("normal")) is not { } b) throw new ModException("The original picture can't be read.");
        Directory.CreateDirectory(Path.Combine(mod.Dir, "art")); Imaging.SavePng(b, FileFor(state));
    }
    void Use(string state, string file)
    {
        // The other pictures only count next to a normal one.
        if (state != "normal" && !File.Exists(FileFor("normal"))) SaveOriginal("normal");
        Art.Save(file, FileFor(state), true); Redraw();
    }

    public static string Ask()
    {
        var d = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.tif;*.tiff" }; return d.ShowDialog() == true ? d.FileName : null;
    }
}

/// <summary>Plays one sound at a time.</summary>
public static class Player
{
    static readonly MediaPlayer player = new(); static Button now;
    static Player() { player.MediaEnded += (_, _) => Stop(); player.MediaFailed += (_, _) => Stop(); }
    static void Icon(Button b, string glyph) { if (b?.Content is StackPanel p) { ((TextBlock)p.Children[0]).Text = glyph; ((TextBlock)p.Children[1]).Text = glyph == "\uE768" ? "Play" : "Stop"; } }
    public static void Stop() { player.Close(); Icon(now, "\uE768"); now = null; }
    public static Button Button(Func<string> file, string style = null)
    {
        Button b = null; b = Ui.Button("Play", () => { bool same = now == b; Stop(); if (same) return; now = b; Icon(b, "\uE71A"); player.Open(new Uri(file())); player.Play(); }, style, "\uE768"); b.MinWidth = 92; b.Unloaded += (_, _) => { if (now == b) Stop(); }; return b;
    }
}

public sealed partial class CreatePage
{
    static string ArtCode(Mod m, string file) => Builder.SpriteName(m, file);
    static Image Big(ImageSource s, double w, double h) { var i = new Image { Source = s, MaxWidth = w, MaxHeight = h, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }
    static Border Frame(UIElement child, double h = double.NaN) => new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(14), Height = h, Child = child }.Use(Border.BackgroundProperty, "Side");
    static Button Left(Button b) { b.HorizontalAlignment = HorizontalAlignment.Left; return b; }

    // ---- pictures -------------------------------------------------------------------------------------
    static IEnumerable<PickItem> AllPictures() => State.Sprites.Names.Order(StringComparer.Ordinal).Select(n => new PickItem(n, Catalog.Pretty(n + "_"), n, PictureGroup(n)));
    public static string PictureGroup(string n) => n.Split('_')[0] switch
    {
        "BIRD" => "Birds and pigs", "TARGET" or "PIGLETTE" => "Enemies", "BLOCK" or "BLOCKS" => "Blocks", "THEME" or "NABOO" or "TATOOINE" or "KAMINO" or "CORUSCANT" or "GUNGAN" or "TEXTURE" => "Scenery", "ABILITY" => "Badges", "BTN" or "BUTTON" or "MENU" or "ICON" => "Menus", "LEVEL" or "PLANET" => "Level map",
        "PARTICLE" or "BUFF" or "SMOKE" or "SPARK" or "EXPLOSION" => "Effects", "PORTRAIT" or "SHOP" => "Shop", _ => "Other",
    };
    string AddPicture()
    {
        int how = Dialogs.Choose("Add a picture", ("Replace one of the game's", "Pick a picture from the game and give it a new look."), ("Add a new one", "For your own scenery and scripts.")); if (how < 0) return null;
        if (how == 0)
        {
            if (Picker.Show("Which picture?", AllPictures()) is not { } id) return null;
            var to = Path.Combine(mod.Dir, "art", "replace", id + ".png"); Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (!File.Exists(to)) Imaging.SavePng(State.Sprites.Render(id) ?? throw new ModException("This picture can't be read."), to); // start from the original
            return to;
        }
        if (Pics.Ask() is not { } f) return null; var file = Free("art", Path.GetFileNameWithoutExtension(f), ".png"); Art.Save(f, file, false); return file;
    }
    FrameworkElement PictureEditor(string file)
    {
        var id = Path.GetFileNameWithoutExtension(file); bool replaces = Path.GetFileName(Path.GetDirectoryName(file)) == "replace"; var now = Imaging.TryLoad(file);
        FrameworkElement Side(string name, BitmapSource b) => Ui.V(7, Frame(b == null ? Ui.Text("Can't be shown", soft: true) : Big(b, 300, 220), 250), Ui.Text(b == null ? name : $"{name}, {b.PixelWidth} x {b.PixelHeight}", 12.5, soft: true));
        var p = Ui.V(0, Ui.Text(replaces ? Catalog.Pretty(id) : id, 18, bold: true).Pad(0, 0, 0, 12));
        if (replaces) { var both = Ui.Cols("* 14 *", Side("Original", State.Sprites.Render(id)), null, Side("Yours", now)); p.Children.Add(both); } else p.Children.Add(Side("Size", now));
        void Again() { RefreshRow(file); Show(PictureEditor(file)); }
        p.Children.Add(Ui.H(6, Ui.Button("Choose a picture", () => { if (Pics.Ask() is { } f) { Art.Save(f, file, false); Again(); } }, "Primary"), Ui.Button("Edit in Paint", () => Process.Start(new ProcessStartInfo("mspaint.exe", $"\"{file}\"") { UseShellExecute = true })), Ui.Button("Cut out the background", () => { Imaging.SavePng(Art.CutOut(Imaging.Load(file)), file); Again(); })).Pad(0, 16));
        p.Children.Add(Ui.Text(replaces ? "Any size works. It is fitted to the size of the original." : $"Its name in scripts is {ArtCode(mod, file)}.", 12.5, soft: true).Pad(0, 14)); return p;
    }
    void RefreshRow(string file)
    {
        if (list.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == file)?.Content is Grid g) { g.Children.RemoveAt(0); g.Children.Insert(0, Thumbs.FileOr(file, null, 36, 36)); }
    }

    // ---- sounds ---------------------------------------------------------------------------------------
    static string AskSound() { var d = new OpenFileDialog { Title = "Choose a sound", Filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac" }; return d.ShowDialog() == true ? d.FileName : null; }
    string AddSound()
    {
        int how = Dialogs.Choose("Add a sound", ("Replace one of the game's", "Pick a sound or a piece of music from the game and swap it."), ("Add a new one", "For your own birds, sceneries and scripts.")); if (how < 0) return null;
        string id = null; if (how == 0 && (id = Picker.Show("Which sound?", Picker.Sounds())) == null) return null;
        if (AskSound() is not { } f) return null;
        var to = how == 0 ? Path.Combine(mod.Dir, "sounds", "replace", id + ".mp3") : Free("sounds", Path.GetFileNameWithoutExtension(f), ".mp3"); Audio.ToMp3(f, to); return to;
    }
    public static string GameSound(string id) => Path.Combine(State.Profile.GamePath, "data", Catalog.Sounds[id].Replace('/', '\\'));
    FrameworkElement SoundEditor(string file)
    {
        var id = Path.GetFileNameWithoutExtension(file); bool replaces = Path.GetFileName(Path.GetDirectoryName(file)) == "replace"; var p = Ui.V(0, Ui.Text(replaces ? Picker.SoundName(id) : id, 18, bold: true).Pad(0, 0, 0, 10));
        if (replaces && Catalog.Sounds.ContainsKey(id)) p.Children.Add(Ui.Row("Original", null, Player.Button(() => GameSound(id))));
        p.Children.Add(Ui.Row("Yours", null, Player.Button(() => file)));
        p.Children.Add(Left(Ui.Button("Choose another file", () => { if (AskSound() is { } f) { Player.Stop(); Audio.ToMp3(f, file); } })).Pad(0, 14));
        p.Children.Add(Ui.Text(replaces ? "Any .mp3 or .wav file works." : $"Pick it in the bird and scenery editors, or play it in a script with CBM.play(\"{ModStore.Slug(id)}\").", 12.5, soft: true).Pad(0, 14)); return p;
    }

    // ---- sceneries ------------------------------------------------------------------------------------
    FrameworkElement SceneryEditor(Doc doc)
    {
        int turn = 0; var view = new Image { Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality); var f = new Form(doc.Data, () => { doc.Touch(); Preview(); });
        void Preview()
        {
            int mine = ++turn; var data = doc.Data.DeepClone().AsObject(); var m = mod;
            Thumbs.Run(() => { if (mine != turn) return null; var pt = State.Painter(m); var s = pt.GetScene(data); return Imaging.Compose(1088, 612, dc => { Painter.DrawBack(dc, s, new Rect(0, 0, 1088, 612), 506); Painter.DrawFront(dc, s, new Rect(0, 0, 1088, 612), 506); }); }, b => { if (mine == turn && b != null) view.Source = b; });
        }
        f.Add(new Border { CornerRadius = new CornerRadius(9), MinHeight = 380, Child = view }.Use(Border.BackgroundProperty, "Side")); f.Add(Left(Try("themes", doc)).Pad(0, 12, 0, 12));
        NameBox(f, doc); f.Pick("base", "Based on", "Its ground, foreground and anything you don't change.", Sceneries, null, after: () => { Edit(); }, show: Catalog.ThemeName);
        IEnumerable<PickItem> Music() => ModSounds().Where(s => s.Group is "This mod" or "Ambience" or "Music").Concat(Picker.Sounds().Where(s => s.Id.StartsWith("music", StringComparison.OrdinalIgnoreCase)));
        f.Pick("music", "Music", null, () => Music().DistinctBy(s => s.Id), null, "Same as the original", show: SoundLabel);
        var sky = Catalog.Scenery.GetValueOrDefault(Game.Same(doc.Data.Text("base", "")))?.Sky ?? new double[] { 0, 0, 0 }; if (doc.Data["sky"] is JsonArray { Count: 3 } own) sky = own.Select(x => x.Number()).ToArray();
        f.Add(Ui.Row("Sky colour", null, new ColorBox(Color.FromRgb((byte)sky[0], (byte)sky[1], (byte)sky[2]), c => { doc.Data["sky"] = new JsonArray(c.R, c.G, c.B); doc.Touch(); Preview(); })));
        f.Switch("keepFront", "Keep the ground picture", "The grass, sand or floor in front of the level.", true);
        var box = new StackPanel(); f.Add(box);
        void Draw()
        {
            box.Children.Clear(); box.Children.Add(Ui.Heading("Background")); var all = doc.Data["layers"] as JsonArray;
            if (all == null)
            {
                box.Children.Add(Ui.Text("It still has the original background. Change it by copying the original layers or starting with an empty sky.", soft: true));
                box.Children.Add(Ui.H(6, Ui.Button("Copy the original layers", () => { doc.Data["layers"] = OriginalLayers(Game.Same(doc.Data.Text("base", Game.Now.Scenery))); doc.Touch(); Draw(); Preview(); }), Ui.Button("Start empty", () => { doc.Data["layers"] = new JsonArray(); doc.Touch(); Draw(); Preview(); })).Pad(0, 10)); return;
            }
            foreach (var o in all.OfType<JsonObject>().ToList())
            {
                var layer = o; void Changed() { doc.Touch(); Preview(); } var form = new Form(o, Changed); bool open = opened.Contains(o); var img = o.Text("image"); var name = img ?? Catalog.Pretty((o.Text("sprite") ?? "Nothing") + "_");
                var head = Ui.Cols("52 * auto auto", Thumbs.FileOr(img == null ? null : Path.Combine(mod.Dir, "art", img), o.Text("sprite"), 44, 32), new Button { Style = (Style)Application.Current.FindResource("Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, Content = Ui.Text(name, 14, wrap: false) }.Name(name),
                    Ui.IconButton(open ? "\uE70E" : "\uE70D", open ? "Close" : "Change", () => Toggle(layer)), Ui.IconButton("\uE711", "Remove", () => { all.Remove(layer); doc.Touch(); Draw(); Preview(); }));
                ((Button)head.Children[1]).Click += (_, _) => Toggle(layer);
                if (open)
                {
                    form.Slider("zDistance", "Distance", "1 is the horizon. Closer layers move more with the camera.", .02, 1, .01, .8); form.Slider("scale", "Size", null, .05, 6, .05); form.Slider("offsetX", "Sideways", null, -1200, 1200, 5, 0); form.Slider("offsetY", "Up and down", null, -800, 800, 5, 0);
                    form.Slider("alpha", "Visibility", null, .05, 1, .05); form.Slider("velX", "Drift", "Like clouds in the wind.", -200, 200, 5, 0);
                    bool repeats = o["flags"] is not JsonArray fl || fl.Any(v => v?.ToString() == "H_REPEAT"); form.Add(Ui.Row("Repeats sideways", null, Ui.Switch(repeats, on => { o["flags"] = on ? new JsonArray("", "H_REPEAT") : new JsonArray("", ""); Changed(); })));
                }
                box.Children.Add(new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 7, 8, 7), Margin = new Thickness(0, 3, 0, 3), Child = Ui.V(0, head, form.Panel) }.Use(Border.BackgroundProperty, "Side"));
            }
            box.Children.Add(Ui.H(6, Ui.Button("Add your picture", () => { if (Pics.Ask() is { } p) { var to = Free("art", Path.GetFileNameWithoutExtension(p), ".png"); Art.Save(p, to, false); NewLayer(new JsonObject { ["image"] = Path.GetFileName(to) }); } }, null, "\uE710"),
                Ui.Button("Add one from the game", () => { if (Picker.Show("Choose a picture", AllPictures().Where(p => p.Group is "Scenery" or "Level map" or "Blocks")) is { } s) NewLayer(new JsonObject { ["sprite"] = s, ["flags"] = new JsonArray("", "") }); }, null, "\uE710")).Pad(0, 10));
        }
        void NewLayer(JsonObject o) { o["zDistance"] = .7; ((JsonArray)doc.Data["layers"]).Add(o); opened.Add(o); doc.Touch(); Draw(); Preview(); }
        void Toggle(JsonObject o) { if (!opened.Remove(o)) opened.Add(o); Draw(); }
        Draw(); Preview(); return f.Panel;
    }
    readonly HashSet<JsonObject> opened = new();
    /// <summary>The game's sceneries and those of mods.</summary>
    public static IEnumerable<PickItem> Sceneries(Mod self) => State.Mods.OrderBy(m => m.Id == self.Id ? 0 : 1).SelectMany(m => m.Items("themes").Select(f => (M: m, F: f, I: Picker.OwnItem(m, self, "themes", f)))).Select(x => new PickItem(x.I.Id, x.I.Name, Group: x.M.Name, Draw: () => State.Painter(self).ScenePicture(x.I.Id, 320, 180), Key: $"{x.F}|{File.GetLastWriteTimeUtc(x.F).Ticks}")).Concat(Sceneries().Select(s => s with { Group = Game.Now.Short }));
    static IEnumerable<PickItem> Sceneries() => Catalog.Themes.Select(t => new PickItem(t, Catalog.ThemeName(t), Draw: () => State.Painter(null).ScenePicture(t, 320, 180)));
    static JsonArray OriginalLayers(string theme)
    {
        var a = new JsonArray();
        foreach (var l in Catalog.Scenery[Catalog.Scenery.ContainsKey(theme) ? theme : Game.Now.Scenery].Back.OrderByDescending(l => l.Z))
        {
            var o = new JsonObject { ["sprite"] = l.Sprite, ["zDistance"] = l.Z, ["offsetX"] = l.X, ["offsetY"] = l.Y, ["flags"] = l.Repeat ? new JsonArray("OVERSTRETCH_ANCHOR_V", "H_REPEAT") : new JsonArray("OVERSTRETCH_ANCHOR_V") };
            if (l.ScaleX == l.ScaleY) o["scale"] = l.ScaleX; else { o["scaleX"] = l.ScaleX; o["scaleY"] = l.ScaleY; }
            if (l.Alpha != 1) o["alpha"] = l.Alpha; a.Add(o);
        }
        return a;
    }

    // ---- levels ---------------------------------------------------------------------------------------
    string NewLevel()
    {
        const string surprise = "surprise"; int seed = Environment.TickCount; Level Invent() => new Architect(new Random(seed)).Level("", seed % 3 == 0 && Game.Now.Sides ? "dark" : "light");
        var start = Picker.Show("Start from", Levels.Items().Prepend(new PickItem(surprise, "A surprise", Group: "New", Draw: () => State.Painter(null).Picture(Invent(), 320, 180), Key: surprise + seed)).Prepend(new PickItem("", "Empty level", Group: "New", Draw: () => State.Painter(null).Picture(new Level(), 320, 180))), ""); if (start == null) return null;
        if (Dialogs.Ask("New level", "Name", start is "" or surprise ? "" : Levels.Name(start) + " remix", "Create") is not { } name) return null;
        var l = start == "" ? new Level() : start == surprise ? Invent() : Levels.Read(start); l.Name = name; var file = Free("levels", name, ".json"); Json.Write(file, l.ToJson()); return file;
    }
    void OpenLevel(string file) { Doc.FlushAll(); MainWindow.Current.Cover(new LevelEditor(mod, file, () => { MainWindow.Current.Cover(null); Fill(file); })); }
    FrameworkElement LevelInfo(Doc doc)
    {
        var level = Level.FromJson(doc.Data); var view = new Image { Stretch = Stretch.Uniform, Cursor = Cursors.Hand }; RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality); var m = mod;
        view.MouseLeftButtonUp += (_, _) => OpenLevel(doc.File); Thumbs.Run(() => State.Painter(m).Picture(level, 1088, 612), b => view.Source = b);
        // The picture keeps its shape while it is still being drawn.
        var frame = new Border { CornerRadius = new CornerRadius(9), Child = view }.Use(Border.BackgroundProperty, "Side"); frame.SizeChanged += (_, e) => { if (e.WidthChanged) frame.Height = e.NewSize.Width * 9 / 16; };
        var f = new Form(doc.Data, doc.Touch); f.Add(frame);
        var play = Ui.Button("Try it", () => MainWindow.Current.Try(mod, doc.File), null, "\uE768");
        f.Add(Ui.H(6, Ui.Button("Open the level editor", () => OpenLevel(doc.File), "Primary", "\uE70F"), play).Pad(0, 12, 0, 12)); NameBox(f, doc);
        int enemies = level.Objects.Count(o => o.Type.StartsWith("enemy") || Catalog.Blocks.GetValueOrDefault(o.Type)?.Goal == true);
        f.Add(Ui.Text($"{level.Birds.Count} birds, {enemies} enemies and {level.Objects.Count - enemies} other objects. It plays in {SceneryName(level.Theme)}.", soft: true).Pad(0, 6));
        if (enemies == 0) f.Add(Ui.Text("It needs at least one enemy, or it can't be finished.").Use(TextBlock.ForegroundProperty, "Bad").Pad(0, 8));
        return f.Panel;
    }

    // ---- scripts --------------------------------------------------------------------------------------
    string NewScript()
    {
        if (Picker.Show("New script", ScriptHelp.Examples.Select(e => new PickItem(e.Name, e.Name, About: e.About))) is not { } id) return null; var e = ScriptHelp.Examples.First(x => x.Name == id);
        if (Dialogs.Ask("New script", "File name", id == "Empty" ? "main" : ModStore.Slug(id), "Create") is not { } name) return null;
        var file = Free("scripts", name, ".lua"); File.WriteAllText(file, e.Code.ReplaceLineEndings("\r\n")); return file;
    }
    FrameworkElement ScriptEditor(string file)
    {
        var problem = Ui.Text("", 13); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) }; bool dirty = false;
        var t = new TextBox { Text = File.ReadAllText(file), AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, MinHeight = 420, MaxHeight = 620, Padding = new Thickness(12, 10, 12, 10), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap }.Name("Script");
        void Check()
        {
            var bad = LuaCheck.Problem(t.Text); problem.Text = bad == null ? "No mistakes found" : $"Line {bad.Value.Line}: {bad.Value.Text}"; problem.Use(TextBlock.ForegroundProperty, bad == null ? "Soft" : "Bad");
        }
        void Write() { timer.Stop(); if (dirty) { dirty = false; Ui.Guard(() => File.WriteAllText(file, t.Text)); } }
        timer.Tick += (_, _) => { Write(); Check(); }; t.TextChanged += (_, _) => { dirty = true; timer.Stop(); timer.Start(); }; t.Unloaded += (_, _) => { if (File.Exists(file)) Write(); }; Doc.Flushing += Flush; t.Unloaded += (_, _) => Doc.Flushing -= Flush; void Flush() { if (File.Exists(file)) Write(); }
        t.PreviewKeyDown += (_, e) => { if (e.Key == Key.Tab && Keyboard.Modifiers == 0) { t.SelectedText = "  "; t.CaretIndex += 2; t.SelectionLength = 0; e.Handled = true; } };
        problem.MouseLeftButtonUp += (_, _) => { if (LuaCheck.Problem(t.Text) is { } b) { t.Focus(); int l = Math.Clamp(b.Line - 1, 0, t.LineCount - 1); t.Select(t.GetCharacterIndexFromLineIndex(l), t.GetLineLength(l)); t.ScrollToLine(l); } };
        var help = Ui.Button("Insert", () =>
        {
            if (Picker.Show("Things scripts can do", ScriptHelp.Parts.Select(x => new PickItem(x.Name, x.Name, Group: x.Group, About: x.About))) is not { } id) return;
            var code = ScriptHelp.Parts.First(x => x.Name == id).Code.ReplaceLineEndings("\r\n"); t.Focus(); t.SelectedText = code; t.CaretIndex = t.SelectionStart + code.Length; t.SelectionLength = 0;
        }, null, "\uE710").Tip("A list of everything scripts can do, ready to paste");
        Check(); var p = Ui.V(10, Ui.Cols("* auto", Ui.Text(Path.GetFileName(file), 18, bold: true), help), t, problem); return p;
    }

    // ---- details --------------------------------------------------------------------------------------
    FrameworkElement About()
    {
        var info = mod.Info; void Save() { mod.SaveInfo(); } var f = new Form(info, Save); var icon = new ContentControl { Focusable = false }; void Icon() { mod.IconFile = File.Exists(Path.Combine(mod.Dir, "icon.png")) ? Path.Combine(mod.Dir, "icon.png") : null; icon.Content = ModsPage.Icon(mod, 84); } Icon();
        f.Add(Ui.H(18, icon, Ui.V(8, Ui.Text("Icon", 14, bold: true), Ui.H(6, Ui.Button("Choose a picture", () => { if (Pics.Ask() is { } p) { Imaging.SavePng(Art.Square(Imaging.TryLoad(p) ?? throw new ModException("That isn't a picture.")), Path.Combine(mod.Dir, "icon.png")); Icon(); } }), Ui.Button("Remove", () => { File.Delete(Path.Combine(mod.Dir, "icon.png")); Icon(); })))).Pad(0, 0, 0, 14));
        f.Text("name", "Name"); f.Text("author", "Made by"); f.Text("version", "Version"); f.Text("about", "Description", "What does it do?", true);
        f.Heading("Works with"); f.Add(GamesRow(mod, Save)); Names("requires", "Needs", "These have to be switched on too."); Names("conflicts", "Clashes with", "These can't be switched on at the same time.");
        void Names(string key, string label, string about)
        {
            string[] Now() => (info[key] as JsonArray ?? []).Select(x => x?.ToString()).ToArray(); var b = new Button(); void Show() { var n = Now(); b.Content = n.Length == 0 ? "None" : string.Join(", ", n.Select(i => State.Mods.FirstOrDefault(m => m.Id == i)?.Name ?? i)); }
            b.Click += (_, _) => Ui.Guard(() =>
            {
                var others = State.Mods.Where(m => m != mod).ToList(); if (others.Count == 0) throw new ModException("There are no other mods yet.");
                var on = Dialogs.Tick(label, others.Select(m => (m.Id, m.Name)), Now()); if (on == null) return; if (on.Count == 0) info.Remove(key); else info[key] = new JsonArray(on.Select(x => (JsonNode)x).ToArray()); Save(); Show();
            }); Show(); b.MinWidth = 200; b.MaxWidth = 300; f.Add(Ui.Row(label, about, b));
        }
        f.Heading("Settings for players"); f.Add(Ui.Text("Switches, sliders and lists that show up on the Mods page and in the game's menu. Scripts read them with CBM.setting.", soft: true).Pad(0, 0, 0, 6)); f.Add(SettingsDesigner());
        f.Add(Ui.H(6, Ui.Button("Compile", () => { Doc.FlushAll(); State.ReloadMods(); ModsPage.Compile(State.Mods.First(m => m.Id == mod.Id)); }, "Primary", "\uE8B7"), Ui.Button("Open folder", () => ModsPage.Folder(mod.Dir), null, "\uE838")).Pad(0, 26)); return f.Panel;
    }
    /// <summary>Which games a mod is for. One of them always stays ticked.</summary>
    public static FrameworkElement GamesRow(Mod m, Action save)
    {
        var b = new Button { MinWidth = 200, MaxWidth = 300 }; void Show() => b.Content = m.GameNames; Show();
        b.Click += (_, _) => Ui.Guard(() =>
        {
            var on = Dialogs.Tick("Games", Game.All.Select(g => (g.Id, g.Name)), m.Games.Select(g => g.Id)); if (on == null) return; if (on.Count == 0) throw new ModException("A mod has to be for one game at least.");
            m.Games = Game.All.Where(g => on.Contains(g.Id)).ToList(); m.Info["games"] = new JsonArray(m.Games.Select(g => (JsonNode)g.Id).ToArray()); save(); Show();
        });
        return Ui.Row("Games", "Tick the ones you have tried it in.", b.Name("Games"));
    }
    FrameworkElement SettingsDesigner()
    {
        var box = new StackPanel();
        void Draw()
        {
            box.Children.Clear(); var all = mod.Info["settings"] as JsonArray;
            foreach (var o in (all ?? []).OfType<JsonObject>().ToList())
            {
                var s = o; var type = s["choices"] is JsonArray ? "choice" : s.Text("type", s["max"] != null ? "slider" : "toggle"); var form = new Form(s, () => mod.SaveInfo()); form.Text("name", "Name"); form.Text("about", "Explanation");
                if (type == "toggle") form.Switch("default", "On at first", null);
                else if (type == "slider")
                {
                    foreach (var (key, label, normal) in new[] { ("min", "Lowest", 0.0), ("max", "Highest", 1), ("step", "Step", .1), ("default", "At first", 0) })
                    { var t = Ui.Input(Ui.Number(s.Num(key, normal)), null, v => { if (double.TryParse(v, out var n)) { s[key] = n; mod.SaveInfo(); } }); t.Width = 110; form.Add(Ui.Row(label, null, t)); }
                }
                else { var t = Ui.Input(string.Join(", ", (s["choices"] as JsonArray).Select(x => x?.ToString())), "One, Two, Three", v => { var c = v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); if (c.Length > 0) { s["choices"] = new JsonArray(c.Select(x => (JsonNode)x).ToArray()); s["default"] = c[0]; mod.SaveInfo(); } }); t.Width = 280; form.Add(Ui.Row("Choices", "Separated by commas. The first one is used at first.", t)); }
                box.Children.Add(new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 10, 12, 10), Margin = new Thickness(0, 4, 0, 6), Child = Ui.V(0, Ui.Cols("* auto", Ui.Text($"CBM.setting(\"{mod.Id}\", \"{s.Text("id")}\")", 12.5, soft: true), Ui.IconButton("\uE711", "Remove", () => { all.Remove(s); if (all.Count == 0) mod.Info.Remove("settings"); mod.SaveInfo(); Draw(); })), form.Panel) }.Use(Border.BackgroundProperty, "Side"));
            }
            box.Children.Add(Left(Ui.Button("Add a setting", () =>
            {
                int how = Dialogs.Choose("Add a setting", ("Switch", "On or off."), ("Slider", "A number between two limits."), ("List", "One of several words.")); if (how < 0 || Dialogs.Ask("New setting", "Name", "", "Add") is not { } name) return;
                if (mod.Info["settings"] is not JsonArray a) mod.Info["settings"] = a = new JsonArray(); var id = ModStore.Slug(name); for (int i = 2; a.OfType<JsonObject>().Any(x => x.Text("id") == id); i++) id = ModStore.Slug(name) + "_" + i;
                var o = new JsonObject { ["id"] = id, ["name"] = name, ["type"] = how == 0 ? "toggle" : how == 1 ? "slider" : "choice" };
                if (how == 0) o["default"] = true; else if (how == 1) { o["min"] = 0; o["max"] = 10; o["step"] = 1; o["default"] = 5; } else { o["choices"] = new JsonArray("One", "Two"); o["default"] = "One"; }
                a.Add(o); mod.SaveInfo(); Draw();
            }, null, "\uE710")).Pad(0, 8));
        }
        Draw(); return box;
    }
}

/// <summary>The game's own levels, for starting a new one.</summary>
public static class Levels
{
    public static string Name(string id) => Originals.Name(id);
    public static Level Read(string id) => Originals.Read(State.Profile.GamePath, id);
    public static IEnumerable<PickItem> Items() => Originals.All.Select(l => new PickItem(l.Id, l.Name, Group: l.Chapter, Draw: () => State.Painter(null).Picture(Read(l.Id), 320, 180)));
}

/// <summary>A colour with three sliders behind it.</summary>
public sealed class ColorBox : Button
{
    public ColorBox(Color c, Action<Color> changed)
    {
        Width = 110; Height = 32; Padding = new Thickness(4); void Show() => Content = new Border { CornerRadius = new CornerRadius(5), Width = 98, Height = 22, Background = new SolidColorBrush(c) }; Show();
        Click += (_, _) =>
        {
            Window w = null; var big = new Border { CornerRadius = new CornerRadius(9), Height = 90, Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 0, 10) }; Color n = c; var hex = Ui.Input($"#{c.R:X2}{c.G:X2}{c.B:X2}", "Code", _ => { }); hex.Width = 110;
            var red = Make(c.R, v => n.R = v); var green = Make(c.G, v => n.G = v); var blue = Make(c.B, v => n.B = v);
            NumberSlider Make(byte v, Action<byte> set) => new(v, 0, 255, 1, v, x => { set((byte)x); Update(); }, 200);
            void Update() { big.Background = new SolidColorBrush(n); var t = $"#{n.R:X2}{n.G:X2}{n.B:X2}"; if (hex.Text != t && !hex.IsKeyboardFocused) hex.Text = t; }
            hex.TextChanged += (_, _) => { if (hex.IsKeyboardFocused && System.Text.RegularExpressions.Regex.IsMatch(hex.Text, "^#?[0-9a-fA-F]{6}$")) { n = (Color)ColorConverter.ConvertFromString("#" + hex.Text.TrimStart('#')); red.Set(n.R); green.Set(n.G); blue.Set(n.B); Update(); } };
            var ok = Ui.Button("Use this", () => { c = n; Show(); changed(c); w.Close(); }, "Primary"); ok.IsDefault = true;
            w = Dialogs.Make("Colour", new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, big, Ui.Row("Red", null, red), Ui.Row("Green", null, green), Ui.Row("Blue", null, blue), Ui.Row("Code", null, hex), Dialogs.Buttons(Ui.Button("Cancel", () => w.Close()), ok)) }, 470); w.ShowDialog();
        };
    }
}
