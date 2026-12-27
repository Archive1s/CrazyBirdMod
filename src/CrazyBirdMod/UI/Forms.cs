using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

/// <summary>A JSON file that is being edited. It saves itself shortly after the last change.</summary>
public sealed class Doc
{
    static readonly HashSet<Doc> waiting = new();
    static readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    static Doc() => timer.Tick += (_, _) => FlushAll();
    public readonly string File; public readonly JsonObject Data;
    public Doc(string file, JsonObject data = null) { File = file; Data = data ?? Json.ReadObject(file); }
    public void Touch() { waiting.Add(this); timer.Stop(); timer.Start(); }
    /// <summary>Asks everything else that saves with a delay, such as the script editor, to save now.</summary>
    public static event Action Flushing;
    public static void FlushAll()
    {
        timer.Stop(); Flushing?.Invoke(); var all = waiting.ToList(); waiting.Clear();
        foreach (var d in all) if (Directory.Exists(Path.GetDirectoryName(d.File))) Ui.Guard(() => Json.Write(d.File, d.Data));
    }
    /// <summary>Forgets unsaved changes to files that are about to go away.</summary>
    public static void Drop(string path) => waiting.RemoveWhere(d => d.File.StartsWith(path, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Something to choose. File is a picture on disk, Sprite one of the game's own, Draw makes a wide one, or a small one with Tile. Drawn pictures are kept under Key.</summary>
public sealed record PickItem(string Id, string Name, string Sprite = null, string Group = null, string File = null, string About = null, Func<System.Windows.Media.Imaging.BitmapSource> Draw = null, bool Tile = false, string Key = null)
{
    public bool HasPicture => Sprite != null || File != null || Draw != null;
}

/// <summary>Search box, group filter and a wall of pictures, or plain rows when nothing has a picture.</summary>
public sealed class PickList : Grid
{
    readonly ListBox list = new(); readonly TextBox search; readonly ComboBox groups; readonly double tile;
    List<PickItem> all; IEnumerator<PickItem> rest; bool quiet; string group = "";
    public event Action<PickItem> Chosen, Opened;
    public PickItem Selected => (list.SelectedItem as ListBoxItem)?.Tag as PickItem;
    public ListBox List => list;
    /// <summary>What a right click on an item offers.</summary>
    public Func<PickItem, ContextMenu> MenuFor;
    /// <summary>Chooses nothing, so that the same item can be chosen again.</summary>
    public void Clear() { quiet = true; list.SelectedItem = null; quiet = false; }

    public PickList(IEnumerable<PickItem> items, string selected = null, double tile = 84, bool narrow = false)
    {
        this.tile = tile; all = items.ToList();
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition());
        search = Ui.Input("", "Search", _ => Fill(null)); groups = new ComboBox { Margin = new Thickness(8, 0, 0, 0), MinWidth = 120, MaxWidth = 190 }.Name("Group");
        groups.SelectionChanged += (_, _) => { if (!quiet && groups.SelectedItem is ComboBoxItem i) { group = (string)i.Tag; Fill(null); } };
        if (narrow) { groups.MaxWidth = double.PositiveInfinity; groups.Margin = new Thickness(0, 0, 0, 6); Children.Add(Ui.V(0, groups, search).Pad(0, 0, 0, 8)); } else Children.Add(Ui.Cols("* auto", search, groups).Pad(0, 0, 0, 10));
        Children.Add(list.At(0, 1));
        ScrollViewer.SetCanContentScroll(list, false);
        list.SelectionChanged += (_, _) => { if (!quiet && Selected is { } s) Chosen?.Invoke(s); };
        list.MouseDoubleClick += (_, _) => { if (Selected is { } s) Opened?.Invoke(s); };
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter && Selected is { } s) { Opened?.Invoke(s); e.Handled = true; } };
        search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, list.SelectedIndex); ((ListBoxItem)list.SelectedItem).Focus(); e.Handled = true; } };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (rest != null && e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 260) More(40); }));
        Reset(all, selected);
    }
    public void FocusSearch() => search.Focus();
    public void Reset(IEnumerable<PickItem> items, string selected = null)
    {
        all = items.ToList(); quiet = true; groups.Items.Clear();
        var names = all.Select(i => i.Group).Where(g => g != null).Distinct().ToList();
        groups.Items.Add(new ComboBoxItem { Content = "Everything", Tag = "" }); foreach (var g in names) groups.Items.Add(new ComboBoxItem { Content = g, Tag = g });
        if (!names.Contains(group)) group = "";
        groups.Pick(group); groups.Visibility = names.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        bool pictures = all.Any(i => i.HasPicture);
        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(pictures ? typeof(WrapPanel) : typeof(StackPanel)));
        quiet = false; Fill(selected);
    }
    void Fill(string selected)
    {
        quiet = true; list.Items.Clear(); var q = search.Text.Trim();
        rest = all.Where(i => (group == "" || i.Group == group) && (q == "" || $"{i.Name} {i.Id} {i.Group}".Contains(q, StringComparison.CurrentCultureIgnoreCase))).GetEnumerator();
        More(90);
        if (selected != null)
        {
            ListBoxItem Find() => list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((PickItem)i.Tag).Id == selected);
            while (Find() == null && rest != null) More(200);
            if (Find() is { } f) { list.SelectedItem = f; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => f.BringIntoView()); }
        }
        quiet = false;
    }
    void More(int n)
    {
        for (; n > 0 && rest != null; n--)
        {
            if (!rest.MoveNext()) { rest = null; break; }
            var i = rest.Current; FrameworkElement c;
            if (i.HasPicture)
            {
                var name = Ui.Text(i.Name, 11.5); name.TextAlignment = TextAlignment.Center; name.MaxHeight = 31; name.TextTrimming = TextTrimming.CharacterEllipsis;
                bool wide = i.Draw != null && !i.Tile; c = Ui.V(5, i.Draw != null ? Thumbs.Drawing(i.Key ?? i.Id, i.Draw, wide ? 198 : tile - 18, wide ? 111 : tile - 30) : Thumbs.FileOr(i.File, i.Sprite, tile - 18, tile - 30), name); c.Width = wide ? 202 : tile;
            }
            else c = Ui.V(1, Ui.Text(i.Name, 14, wrap: false), i.About == null ? null : Ui.Text(i.About, 12.5, soft: true));
            list.Items.Add(new ListBoxItem { Content = c, Tag = i, Padding = i.HasPicture ? new Thickness(5, 8, 5, 8) : new Thickness(12, 8, 12, 8), VerticalContentAlignment = VerticalAlignment.Top, ContextMenu = MenuFor?.Invoke(i) }.Name(i.Name).Tip(i.About ?? i.Name));
        }
    }
}

/// <summary>A window to choose one thing from a list.</summary>
public static class Picker
{
    public static string Show(string title, IEnumerable<PickItem> items, string selected = null)
    {
        string r = null; Window w = null; var all = items.ToList(); bool pictures = all.Any(i => i.HasPicture);
        var list = new PickList(all, selected) { Height = 500 };
        void Done() { if (list.Selected is { } s) { r = s.Id; w.Close(); } }
        list.Opened += _ => Done();
        var ok = Ui.Button("Choose", Done, "Primary"); ok.IsDefault = true;
        w = Dialogs.Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, list, Dialogs.Buttons(Ui.Button("Cancel", () => w.Close()), ok)) }, pictures ? 760 : 480);
        w.Loaded += (_, _) => list.FocusSearch(); w.ShowDialog(); return r;
    }

    // ---- the lists that come up again and again ----
    public static IEnumerable<PickItem> Characters() => Catalog.Characters.Select(c => new PickItem(c.Id, c.Name, Catalog.Blocks[c.Def].Sprite, !Game.Now.Sides ? null : c.Dark ? "Pork side" : "Bird side"));
    public static IEnumerable<PickItem> Enemies() => Names.Enemies.Select(b => new PickItem(b.Name, Names.Of(b.Name), b.Sprite, Names.Kind(b)));
    public static IEnumerable<PickItem> Blocks() => Names.Blocks.Select(b => new PickItem(b.Name, Names.Of(b.Name), b.Sprite, Names.Group(b)));
    public static IEnumerable<PickItem> Special(Painter p) => Names.Special.Select(x => new PickItem(x.Id, x.Name, Group: "Special", About: x.About, Draw: () => p.Sketch(Stamp.One(x.Id), 128, 96), Tile: true));
    public static IEnumerable<PickItem> Own(IEnumerable<Mod> mods, Mod self, params string[] kinds) => mods.SelectMany(m => kinds.SelectMany(kind => m.Items(kind).Select(f => OwnItem(m, self, kind, f))));
    public static PickItem OwnItem(Mod m, Mod self, string kind, string file)
    {
        string id = Path.GetFileNameWithoutExtension(file), name = Catalog.Pretty(id), basis = null;
        try { var o = Json.ReadObject(file); name = o.Text("name", name); basis = o.Text("base"); } catch (Exception e) when (e is System.Text.Json.JsonException or IOException) { }
        var one = kind switch { "birds" => "bird", "enemies" => "enemy", "blocks" => "block", _ => "theme" };
        var sprite = kind == "birds" ? TuningPage.BaseSprite(basis ?? Game.Now.Bird) : Catalog.Blocks.GetValueOrDefault(Game.Same(basis ?? (kind == "enemies" ? Game.Now.Enemy : Game.Now.Block)))?.Sprite;
        var art = Path.Combine(m.Dir, "art", id + ".png");
        return new PickItem(m == self ? $"{one}:{id}" : $"{one}:{m.Id}/{id}", name, sprite, m.Name, File.Exists(art) ? art : null);
    }
    public static IEnumerable<PickItem> Sounds() => Catalog.Sounds.Keys.Select(s => new PickItem(s, SoundName(s), Group: SoundGroup(s)));
    public static string SoundName(string id) => Names.Sound(id);
    public static string SoundGroup(string id) => Names.SoundGroup(id);
    /// <summary>The name shown for a reference such as "enemy:slime", "Yoda" or BLOCK_WOOD_4X4_1.</summary>
    public static string NameOf(Mod self, string id)
    {
        if (string.IsNullOrEmpty(id)) return ""; if (Game.Same(id) is { Length: > 0 } here) id = here;
        if (Catalog.Characters.FirstOrDefault(c => c.Id == id) is { } c) return c.Name;
        int at = id.IndexOf(':'); if (at < 0) return Names.Of(id);
        var kind = id[..at] switch { "bird" => "birds", "enemy" => "enemies", "block" => "blocks", _ => "themes" };
        var path = id[(at + 1)..].Split('/'); var m = path.Length == 2 ? State.Mods.FirstOrDefault(x => x.Id == path[0]) : self;
        var file = m == null ? null : Path.Combine(m.Dir, kind, path[^1] + ".json");
        return file != null && File.Exists(file) ? OwnItem(m, self, kind, file).Name : Catalog.Pretty(path[^1]);
    }
}

/// <summary>Rows of controls that read and write one JSON object. A value at its normal setting isn't stored.</summary>
public sealed class Form(JsonObject data, Action changed)
{
    public readonly StackPanel Panel = new();
    void Put(string key, JsonNode value, bool normal) { if (normal) data.Remove(key); else data[key] = value; changed(); }
    public void Add(UIElement e) { if (e != null) Panel.Children.Add(e); }
    public void Heading(string s) => Add(Ui.Heading(s));
    public TextBox Text(string key, string label, string hint = null, bool lines = false)
    {
        var t = Ui.Input(data.Text(key, ""), hint, s => Put(key, lines ? s : s.Trim(), s.Trim() == ""), lines).Name(label);
        if (lines) Add(Ui.V(5, Ui.Text(label, 14), t).Pad(0, 6, 0, 6)); else { t.Width = 280; Add(Ui.Row(label, null, t)); }
        return t;
    }
    public void Slider(string key, string label, string about, double min, double max, double step, double normal = 1) => Add(Ui.Row(label, about, new NumberSlider(data.Num(key, normal), min, max, step, normal, v => Put(key, v, Math.Abs(v - normal) < 1e-6))));
    public void Switch(string key, string label, string about, bool normal = false) => Add(Ui.Row(label, about, Ui.Switch(data.Flag(key, normal), v => Put(key, v, v == normal))));
    public void Choice(string key, string label, string about, IEnumerable<(string, string)> items, string normal) => Add(Ui.Row(label, about, Ui.Choice(items, data.Text(key, normal), v => Put(key, v, v == normal), 230)));
    /// <summary>A button that opens a list. normalLabel is what it says while nothing is chosen; null means something always is.</summary>
    public void Pick(string key, string label, string about, Func<IEnumerable<PickItem>> items, string normal, string normalLabel = null, Action after = null, Func<string, string> show = null)
    {
        show ??= id => Picker.NameOf(null, id); Button b = null, clear = null; string Now() => data.Text(key) ?? normal;
        void Show() { b.Content = Now() is { } v && (v != normal || normalLabel == null) ? show(v) : normalLabel; clear.Visibility = normalLabel != null && data.Text(key) != null ? Visibility.Visible : Visibility.Hidden; }
        b = Ui.Button("", () => { if (Picker.Show(label, items(), Now()) is { } id) { Put(key, id, id == normal); Show(); after?.Invoke(); } }).Name(label); b.MinWidth = 200; b.MaxWidth = 300;
        clear = Ui.IconButton("\uE711", "Back to normal", () => { Put(key, null, true); Show(); after?.Invoke(); });
        Show(); Add(Ui.Row(label, about, Ui.H(4, clear, b)));
    }
}

/// <summary>Turns the original picture into a new one by shifting its colours.</summary>
public static class Recolor
{
    /// <summary>Asks for colours and writes one picture for every state of the original.</summary>
    public static bool Show(string definition, Func<string, string> fileFor)
    {
        var info = Catalog.Blocks[definition]; var states = Catalog.States.GetValueOrDefault(definition) ?? new() { ["normal"] = info.Sprite };
        var original = State.Sprites.Render(states.GetValueOrDefault("normal") ?? info.Sprite); if (original == null) throw new ModException("This one has no picture that can be recoloured.");
        double hue = 0, sat = 1, light = 1; bool done = false; Window w = null;
        Image Pic(BitmapSource s) { var i = new Image { Source = s, Width = 150, Height = 150, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }
        var now = Pic(original); void Update() => now.Source = Art.Recolor(original, hue, sat, light);
        var ok = Ui.Button("Use this", () =>
        {
            foreach (var (state, sprite) in states)
                if (State.Sprites.Render(sprite) is { } b) { var f = fileFor(state); Directory.CreateDirectory(Path.GetDirectoryName(f)); Imaging.SavePng(Art.Recolor(b, hue, sat, light), f); }
            done = true; w.Close();
        }, "Primary"); ok.IsDefault = true;
        NumberSlider S(double v, double min, double max, double step, double normal, Action<double> set) => new(v, min, max, step, normal, x => { set(x); Update(); }, 230);
        w = Dialogs.Make("Recolour", new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, Ui.Cols("* *", Pic(original), now).Pad(0, 0, 0, 16),
            Ui.Row("Colour", null, S(0, -180, 180, 5, 0, v => hue = v)), Ui.Row("Strength", null, S(1, 0, 3, .1, 1, v => sat = v)), Ui.Row("Brightness", null, S(1, .2, 2, .05, 1, v => light = v)),
            states.Count > 1 ? Ui.Text($"All {states.Count} pictures get these colours: resting, blinking, hurt and so on.", 12.5, soft: true).Pad(0, 10) : null, Dialogs.Buttons(Ui.Button("Cancel", () => w.Close()), ok)) }, 520);
        w.ShowDialog(); return done;
    }
}
