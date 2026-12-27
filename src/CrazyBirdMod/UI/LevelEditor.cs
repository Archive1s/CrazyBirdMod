using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

/// <summary>Builds levels: pieces on the left, the level in the middle, settings of whatever is chosen on the right.</summary>
public sealed partial class LevelEditor : Grid
{
    readonly Mod mod; readonly Doc doc; readonly Action done; readonly Painter painter; readonly LevelCanvas canvas; readonly PickList pieces; readonly ScrollViewer scroll; readonly Architect architect = new(new Random());
    readonly TextBlock title, place = Ui.Text("", 12.5, soft: true, wrap: false), hint = Ui.Text("", 12.5, soft: true, wrap: false); readonly Button undoButton, redoButton, warning, zoomText; readonly CheckBox front, snap;
    readonly DispatcherTimer checker = new() { Interval = TimeSpan.FromMilliseconds(300) };
    Level level; (string Json, int[] Chosen) now; readonly Stack<(string Json, int[] Chosen)> undo = new(), redo = new(); string merge, lastMerge; DateTime lastChange; static Stamp clip;

    public LevelEditor(Mod mod, string file, Action done)
    {
        this.mod = mod; this.done = done; doc = new Doc(file); painter = State.Painter(mod); level = Level.FromJson(doc.Data); this.Use(BackgroundProperty, "Bg"); Focusable = false;
        canvas = new LevelCanvas(painter); canvas.Show(level); now = (Json(), []);
        // In the middle of a change, undoing still has to know what was chosen before.
        canvas.Chosen += () => { if (Json() == now.Json) now.Chosen = Chosen(); ShowPanel(); }; canvas.Changed += Commit; canvas.Moving += () => { foreach (var a in live) a(); Where(); }; canvas.Viewed += Where; canvas.MenuWanted += OpenMenu;
        canvas.BrushGone += () => { pieces.Clear(); brush = null; Hint(); }; canvas.Placed += () => { if (brush is "build:random") canvas.SetBrush(Building("random")); };

        // ---- top ----
        title = Ui.Text(level.Name, 15, bold: true, wrap: false); title.VerticalAlignment = VerticalAlignment.Center; title.MaxWidth = 340;
        undoButton = Ui.IconButton("\uE7A7", "Undo (Ctrl+Z)", () => Step(undo, redo)); redoButton = Ui.IconButton("\uE7A6", "Redo (Ctrl+Y)", () => Step(redo, undo));
        var status = Ui.Text("", 12.5, soft: true, wrap: false); status.VerticalAlignment = VerticalAlignment.Center; status.HorizontalAlignment = HorizontalAlignment.Right; status.SetBinding(TextBlock.TextProperty, new Binding("Text") { Source = MainWindow.Current.Status });
        var left = Ui.H(6, Ui.Button("Done", Close, null, "\uE72B"), title.Pad(10, 0, 8), undoButton, redoButton); var right = Ui.H(8, Ui.IconButton("\uE897", "Keys and mouse", ShowKeys), Ui.Button("Try it", Try, "Primary", "\uE768").Tip("Plays the level in the game (F5)"));
        var bar = Ui.Cols("auto * auto", left, status.Pad(10, 0, 12), right).Pad(12, 9, 12, 9);

        // ---- pieces ----
        pieces = new PickList(Array.Empty<PickItem>(), null, 60, true); pieces.MenuFor = PieceMenu; pieces.Reset(Pieces()); pieces.Chosen += p => Take(p.Id); Point pressed = default; bool held = false;
        pieces.List.PreviewMouseLeftButtonDown += (_, e) => { pressed = e.GetPosition(this); held = true; };
        // Pulling a piece straight into the level works too.
        pieces.List.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { held = false; return; }
            if (held && canvas.Brush != null && (e.GetPosition(this) - pressed).Length > 7 && e.OriginalSource is not System.Windows.Controls.Primitives.Thumb) { held = false; canvas.BeginDrop(canvas.Brush); e.Handled = true; }
        };
        var shelf = new Border { Padding = new Thickness(10, 10, 4, 0), Child = pieces }.Use(Border.BackgroundProperty, "Side");

        // ---- settings and bottom ----
        scroll = Ui.Scroll(null); var sidePanel = new Border { Child = scroll }.Use(Border.BackgroundProperty, "Side");
        warning = Ui.Button("", () => (problems.Count > 0 ? problems[0].Fix : null)?.Invoke(), "Ghost"); warning.Use(ForegroundProperty(), "Bad"); warning.Visibility = Visibility.Collapsed; warning.MinHeight = 26;
        zoomText = Ui.Button("100%", () => canvas.Fit(), "Ghost").Tip("Shows the whole level (F)").Name("Fit"); zoomText.MinWidth = 56; zoomText.MinHeight = 26;
        front = Ui.Switch(true, on => canvas.Front = on, "Foreground").Tip("The scenery's nearest layer"); snap = Ui.Switch(true, on => canvas.Snapping = on, "Snap").Tip("Lines things up with their neighbours. Hold Alt for a moment without it."); hint.VerticalAlignment = place.VerticalAlignment = VerticalAlignment.Center; hint.TextTrimming = TextTrimming.CharacterEllipsis;
        Button Small(string g, string tip, Action a) { var b = Ui.IconButton(g, tip, a); b.MinHeight = 26; b.Padding = new Thickness(7, 0, 7, 0); return b; }
        var foot = Ui.Cols("* auto", Ui.Cols("auto *", warning, hint.Pad(6, 0, 16)), Ui.H(14, place, snap, front, Ui.H(0, Small("\uE738", "Zoom out", () => canvas.ZoomBy(.8)), zoomText, Small("\uE710", "Zoom in", () => canvas.ZoomBy(1.25))))).Pad(10, 5, 10, 5);

        foreach (var h in new[] { "auto", "auto", "*", "auto", "auto" }) RowDefinitions.Add(new RowDefinition { Height = h == "*" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        Children.Add(bar.At()); Children.Add(Ui.Line().At(0, 1)); Children.Add(Ui.Cols("246 * 292", shelf, canvas, sidePanel).At(0, 2)); Children.Add(Ui.Line().At(0, 3)); Children.Add(foot.At(0, 4));
        checker.Tick += (_, _) => { checker.Stop(); Check(); }; // Listening on the window, because the keyboard focus gets lost whenever the control that has it disappears.
        Loaded += (_, _) => { MainWindow.Current.PreviewKeyDown += Keys; canvas.Focus(); }; Unloaded += (_, _) => { MainWindow.Current.PreviewKeyDown -= Keys; checker.Stop(); }; Buttons(); ShowPanel(); Hint(); checker.Start();
    }
    static DependencyProperty ForegroundProperty() => Control.ForegroundProperty;
    void Close() { canvas.SetBrush(null); Doc.FlushAll(); done(); }

    // ---- changes ----------------------------------------------------------------------------------

    string Json() => level.ToJson().ToJsonString();
    int[] Chosen() => canvas.Selection.Select(o => level.Objects.IndexOf(o)).ToArray();
    /// <summary>Remembers what was, and saves what is.</summary>
    void Commit()
    {
        var json = Json(); if (json == now.Json) { merge = null; return; }
        // Pulling a slider makes many small changes that belong together.
        if (merge == null || merge != lastMerge || DateTime.UtcNow - lastChange > TimeSpan.FromSeconds(1.5)) undo.Push(now);
        lastMerge = merge; lastChange = DateTime.UtcNow; merge = null; redo.Clear(); now = (json, Chosen()); Store();
    }
    void Store()
    {
        var o = JsonNode.Parse(now.Json).AsObject(); foreach (var k in new[] { "world", "source", "music", "joints" }) if (!o.ContainsKey(k)) doc.Data.Remove(k);
        foreach (var (k, v) in o.ToList()) doc.Data[k] = v?.DeepClone(); doc.Touch(); title.Text = level.Name; Buttons(); checker.Stop(); checker.Start();
    }
    void Step(Stack<(string, int[])> from, Stack<(string, int[])> to)
    {
        if (canvas.Busy || from.Count == 0) return; to.Push(now); now = from.Pop(); level = Level.FromJson(JsonNode.Parse(now.Json).AsObject()); var pick = now.Chosen; canvas.Show(level); lastMerge = null;
        canvas.Select(pick.Where(i => i >= 0 && i < level.Objects.Count).Select(i => level.Objects[i])); Store();
    }
    void Buttons() { undoButton.IsEnabled = undo.Count > 0; redoButton.IsEnabled = redo.Count > 0; }
    /// <summary>Changes settings of the chosen objects. key joins the many small steps of one slider into one.</summary>
    void Edit(Action a, string key = null, bool all = false, bool pins = true) { var carry = Stamp.Carry(level, Sel); a(); if (pins) carry(); merge = key; if (all) canvas.Refresh(); else canvas.Follow(canvas.Selection.ToList(), true); canvas.Settle(); }

    // ---- pieces -----------------------------------------------------------------------------------

    string brush; Dictionary<string, PickItem> known;
    IEnumerable<PickItem> Things()
    {
        var others = State.Mods.Where(m => m.Id != mod.Id).ToList();
        return Picker.Own(new[] { mod }, mod, "enemies", "blocks").Concat(Picker.Own(others, mod, "enemies", "blocks")).Concat(Picker.Enemies()).Concat(Picker.Blocks().Where(b => b.Group is "Wood" or "Glass" or "Stone" or "Explosives" or "Ground")).Concat(Picker.Special(painter)).Concat(Picker.Blocks().Where(b => b.Group is not ("Wood" or "Glass" or "Stone" or "Explosives" or "Ground")));
    }
    IEnumerable<PickItem> Pieces()
    {
        var things = Things().ToList(); known = things.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First()); int cut = things.FindIndex(t => t.Group == "Special");
        var ready = Architect.Kinds.Select(k => new PickItem("build:" + k.Id, k.Name, Group: "Buildings", Draw: () => painter.Sketch(new Architect(new Random(3)).Build(k.Id), 396, 222)));
        var saved = !Directory.Exists(Stamp.Folder) ? [] : Directory.EnumerateFiles(Stamp.Folder, "*.json").Order(StringComparer.CurrentCultureIgnoreCase).Select(f => { try { var s = Stamp.FromJson(Core.Json.ReadObject(f)); return new PickItem("saved:" + f, s.Name ?? Path.GetFileNameWithoutExtension(f), Group: "My buildings", Draw: () => painter.Sketch(s, 396, 222)); } catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { return null; } }).Where(p => p != null).ToList();
        return things.Take(cut).Concat(saved).Concat(ready).Concat(things.Skip(cut));
    }
    Stamp Building(string kind) { string[] who = level.Side == "dark" ? ["LEVELGOAL_BIRD_SHOCKTROOPER", "LEVELGOAL_BIRD_SOLDIER_RED", "LEVELGOAL_BIRD_SOLDIER_YELLOW"] : ["LEVELGOAL_PIG_BATTLEDROID", "LEVELGOAL_PIG_BATTLEDROID", "LEVELGOAL_PIG_TUSKENRAIDER"]; architect.Enemies = who.Select(Game.Same).ToArray(); return architect.Build(kind); }
    void Take(string id)
    {
        Ui.Guard(() => { brush = id; canvas.SetBrush(id.StartsWith("build:") ? Building(id[6..]) : id.StartsWith("saved:") ? Stamp.FromJson(Core.Json.ReadObject(id[6..])) : Stamp.One(id)); Hint(); });
        canvas.Focus();
    }
    ContextMenu PieceMenu(PickItem p)
    {
        if (!p.Id.StartsWith("saved:")) return null; var m = new ContextMenu(); Add(m, "Delete", () => { if (!Dialogs.Confirm($"Delete {p.Name}?", "It disappears from the list. Levels that already have it keep it.", "Delete")) return; File.Delete(p.Id[6..]); canvas.SetBrush(null); pieces.Reset(Pieces()); }); return m;
    }
    void SaveBuilding()
    {
        if (canvas.Selection.Count == 0 || Dialogs.Ask("Save as a building", "Name", "", "Save") is not { } name) return; Directory.CreateDirectory(Stamp.Folder); var b = canvas.BoundsOf(canvas.Selection); var s = Stamp.Copy(canvas.Selection, level.Joints, b.X + b.Width / 2, b.Bottom); s.Name = name;
        var f = Path.Combine(Stamp.Folder, ModStore.Slug(name) + ".json"); for (int i = 2; File.Exists(f); i++) f = Path.Combine(Stamp.Folder, $"{ModStore.Slug(name)}_{i}.json"); Core.Json.Write(f, s.ToJson()); pieces.Reset(Pieces());
    }
    void Hint() => hint.Text = canvas.Brush != null ? "Click to place it. Q and E turn it. Esc when you're done." : canvas.Selection.Count == 0 ? "Pick a piece on the left, or click something in the level." : "Drag to move it, or Ctrl+drag for a copy. Q and E turn it.";
    void Where() { var c = canvas.Spot; place.Text = $"{c.X:0.00} across, {-c.Y:0.00} up"; zoomText.Content = $"{canvas.Zoom / 1.3:0}%"; }

    // ---- what can be done with the chosen things --------------------------------------------------

    List<LevelObject> Sel => canvas.Selection;
    void Delete()
    {
        if (canvas.Joint is { } j) { level.Joints.Remove(j); canvas.Select(Sel.ToList()); canvas.Refresh(); canvas.Settle(); return; }
        if (Sel.Count == 0) return; var gone = Sel.ToHashSet(); var names = gone.Where(o => o.Name != null).Select(o => o.Name).ToHashSet(); level.Objects.RemoveAll(gone.Contains);
        foreach (var x in level.Joints.OfType<JsonObject>().Where(x => names.Contains(x.Text("end1", "")) || names.Contains(x.Text("end2", ""))).ToList()) level.Joints.Remove(x);
        canvas.Select(Array.Empty<LevelObject>()); canvas.Refresh(); canvas.Settle();
    }
    void Copy() { if (Sel.Count == 0) return; var b = canvas.BoundsOf(Sel); clip = Stamp.Copy(Sel, level.Joints, b.X + b.Width / 2, b.Y + b.Height / 2); }
    void Paste(Point? at = null)
    {
        if (clip == null) return; var p = at ?? canvas.Spot; if (canvas.Snapping) p = new(Math.Round(p.X / .05) * .05, Math.Round(p.Y / .05) * .05); Added(clip.PutInto(level, p.X, p.Y));
    }
    void Duplicate() { if (Sel.Count == 0) return; var b = canvas.BoundsOf(Sel); Added(Stamp.Copy(Sel, level.Joints, 0, 0).PutInto(level, b.Width, 0)); } // right beside, so that repeating it builds a row
    void Added(List<LevelObject> n) { canvas.Refresh(); canvas.Select(n); canvas.Settle(); }
    void Nudge(double x, double y) { if (canvas.SlingChosen) { level.SlingX += x; level.SlingY += y; canvas.Team(); merge = "nudge"; canvas.Settle(); foreach (var a in live) a(); } else if (Sel.Count > 0) { Edit(() => { foreach (var o in Sel) { o.X = Math.Round(o.X + x, 4); o.Y = Math.Round(o.Y + y, 4); } }, "nudge"); foreach (var a in live) a(); } }
    void Mirror() { if (Sel.Count == 0) return; var b = canvas.BoundsOf(Sel); Edit(() => Stamp.Mirror(Sel, level.Joints, b.X + b.Width / 2, canvas.LookOf), all: true, pins: false); ShowPanel(); }
    /// <summary>Lets everything chosen fall until it lands on something. Things that are joined fall together.</summary>
    void Fall()
    {
        if (Sel.Count == 0) return; var left = Sel.ToHashSet(); var solid = level.Objects.Where(o => !left.Contains(o) && Solid(o)).Select(canvas.OutlineOf).ToList(); var parts = new List<List<LevelObject>>(); var rest = Sel.ToList();
        while (rest.Count > 0) { var part = canvas.Joined(new[] { rest[0] }).Where(left.Contains).ToList(); parts.Add(part); rest.RemoveAll(part.Contains); }
        Edit(() =>
        {
            foreach (var part in parts.OrderByDescending(p => canvas.BoundsOf(p).Bottom))
            {
                double fall = level.Ground ? Math.Max(0, -canvas.BoundsOf(part).Bottom) : double.PositiveInfinity; foreach (var o in part) { var a = canvas.OutlineOf(o); foreach (var s in solid) fall = Math.Min(fall, Shapes.Gap(a, s)); }
                if (!double.IsInfinity(fall)) foreach (var o in part) o.Y += fall; canvas.Follow(part); solid.AddRange(part.Where(Solid).Select(canvas.OutlineOf));
            }
        }); foreach (var a in live) a();
    }
    bool Solid(LevelObject o) => canvas.LookOf(o) is { } l && !l.Area && !l.Veil && !l.Info.Ghost && l.Info.Material is not "sensor";
    void Align(int way)
    {
        var all = canvas.BoundsOf(Sel); Edit(() =>
        {
            foreach (var o in Sel) { var b = canvas.BoundsOf(new[] { o }); switch (way) { case 0: o.X += all.X - b.X; break; case 1: o.X += all.X + all.Width / 2 - b.X - b.Width / 2; break; case 2: o.X += all.Right - b.Right; break; case 3: o.Y += all.Y - b.Y; break; case 4: o.Y += all.Y + all.Height / 2 - b.Y - b.Height / 2; break; case 5: o.Y += all.Bottom - b.Bottom; break; } }
        });
    }
    /// <summary>The same gap between all of them.</summary>
    void Spread(bool across)
    {
        if (Sel.Count < 3) return; var s = Sel.Select(o => (O: o, B: canvas.BoundsOf(new[] { o }))).OrderBy(x => across ? x.B.X : x.B.Y).ToList(); var all = canvas.BoundsOf(Sel); double room = (across ? all.Width - s.Sum(x => x.B.Width) : all.Height - s.Sum(x => x.B.Height)) / (s.Count - 1), at = across ? all.X : all.Y;
        Edit(() => { foreach (var (o, b) in s) { if (across) { o.X += at - b.X; at += b.Width + room; } else { o.Y += at - b.Y; at += b.Height + room; } } });
    }
    void SelectSame() { var types = Sel.Select(o => o.Type).ToHashSet(); canvas.Select(level.Objects.Where(o => types.Contains(o.Type)).ToList()); }

    // ---- menus, keys and playing ------------------------------------------------------------------

    static void Add(ContextMenu m, string name, Action a, bool on = true) { var i = new MenuItem { Header = name, IsEnabled = on }; i.Click += (_, _) => Ui.Guard(a); m.Items.Add(i); }
    void OpenMenu(Point at)
    {
        var m = new ContextMenu { PlacementTarget = canvas }; bool any = Sel.Count > 0;
        if (any) { Add(m, "Copy", Copy); Add(m, "Duplicate", Duplicate); } Add(m, "Paste here", () => Paste(at), clip != null);
        if (any) { Add(m, "Mirror", Mirror); Add(m, "Let it fall", Fall); Add(m, "Choose everything like this", SelectSame); Add(m, "Choose everything joined to it", () => canvas.Select(canvas.Joined(Sel))); Add(m, "Swap for something else", Swap); Add(m, "Save as a building", SaveBuilding); Add(m, "Delete", Delete); }
        else { Add(m, "Choose everything", () => canvas.Select(level.Objects.ToList())); Add(m, "Put the slingshot here", () => { level.SlingX = Math.Round(at.X / .05) * .05; level.SlingY = Math.Abs(at.Y) < .3 && level.Ground ? 0 : Math.Round(at.Y / .05) * .05; canvas.Team(); canvas.Settle(); canvas.SelectSling(); }); }
        m.IsOpen = true;
    }
    void Swap()
    {
        if (Sel.Count == 0 || Picker.Show("Swap for something else", Things(), Sel[^1].Type) is not { } id) return;
        Edit(() => { foreach (var o in Sel) { var n = Stamp.Make(id); o.Type = id; o.Extra = n.Extra; } }, all: true); ShowPanel();
    }
    void Keys(object sender, KeyEventArgs e)
    {
        var focus = Keyboard.FocusedElement; if (focus is TextBox or ComboBox or ComboBoxItem) return; bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0; double step = shift ? .1 : .01, turn = shift ? Math.PI / 2 : Math.PI / 12; bool used = true;
        if (e.Key == Key.F5) Ui.Guard(Try);
        else if (canvas.Busy) return;
        else if (ctrl) switch (e.Key)
        {
            case Key.Z: if (shift) Step(redo, undo); else Step(undo, redo); break; case Key.Y: Step(redo, undo); break; case Key.C: Copy(); break; case Key.X: Copy(); Delete(); break; case Key.V: Paste(); break;
            case Key.D: Duplicate(); break; case Key.A: canvas.Select(level.Objects.ToList()); break; case Key.S: Doc.FlushAll(); break; default: used = false; break;
        }
        else if (focus is ListBoxItem && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter) return;
        else switch (e.Key)
        {
            case Key.Escape: if (canvas.Brush != null) { canvas.SetBrush(null); pieces.Clear(); brush = null; Hint(); } else canvas.Select(Array.Empty<LevelObject>()); break;
            case Key.Delete or Key.Back: Delete(); break; case Key.Left: Nudge(-step, 0); break; case Key.Right: Nudge(step, 0); break; case Key.Up: Nudge(0, -step); break; case Key.Down: Nudge(0, step); break;
            case Key.Q: canvas.TurnBy(-turn); break; case Key.E: canvas.TurnBy(turn); break; case Key.M: Mirror(); break; case Key.G: Fall(); break;
            case Key.F: if (Sel.Count > 0 && shift) canvas.Fit(canvas.BoundsOf(Sel)); else canvas.Fit(); break; case Key.OemPlus or Key.Add: canvas.ZoomBy(1.25); break; case Key.OemMinus or Key.Subtract: canvas.ZoomBy(.8); break;
            default: used = false; break;
        }
        if (used) e.Handled = true;
    }
    static void ShowKeys()
    {
        var rows = new (string, string)[] { ("Click a piece, then the level", "Places it, again and again"), ("Right click or Esc", "Stops placing"), ("Drag", "Moves; Shift keeps it straight, Alt moves freely"), ("Ctrl+drag", "Leaves a copy behind"), ("Drag over empty space", "Chooses everything in the box"), ("Shift+click", "Adds to what is chosen"), ("Click again", "Chooses what lies behind"), ("Double-click", "Chooses everything joined to it"),
            ("Wheel", "Zooms"), ("Right, middle or Space+drag", "Moves the view"), ("Q, E", "Turns by 15°, with Shift by 90°"), ("Arrow keys", "Moves a tiny bit, with Shift a bit more"), ("G", "Lets it fall until it lands"), ("M", "Mirrors"), ("Ctrl+D", "Puts a copy right beside it"), ("Ctrl+C, X, V", "Copies, cuts and pastes, also between levels"), ("Ctrl+Z, Ctrl+Y", "Undoes and redoes"), ("F, Shift+F", "Shows the whole level, or what is chosen"), ("F5", "Plays the level") };
        Window w = null; var g = Ui.Cols("auto *"); int n = 0; foreach (var (k, v) in rows) { g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.Children.Add(Ui.Text(k, 13, bold: true, wrap: false).Pad(0, 4, 22, 4).At(0, n)); g.Children.Add(Ui.Text(v, 13, soft: true).Pad(0, 4, 0, 4).At(1, n)); n++; }
        var ok = Ui.Button("OK", () => w.Close(), "Primary"); ok.IsDefault = true; w = Dialogs.Make("Keys and mouse", new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(0, g, Dialogs.Buttons(ok)) }, 580); w.ShowDialog();
    }
    void Try() { canvas.Focus(); MainWindow.Current.Try(mod, doc.File); }
}
