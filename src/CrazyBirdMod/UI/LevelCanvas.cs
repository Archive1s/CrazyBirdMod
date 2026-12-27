using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

/// <summary>The level editor's board. It draws the level and turns the mouse into moves, turns and new pieces.</summary>
public sealed class LevelCanvas : FrameworkElement
{
    sealed class Item { public LevelObject O; public Look Look; public readonly DrawingVisual Body = new(); public DrawingVisual Under; public Point[] Outline; public Rect Bounds; public bool Region => Look.Area || Look.Veil; }
    enum Act { None, Press, Pan, Move, Box, Turn, Size, Sling, Joint, Drop }
    /// <summary>A round spot that can be dragged. Id says which side of a region or which end of a joint.</summary>
    readonly record struct Grip(Act Act, int Id, Point At, JsonObject Joint = null);

    readonly Painter painter; readonly VisualCollection children;
    readonly ContainerVisual world = new(), bottom = new(), under = new(), middle = new(), veil = new(), top = new();
    readonly DrawingVisual back = new(), sling = new(), band = new(), joints = new(), front = new(), ghost = new() { Opacity = .7 }, overlay = new();
    readonly Dictionary<LevelObject, Item> items = new(); List<Item> order = new(); readonly DispatcherTimer still = new() { Interval = TimeSpan.FromMilliseconds(220) };
    Scene scene; Rect frame; double zoom = 100; Point origin; bool shown, showFront = true;

    public Level Level { get; private set; }
    /// <summary>What is chosen. The last one is the one that others line up with.</summary>
    public readonly List<LevelObject> Selection = new();
    public JsonObject Joint { get; private set; }
    public bool SlingChosen { get; private set; }
    /// <summary>What the next click puts down.</summary>
    public Stamp Brush { get; private set; }
    public bool Snapping = true;
    /// <summary>Where the mouse is, in the level.</summary>
    public Point Spot { get; private set; }
    public double Zoom => zoom;
    /// <summary>Chosen: something else is selected. Moving: it is being dragged. Changed: a change is complete. Placed: the brush was used.</summary>
    public event Action Chosen, Moving, Changed, Viewed, BrushGone, Placed; public event Action<Point> MenuWanted;

    public LevelCanvas(Painter painter)
    {
        this.painter = painter; children = new VisualCollection(this) { world, overlay }; foreach (var v in new Visual[] { back, bottom, under, sling, middle, band, joints, veil, top, front, ghost }) world.Children.Add(v);
        ClipToBounds = true; Focusable = true; FocusVisualStyle = null; this.Name("Level"); Quality(true); still.Tick += (_, _) => { still.Stop(); Quality(true); };
    }
    protected override int VisualChildrenCount => children.Count;
    protected override Visual GetVisualChild(int i) => children[i];
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(new SolidColorBrush(Palette.Get("Canvas")), null, new Rect(RenderSize));
    // Fast pictures while something moves, fine ones once it stops.
    void Quality(bool fine) { RenderOptions.SetBitmapScalingMode(this, fine ? BitmapScalingMode.HighQuality : BitmapScalingMode.LowQuality); if (!fine) { still.Stop(); still.Start(); } }

    // ---- showing the level ------------------------------------------------------------------------

    public void Show(Level level) { Level = level; items.Clear(); Selection.Clear(); Joint = null; SlingChosen = false; Refresh(); }
    /// <summary>Draws everything again after something was added, taken away or given another look.</summary>
    public void Refresh()
    {
        scene = painter.GetScene(Level.Theme); var here = Level.Objects.ToHashSet(); foreach (var o in items.Keys.Where(o => !here.Contains(o)).ToList()) items.Remove(o); Selection.RemoveAll(o => !here.Contains(o));
        foreach (var o in Level.Objects) { if (!items.TryGetValue(o, out var i)) items[o] = i = new Item { O = o }; Dress(i); }
        order = Level.Objects.Select(o => items[o]).OrderBy(i => i.Look.Z).ToList(); foreach (var c in new[] { bottom, under, middle, veil, top }) c.Children.Clear();
        foreach (var i in order) { if (i.Under != null) under.Children.Add(i.Under); (i.Look.Veil ? veil : i.Look.Z < 1 ? bottom : i.Look.Z < 60 ? middle : top).Children.Add(i.Body); }
        DrawSling(); DrawJoints(); DrawScene(); Overlay();
    }
    /// <summary>Gives an object the picture it should have now and puts it in its place.</summary>
    void Dress(Item i)
    {
        var look = painter.GetLook(i.O, scene) ?? new Look { Info = new BlockInfo { Name = i.O.Type, Type = "box", Material = "missing" }, Box = new Rect(-.2, -.2, .4, .4), Area = true, Tint = Color.FromArgb(150, 220, 40, 40) };
        if (i.Look != look)
        {
            i.Look = look; using (var dc = i.Body.RenderOpen()) Painter.Draw(dc, look, 0, 0, 0);
            if (look.Under == null) i.Under = null; else { i.Under ??= new DrawingVisual(); using var dc = i.Under.RenderOpen(); dc.DrawImage(look.Under, look.UnderBox); }
        }
        Place(i);
    }
    void Place(Item i)
    {
        var t = new MatrixTransform(Painter.Place(i.O.X, i.O.Y, i.O.Angle)); t.Freeze(); i.Body.Transform = t; if (i.Under != null) i.Under.Transform = t;
        i.Outline = Shapes.Outline(i.Look, i.O.X, i.O.Y, i.O.Angle); i.Bounds = Shapes.Bounds(i.Outline);
    }
    /// <summary>Moves the pictures of these objects to where the objects are now.</summary>
    public void Follow(IEnumerable<LevelObject> moved, bool looks = false) { foreach (var o in moved) if (items.TryGetValue(o, out var i)) { if (looks) Dress(i); else Place(i); } DrawJoints(); Overlay(); }
    void DrawSling()
    {
        using (var dc = sling.RenderOpen()) { painter.DrawSling(dc, Level, false); painter.DrawBirds(dc, Level); }
        using (var dc = band.RenderOpen()) painter.DrawSling(dc, Level, true);
    }
    void DrawJoints() { using var dc = joints.RenderOpen(); painter.DrawJoints(dc, Level); }
    Rect Wide => new(frame.X - frame.Width * 1.5, frame.Y - frame.Height * 2.2, frame.Width * 4, frame.Height * 3.9);
    void DrawScene()
    {
        frame = painter.View(Level); double tide = Painter.Tide(Level);
        using (var dc = back.RenderOpen()) Painter.DrawBack(dc, scene, frame, 0, tide, Wide, (1, 0));
        using (var dc = front.RenderOpen()) if (showFront) Painter.DrawFront(dc, scene, frame, 0, tide, Wide, (1, 0));
    }
    public bool Front { get => showFront; set { showFront = value; DrawScene(); } }
    /// <summary>The part of the level the game's camera shows.</summary>
    public Rect Frame => frame;

    // ---- the view ---------------------------------------------------------------------------------

    public Point ToLevel(Point p) => new(origin.X + p.X / zoom, origin.Y + p.Y / zoom);
    Point ToScreen(Point p) => new((p.X - origin.X) * zoom, (p.Y - origin.Y) * zoom);
    Rect ToScreen(Rect r) => new(ToScreen(r.TopLeft), ToScreen(r.BottomRight));
    void Look(double z, Point o)
    {
        zoom = Math.Clamp(z, 14, 1600); var w = Wide; double cx = ActualWidth / 2 / zoom, cy = ActualHeight / 2 / zoom;
        origin = new(Math.Clamp(o.X + cx, w.X, w.Right) - cx, Math.Clamp(o.Y + cy, w.Y, w.Bottom) - cy);
        var t = new MatrixTransform(zoom, 0, 0, zoom, -origin.X * zoom, -origin.Y * zoom); t.Freeze(); world.Transform = t; Quality(false); Overlay(); Viewed?.Invoke();
    }
    public void ZoomBy(double by, Point? at = null) { var p = at ?? new Point(ActualWidth / 2, ActualHeight / 2); var l = ToLevel(p); double z = Math.Clamp(zoom * by, 14, 1600); Look(z, new(l.X - p.X / z, l.Y - p.Y / z)); }
    public void Fit(Rect? what = null)
    {
        if (ActualWidth < 20 || ActualHeight < 20) return; var r = what ?? Rect.Union(frame, new Rect(Level.SlingX - 1.3, Level.SlingY - 1.4, 2.6, 1.7)); double pad = what == null ? .04 : .6;
        double z = Math.Min(Math.Min(ActualWidth / (r.Width * (1 + pad * 2)), ActualHeight / (r.Height * (1 + pad * 2))), 500); Look(z, new(r.X + r.Width / 2 - ActualWidth / 2 / z, r.Y + r.Height / 2 - ActualHeight / 2 / z));
    }
    public Rect BoundsOf(IEnumerable<LevelObject> objects) { var r = Rect.Empty; foreach (var o in objects) if (items.TryGetValue(o, out var i)) r.Union(i.Bounds); return r; }
    public Point[] OutlineOf(LevelObject o) => items.TryGetValue(o, out var i) ? i.Outline : null;
    public Look LookOf(LevelObject o) => items.TryGetValue(o, out var i) ? i.Look : null;
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info); if (Level == null) return; if (!shown) { shown = true; Fit(); return; }
        Look(zoom, new(origin.X + (info.PreviousSize.Width - info.NewSize.Width) / 2 / zoom, origin.Y + (info.PreviousSize.Height - info.NewSize.Height) / 2 / zoom));
    }

    // ---- choosing ---------------------------------------------------------------------------------

    public void Select(IEnumerable<LevelObject> objects) { var l = objects.ToList(); Selection.Clear(); Selection.AddRange(l); Joint = null; SlingChosen = false; Overlay(); Chosen?.Invoke(); }
    public void Select(JsonObject joint) { Joint = joint; Overlay(); Chosen?.Invoke(); }
    public void SelectSling() { Selection.Clear(); Joint = null; SlingChosen = true; Overlay(); Chosen?.Invoke(); }
    /// <summary>Everything under a point, the nearest to the eye first. Regions only count near their edge.</summary>
    List<Item> At(Point p)
    {
        double near = 5 / zoom; var hit = new List<Item>(); Item edge = null; double best = near;
        foreach (var i in Enumerable.Reverse(order))
        {
            var b = i.Bounds; b.Inflate(near, near); if (!b.Contains(p)) continue;
            if (!i.Region && Shapes.Contains(i.Outline, p)) { hit.Add(i); continue; }
            double d = Shapes.EdgeDistance(i.Outline, p); if (d < best) { best = d; edge = i; }
        }
        if (edge != null) { if (edge.Region || hit.Count == 0) hit.Insert(0, edge); } return hit;
    }
    Rect SlingBox => Game.Now.Sides ? new Rect(Level.SlingX - .17, Level.SlingY - .52, .34, .54) : new Rect(Level.SlingX - .2, Level.SlingY - 1.02, .4, 1.04);
    bool OnSling(Point p) => SlingBox.Contains(p);
    /// <summary>These and everything that is joined to them, near or far.</summary>
    public List<LevelObject> Joined(IEnumerable<LevelObject> from)
    {
        var all = from.ToHashSet(); var named = Level.Named(); var links = Level.Joints.OfType<JsonObject>().Select(j => (A: named.GetValueOrDefault(j.Text("end1", "")), B: named.GetValueOrDefault(j.Text("end2", "")))).Where(j => j.A != null && j.B != null).ToList();
        for (bool more = true; more;) { more = false; foreach (var (a, b) in links) if (all.Contains(a) != all.Contains(b) && a != Level.FloorObject && b != Level.FloorObject) { all.Add(a); all.Add(b); more = true; } }
        return Level.Objects.Where(all.Contains).ToList();
    }

    // ---- the brush --------------------------------------------------------------------------------

    Rect brushBox; bool inside, lands;
    /// <summary>Things that can move by themselves have no business below a solid floor.</summary>
    bool Lands(IEnumerable<Look> looks) => looks.All(l => l != null && !l.Area && !l.Veil && !l.Info.Fixed && !l.Info.Ghost);
    public void SetBrush(Stamp s)
    {
        Brush = s; if (s == null) { ghost.Children.Clear(); using (ghost.RenderOpen()) { } guides.Clear(); Overlay(); return; }
        brushBox = Rect.Empty; foreach (var o in s.Objects) if (painter.GetLook(o, scene) is { } l) brushBox.Union(Shapes.Bounds(Shapes.Outline(l, o.X, o.Y, o.Angle))); if (brushBox.IsEmpty) brushBox = new Rect(-.2, -.2, .4, .4); lands = Lands(s.Objects.Select(o => painter.GetLook(o, scene)));
        using (var dc = ghost.RenderOpen()) if (inside) painter.DrawObjects(dc, new Level { Objects = s.Objects, Joints = s.Joints }, scene, true);
        MoveGhost();
    }
    Point brushAt;
    void MoveGhost()
    {
        if (Brush == null) return; double x = Spot.X - brushBox.X - brushBox.Width / 2, y = Spot.Y - brushBox.Y - brushBox.Height / 2; var d = Stick(Rect.Offset(brushBox, x, y), null); brushAt = new(x + d.X, y + d.Y);
        ghost.Transform = new TranslateTransform(brushAt.X, brushAt.Y); Overlay();
    }
    void PutDown() { var added = Brush.PutInto(Level, brushAt.X, brushAt.Y); guides.Clear(); Selection.Clear(); Selection.AddRange(added); Joint = null; SlingChosen = false; Refresh(); Chosen?.Invoke(); Placed?.Invoke(); Changed?.Invoke(); }
    /// <summary>Takes over a drag that began in the list of pieces.</summary>
    public void BeginDrop(Stamp s) { SetBrush(s); if (CaptureMouse()) act = Act.Drop; }
    void Shown(bool now) { if (inside == now) return; inside = now; if (Brush != null) SetBrush(Brush); }
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Shown(true); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (act != Act.Drop) Shown(false); hover = null; Overlay(); }

    // ---- sticking to neighbours -------------------------------------------------------------------

    readonly List<(Point A, Point B)> guides = new();
    static bool Alt => (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
    static bool Ctrl => (Keyboard.Modifiers & ModifierKeys.Control) != 0;
    static bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
    /// <summary>How far to shift a rectangle so that it lines up with the ground, a neighbour or the grid.</summary>
    Vector Stick(Rect r, HashSet<LevelObject> own)
    {
        guides.Clear(); if (!Snapping || Alt || r.IsEmpty) return default;
        double reach = 7 / zoom, bestX = reach, bestY = reach, dx = 0, dy = 0; Rect? overX = null, overY = null; double lineX = 0, lineY = 0;
        void X(double mine, double line, Rect o) { double d = line - mine; if (Math.Abs(d) < bestX - 1e-7) { bestX = Math.Abs(d); dx = d; lineX = line; overX = o; } }
        void Y(double mine, double line, Rect o) { double d = line - mine; if (Math.Abs(d) < bestY - 1e-7) { bestY = Math.Abs(d); dy = d; lineY = line; overY = o; } }
        if (Level.Ground) Y(r.Bottom, 0, new Rect(r.X, 0, r.Width, 0));
        foreach (var i in order)
        {
            if (i.Region || i.Look.Info.Ghost || own != null && own.Contains(i.O)) continue; var o = i.Bounds; const double far = 1.3;
            if (o.X > r.Right + far || o.Right < r.X - far || o.Y > r.Bottom + far || o.Bottom < r.Y - far) continue;
            X(r.X, o.Right, o); X(r.Right, o.X, o); X(r.X + r.Width / 2, o.X + o.Width / 2, o); X(r.X, o.X, o); X(r.Right, o.Right, o);
            Y(r.Bottom, o.Y, o); Y(r.Y, o.Bottom, o); Y(r.Y + r.Height / 2, o.Y + o.Height / 2, o); Y(r.Bottom, o.Bottom, o); Y(r.Y, o.Y, o);
        }
        if (overX == null) dx = Math.Round(r.X / .05) * .05 - r.X; if (overY == null) dy = Math.Round(r.Bottom / .05) * .05 - r.Bottom;
        if (lands && Level.Ground && r.Bottom + dy > 0) { dy = -r.Bottom; lineY = 0; overY = new Rect(r.X, 0, r.Width, 0); }
        var m = Rect.Offset(r, dx, dy);
        if (overX is { } a) guides.Add((new(lineX, Math.Min(a.Y, m.Y)), new(lineX, Math.Max(a.Bottom, m.Bottom)))); if (overY is { } b) guides.Add((new(Math.Min(b.X, m.X), lineY), new(Math.Max(b.Right, m.Right), lineY)));
        return new(dx, dy);
    }

    // ---- grips ------------------------------------------------------------------------------------

    static bool Sizable(Item i) => i.O.Extra is { } e && i.Region && (e["radius"] != null || e["width"] != null);
    double turnRadius, turned; bool group;
    List<Grip> Grips()
    {
        var g = new List<Grip>(); if (Brush != null || Selection.Count == 0) return g;
        if (Selection.Count == 1 && items.TryGetValue(Selection[0], out var one))
        {
            var m = Painter.Place(one.O.X, one.O.Y, one.O.Angle); var b = one.Look.Round ? new Rect(-one.Look.Radius, -one.Look.Radius, one.Look.Radius * 2, one.Look.Radius * 2) : one.Look.Outline == null ? one.Look.Box : Shapes.Bounds(one.Look.Outline);
            g.Add(new(Act.Turn, 0, m.Transform(new Point(0, b.Y - 24 / zoom))));
            if (Sizable(one))
            {
                if (one.Look.Round) g.Add(new(Act.Size, 2, m.Transform(new Point(one.Look.Radius, 0))));
                else foreach (int id in new[] { 1, 2, 4, 8, 5, 6, 9, 10 }) g.Add(new(Act.Size, id, m.Transform(new Point((id & 1) != 0 ? b.X : (id & 2) != 0 ? b.Right : 0, (id & 4) != 0 ? b.Y : (id & 8) != 0 ? b.Bottom : 0))));
            }
        }
        else
        {
            var b = BoundsOf(Selection); var c = new Point(b.X + b.Width / 2, b.Y + b.Height / 2); double r = b.Height / 2 + 24 / zoom, a = act == Act.Turn ? turned : 0; if (act == Act.Turn) { c = turnAround; r = turnRadius; }
            g.Add(new(Act.Turn, 0, new(c.X + Math.Sin(a) * r, c.Y - Math.Cos(a) * r)));
        }
        g.AddRange(Marks()); return g;
    }
    /// <summary>Where the chosen objects are tied to something.</summary>
    IEnumerable<Grip> Marks()
    {
        if (Selection.Count > 40) yield break; var mine = Selection.Where(o => o.Name != null).Select(o => o.Name).ToHashSet(); if (mine.Count == 0) yield break;
        var named = Level.Named();
        foreach (var j in Level.Joints.OfType<JsonObject>())
        {
            string a = j.Text("end1", ""), b = j.Text("end2", ""); if (!mine.Contains(a) && !mine.Contains(b) || !named.TryGetValue(a, out var A) || !named.TryGetValue(b, out var B)) continue;
            if (j.Num("type", 0) == 5) { yield return new(Act.Joint, 3, new((A.X + B.X) / 2, (A.Y + B.Y) / 2), j); continue; }
            Point p = Core.Joint.Where(j, 1, A), q = Core.Joint.Where(j, 2, B); if ((p - q).Length < .03) yield return new(Act.Joint, 0, p, j); else { yield return new(Act.Joint, 1, p, j); yield return new(Act.Joint, 2, q, j); }
        }
    }
    Grip? GripAt(Point screen) { Grip? best = null; double d = 11; foreach (var g in Grips()) { double e = (ToScreen(g.At) - screen).Length; if (e < d) { d = e; best = g; } } return best; }

    // ---- the mouse --------------------------------------------------------------------------------

    Act act, press; Point downScreen, down, startOrigin; Grip grip; Item hover; bool copy, moved, cycle; List<Item> stack = new(); MouseButton button;
    Action carry = () => { }; readonly Dictionary<LevelObject, (double X, double Y, double Angle)> starts = new(); Rect startBox; Point turnAround; double turnFrom; JsonObject startExtra; Rect box; List<LevelObject> before = new();

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e); Focus(); e.Handled = true; if (act != Act.None) return;
        downScreen = e.GetPosition(this); Spot = down = ToLevel(downScreen); startOrigin = origin; moved = false; button = e.ChangedButton; press = Act.None; copy = cycle = false; stack.Clear();
        if (button is MouseButton.Middle or MouseButton.Right || button == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)) press = Act.Pan;
        else if (button != MouseButton.Left) return;
        else if (Brush != null) { MoveGhost(); PutDown(); return; }
        else if (GripAt(downScreen) is { } g) { grip = g; press = g.Act; if (g.Joint != null && g.Joint != Joint) Select(g.Joint); }
        else
        {
            stack = At(down); var hit = stack.FirstOrDefault(i => Selection.Contains(i.O)) ?? stack.FirstOrDefault();
            if (e.ClickCount == 2 && hit != null) { Select(Joined(new[] { hit.O })); return; }
            if (hit != null)
            {
                bool had = Selection.Contains(hit.O); press = Act.Move;
                if (Ctrl) { copy = true; if (!had) Select(Selection.Append(hit.O)); else cycle = true; }
                else if (Shift) { if (!had) Select(Selection.Append(hit.O)); else cycle = true; }
                else if (!had) Select(new[] { hit.O }); else { cycle = true; Selection.Remove(hit.O); Selection.Add(hit.O); if (Joint != null) Select(Selection.ToList()); }
            }
            else if (OnSling(down)) { press = Act.Sling; if (!SlingChosen) SelectSling(); }
            else { press = Act.Box; before = Ctrl || Shift ? Selection.ToList() : new(); }
        }
        CaptureMouse(); act = Act.Press;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); var s = e.GetPosition(this); Spot = ToLevel(s); Viewed?.Invoke();
        if (act == Act.Press && (s - downScreen).Length > 3) { act = press; moved = true; Begin(); }
        switch (act)
        {
            case Act.None:
                if (Brush != null) { MoveGhost(); base.Cursor = Cursors.Cross; return; }
                var h = At(Spot).FirstOrDefault(); var g = GripAt(s); base.Cursor = g != null ? Cursors.Hand : h != null && Selection.Contains(h.O) || OnSling(Spot) ? Cursors.SizeAll : null; if (h != hover) { hover = h; Overlay(); } break;
            case Act.Drop: Shown(new Rect(RenderSize).Contains(s)); MoveGhost(); break;
            case Act.Pan: Look(zoom, startOrigin - (s - downScreen) / zoom); break;
            case Act.Move: Drag(); break;
            case Act.Box:
                box = new Rect(down, Spot); var within = order.Where(i => i.Region ? box.Contains(i.Bounds) : box.IntersectsWith(i.Bounds) && i.Outline.Any(box.Contains) || box.Contains(i.Bounds)).Select(i => i.O); var now = before.Union(within).ToList();
                if (!now.SequenceEqual(Selection)) Select(now); else Overlay(); break;
            case Act.Turn: Turn(); break;
            case Act.Size: Resize(); break;
            case Act.Sling:
                double sx = startBox.X + Spot.X - down.X, sy = startBox.Y + Spot.Y - down.Y; if (Snapping && !Alt) { sx = Math.Round(sx / .05) * .05; sy = Level.Ground && Math.Abs(sy) < 7 / zoom ? 0 : Math.Round(sy / .05) * .05; }
                Level.SlingX = sx; Level.SlingY = sy; DrawSling(); Overlay(); Moving?.Invoke(); break;
            case Act.Joint: Tie(); break;
        }
    }
    void Begin()
    {
        starts.Clear(); hover = null;
        if (act == Act.Move && copy && Selection.Count > 0) { var added = Stamp.Copy(Selection, Level.Joints, 0, 0).PutInto(Level, 0, 0); Selection.Clear(); Selection.AddRange(added); Joint = null; Refresh(); Chosen?.Invoke(); }
        carry = Stamp.Carry(Level, Selection); lands = act == Act.Move && Lands(Selection.Select(LookOf)); foreach (var o in Selection) starts[o] = (o.X, o.Y, o.Angle); startBox = act == Act.Sling ? new Rect(Level.SlingX, Level.SlingY, 0, 0) : BoundsOf(Selection);
        if (act == Act.Turn)
        {
            group = Selection.Count > 1; turnAround = group ? new(startBox.X + startBox.Width / 2, startBox.Y + startBox.Height / 2) : new(Selection[0].X, Selection[0].Y); turnFrom = Direction(down); turnRadius = startBox.Height / 2 + 24 / zoom; turned = 0;
        }
        if (act == Act.Size) startExtra = Selection[0].Extra.DeepClone().AsObject();
    }
    double Direction(Point p) => Math.Atan2(p.X - turnAround.X, turnAround.Y - p.Y);
    void Drag()
    {
        var d = Spot - down; if (Shift && !copy) { if (Math.Abs(d.X) > Math.Abs(d.Y)) d.Y = 0; else d.X = 0; }
        d += Stick(Rect.Offset(startBox, d), starts.Keys.ToHashSet()); if (Shift && !copy) { var raw = Spot - down; if (Math.Abs(raw.X) > Math.Abs(raw.Y)) d.Y = 0; else d.X = 0; }
        foreach (var (o, s) in starts) { o.X = s.X + d.X; o.Y = s.Y + d.Y; } carry(); Follow(starts.Keys); Moving?.Invoke();
    }
    void Turn()
    {
        double by = Direction(Spot) - turnFrom; const double step = Math.PI / 12; if (!Alt) by = group ? Math.Round(by / step) * step : Math.Round((starts.First().Value.Angle + by) / step) * step - starts.First().Value.Angle;
        turned = by; Rotate(by); Moving?.Invoke();
    }
    void Rotate(double by)
    {
        double c = Math.Cos(by), s = Math.Sin(by);
        foreach (var (o, at) in starts) { double x = at.X - turnAround.X, y = at.Y - turnAround.Y; o.X = turnAround.X + x * c - y * s; o.Y = turnAround.Y + x * s + y * c; o.Angle = Wrap(at.Angle + by); } carry(); Follow(starts.Keys);
    }
    public static double Wrap(double a) { a %= Math.PI * 2; if (a < -1e-9) a += Math.PI * 2; return a > Math.PI * 2 - 1e-6 ? 0 : a; }
    void Resize()
    {
        var o = Selection[0]; var e = o.Extra; var s = starts[o]; double Round(double v) => Snapping && !Alt ? Math.Max(.1, Math.Round(v / .1) * .1) : Math.Max(.05, v);
        if (startExtra["radius"] != null) e["radius"] = Math.Round(Round((Spot - new Point(s.X, s.Y)).Length), 3);
        else
        {
            var m = Painter.Place(s.X, s.Y, s.Angle); m.Invert(); var p = m.Transform(Spot); double w = startExtra.Num("width", 1), h = startExtra.Num("height", 1), cx = 0, cy = 0; int id = grip.Id;
            // The side across from the grip stays where it is.
            if ((id & 3) != 0) { int way = (id & 2) != 0 ? 1 : -1; double n = Round(p.X * way + w / 2); cx = way * (n - w) / 2; w = n; } if ((id & 12) != 0) { int way = (id & 8) != 0 ? 1 : -1; double n = Round(p.Y * way + h / 2); cy = way * (n - h) / 2; h = n; }
            e["width"] = Math.Round(w, 3); e["height"] = Math.Round(h, 3); m = Painter.Place(s.X, s.Y, s.Angle); var c = m.Transform(new Point(cx, cy)); o.X = c.X; o.Y = c.Y;
        }
        Follow(Selection, true); Moving?.Invoke();
    }
    void Tie()
    {
        if (Joint == null || grip.Id == 3) return; var named = Level.Named(); var a = named[Joint.Text("end1")]; var b = named[Joint.Text("end2")]; var p = Spot; guides.Clear();
        // The middles and corners of both objects are good places for a knot.
        if (Snapping && !Alt) { double best = 8 / zoom; foreach (var q in new[] { a, b }.Where(items.ContainsKey).SelectMany(o => (items[o].Look.Round ? Array.Empty<Point>() : items[o].Outline).Append(new Point(o.X, o.Y)))) if ((q - Spot).Length < best) { best = (q - Spot).Length; p = q; } }
        if (grip.Id != 2) Core.Joint.Anchor(Joint, 1, a, p); if (grip.Id != 1) Core.Joint.Anchor(Joint, 2, b, p); grip = grip with { At = p }; DrawJoints(); Overlay(); Moving?.Invoke();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e); e.Handled = true; if (act == Act.None || act != Act.Drop && e.ChangedButton != button) return; var was = act; act = Act.None; ReleaseMouseCapture(); guides.Clear();
        if (was == Act.Drop) { bool here = new Rect(RenderSize).Contains(e.GetPosition(this)); if (here) PutDown(); if (here) { SetBrush(null); BrushGone?.Invoke(); } return; }
        if (was == Act.Press)
        {
            if (button == MouseButton.Right) { if (Brush != null) { SetBrush(null); BrushGone?.Invoke(); } else { var h = At(down).FirstOrDefault(); if (h != null && !Selection.Contains(h.O)) Select(new[] { h.O }); MenuWanted?.Invoke(down); } }
            else if (press == Act.Box && before.Count == 0 && (Selection.Count > 0 || SlingChosen || Joint != null)) Select(Array.Empty<LevelObject>());
            else if (press == Act.Move && cycle)
            {
                if (Ctrl || Shift) Select(Selection.Where(o => !stack.Any(i => i.O == o)).ToList());
                else { int at = stack.FindIndex(i => Selection.Contains(i.O)); if (Selection.Count > 1 || stack.Count > 1) Select(new[] { stack[Selection.Count > 1 ? at : (at + 1) % stack.Count].O }); }
            }
            Overlay(); return;
        }
        if (was is Act.Move or Act.Turn or Act.Size or Act.Sling or Act.Joint) Settle(); else Overlay();
    }
    /// <summary>After a change is complete: the camera and the water may have moved with it.</summary>
    public void Settle() { DrawScene(); Overlay(); Changed?.Invoke(); }
    /// <summary>Shows the birds and the slingshot again after they changed.</summary>
    public void Team() { DrawSling(); DrawScene(); Overlay(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (act == Act.None) return; var was = act; act = Act.None; guides.Clear(); if (was == Act.Drop) { SetBrush(null); BrushGone?.Invoke(); } else if (moved && was is Act.Move or Act.Turn or Act.Size or Act.Sling or Act.Joint) Settle(); else Overlay(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { base.OnMouseWheel(e); e.Handled = true; if (act is Act.None or Act.Press or Act.Move or Act.Drop) { ZoomBy(Math.Pow(1.0016, e.Delta), e.GetPosition(this)); if (Brush != null) { Spot = ToLevel(e.GetPosition(this)); MoveGhost(); } } }
    public bool Busy => act != Act.None;

    /// <summary>Turns the chosen objects, or the brush, around their middle.</summary>
    public void TurnBy(double by)
    {
        if (Brush != null) { var pins = Stamp.Carry(new Level { Objects = Brush.Objects, Joints = Brush.Joints }, Brush.Objects); var c = new Point(brushBox.X + brushBox.Width / 2, brushBox.Y + brushBox.Height / 2); var m = Matrix.Identity; m.RotateAt(by * 180 / Math.PI, c.X, c.Y); foreach (var o in Brush.Objects) { var p = m.Transform(new Point(o.X, o.Y)); o.X = p.X; o.Y = p.Y; o.Angle = Wrap(o.Angle + by); } pins(); SetBrush(Brush); return; }
        if (Selection.Count == 0) return; starts.Clear(); carry = Stamp.Carry(Level, Selection); foreach (var o in Selection) starts[o] = (o.X, o.Y, o.Angle); var b = BoundsOf(Selection); turnAround = Selection.Count == 1 ? new(Selection[0].X, Selection[0].Y) : new(b.X + b.Width / 2, b.Y + b.Height / 2); Rotate(by); Moving?.Invoke(); Settle();
    }

    // ---- lines and marks on top -------------------------------------------------------------------

    static Pen Pen(Color c, double w, params double[] dash) { var p = new Pen(new SolidColorBrush(c), w) { LineJoin = PenLineJoin.Round }; if (dash.Length > 0) p.DashStyle = new DashStyle(dash, 0); p.Freeze(); return p; }
    static Color Fade(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    void Shape(DrawingContext dc, Point[] outline, Pen pen, Brush fill = null)
    {
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(ToScreen(outline[0]), fill != null, true); c.PolyLineTo(outline.Skip(1).Select(ToScreen).ToList(), true, true); } g.Freeze(); dc.DrawGeometry(fill, pen, g);
    }
    void Overlay()
    {
        if (Level == null) return; using var dc = overlay.RenderOpen(); var accent = Color.FromRgb(255, 122, 26); var dark = Pen(Color.FromArgb(120, 0, 0, 0), 3.5); var line = Pen(accent, 1.75); var white = new SolidColorBrush(Colors.White);
        var f = ToScreen(frame); dc.DrawRectangle(null, Pen(Color.FromArgb(70, 0, 0, 0), 1), f); dc.DrawRectangle(null, Pen(Color.FromArgb(170, 255, 255, 255), 1, 6, 6), f);
        foreach (var i in order) if (i.Region) { var c = i.Look.Info.Material == "missing" ? Colors.Red : Colors.White; Shape(dc, i.Outline, Pen(Color.FromArgb(90, 0, 0, 0), 2)); Shape(dc, i.Outline, Pen(Fade(c, 220), 1.2, 5, 4)); if (Pushes(i.O)) Arrow(dc, i); }
        if (hover != null && act == Act.None && !Selection.Contains(hover.O) && items.ContainsKey(hover.O)) Shape(dc, hover.Outline, Pen(Color.FromArgb(210, 255, 255, 255), 1.5));
        foreach (var o in Selection) if (items.TryGetValue(o, out var i)) { Shape(dc, i.Outline, dark); Shape(dc, i.Outline, line); }
        if (Selection.Count > 1) { var b = ToScreen(BoundsOf(Selection)); b.Inflate(5, 5); if (act != Act.Turn) dc.DrawRectangle(null, Pen(Fade(accent, 170), 1, 4, 3), b); }
        if (SlingChosen) { var b = ToScreen(SlingBox); dc.DrawRectangle(null, dark, b); dc.DrawRectangle(null, line, b); }
        if (act is Act.None or Act.Press or Act.Turn or Act.Size or Act.Joint) DrawGrips(dc, accent, white);
        foreach (var (a, b) in guides) dc.DrawLine(Pen(Color.FromRgb(255, 60, 160), 1), ToScreen(a), ToScreen(b));
        if (act == Act.Box) { var b = ToScreen(box); dc.DrawRectangle(new SolidColorBrush(Fade(accent, 36)), Pen(accent, 1), b); }
    }
    void DrawGrips(DrawingContext dc, Color accent, Brush white)
    {
        var edge = Pen(accent, 2); var grips = Grips();
        foreach (var g in grips.Where(g => g.Act == Act.Turn))
        {
            var p = ToScreen(g.At); var c = group && act == Act.Turn ? ToScreen(turnAround) : Selection.Count == 1 ? ToScreen(new Point(Selection[0].X, Selection[0].Y)) : new Point(p.X, p.Y + 19); var v = p - c; double n = v.Length; if (n > 1) { v /= n; dc.DrawLine(edge, p, p + -v * Math.Min(19, n)); }
            dc.DrawEllipse(white, edge, p, 6, 6); dc.DrawEllipse(new SolidColorBrush(accent), null, p, 2, 2);
        }
        foreach (var g in grips.Where(g => g.Act == Act.Size)) { var p = ToScreen(g.At); dc.DrawRectangle(white, edge, new Rect(p.X - 4.5, p.Y - 4.5, 9, 9)); }
        var marks = grips.Where(g => g.Act == Act.Joint).ToList(); foreach (var pair in marks.Where(m => m.Id is 1 or 2).GroupBy(m => m.Joint)) { var a = pair.ToList(); if (a.Count == 2) dc.DrawLine(Pen(Color.FromRgb(90, 200, 255), 2, 3, 2), ToScreen(a[0].At), ToScreen(a[1].At)); }
        foreach (var g in marks)
        {
            var p = ToScreen(g.At); bool on = g.Joint == Joint; var c = on ? Color.FromRgb(255, 210, 60) : Color.FromRgb(90, 200, 255); int type = (int)g.Joint.Num("type", 0);
            if (type == 4 && on) Rail(dc, g);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 25, 28, 34)), Pen(c, 2), p, on ? 8 : 6.5, on ? 8 : 6.5); var b = new SolidColorBrush(c);
            switch (type) { case 3: dc.DrawEllipse(null, Pen(c, 1.5), p, 3, 3); break; case 4: dc.DrawLine(Pen(c, 1.7), new(p.X - 3.5, p.Y), new(p.X + 3.5, p.Y)); break; case 1: dc.DrawLine(Pen(c, 1.7), new(p.X - 3, p.Y - 2), new(p.X + 3, p.Y + 2)); break; default: dc.DrawRectangle(b, null, new Rect(p.X - 2, p.Y - 2, 4, 4)); break; }
        }
    }
    /// <summary>The line a slider runs along, as far as its limits let it.</summary>
    void Rail(DrawingContext dc, Grip g)
    {
        double x = g.Joint.Num("worldAxisX", 0), y = g.Joint.Num("worldAxisY", 1), n = Math.Sqrt(x * x + y * y); if (n < 1e-6) return; x /= n; y /= n; double from = g.Joint.Flag("limit") ? g.Joint.Num("lowerLimit", 0) : -20, to = g.Joint.Flag("limit") ? g.Joint.Num("upperLimit", 0) : 20; if (from > to) (from, to) = (to, from);
        Point a = ToScreen(new Point(g.At.X + x * from, g.At.Y + y * from)), b = ToScreen(new Point(g.At.X + x * to, g.At.Y + y * to)); var c = Color.FromRgb(255, 210, 60); dc.DrawLine(Pen(Color.FromArgb(120, 0, 0, 0), 5), a, b); dc.DrawLine(Pen(c, 2), a, b); foreach (var p in new[] { a, b }) dc.DrawEllipse(new SolidColorBrush(c), null, p, 4, 4);
    }
    public static bool Pushes(LevelObject o) => o.Extra?["forceAngle"] != null || o.Type is "BLOCK_KAMINO_SEACURRENT" or "BLOCK_CORUSCANT_PIPE_GRAVITATION_PUSH";
    void Arrow(DrawingContext dc, Item i)
    {
        double a = i.O.Angle + i.O.Extra.Num("forceAngle", 0), size = Math.Clamp(Math.Min(i.Look.Box.Width, i.Look.Box.Height) * zoom * .3, 8, 34); var c = ToScreen(new Point(i.O.X, i.O.Y)); if (i.O.Extra.Num("gravitationMaxForce", 1) < 0) a += Math.PI; var up = new Vector(Math.Sin(a), -Math.Cos(a)); var side = new Vector(-up.Y, up.X);
        Point tip = c + up * size, tail = c - up * size; foreach (var p in new[] { Pen(Color.FromArgb(110, 0, 0, 0), 5), Pen(Colors.White, 2.5) }) { dc.DrawLine(p, tail, tip); dc.DrawLine(p, tip, tip - up * size * .5 + side * size * .45); dc.DrawLine(p, tip, tip - up * size * .5 - side * size * .45); }
    }
}
