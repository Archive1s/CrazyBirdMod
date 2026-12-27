using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

// The right side of the level editor: settings of the level, or of whatever is chosen in it.
public sealed partial class LevelEditor
{
    StackPanel panel, checks; readonly List<Action> live = new(); List<(string Text, Action Fix, bool Serious)> problems = new(); bool queued;

    /// <summary>Fills the panel once the mouse has settled, however often the choice changed meanwhile.</summary>
    void ShowPanel() { if (queued) return; queued = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { queued = false; FillPanel(); }); }
    void FillPanel()
    {
        Hint(); live.Clear(); checks = null; panel = new StackPanel { Margin = new Thickness(16, 14, 14, 24) };
        if (canvas.Joint is { } j && level.Joints.Contains(j)) JointPanel(j); else if (canvas.SlingChosen) SlingPanel(); else if (Sel.Count == 1) ObjectPanel(Sel[0]); else if (Sel.Count > 1) ManyPanel(); else LevelPanel();
        scroll.Content = panel; scroll.ScrollToTop();
    }

    // ---- rows -------------------------------------------------------------------------------------

    void Put(FrameworkElement e, double above = 0) { if (above > 0) e.Margin = new Thickness(0, above, 0, 0); panel.Children.Add(e); }
    void Head(string s) => Put(Ui.Text(s, 14, bold: true), panel.Children.Count == 0 ? 0 : 22);
    void Say(string s) => Put(Ui.Text(s, 12.5, soft: true), 4);
    static Button Wide(string text, Action click, string icon = null) { var b = Ui.Button(text, click, null, icon); b.HorizontalAlignment = HorizontalAlignment.Stretch; return b; }
    /// <summary>A small box for one number. The arrow keys change it in steps.</summary>
    FrameworkElement Number(string label, Func<double> get, Action<double> set, double step = .05, string key = null)
    {
        var t = new TextBox { Text = Ui.Number(get()), Padding = new Thickness(7, 5, 7, 5), MinHeight = 30 }.Name(label); void Set(double v) { Edit(() => set(v), key ?? label); t.Text = Ui.Number(get()); }
        void Typed() { if (double.TryParse(t.Text, out var v)) { if (Math.Abs(v - get()) > 1e-6) Set(v); } t.Text = Ui.Number(get()); }
        t.LostKeyboardFocus += (_, _) => Typed(); t.GotKeyboardFocus += (_, _) => t.SelectAll(); t.PreviewKeyDown += (_, e) => { int way = e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0; if (way != 0) { Set(Math.Round(get() / step) * step + way * step); e.Handled = true; } else if (e.Key == Key.Enter) { Typed(); canvas.Focus(); e.Handled = true; } else if (e.Key == Key.Escape) { t.Text = Ui.Number(get()); canvas.Focus(); e.Handled = true; } };
        live.Add(() => { if (!t.IsKeyboardFocused) t.Text = Ui.Number(get()); }); return Ui.V(3, Ui.Text(label, 12.5, soft: true, wrap: false), t);
    }
    void Numbers(params FrameworkElement[] items) { var g = new Grid(); for (int i = 0; i < items.Length; i++) { g.ColumnDefinitions.Add(new ColumnDefinition()); items[i].Margin = new Thickness(i == 0 ? 0 : 4, 0, i == items.Length - 1 ? 0 : 4, 0); g.Children.Add(items[i].At(i)); } Put(g, 10); }
    void Slide(string label, string about, double min, double max, double step, double normal, Func<double> get, Action<double> set, bool whole = false)
    {
        var s = new NumberSlider(get(), min, max, step, normal, v => { if (whole) Whole(() => set(v), label); else Edit(() => set(v), label); }, 156, true).Name(label); live.Add(() => s.Set(get())); var words = Ui.Text(label, 13); if (about != null) words.Tip(about); Put(Ui.V(1, words, s), 10);
    }
    void Toggle(string label, bool on, Action<bool> set) { var s = Ui.Switch(on, set).Name(label); var words = Ui.Text(label, 13); words.VerticalAlignment = VerticalAlignment.Center; Put(Ui.Cols("* auto", words, s), 10); }
    void Choose(string label, IEnumerable<(string, string)> items, string value, Action<string> set) { var c = Ui.Choice(items, value, set, double.NaN).Name(label); c.HorizontalAlignment = HorizontalAlignment.Stretch; Put(Ui.V(3, Ui.Text(label, 12.5, soft: true), c), 10); }
    /// <summary>Changes something about the level itself.</summary>
    void Whole(Action a, string key = null) { a(); merge = key; canvas.Refresh(); canvas.Settle(); }
    JsonObject Extra(LevelObject o) => o.Extra ??= new JsonObject();

    // ---- the level --------------------------------------------------------------------------------

    void LevelPanel()
    {
        Head("Level"); var name = Ui.Input(level.Name, null, s => { if (s.Trim() != "") { level.Name = s.Trim(); merge = "name"; Commit(); } }).Name("Name"); Put(Ui.V(3, Ui.Text("Name", 12.5, soft: true), name), 6);
        if (Game.Now.Sides) Choose("Side", new[] { ("light", "Birds against pigs"), ("dark", "Pigs against birds") }, level.Side, v => { Whole(() => level.Side = v); });
        var label = Ui.Text(SceneryName(), 13, wrap: false); label.VerticalAlignment = VerticalAlignment.Center; var picture = new Image { Height = 56, Width = 99, Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality); var theme = level.Theme; Thumbs.Run(() => painter.ScenePicture(theme, 198, 112), b => picture.Source = b);
        var scenery = Ui.Button(null, () => { if (Picker.Show("Scenery", CreatePage.Sceneries(mod), level.Theme) is { } t) { Whole(() => level.Theme = t); ShowPanel(); } }); scenery.Content = Ui.Cols("auto *", picture, label.Pad(10)); scenery.Padding = new Thickness(5); scenery.HorizontalAlignment = HorizontalAlignment.Stretch; scenery.HorizontalContentAlignment = HorizontalAlignment.Stretch; Put(Ui.V(3, Ui.Text("Scenery", 12.5, soft: true), scenery.Name("Scenery")), 10);
        var tunes = Names.Tunes.Select(t => (t, Names.Tune(t)));
        Choose("Music", new[] { ("", "The scenery's own") }.Concat(mod.Sounds.Select(f => (ModStore.Slug(Path.GetFileNameWithoutExtension(f)), Path.GetFileNameWithoutExtension(f)))).Concat(tunes), level.Music ?? "", v => { level.Music = v == "" ? null : v; Commit(); });
        Toggle("Solid floor", level.Ground, on => Whole(() => level.Ground = on)); Slide("Gravity", $"{Game.Now.Gravity.ToString(System.Globalization.CultureInfo.InvariantCulture)} is normal. 0 lets everything float.", 0, 6, .05, Game.Now.Gravity, () => level.Gravity, v => level.Gravity = v, true);
        if (!Game.Now.Sides) Slide("Water", "How high it stands. 0 is a level without water.", 0, 12, .1, 0, () => level.Water ?? 0, v => level.Water = v <= 0 ? null : v, true);

        Head(level.Side == "dark" ? "Pigs to shoot" : "Birds to shoot"); var team = new StackPanel(); void Team() { team.Children.Clear(); for (int i = 0; i < level.Birds.Count; i++) team.Children.Add(Shooter(i, Team)); } Team(); Put(team, 6);
        Put(Wide("Add one", () => { if (Shooters() is { } id) { Whole(() => level.Birds.Add(id)); Team(); } }, "\uE710"), 8);

        Head("Stars"); Say("Finishing it gives one star. More points give more."); Numbers(Number("Two stars from", () => level.Stars[0], v => level.Stars[0] = (int)Math.Max(0, v), 1000), Number("Three stars from", () => level.Stars[1], v => level.Stars[1] = (int)Math.Max(0, v), 1000));
        Put(Wide("Suggest scores", () => { level.Stars = Architect.Scores(level); Commit(); foreach (var a in live) a(); }), 8);
        if (level.World?["castleCameraData"] != null) { Head("Camera"); Say("The camera is still where the original level had it."); Put(Wide("Fit it to what is there now", () => { Whole(() => { level.World.Remove("castleCameraData"); level.World.Remove("birdCameraData"); }); canvas.Fit(); ShowPanel(); }), 6); }
        checks = new StackPanel(); Put(checks); ShowChecks();
    }
    string SceneryName() => level.Theme.StartsWith("theme:") ? Picker.NameOf(mod, level.Theme) : Catalog.ThemeName(level.Theme);
    string Shooters(string now = null) => Picker.Show("Choose one", Picker.Own(State.Mods.OrderBy(m => m.Id == mod.Id ? 0 : 1), mod, "birds").Concat(Picker.Characters().OrderBy(c => c.Group == null || c.Group.StartsWith(level.Side == "dark" ? "Pork" : "Bird") ? 0 : 1)), now);
    FrameworkElement Shooter(int i, Action again)
    {
        var id = level.Birds[i]; var own = id.Contains(':') ? Picker.Own(State.Mods, mod, "birds").FirstOrDefault(p => p.Id == id) : null; var c = Catalog.Characters.FirstOrDefault(c => c.Id == id); var name = Ui.Text(own?.Name ?? c?.Name ?? Picker.NameOf(mod, id), 13, wrap: false); name.VerticalAlignment = VerticalAlignment.Center;
        Button Small(string g, string tip, Action a, bool on = true) { var b = Ui.IconButton(g, tip, a); b.Padding = new Thickness(5, 0, 5, 0); b.MinHeight = 28; b.IsEnabled = on; return b; }
        void Change(Action a) { Whole(a); again(); }
        var pick = Ui.Button(null, () => { if (Shooters(id) is { } n) Change(() => level.Birds[i] = n); }, "Ghost"); pick.Content = Ui.Cols("30 *", Thumbs.FileOr(own?.File, own?.Sprite ?? (c == null ? null : Catalog.Blocks[c.Def].Sprite), 28, 28), name.Pad(8)); pick.Padding = new Thickness(4, 2, 4, 2); pick.HorizontalContentAlignment = HorizontalAlignment.Stretch; pick.HorizontalAlignment = HorizontalAlignment.Stretch; pick.Name(name.Text).Tip("Swap for another one");
        return Ui.Cols("* auto auto auto", pick, Small("\uE70E", "Earlier", () => Change(() => (level.Birds[i - 1], level.Birds[i]) = (level.Birds[i], level.Birds[i - 1])), i > 0), Small("\uE70D", "Later", () => Change(() => (level.Birds[i + 1], level.Birds[i]) = (level.Birds[i], level.Birds[i + 1])), i < level.Birds.Count - 1), Small("\uE711", "Remove", () => Change(() => level.Birds.RemoveAt(i))));
    }
    void SlingPanel()
    {
        Head("Slingshot"); Say("Drag it wherever the birds should start. The rest of the team waits behind it."); Numbers(Number("Across", () => level.SlingX, v => { level.SlingX = v; canvas.Team(); }), Number("Up", () => -level.SlingY, v => { level.SlingY = -v; canvas.Team(); }));
        Put(Wide("Back to the usual place", () => Whole(() => level.SlingX = level.SlingY = 0)), 12);
    }

    // ---- what is wrong with it --------------------------------------------------------------------

    void Check()
    {
        problems = LevelCheck.Run(level, canvas.LookOf).Select(f => (f.Text, (Action)(() => Lead(f)), f.Serious)).ToList(); ShowChecks();
        warning.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed; if (problems.Count > 0) { warning.Content = problems[0].Text + (problems.Count > 1 ? $", and {problems.Count - 1} more" : ""); warning.Name(problems[0].Text); warning.Use(Control.ForegroundProperty, problems[0].Serious ? "Bad" : "Soft"); }
    }
    void Lead(Finding f) { canvas.Select(f.Which); if (f.Which.Count > 0) { var b = canvas.BoundsOf(f.Which); if (!new Rect(canvas.ToLevel(new()), canvas.ToLevel(new(canvas.ActualWidth, canvas.ActualHeight))).Contains(b)) canvas.Fit(Rect.Union(b, canvas.Frame)); canvas.Focus(); } }
    void ShowChecks()
    {
        if (checks == null) return; checks.Children.Clear(); if (problems.Count == 0) return; checks.Children.Add(Ui.Text("Worth a look", 14, bold: true).Pad(0, 22, 0, 4));
        foreach (var (text, fix, serious) in problems) { var b = Ui.Button(text, fix, "Ghost"); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.HorizontalAlignment = HorizontalAlignment.Stretch; b.Padding = new Thickness(8, 4, 8, 4); b.Margin = new Thickness(-8, 0, 0, 0); if (serious) b.Use(Control.ForegroundProperty, "Bad"); checks.Children.Add(b); }
    }

    // ---- one thing --------------------------------------------------------------------------------

    string NameOf(LevelObject o) => o == Level.FloorObject ? "the background" : known.GetValueOrDefault(o.Type)?.Name ?? Picker.NameOf(mod, o.Type);
    void Tools(params (string Icon, string Tip, Action Do, bool On)[] items) { var w = new WrapPanel(); foreach (var (i, t, a, on) in items) { var b = Ui.IconButton(i[^1..], t, a); if (i.Length > 1 && b.Content is FrameworkElement f) { f.RenderTransformOrigin = new Point(.5, .5); f.RenderTransform = new RotateTransform(90); } b.IsEnabled = on; b.Padding = new Thickness(9, 0, 9, 0); b.Margin = new Thickness(0, 0, 2, 2); w.Children.Add(b); } Put(w, 10); }
    void ObjectPanel(LevelObject o)
    {
        var look = canvas.LookOf(o); var info = look.Info; var title = Ui.V(1, Ui.Text(NameOf(o), 15, bold: true)); title.VerticalAlignment = VerticalAlignment.Center; var kind = known.GetValueOrDefault(o.Type); if (kind?.About != null) title.Children.Add(Ui.Text(kind.About, 12.5, soft: true)); else if (kind?.Group != null) title.Children.Add(Ui.Text(kind.Group, 12.5, soft: true));
        if (look.Image != null && !look.Veil) { var i = new Image { Source = look.Image, Width = 52, Height = 52, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); Put(Ui.Cols("52 *", i, title.Pad(12))); } else Put(title);
        Tools(("\uE8AB", "Swap for something else", Swap, true), ("\uE8C8", "Put a copy right beside it (Ctrl+D)", Duplicate, true), ("\uE7AD", "Turn by 90° (Shift+E)", () => canvas.TurnBy(Math.PI / 2), true), ("\uE89F", "Mirror (M)", Mirror, true), ("\uE74B", "Let it fall until it lands (G)", Fall, !look.Area && !look.Veil), ("\uE74D", "Delete", Delete, true));
        Numbers(Number("Across", () => o.X, v => o.X = v), Number("Up", () => -o.Y, v => o.Y = -v), Number("Turn", () => Math.Round(o.Angle * 180 / Math.PI, 2), v => o.Angle = LevelCanvas.Wrap(v * Math.PI / 180), 15));
        if (info.Themed && Game.Now.Sides) Surface();
        if (info.Explodes) { Head("Explosion"); void S(string key, string label, string about, double max, double step) { double n = info.Extras.Num(key, 0); Slide(label, about, 0, Math.Max(max, n), step, n, () => o.Extra.Num(key, n), v => Extra(o)[key] = v); } S("explosionForce", "Blast", "How hard it throws things.", 60, .5); S("explosionRadius", "Reach", "How far the blast goes.", 8, .1); S("explosionDamage", "Damage", null, 1000, 10); S("explosionDamageRadius", "Damage reach", null, 8, .1); }
        if (look.Area || look.Veil) Region(o, look);
        if (info.Patterns > 1) { Head("Laser"); Choose("Shoots", new[] { ("1", "Three, then a break"), ("2", "Two, then a break"), ("3", "One, then a break"), ("4", "Without a break") }.Take(info.Patterns), ((int)o.Extra.Num("shotPattern", 1)).ToString(), v => Edit(() => Extra(o)["shotPattern"] = int.Parse(v))); }
        if (!look.Area && !look.Veil && info.Material != "missing") Ties(o, info);
        Put(Wide("More settings", () => Raw(o)), 22);
    }
    void Surface()
    {
        var o = Sel[^1]; string now = o.Extra.Text("themeTexture"); Head("Surface"); var pick = Ui.Button(now == null ? "Like the scenery" : Catalog.Pretty(now.Replace("_TEXTURE", "").Replace("THEME_", "")), () =>
        {
            var lib = State.Sprites; var items = lib.Textures.Order().Select(t => new PickItem(t, Catalog.Pretty(t.Replace("_TEXTURE", "").Replace("THEME_", "")), Draw: () => lib.Texture(t) is { } b ? Imaging.Fit(b, 128, 128, false) : null, Tile: true)).Prepend(new PickItem("", "Like the scenery", "BLOCK_STATIC_4X4"));
            if (Picker.Show("Surface", items, now ?? "") is not { } id) return; Edit(() => { foreach (var x in Sel) if (canvas.LookOf(x).Info.Themed) { if (id == "") { x.Extra?.Remove("themeTexture"); } else Extra(x)["themeTexture"] = id; } }); ShowPanel();
        }); pick.HorizontalAlignment = HorizontalAlignment.Stretch; Put(pick.Name("Surface"), 6);
    }
    void Region(LevelObject o, Look look)
    {
        var e = Extra(o); Head("Size"); if (e["radius"] != null || look.Round) Numbers(Number("Radius", () => o.Extra.Num("radius", look.Radius), v => Extra(o)["radius"] = Math.Clamp(v, .05, 60), .1)); else Numbers(Number("Width", () => o.Extra.Num("width", look.Info.W), v => Extra(o)["width"] = Math.Clamp(v, .05, 200), .1), Number("Height", () => o.Extra.Num("height", look.Info.H), v => Extra(o)["height"] = Math.Clamp(v, .05, 200), .1));
        if (e["gravitationMaxForce"] != null)
        {
            double normal = look.Info.Extras.Num("gravitationMaxForce", 20); bool wind = LevelCanvas.Pushes(o), water = look.Info.Water; Head(water ? "Water" : wind ? "Wind" : "Pull"); if (wind) Say("Turn it to change the direction."); else if (!water) Say("Below zero it pushes away instead.");
            Slide(water ? "Lift" : "Strength", null, water || wind ? 0 : -120, wind ? 300 : 120, 1, normal, () => o.Extra.Num("gravitationMaxForce", normal), v => { Extra(o)["gravitationMinForce"] = v; o.Extra["gravitationMaxForce"] = v; });
            if (o.Extra["waterDensityZeroLevel"] != null) Slide("Floating", "Higher lets heavier things float.", 0, 12, .1, look.Info.Extras.Num("waterDensityZeroLevel", 4), () => o.Extra.Num("waterDensityZeroLevel", 4), v => Extra(o)["waterDensityZeroLevel"] = v);
        }
    }
    /// <summary>Every setting as text, for the ones that have no control of their own.</summary>
    void Raw(LevelObject o)
    {
        Window w = null; var t = new TextBox { Text = (o.Extra ?? new JsonObject()).ToJsonString(Core.Json.Options), AcceptsReturn = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Height = 260, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10) }.Name("Settings");
        var ok = Ui.Button("Use these", () => { JsonObject n; try { n = JsonNode.Parse(t.Text) as JsonObject ?? throw new ModException("It has to stay inside { and }."); } catch (JsonException x) { throw new ModException("Line " + (x.LineNumber + 1) + " can't be read. " + x.Message); } Edit(() => o.Extra = n.Count == 0 ? null : n); w.Close(); ShowPanel(); }, "Primary");
        w = Dialogs.Make(NameOf(o), new Border { Padding = new Thickness(24, 14, 24, 22), Child = Ui.V(10, Ui.Text($"What the game reads for this one. Its name in the game is {o.Type}.", soft: true), t, Dialogs.Buttons(Ui.Button("Cancel", () => w.Close()), ok)) }, 560); w.ShowDialog();
    }

    // ---- several things ---------------------------------------------------------------------------

    void ManyPanel()
    {
        Head($"{Sel.Count} things chosen"); Tools(("\uE8AB", "Swap for something else", Swap, true), ("\uE8C8", "Put a copy right beside them (Ctrl+D)", Duplicate, true), ("\uE7AD", "Turn by 90° (Shift+E)", () => canvas.TurnBy(Math.PI / 2), true), ("\uE89F", "Mirror (M)", Mirror, true), ("\uE74B", "Let them fall until they land (G)", Fall, true), ("\uE74D", "Delete", Delete, true));
        Head("Line up"); Tools(("\uE8E4", "Left edges", () => Align(0), true), ("\uE8E3", "Middles, one above the other", () => Align(1), true), ("\uE8E2", "Right edges", () => Align(2), true)); Tools(("r\uE8E4", "Tops", () => Align(3), true), ("r\uE8E3", "Middles, side by side", () => Align(4), true), ("r\uE8E2", "Bottoms", () => Align(5), true));
        if (Sel.Count > 2) Put(Ui.Cols("* 8 *", Wide("Space across", () => Spread(true)).Tip("The same gap between all of them, from left to right"), null, Wide("Space up", () => Spread(false)).Tip("The same gap between all of them, from top to bottom")), 6);
        if (Game.Now.Sides && Sel.All(o => canvas.LookOf(o).Info.Themed)) Surface();
        Head("Join them");
        if (Sel.Count == 2)
        {
            Say($"{NameOf(Sel[0])} and {NameOf(Sel[1])}."); foreach (var (type, name, about) in Core.Joint.Kinds) Put(Wide(name, () => Join(type)).Tip(about), 6); Put(Wide("Chain", () => Chain("ROPE_HEAVY")).Tip("Hangs a chain between them."), 6); Put(Wide("Rope", () => Chain("ROPE_LIGHT")).Tip("Hangs a rope between them."), 6);
        }
        else { Say("Glues every two that touch, so that they hold together like one piece."); Put(Wide("Glue what touches", GlueAll), 6); Put(Wide("Take them apart", Unjoin), 6); }
        Put(Wide("Save as a building", SaveBuilding, "\uE74E"), 22);
    }
    void NeedLoose(params LevelObject[] o) { if (o.All(x => x == Level.FloorObject || canvas.LookOf(x).Info.Fixed)) throw new ModException("One of them has to be able to move. Both are fixed in place."); }
    void Join(int type)
    {
        LevelObject a = Sel[0], b = Sel[1]; NeedLoose(a, b); if (type == 4 && canvas.LookOf(b).Info.Fixed) (a, b) = (b, a); var (gap, at) = Shapes.Touch(canvas.OutlineOf(a), canvas.OutlineOf(b)); if (gap > .3) at = new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var j = Core.Joint.Make(type, a, b, at); if (type == 1) { Core.Joint.Anchor(j, 1, a, new(a.X, a.Y)); Core.Joint.Anchor(j, 2, b, new(b.X, b.Y)); } level.Join(j, a, b); canvas.Refresh(); canvas.Select(j); canvas.Settle();
    }
    void Chain(string link) { LevelObject a = Sel[0], b = Sel[1]; Point Edge(LevelObject from, LevelObject to) { var p = canvas.OutlineOf(from); var c = new Point(from.X, from.Y); var d = new Vector(to.X - from.X, to.Y - from.Y); d.Normalize(); double far = 0; for (double t = 0; t < 40; t += .02) { if (!Shapes.Contains(p, c + d * t)) break; far = t; } return c + d * far; } Added(Stamp.Rope(level, a, Edge(a, b), b, Edge(b, a), link)); }
    void GlueAll()
    {
        int n = 0; var together = level.Joints.OfType<JsonObject>().Select(j => (j.Text("end1"), j.Text("end2"))).ToHashSet(); for (int i = 0; i < Sel.Count; i++) for (int k = i + 1; k < Sel.Count; k++)
        {
            LevelObject a = Sel[i], b = Sel[k]; if (!Solid(a) || !Solid(b) || canvas.LookOf(a).Info.Fixed && canvas.LookOf(b).Info.Fixed || a.Name != null && b.Name != null && (together.Contains((a.Name, b.Name)) || together.Contains((b.Name, a.Name)))) continue; var (gap, at) = Shapes.Touch(canvas.OutlineOf(a), canvas.OutlineOf(b)); if (gap > .03) continue; level.Join(Core.Joint.Make(2, a, b, at), a, b); n++;
        }
        if (n == 0) throw new ModException("None of them touch, or they are glued already."); canvas.Refresh(); canvas.Settle();
    }
    void Unjoin() { var names = Sel.Where(o => o.Name != null).Select(o => o.Name).ToHashSet(); foreach (var j in level.Joints.OfType<JsonObject>().Where(j => names.Contains(j.Text("end1", "")) && names.Contains(j.Text("end2", ""))).ToList()) level.Joints.Remove(j); canvas.Refresh(); canvas.Settle(); }

    // ---- joints -----------------------------------------------------------------------------------

    static string KindName(JsonObject j) => Core.Joint.Kinds.FirstOrDefault(k => k.Type == (int)j.Num("type", 0)).Name ?? "Joined";
    void Ties(LevelObject o, BlockInfo info)
    {
        var named = level.Named(); var mine = o.Name == null ? new() : level.Joints.OfType<JsonObject>().Where(j => j.Text("end1") == o.Name || j.Text("end2") == o.Name).ToList(); if (mine.Count == 0 && info.Fixed) return; Head("Joined to");
        foreach (var j in mine)
        {
            var other = named.GetValueOrDefault(j.Text("end1") == o.Name ? j.Text("end2", "") : j.Text("end1", "")); var b = Ui.Button(null, () => canvas.Select(j), "Ghost"); b.Content = Ui.V(0, Ui.Text(other == null ? "Something that is gone" : char.ToUpper(NameOf(other)[0]) + NameOf(other)[1..], 13, wrap: false), Ui.Text(KindName(j), 12, soft: true)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.HorizontalAlignment = HorizontalAlignment.Stretch; b.Padding = new Thickness(8, 4, 8, 4); b.Margin = new Thickness(-8, 0, 0, 0); b.Name(KindName(j)); var x = Ui.IconButton("\uE711", "Take apart", () => { level.Joints.Remove(j); canvas.Refresh(); canvas.Settle(); ShowPanel(); }); panel.Children.Add(Ui.Cols("* auto", b, x));
        }
        if (mine.Count == 0) Say("Nothing yet. Choose two things together to join them, or hold this one in the air:"); if (info.Fixed) return;
        void Hold(int type, Action<JsonObject> more = null) { if (!level.Ground) throw new ModException("This needs the solid floor, because the background belongs to it. Switch it on in the level's settings, or join this to a piece of ground."); var j = Core.Joint.Make(type, Level.FloorObject, o, new Point(o.X, o.Y)); more?.Invoke(j); level.Join(j, null, o); canvas.Refresh(); canvas.Select(j); canvas.Settle(); }
        Put(Wide("Pin it so that it can turn", () => Hold(3)), 6); Put(Wide("Let it glide back and forth", () => Hold(4, j => { j["worldAxisX"] = 1; j["worldAxisY"] = 0; })), 6);
        Put(Wide("Hang it from a chain", () => { if (!level.Ground) throw new ModException("This needs the solid floor, because the background belongs to it."); var b = canvas.BoundsOf(new[] { o }); var top = new Point(b.X + b.Width / 2, b.Y); Added(Stamp.Rope(level, Level.FloorObject, new Point(top.X, top.Y - 1.14), o, top)); }), 6);
    }
    void JointPanel(JsonObject j)
    {
        int type = (int)j.Num("type", 0); var named = level.Named(); var a = named.GetValueOrDefault(j.Text("end1", "")); var b = named.GetValueOrDefault(j.Text("end2", "")); Head(KindName(j)); Say(Core.Joint.Kinds.FirstOrDefault(k => k.Type == type).About ?? "");
        foreach (var o in new[] { a, b }.Where(o => o != null && o != Level.FloorObject)) { var go = Ui.Button(NameOf(o), () => canvas.Select(new[] { o }), "Ghost"); go.HorizontalContentAlignment = HorizontalAlignment.Left; go.HorizontalAlignment = HorizontalAlignment.Stretch; go.Padding = new Thickness(8, 4, 8, 4); go.Margin = new Thickness(-8, 0, 0, 0); panel.Children.Add(go); }
        void S(string key, string label, string about, double min, double max, double step, double normal) => Slide(label, about, min, max, step, normal, () => j.Num(key, normal), v => j[key] = v);
        void T(string key, string label, Action<bool> also = null) => Toggle(label, j.Flag(key), on => { Edit(() => { j[key] = on; also?.Invoke(on); }); ShowPanel(); });
        void Degrees(string key, string label, double normal) => Slide(label, null, -360, 360, 5, normal, () => Math.Round(j.Num(key, 0) * 180 / Math.PI, 1), v => j[key] = v * Math.PI / 180);
        Choose("Kind", Core.Joint.Kinds.Select(k => (k.Type.ToString(), k.Name)), type.ToString(), v => { if (a == null || b == null) return; var at = type == 5 ? new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2) : Core.Joint.Where(j, 2, b); var n = Core.Joint.Make(int.Parse(v), a, b, at); foreach (var k in new[] { "end1", "end2", "name" }) n[k] = j[k]?.DeepClone(); int i = level.Joints.IndexOf(j); level.Joints[i] = n; canvas.Refresh(); canvas.Select(n); canvas.Settle(); });
        if (type == 3)
        {
            T("motor", "Turns by itself", on => { if (on && j.Num("motorSpeed", 0) == 0) j["motorSpeed"] = 1; }); if (j.Flag("motor")) { S("motorSpeed", "Speed", "Below zero it turns the other way.", -10, 10, .1, 1); S("maxTorque", "Strength", null, 0, 20000, 100, 10000); }
            T("limit", "Only turns so far", on => { if (on && j.Num("lowerLimit", 0) == 0 && j.Num("upperLimit", 0) > 3) { j["lowerLimit"] = -Math.PI / 4; j["upperLimit"] = Math.PI / 4; } }); if (j.Flag("limit")) { Degrees("lowerLimit", "From, in degrees", -45); Degrees("upperLimit", "To, in degrees", 45); if (j.Flag("motor")) T("backAndForth", "Turns back at the end"); }
        }
        else if (type == 4)
        {
            Slide("Direction", "0 is up and down, 90 is sideways.", 0, 180, 5, 0, () => Math.Round(Math.Atan2(j.Num("worldAxisX", 0), j.Num("worldAxisY", 1)) * 180 / Math.PI + 360) % 180, v => { double r = v * Math.PI / 180; j["worldAxisX"] = Math.Round(Math.Sin(r), 5); j["worldAxisY"] = Math.Round(Math.Cos(r), 5); });
            T("motor", "Moves by itself", on => { if (on && j.Num("motorSpeed", 0) == 0) j["motorSpeed"] = .5; }); if (j.Flag("motor")) { S("motorSpeed", "Speed", "Below zero it starts the other way.", -5, 5, .05, .5); S("maxTorque", "Strength", null, 0, 20000, 100, 10000); T("backAndForth", "Turns back at the end"); }
            T("limit", "Only goes so far"); if (j.Flag("limit")) { S("lowerLimit", "From", "How far it goes one way.", -10, 0, .05, -1); S("upperLimit", "To", "How far it goes the other way.", 0, 10, .05, 1); }
        }
        else if (type == 1) { S("frequency", "Stiffness", null, .2, 20, .1, 4); S("dampingRatio", "Calming", "0 bounces forever.", 0, 1, .05, .5); }
        else if (type == 5) { S("destroyTimer", "Seconds later", null, 0, 5, .1, 0); T("oneWayDestroy", $"Only when {(a == null ? "the first" : NameOf(a))} breaks"); }
        if (type is 2 or 3) T("isDrawn", "Show a screw");
        if (type != 5) { T("breakable", "Can tear", on => { if (on && j.Num("breakForce", 0) <= 0) j["breakForce"] = 5; }); if (j.Flag("breakable")) S("breakForce", "Holds up to", "Low numbers tear easily.", .1, 125, .1, 5); }
        Put(Wide("Take apart", Delete), 22);
    }
}
