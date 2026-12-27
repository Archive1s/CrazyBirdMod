using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CrazyBirdMod.Core;
using Microsoft.Win32;

namespace CrazyBirdMod.UI;

public sealed class ModsPage : ContentControl
{
    readonly ListBox list = new() { Margin = new Thickness(-10, 0, 0, 0), AllowDrop = true };
    readonly ContentControl details = new() { Focusable = false }, body = new() { Focusable = false };
    readonly Border notice = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 12) }.Use(Border.BackgroundProperty, "AccentSoft");
    readonly TextBox search; readonly Grid full; readonly UIElement empty; readonly TextBlock others;
    Point pressed; bool filling;

    public ModsPage()
    {
        Focusable = false;
        search = Ui.Input("", "Search", _ => Fill()); search.Width = 200;
        var head = Ui.Cols("* auto auto auto", Ui.Title("Mods"), search, Ui.Button("New mod", NewMod, null, "\uE710").Pad(10), Ui.Button("Add mod", Add, null, "\uE8E5").Pad(8));
        full = Ui.Cols("* 300", list, new Border { Margin = new Thickness(24, 0, 0, 0), Child = Ui.Scroll(details) });
        var pick = Ui.V(10, Ui.Text("No mods yet", 19, bold: true), Ui.Text("Drop a .cbm or .zip file anywhere in this window, or make your own.", soft: true), Ui.H(8, Ui.Button("Add mod", Add, "Primary", "\uE8E5"), Ui.Button("New mod", NewMod, null, "\uE710")).Pad(0, 8));
        pick.VerticalAlignment = VerticalAlignment.Center; pick.HorizontalAlignment = HorizontalAlignment.Center; empty = pick;
        others = Ui.Text("", 12.5, soft: true).Pad(0, 10);
        Content = Ui.Rows("auto auto * auto", head.Pad(0, 0, 0, 18), notice, body, others).Pad(32, 26, 24, 18);
        list.SelectionChanged += (_, _) => { if (!filling) ShowDetails(); };
        list.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(list);
        list.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || Math.Abs(e.GetPosition(list).Y - pressed.Y) < 8 || search.Text != "" || (e.OriginalSource as DependencyObject) is null) return;
            if (ItemAt(pressed) is { } i && i.Tag is Mod m && !Inside<CheckBox>(e.OriginalSource as DependencyObject)) DragDrop.DoDragDrop(list, new DataObject("cbm-mod", m.Id), DragDropEffects.Move);
        };
        list.DragOver += (_, e) => { if (e.Data.GetDataPresent("cbm-mod")) { e.Effects = DragDropEffects.Move; e.Handled = true; Mark(e.GetPosition(list)); } };
        list.DragLeave += (_, _) => Mark(null);
        list.Drop += (_, e) =>
        {
            Mark(null);
            if (e.Data.GetData("cbm-mod") is not string id || State.Mods.FirstOrDefault(x => x.Id == id) is not { } m) return;
            e.Handled = true; int to = Index(e.GetPosition(list)), from = State.Mods.IndexOf(m);
            State.Move(m, to > from ? to - 1 : to); Select(id);
        };
        list.KeyDown += (_, e) =>
        {
            if (Current is not { } m) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Space) { State.Enable(m, !State.Profile.Enabled.Contains(m.Id)); Select(m.Id); e.Handled = true; }
            else if (key == Key.Delete) { Ui.Guard(() => Delete(m)); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down) { State.Move(m, State.Mods.IndexOf(m) + (key == Key.Up ? -1 : 1)); Select(m.Id); e.Handled = true; }
        };
        State.ModsChanged += Fill; Fill();
    }
    static bool Inside<T>(DependencyObject d) { for (; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is T) return true; return false; }
    Mod Current => (list.SelectedItem as ListBoxItem)?.Tag as Mod;
    ListBoxItem ItemAt(Point p) => list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.IsVisible && new Rect(i.TranslatePoint(new Point(), list), i.RenderSize).Contains(p));
    int Index(Point p) { int n = 0; foreach (ListBoxItem i in list.Items) if (i.TranslatePoint(new Point(0, i.ActualHeight / 2), list).Y < p.Y) n++; return n; }
    void Mark(Point? p)
    {
        int at = p is { } q ? Index(q) : -1;
        for (int i = 0; i < list.Items.Count; i++)
        {
            var b = (ListBoxItem)list.Items[i]; b.BorderThickness = new Thickness(0);
            if (b.Content is Grid g && g.Children[^1] is Border line) { line.Visibility = i == at || i == at - 1 && at == list.Items.Count ? Visibility.Visible : Visibility.Hidden; line.VerticalAlignment = i == at ? VerticalAlignment.Top : VerticalAlignment.Bottom; }
        }
    }

    public void Select(string id) { list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Mod)i.Tag).Id == id); (list.SelectedItem as ListBoxItem)?.BringIntoView(); }

    public static FrameworkElement Icon(Mod m, double size)
    {
        var pic = m.IconFile != null ? Imaging.TryLoad(m.IconFile) : null;
        // Without an icon, the first bird or enemy picture says more than a blank square.
        if (pic == null) foreach (var kind in new[] { "birds", "enemies", "blocks" }) { var f = m.Items(kind).Select(i => System.IO.Path.Combine(m.Dir, "art", System.IO.Path.GetFileNameWithoutExtension(i) + ".png")).FirstOrDefault(System.IO.File.Exists); if (f != null && (pic = Imaging.TryLoad(f)) != null) break; }
        var box = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 6), ClipToBounds = true }.Use(Border.BackgroundProperty, "Hover");
        if (pic == null) { var t = Ui.Icon("\uE7B8", size * .42); t.HorizontalAlignment = HorizontalAlignment.Center; t.Use(TextBlock.ForegroundProperty, "Soft"); box.Child = t; return box; }
        if (m.IconFile != null) { var brush = new ImageBrush(pic) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality); box.Background = brush; }
        else { var i = new Image { Source = pic, Margin = new Thickness(size * .1) }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); box.Child = i; }
        return box;
    }

    void Fill()
    {
        filling = true; var keep = Current?.Id; list.Items.Clear();
        var q = search.Text.Trim();
        foreach (var m in State.Mods.Where(m => q == "" || $"{m.Name} {m.Author} {m.About}".Contains(q, StringComparison.CurrentCultureIgnoreCase)))
        {
            var words = Ui.V(2, Ui.Text(m.Name, 14.5, bold: true, wrap: false), Ui.Text((string.IsNullOrEmpty(m.Author) ? "" : m.Author + "  ·  ") + m.Contents, 12.5, soft: true, wrap: false)).Pad(14, 0, 14); words.VerticalAlignment = VerticalAlignment.Center;
            var on = Ui.Switch(State.Profile.Enabled.Contains(m.Id), v => { State.Enable(m, v); Select(m.Id); }).Name(m.Name + " on"); on.Focusable = false;
            var line = new Border { Height = 2, Visibility = Visibility.Hidden, Margin = new Thickness(0, -6, 0, -6) }.Use(Border.BackgroundProperty, "Accent");
            var g = Ui.Cols("auto * auto", Icon(m, 46), words, on); g.Children.Add(line.At(0, 0, 3));
            if (!State.Profile.Enabled.Contains(m.Id)) words.Opacity = .62;
            var item = new ListBoxItem { Content = g, Tag = m, Padding = new Thickness(10, 9, 14, 9), ContextMenu = Menu(m) }.Name(m.Name);
            item.MouseDoubleClick += (_, e) => { if (!Inside<CheckBox>(e.OriginalSource as DependencyObject)) Edit(m); };
            list.Items.Add(item);
        }
        if (keep != null) Select(keep); if (list.SelectedItem == null && list.Items.Count > 0) list.SelectedIndex = 0;
        filling = false;
        body.Content = State.Mods.Count == 0 ? empty : full;
        var away = ModStore.Installed().Where(m => !m.Fits() && m.Games.Count > 0).ToList(); others.Visibility = away.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        others.Text = away.Count == 1 ? $"{away[0].Name} is for {away[0].GameNames}. It shows up when you change the game at the top left." : $"{away.Count} more mods are for {string.Join(" and ", away.SelectMany(m => m.Games).Distinct().Select(g => g.Short))}. They show up when you change the game at the top left.";
        var clashes = ModStore.Clashes(State.Enabled).ToList();
        notice.Visibility = clashes.Count > 0 ? Visibility.Visible : Visibility.Collapsed; notice.Child = Ui.Text(string.Join("\n", clashes));
        ShowDetails();
    }

    ContextMenu Menu(Mod m)
    {
        var c = new ContextMenu();
        void Add(string name, Action a) { var i = new MenuItem { Header = name }; i.Click += (_, _) => Ui.Guard(a); c.Items.Add(i); }
        Add("Edit", () => Edit(m)); Add("Compile", () => Compile(m)); Add("Export", () => Export(m)); Add("Make a copy", () => Copy(m)); Add("Open folder", () => Folder(m.Dir));
        Add("Move to top", () => { State.Move(m, 0); Select(m.Id); }); Add("Move to bottom", () => { State.Move(m, State.Mods.Count); Select(m.Id); }); Add("Delete", () => Delete(m));
        return c;
    }

    void ShowDetails()
    {
        if (Current is not { } m) { details.Content = null; return; }
        var p = Ui.V(0, Ui.H(14, Icon(m, 72), Ui.V(2, Ui.Text(m.Name, 18, bold: true), Ui.Text(string.Join("  ·  ", new[] { m.Author, "Version " + m.Version }.Where(s => !string.IsNullOrEmpty(s))), 12.5, soft: true))));
        ((FrameworkElement)((StackPanel)p.Children[0]).Children[1]).MaxWidth = 205; ((FrameworkElement)((StackPanel)p.Children[0]).Children[1]).VerticalAlignment = VerticalAlignment.Center;
        if (!string.IsNullOrEmpty(m.About)) p.Children.Add(Ui.Text(m.About).Pad(0, 16));
        p.Children.Add(Ui.Text(string.Join("\n", new[] { m.Contents, m.Games.Count > 0 ? "For " + m.GameNames : null }.Where(s => !string.IsNullOrEmpty(s))), 12.5, soft: true).Pad(0, 10));
        foreach (var x in m.Problems) p.Children.Add(Ui.Text(x, 12.5).Use(TextBlock.ForegroundProperty, "Bad").Pad(0, 8));
        var buttons = Ui.H(6, Ui.Button("Edit", () => Edit(m), null, "\uE70F"), Ui.Button("Compile", () => Compile(m), null, "\uE8B7"), Ui.IconButton("\uE838", "Open folder", () => Folder(m.Dir)), Ui.IconButton("\uE74D", "Delete", () => Delete(m)));
        p.Children.Add(buttons.Pad(0, 18));
        if (m.Settings.Count > 0) { p.Children.Add(Ui.Heading("Settings")); foreach (var s in m.Settings) p.Children.Add(Setting(m, s)); }
        details.Content = p.Pad(0, 6, 8, 10);
    }

    static FrameworkElement Setting(Mod m, ModSetting s)
    {
        var all = State.Profile.ModSettings; var v = all.GetValueOrDefault(m.Id)?.GetValueOrDefault(s.Id) ?? s.Default;
        void Set(JsonNode x) { if (!all.TryGetValue(m.Id, out var d)) all[m.Id] = d = new(); d[s.Id] = x; State.Save(); }
        if (s.Type == "toggle") return Ui.Row(s.Name, s.About, Ui.Switch(v is JsonValue b && b.TryGetValue(out bool on) && on, x => Set(x)));
        FrameworkElement c = s.Type == "choice" ? Ui.Choice(s.Choices.Select(x => (x, x)), v?.ToString(), x => Set(x), 260) : new NumberSlider(v.Number(s.Min), s.Min, s.Max, s.Step > 0 ? s.Step : .1, s.Default.Number(s.Min), x => Set(x), 150);
        c.HorizontalAlignment = HorizontalAlignment.Left; if (c is NumberSlider) c.Margin = new Thickness(-30, 0, 0, 0);
        return Ui.V(4, Ui.Text(s.Name, 14), string.IsNullOrEmpty(s.About) ? null : Ui.Text(s.About, 12.5, soft: true), c.Name(s.Name)).Pad(0, 6, 0, 8);
    }

    // ---- what the buttons do ----
    public static void Folder(string dir) => Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    void Add()
    {
        var d = new OpenFileDialog { Title = "Add mods", Filter = "Mods (*.cbm, *.zip)|*.cbm;*.zip", Multiselect = true };
        if (d.ShowDialog(Window.GetWindow(this)) == true) MainWindow.Current.Import(d.FileNames);
    }
    /// <summary>Opens the compiler page with this mod.</summary>
    public static void Compile(Mod m) => MainWindow.Current.Page<CompilerPage>("compiler").Select(m.Dir);
    static void Edit(Mod m) => MainWindow.Current.Page<CreatePage>("create").Open(m.Id);
    void NewMod() { if (CreatePage.NewMod() is { } m) Edit(m); }
    public static void Export(Mod m)
    {
        var d = new SaveFileDialog { Title = "Export mod", FileName = $"{m.Name} {m.Version}".Trim() + ".cbm", Filter = "CrazyBirdMod mod (*.cbm)|*.cbm|Zip file (*.zip)|*.zip" };
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) d.FileName = d.FileName.Replace(c, '-');
        if (d.ShowDialog() != true) return;
        ModStore.Export(m, d.FileName); Process.Start("explorer.exe", $"/select,\"{d.FileName}\"");
    }
    void Copy(Mod m) { var c = ModStore.Copy(m); State.ReloadMods(); Select(c.Id); }
    static void Delete(Mod m)
    {
        if (!Dialogs.Confirm($"Delete {m.Name}?", "The mod moves to the Recycle Bin.", "Delete")) return;
        ModStore.Delete(m); State.Profile.Enabled.Remove(m.Id); State.Save(); State.ReloadMods();
    }
}
