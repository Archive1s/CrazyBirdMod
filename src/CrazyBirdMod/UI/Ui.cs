using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CrazyBirdMod.UI;

/// <summary>Light and dark colours. Everything on screen refers to these names, so switching is instant.</summary>
public static class Palette
{
    static readonly (string Name, string Light, string Dark)[] Colors =
    {
        ("Side", "#F3F4F6", "#151619"), ("Bg", "#FFFFFF", "#1B1C20"), ("Raised", "#FFFFFF", "#24252A"), ("Pop", "#FFFFFF", "#2A2B31"), ("Line", "#DFE2E7", "#33353C"),
        ("Hover", "#EDEFF2", "#2A2C32"), ("Selected", "#E4E7EC", "#34363E"), ("Text", "#191B1F", "#F1F2F4"), ("Soft", "#5C636E", "#A3A8B3"), ("Track", "#C6CBD3", "#4A4D57"), ("Scroll", "#C9CDD4", "#474A53"),
        ("Accent", "#D4450C", "#FF7A1A"), ("OnAccent", "#FFFFFF", "#1C1206"), ("AccentSoft", "#FDEDE4", "#3A2516"), ("Good", "#1E7F43", "#5DC884"), ("Bad", "#C0281C", "#FF7B6E"), ("Canvas", "#E9EDF2", "#101114"),
    };
    public static bool Dark { get; private set; }
    public static event Action Changed;

    static bool SystemDark()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is 0;
    }
    public static void Apply(string theme)
    {
        Dark = theme == "dark" || theme != "light" && SystemDark();
        foreach (var (name, light, dark) in Colors)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light)); b.Freeze();
            Application.Current.Resources[name] = b;
        }
        Changed?.Invoke();
    }
    public static Color Get(string name) => ((SolidColorBrush)Application.Current.Resources[name]).Color;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [System.Runtime.InteropServices.DllImport("uxtheme.dll")] static extern int SetWindowThemeAttribute(IntPtr h, int kind, ref long options, int size);
    /// <summary>Makes the title bar match the window. Windows would write the title in its own font, so every window shows it further down instead.</summary>
    public static void Caption(Window w, string color)
    {
        var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
        int dark = Dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref dark, 4);
        var c = Get(color); int bgr = c.R | c.G << 8 | c.B << 16; DwmSetWindowAttribute(h, 35, ref bgr, 4);
        long bare = 3L | 3L << 32; SetWindowThemeAttribute(h, 1, ref bare, 8); // neither title nor icon
    }
}

/// <summary>The lettering of the game for every text on screen. As long as there is no game, it is the one of Windows.</summary>
public static class Lettering
{
    public static void Apply(string game)
    {
        const string plain = "Segoe UI Variable Text, Segoe UI"; FontFamily f = null;
        if (Core.GameFont.Folder(game) is { } dir)
        {
            f = new FontFamily(new Uri(dir + System.IO.Path.DirectorySeparatorChar), $"./#{Core.GameFont.Family}, {plain}");
            // Windows quietly takes another font when it can't read one, so ask which one it took.
            if (!new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var g) || !g.FontUri.LocalPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) f = null;
        }
        Application.Current.Resources["Body"] = Application.Current.Resources["Display"] = f ?? new FontFamily(plain);
    }
}

/// <summary>Small building blocks the pages are put together from.</summary>
public static class Ui
{
    public static T Use<T>(this T e, DependencyProperty p, string resource) where T : FrameworkElement { e.SetResourceReference(p, resource); return e; }
    public static T At<T>(this T e, int column = 0, int row = 0, int columns = 1, int rows = 1) where T : UIElement { Grid.SetColumn(e, column); Grid.SetRow(e, row); Grid.SetColumnSpan(e, columns); Grid.SetRowSpan(e, rows); return e; }
    public static T Pad<T>(this T e, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
    public static T Tip<T>(this T e, string s) where T : FrameworkElement { e.ToolTip = s; return e; }
    public static T Name<T>(this T e, string s) where T : FrameworkElement { System.Windows.Automation.AutomationProperties.SetName(e, s); return e; }

    public static TextBlock Text(string s, double size = 13.5, bool soft = false, bool bold = false, bool wrap = true)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };
        if (soft) t.Use(TextBlock.ForegroundProperty, "Soft"); if (bold) t.FontWeight = FontWeights.SemiBold;
        return t;
    }
    public static TextBlock Title(string s) => new TextBlock { Text = s, FontSize = 25, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.FontFamilyProperty, "Display");
    public static TextBlock Heading(string s) => Text(s, 15, bold: true).Pad(0, 22, 0, 6);
    public static TextBlock Icon(string glyph, double size = 16) => new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.FontFamilyProperty, "Icons");

    public static StackPanel H(double gap, params UIElement[] items) => Stack(Orientation.Horizontal, gap, items);
    public static StackPanel V(double gap, params UIElement[] items) => Stack(Orientation.Vertical, gap, items);
    static StackPanel Stack(Orientation o, double gap, UIElement[] items)
    {
        var p = new StackPanel { Orientation = o };
        foreach (var i in items.Where(i => i != null))
        {
            if (p.Children.Count > 0 && i is FrameworkElement f && gap > 0) { var m = f.Margin; f.Margin = o == Orientation.Horizontal ? new(m.Left + gap, m.Top, m.Right, m.Bottom) : new(m.Left, m.Top + gap, m.Right, m.Bottom); }
            p.Children.Add(i);
        }
        return p;
    }
    /// <summary>Columns such as "200 * auto".</summary>
    public static Grid Cols(string spec, params UIElement[] items)
    {
        var g = new Grid();
        foreach (var s in spec.Split(' ')) g.ColumnDefinitions.Add(new ColumnDefinition { Width = Len(s) });
        for (int i = 0; i < items.Length; i++) if (items[i] != null) g.Children.Add(items[i].At(i));
        return g;
    }
    public static Grid Rows(string spec, params UIElement[] items)
    {
        var g = new Grid();
        foreach (var s in spec.Split(' ')) g.RowDefinitions.Add(new RowDefinition { Height = Len(s) });
        for (int i = 0; i < items.Length; i++) if (items[i] != null) g.Children.Add(items[i].At(0, i));
        return g;
    }
    static GridLength Len(string s) => s == "auto" ? GridLength.Auto : s.EndsWith('*') ? new GridLength(s == "*" ? 1 : double.Parse(s[..^1], CultureInfo.InvariantCulture), GridUnitType.Star) : new GridLength(double.Parse(s, CultureInfo.InvariantCulture));

    public static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    public static Border Line() => new Border { Height = 1 }.Use(Border.BackgroundProperty, "Line");

    public static Button Button(string text, Action click, string style = null, string icon = null)
    {
        object content = icon == null ? new TextBlock { Text = text } : text == null ? Icon(icon) : H(8, Icon(icon, 14), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Content = content }; if (style != null) b.Style = (Style)Application.Current.FindResource(style);
        // Labels inside a button take the button's own text colour.
        if (content is StackPanel p) foreach (var t in p.Children.OfType<TextBlock>()) t.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        else if (content is TextBlock one) one.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        if (text != null) b.Name(text);
        b.Click += (_, _) => Guard(click);
        return b;
    }
    public static Button IconButton(string glyph, string tip, Action click) => Button(null, click, "Ghost", glyph).Tip(tip).Name(tip);

    /// <summary>Runs something the user asked for and shows what went wrong instead of closing the program.</summary>
    public static void Guard(Action a)
    {
        try { a(); }
        catch (Core.ModException e) { Dialogs.Message("That didn't work", e.Message); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { Dialogs.Message("That didn't work", e.Message); }
    }

    public static CheckBox Switch(bool value, Action<bool> changed, string label = null)
    {
        var c = new CheckBox { IsChecked = value, Content = label == null ? null : Text(label, wrap: false) };
        // Not Click: screen readers and voice control switch without a click.
        c.Checked += (_, _) => changed(true); c.Unchecked += (_, _) => changed(false);
        return c;
    }

    public static ComboBox Choice(IEnumerable<(string Id, string Label)> items, string value, Action<string> changed, double width = 220)
    {
        var c = new ComboBox { Width = width, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (id, label) in items) c.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        c.SelectedItem = c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value);
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem i) changed((string)i.Tag); };
        return c;
    }
    public static void Pick(this ComboBox c, string id) => c.SelectedItem = c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == id);

    public static TextBox Input(string value, string hint, Action<string> changed, bool multiline = false)
    {
        var t = new TextBox { Text = value ?? "", Tag = hint ?? "" };
        if (multiline) { t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.MinHeight = 74; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; t.VerticalContentAlignment = VerticalAlignment.Top; }
        if (hint != null) t.Name(hint);
        t.TextChanged += (_, _) => changed(t.Text);
        return t;
    }

    /// <summary>Name and explanation on the left, the control on the right.</summary>
    public static Grid Row(string name, string about, UIElement control, UIElement extra = null)
    {
        var words = V(1, Text(name, 14)); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(0, 0, 18, 0);
        if (!string.IsNullOrEmpty(about)) words.Children.Add(Text(about, 12.5, soft: true));
        if (control is FrameworkElement f && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(f))) f.Name(name);
        if (control is FrameworkElement { VerticalAlignment: VerticalAlignment.Stretch } tall) tall.VerticalAlignment = VerticalAlignment.Center;
        var g = Cols("* auto auto", words, control, extra); g.MinHeight = 46; g.Margin = new Thickness(0, 3, 0, 3); g.Tag = name + " " + about;
        return g;
    }
    public static string Number(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);
}

/// <summary>A slider with a box to type exact numbers and a button that appears when it isn't at its normal value.</summary>
public sealed class NumberSlider : Grid
{
    readonly Slider slider; readonly TextBox box; readonly Button reset; readonly double step, normal; readonly Action<double> changed; bool quiet;
    public double Value { get; private set; }
    public NumberSlider(double value, double min, double max, double step, double normal, Action<double> changed, double width = 190, bool narrow = false)
    {
        this.step = step; this.normal = normal; this.changed = changed; Value = value; VerticalAlignment = VerticalAlignment.Center;
        foreach (var w in narrow ? new[] { width, 66, 30 } : new[] { 30, width, 66 }) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, Value = value, VerticalAlignment = VerticalAlignment.Center }.At(narrow ? 0 : 1);
        box = new TextBox { Text = Ui.Number(value), Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(7, 4, 7, 4), MinHeight = 28, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }.At(narrow ? 1 : 2);
        reset = Ui.IconButton("\uE7A7", "Back to normal", () => Set(normal, true)).At(narrow ? 2 : 0); reset.MinHeight = 26; reset.Padding = new Thickness(6, 0, 6, 0);
        slider.ValueChanged += (_, _) => { if (!quiet) Set(Math.Round((slider.Value - min) / step) * step + min, true); };
        box.LostKeyboardFocus += (_, _) => Typed(); box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Typed(); e.Handled = true; } };
        Children.Add(reset); Children.Add(slider); Children.Add(box);
        Loaded += (_, _) => { var n = System.Windows.Automation.AutomationProperties.GetName(this); slider.Name(n); box.Name(n); };
        ShowReset();
    }
    void Typed() { if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v)) Set(Math.Clamp(v, slider.Minimum, slider.Maximum), true); else box.Text = Ui.Number(Value); }
    void ShowReset() => reset.Visibility = Math.Abs(Value - normal) < step / 100 ? Visibility.Hidden : Visibility.Visible;
    public void Set(double v, bool tell = false)
    {
        v = Math.Round(v, 5); bool same = Math.Abs(v - Value) < 1e-9; Value = v;
        quiet = true; slider.Value = v; quiet = false;
        box.Text = Ui.Number(v); ShowReset();
        if (tell && !same) changed(v);
    }
}

public static class Dialogs
{
    internal static Window Make(string title, UIElement body, double width = 460)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;
        var w = new Window { Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = Ui.Rows("auto *", Ui.Text(title, 19, bold: true).Pad(24, 2, 24), body) };
        if (owner is { IsLoaded: true } && owner != w) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Dress(w); return w;
    }
    public static void Dress(Window w)
    {
        w.Use(Control.BackgroundProperty, "Bg").Use(Control.FontFamilyProperty, "Body"); w.FontSize = 13.5; w.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Ideal);
        w.SourceInitialized += (_, _) => Palette.Caption(w, "Bg");
        w.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && w.Owner != null) w.Close(); };
    }
    internal static StackPanel Buttons(params UIElement[] b) { var p = Ui.H(8, b); p.HorizontalAlignment = HorizontalAlignment.Right; p.Margin = new Thickness(0, 22, 0, 0); return p; }

    public static void Message(string title, string text)
    {
        Window w = null; var ok = Ui.Button("OK", () => w.Close(), "Primary"); ok.IsDefault = true;
        var t = Ui.Text(text); w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, new ScrollViewer { Content = t, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Buttons(ok)) });
        w.ShowDialog();
    }
    public static bool Confirm(string title, string text, string yes, string no = "Cancel")
    {
        bool r = false; Window w = null;
        var ok = Ui.Button(yes, () => { r = true; w.Close(); }, "Primary"); ok.IsDefault = true;
        w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, Ui.Text(text), Buttons(Ui.Button(no, () => w.Close()), ok)) });
        w.ShowDialog(); return r;
    }
    public static string Ask(string title, string label, string value, string yes)
    {
        string r = null; Window w = null;
        var box = Ui.Input(value, label, _ => { }); box.SelectAll();
        var ok = Ui.Button(yes, () => { if (box.Text.Trim().Length > 0) { r = box.Text.Trim(); w.Close(); } }, "Primary"); ok.IsDefault = true;
        w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(6, Ui.Text(label, soft: true), box, Buttons(Ui.Button("Cancel", () => w.Close()), ok)) });
        w.Loaded += (_, _) => box.Focus(); w.ShowDialog(); return r;
    }
    /// <summary>Two or three big choices. Returns which one, or -1 when cancelled.</summary>
    public static int Choose(string title, params (string Name, string About)[] options)
    {
        int r = -1; Window w = null; var p = new StackPanel();
        for (int i = 0; i < options.Length; i++)
        {
            int n = i; var b = new Button { Content = Ui.V(2, Ui.Text(options[i].Name, 14.5, bold: true), Ui.Text(options[i].About, 12.5, soft: true)), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 12, 16, 13), Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) }.Name(options[i].Name);
            b.Click += (_, _) => { r = n; w.Close(); }; p.Children.Add(b);
        }
        w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, p, Buttons(Ui.Button("Cancel", () => w.Close()))) }); w.ShowDialog(); return r;
    }
    /// <summary>A list to tick things in. Null when cancelled.</summary>
    public static List<string> Tick(string title, IEnumerable<(string Id, string Name)> items, IEnumerable<string> on)
    {
        List<string> r = null; Window w = null; var set = on.ToHashSet(); var p = new StackPanel();
        foreach (var (id, name) in items) p.Children.Add(Ui.Row(name, null, Ui.Switch(set.Contains(id), v => { if (v) set.Add(id); else set.Remove(id); })));
        var ok = Ui.Button("Done", () => { r = set.ToList(); w.Close(); }, "Primary"); ok.IsDefault = true;
        w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, new ScrollViewer { Content = p, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Buttons(Ui.Button("Cancel", () => w.Close()), ok)) }); w.ShowDialog(); return r;
    }
    /// <summary>Waits for one key and returns its game name, or null when cancelled. Backspace returns "".</summary>
    public static string Key(string title, string text)
    {
        string r = null; Window w = null;
        w = Make(title, new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, Ui.Text(text), Buttons(Ui.Button("No key", () => { r = ""; w.Close(); }), Ui.Button("Cancel", () => w.Close()))) });
        w.PreviewKeyDown += (_, e) => { if (GameKey(e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key) is { } k) { r = k; e.Handled = true; w.Close(); } };
        w.ShowDialog(); return r;
    }
    static string GameKey(Key k) => k switch
    {
        >= System.Windows.Input.Key.A and <= System.Windows.Input.Key.Z => k.ToString(),
        >= System.Windows.Input.Key.F1 and <= System.Windows.Input.Key.F12 => k.ToString(),
        >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => k.ToString()[1..],
        _ => null,
    };
}
