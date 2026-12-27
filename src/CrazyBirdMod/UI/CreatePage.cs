using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CrazyBirdMod.Core;
using Microsoft.Win32;

namespace CrazyBirdMod.UI;

/// <summary>Everything for making a mod: a list of what is in it on the left, the chosen thing on the right.</summary>
public sealed partial class CreatePage : ContentControl
{
    static readonly (string Id, string Name, string New, string Empty)[] Tabs =
    {
        ("birds", "Birds", "New bird", "Birds you make join the slingshot next to the game's own. Nothing gets replaced."), ("enemies", "Enemies", "New enemy", "Enemies you make can live in your levels and drop into the game's own ones."),
        ("blocks", "Blocks", "New block", "Blocks can bounce, explode, shoot birds away or call for help when they break."), ("levels", "Levels", "New level", "Build a level from scratch or start from one of the game's own."),
        ("themes", "Scenery", "New scenery", "A sky, music and as many background layers as you like."), ("pictures", "Pictures", "Add a picture", "Swap any picture in the game, or add your own for scenery and scripts."),
        ("sounds", "Sounds", "Add a sound", "Swap any sound in the game, or add new ones for your birds."), ("scripts", "Scripts", "New script", "Lua scripts can change anything the ready-made parts can't."),
        ("texts", "Texts", "Change a text", "Rewrite what the game says."), ("about", "Details", null, null),
    };
    readonly ComboBox mods = new() { Width = 220 }; readonly Dictionary<string, RadioButton> tabs = new(); readonly ListBox list = new() { Margin = new Thickness(-10, 8, 0, 0) };
    readonly ContentControl editor = new() { Focusable = false }, side = new() { Focusable = false }, body = new() { Focusable = false }; readonly ScrollViewer scroll; readonly UIElement full, empty;
    readonly Dictionary<string, TextBlock> labels = new(); readonly StackPanel actions;
    string tab = "birds"; Mod mod; bool quiet;

    public CreatePage()
    {
        Focusable = false; AllowDrop = true;
        mods.Name("Mod"); mods.SelectionChanged += (_, _) => { if (!quiet && mods.SelectedItem is ComboBoxItem i) { mod = State.Mods.First(m => m.Id == (string)i.Tag); Fill(); } };
        actions = Ui.H(6, mods, Ui.Button("New mod", () => { if (NewMod() is { } m) Open(m.Id); }, null, "\uE710"), Ui.Button("Compile", () => { Doc.FlushAll(); ModsPage.Compile(mod); }, null, "\uE8B7"), Ui.IconButton("\uE838", "Open the mod's folder", () => ModsPage.Folder(mod.Dir)));
        var bar = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (id, name, _, _) in Tabs)
        {
            var t = new RadioButton { Style = (Style)Application.Current.FindResource("Tab"), Content = name, GroupName = "create", IsChecked = id == tab }.Name(name);
            t.Checked += (_, _) => { tab = id; Fill(); }; tabs[id] = t; bar.Children.Add(t);
        }
        scroll = Ui.Scroll(editor);
        var columns = Ui.Cols("auto *", side, scroll);
        full = Ui.Rows("auto auto *", bar, Ui.Line(), columns);
        var hello = Ui.V(10, Ui.Text("Make your first mod", 19, bold: true), Ui.Text("New birds, enemies, blocks, levels and scenery, all without replacing what the game already has.", soft: true), Ui.Button("New mod", () => { if (NewMod() is { } m) Open(m.Id); }, "Primary", "\uE710").Pad(0, 8));
        ((FrameworkElement)hello.Children[2]).HorizontalAlignment = HorizontalAlignment.Left; hello.MaxWidth = 430; hello.VerticalAlignment = VerticalAlignment.Center; hello.HorizontalAlignment = HorizontalAlignment.Center; empty = hello;
        Content = Ui.Rows("auto *", Ui.Cols("* auto", Ui.Title("Create"), actions), body).Pad(32, 26, 14, 0);
        list.SelectionChanged += (_, _) => { if (!quiet) Edit(); };
        list.KeyDown += (_, e) => { if (e.Key == Key.Delete && Current is { } f && tab != "texts") { Ui.Guard(() => Remove(f)); e.Handled = true; } };
        State.ModsChanged += Reload; Reload();
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.All(x => IsPicture(x) || IsSound(x))) { e.Handled = true; Ui.Guard(() => Dropped(f)); } };
    }
    string Current => (list.SelectedItem as ListBoxItem)?.Tag as string;
    public static bool IsPicture(string f) => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".tif" or ".tiff";
    public static bool IsSound(string f) => Path.GetExtension(f).ToLowerInvariant() is ".mp3" or ".wav" or ".m4a" or ".wma" or ".aac" or ".flac";

    public static Mod NewMod()
    {
        if (Dialogs.Ask("New mod", "Name", "", "Create") is not { } name) return null;
        var m = ModStore.Create(name, State.Mods.Select(x => x.Author).LastOrDefault(a => !string.IsNullOrEmpty(a))); State.Profile.Enabled.Add(m.Id); State.Save(); State.ReloadMods(); return m;
    }
    public void Open(string modId, string where = null, string file = null)
    {
        mod = State.Mods.FirstOrDefault(m => m.Id == modId) ?? mod; Reload();
        if (where != null && tab != where) tabs[where].IsChecked = true; Fill(file);
    }
    void Reload()
    {
        var keep = Current; mod = State.Mods.FirstOrDefault(m => m.Id == mod?.Id) ?? State.Mods.FirstOrDefault();
        quiet = true; mods.Items.Clear(); foreach (var m in State.Mods) mods.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Id }); if (mod != null) mods.Pick(mod.Id); quiet = false;
        actions.Visibility = mod == null ? Visibility.Collapsed : Visibility.Visible; body.Content = mod == null ? empty : full; if (mod != null) Fill(keep);
    }

    // ---- the list -------------------------------------------------------------------------------
    void Fill(string select = null)
    {
        if (mod == null) return;
        var (_, _, create, about) = Tabs.First(t => t.Id == tab); quiet = true; list.Items.Clear(); labels.Clear();
        if (tab == "about") { side.Content = null; quiet = false; Show(About()); return; }
        void Row(string key, string name, string sub, FrameworkElement picture)
        {
            var label = Ui.Text(name, 14, wrap: false); label.VerticalAlignment = VerticalAlignment.Center; labels[key] = label;
            var words = sub == null ? (FrameworkElement)label : Ui.V(0, label, Ui.Text(sub, 12, soft: true, wrap: false)); words.VerticalAlignment = VerticalAlignment.Center;
            list.Items.Add(new ListBoxItem { Tag = key, Content = picture == null ? words : Ui.Cols("40 *", picture, words.Pad(8)), Padding = new Thickness(9, 7, 9, 7), ContextMenu = tab == "texts" ? null : ItemMenu(key) }.Name(name));
        }
        switch (tab)
        {
            case "birds" or "enemies" or "blocks":
                foreach (var f in mod.Items(tab)) { var i = Picker.OwnItem(mod, mod, tab, f); Row(f, i.Name, null, Thumbs.FileOr(i.File, i.Sprite, 36, 36)); } break;
            case "levels" or "themes":
                foreach (var f in mod.Items(tab)) { var o = TryRead(f); Row(f, o?.Text("name") ?? Catalog.Pretty(Path.GetFileNameWithoutExtension(f)), tab == "levels" ? SceneryName(o?.Text("theme")) : null, null); } break;
            case "pictures":
                foreach (var f in mod.ReplacedArt) Row(f, Catalog.Pretty(Path.GetFileNameWithoutExtension(f)), "Replaces the game's", Thumbs.FileOr(f, null, 36, 36));
                foreach (var f in mod.Loose()) Row(f, Path.GetFileNameWithoutExtension(f), "For scenery and scripts", Thumbs.FileOr(f, null, 36, 36)); break;
            case "sounds":
                foreach (var f in mod.ReplacedSounds) Row(f, Picker.SoundName(Path.GetFileNameWithoutExtension(f)), "Replaces the game's", null);
                foreach (var f in mod.Sounds) Row(f, Path.GetFileNameWithoutExtension(f), "New", null); break;
            case "scripts": foreach (var f in mod.Scripts) Row(f, Path.GetFileName(f), null, null); break;
            case "texts": foreach (var (k, v) in mod.Info["text"] as JsonObject ?? new()) Row(k, v?.ToString() ?? "", GameTexts.Of(State.Profile.GamePath).GetValueOrDefault(k, k), null); break;
        }
        list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == select) ?? list.Items.Cast<ListBoxItem>().FirstOrDefault(); quiet = false;
        var add = Ui.Button(create, Create, list.Items.Count == 0 ? "Primary" : null, "\uE710"); (list.Parent as Panel)?.Children.Remove(list);
        if (list.Items.Count == 0)
        {
            side.Content = null; add.HorizontalAlignment = HorizontalAlignment.Left;
            Show(Ui.V(8, Ui.Text("Nothing here yet", 17, bold: true), Ui.Text(about, soft: true), add.Pad(0, 8)).Pad(0, 26));
        }
        else { side.Content = Ui.Rows("auto *", add, list).Pad(0, 18, 0, 0); ((FrameworkElement)side.Content).Width = 230; Edit(); }
    }
    void Show(FrameworkElement e) { e.Margin = new Thickness(side.Content == null ? 0 : 34, 18, 22, 30); e.HorizontalAlignment = HorizontalAlignment.Stretch; editor.Content = null; page.Children.Clear(); page.Children.Add(e); editor.Content = page; scroll.ScrollToTop(); }
    // As wide as the window allows, but never wider than is comfortable, and always on the left.
    readonly Grid page = new() { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 776 }, new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) } } };
    static JsonObject TryRead(string f) { try { return Json.ReadObject(f); } catch (Exception e) when (e is JsonException or IOException) { return null; } }
    string SceneryName(string id) => id == null ? "" : id.StartsWith("theme:") ? Picker.NameOf(mod, id) : Catalog.ThemeName(id);
    ContextMenu ItemMenu(string file)
    {
        var c = new ContextMenu(); void Add(string n, Action a) { var i = new MenuItem { Header = n }; i.Click += (_, _) => Ui.Guard(a); c.Items.Add(i); }
        if (tab is "birds" or "enemies" or "blocks" or "levels" or "themes" or "scripts") Add("Make a copy", () => Copy(file));
        Add("Show in folder", () => Process.Start("explorer.exe", $"/select,\"{file}\"")); Add("Delete", () => Remove(file)); return c;
    }

    // ---- making, copying and removing -------------------------------------------------------------
    string Free(string folder, string name, string ext)
    {
        var dir = Path.Combine(mod.Dir, folder); Directory.CreateDirectory(dir); var slug = ModStore.Slug(name); var f = Path.Combine(dir, slug + ext);
        for (int i = 2; File.Exists(f); i++) f = Path.Combine(dir, $"{slug}_{i}{ext}"); return f;
    }
    void Create()
    {
        string file = null;
        switch (tab)
        {
            case "birds": if (Dialogs.Ask("New bird", "Name", "", "Create") is { } b) Json.Write(file = Free("birds", b, ".json"), new JsonObject { ["name"] = b, ["base"] = Game.Now.Bird }); break;
            case "enemies": if (Dialogs.Ask("New enemy", "Name", "", "Create") is { } e) Json.Write(file = Free("enemies", e, ".json"), new JsonObject { ["name"] = e, ["base"] = Game.Now.Enemy }); break;
            case "blocks": if (Dialogs.Ask("New block", "Name", "", "Create") is { } k) Json.Write(file = Free("blocks", k, ".json"), new JsonObject { ["name"] = k, ["base"] = Game.Now.Box }); break;
            case "themes": if (Dialogs.Ask("New scenery", "Name", "", "Create") is { } s) Json.Write(file = Free("themes", s, ".json"), new JsonObject { ["name"] = s, ["base"] = Game.Now.Scenery }); break;
            case "levels": file = NewLevel(); if (file != null) { Fill(file); OpenLevel(file); return; } break;
            case "pictures": file = AddPicture(); break;
            case "sounds": file = AddSound(); break;
            case "scripts": file = NewScript(); break;
            case "texts":
                if (Picker.Show("Change a text", GameTexts.Of(State.Profile.GamePath).Select(t => new PickItem(t.Key, t.Value.ReplaceLineEndings(" "), About: t.Key))) is { } id)
                {
                    if (mod.Info["text"] is not JsonObject texts) mod.Info["text"] = texts = new JsonObject();
                    texts[id] ??= GameTexts.Of(State.Profile.GamePath)[id]; mod.SaveInfo(); file = id;
                }
                break;
        }
        if (file != null) Fill(file);
    }
    void Copy(string file)
    {
        Doc.FlushAll(); var to = Free(Path.GetFileName(Path.GetDirectoryName(file)), Path.GetFileNameWithoutExtension(file), Path.GetExtension(file)); File.Copy(file, to);
        if (tab is "birds" or "enemies" or "blocks") foreach (var a in mod.ArtOf(file)) File.Copy(a, Path.Combine(Path.GetDirectoryName(a), Path.GetFileNameWithoutExtension(to) + Path.GetFileName(a)[Path.GetFileNameWithoutExtension(file).Length..]));
        if (tab != "scripts" && TryRead(to) is { } o) { o["name"] = o.Text("name", "") + " copy"; Json.Write(to, o); }
        Fill(to);
    }
    void Remove(string file)
    {
        var name = labels.GetValueOrDefault(file)?.Text ?? Path.GetFileName(file);
        if (!Dialogs.Confirm($"Delete {name}?", "Its files move to the Recycle Bin.", "Delete")) return;
        Doc.Drop(file); var all = new List<string> { file }; if (tab is "birds" or "enemies" or "blocks") all.AddRange(mod.ArtOf(file));
        ModStore.Recycle(all);
        Fill();
    }
    void Dropped(string[] files)
    {
        foreach (var f in files)
            if (IsSound(f)) { Audio.ToMp3(f, Free("sounds", Path.GetFileNameWithoutExtension(f), ".mp3")); tab = "sounds"; }
            else { Art.Save(f, Free("art", Path.GetFileNameWithoutExtension(f), ".png"), false); tab = "pictures"; }
        tabs[tab].IsChecked = true; Fill();
    }

    // ---- editors ------------------------------------------------------------------------------------
    void Edit()
    {
        Doc.FlushAll(); if (Current is not { } file) { editor.Content = null; return; }
        if (tab == "texts") { Show(TextEditor(file)); return; }
        if (tab is "pictures") { Show(PictureEditor(file)); return; }
        if (tab is "sounds") { Show(SoundEditor(file)); return; }
        if (tab is "scripts") { Show(ScriptEditor(file)); return; }
        Doc doc;
        try { doc = new Doc(file); }
        catch (Exception e) when (e is JsonException or IOException)
        {
            Show(Ui.V(8, Ui.Text("This file can't be read", 17, bold: true), Ui.Text(e.Message, soft: true), Ui.Button("Open it in a text editor", () => Process.Start("notepad.exe", $"\"{file}\"")).Pad(0, 8))); return;
        }
        Show(tab switch { "birds" => BirdEditor(doc), "enemies" => EnemyEditor(doc), "blocks" => BlockEditor(doc), "levels" => LevelInfo(doc), _ => SceneryEditor(doc) });
    }
    TextBox NameBox(Form f, Doc doc) { var t = f.Text("name", "Name", "Name"); t.TextChanged += (_, _) => { if (labels.TryGetValue(doc.File, out var l)) l.Text = t.Text; }; return t; }
    /// <summary>The end of the slider: wood and stone in Seasons already hold as well as 4.</summary>
    static double MostGrip(BlockInfo info) => Math.Max(4, Math.Ceiling(MaterialValue(info, "friction", 1) * 2));
    static double MaterialValue(BlockInfo b, string key, double other) => b?.Material != null && Catalog.Materials.TryGetValue(b.Material, out var m) && m.TryGetValue(key, out var v) ? Math.Round(v, 3) : other;
    static Form Sub(JsonObject parent, string key, Action changed)
    {
        var o = parent[key] as JsonObject ?? new JsonObject();
        return new Form(o, () => { if (o.Count == 0) parent.Remove(key); else if (o.Parent == null) parent[key] = o; changed(); });
    }
    Button Try(string kind, Doc doc) => Ui.Button("Try it", () =>
    {
        var id = $"{(kind == "enemies" ? "enemy" : kind.TrimEnd('s'))}:{mod.Id}/{Path.GetFileNameWithoutExtension(doc.File)}"; if (!State.Profile.Enabled.Contains(mod.Id)) State.Enable(mod, true);
        var info = Catalog.Blocks.GetValueOrDefault(Game.Same(doc.Data.Text("base", ""))); double k = doc.Data.Num("size", 1);
        MainWindow.Current.Start("cbm_test", kind == "themes" ? Arena.For(kind, null, theme: id) : Arena.For(kind, id, (info?.W ?? .4) * k, (info?.H ?? .4) * k));
    }, "Primary", "\uE768").Tip("Starts the game in a small level made for trying this out");

    static readonly (string, string)[] Trails = Features.TrailChoices.Select(t => (t, Features.TrailName(t))).ToArray();
    FrameworkElement BirdEditor(Doc doc)
    {
        var f = new Form(doc.Data, doc.Touch); var c = Catalog.Characters.FirstOrDefault(x => x.Id == Game.Same(doc.Data.Text("base", Game.Now.Bird))) ?? Catalog.Characters[0]; var info = Catalog.Blocks[c.Def];
        f.Add(new Pics(mod, doc.File, "birds", c.Def, () => RefreshPicture(doc.File), Try("birds", doc)));
        NameBox(f, doc);
        f.Pick("base", "Moves and sounds like", "Everything you don't change comes from this one.", Picker.Characters, null, after: Edit);
        if (Game.Now.Sides) f.Choice("side", "Joins", null, new[] { ("both", "Both sides"), ("light", "Bird side"), ("dark", "Pork side") }, "both");
        f.Heading("Power");
        var mine = Library.Own(mod, "birds");
        IEnumerable<PickItem> Powers() => new[] { new PickItem("none", "No power", Group: "Ready-made", About: "Just a bird") }.Concat(Library.Powers.Select(p => new PickItem(p.Id, p.Name, Group: "Ready-made", About: p.About))).Concat(mine.Select(p => new PickItem(p.Id, p.Name, Group: "This mod's scripts", About: p.About))).Concat(Catalog.Characters.Select(x => new PickItem(x.Id, $"{x.Name}'s own", Group: "From the game", About: "Works like the original")));
        f.Pick("ability", "Power", "Click while the bird is flying.", Powers, null, $"Same as {c.Name}", show: id => id == "none" ? "No power" : mine.Concat(Library.Powers).FirstOrDefault(p => p.Id == id)?.Name ?? $"{Picker.NameOf(null, id)}'s own");
        f.Slider("abilityPower", "Power strength", "For ready-made powers.", .25, 4, .05);
        f.Heading("Flight");
        f.Slider("power", "Launch power", null, .3, 4, .05); f.Slider("size", "Size", null, .4, 4, .05); f.Slider("weight", "Weight", "Heavy birds push through walls.", .1, 12, .1);
        f.Slider("gravity", "Gravity", "0 flies in a straight line, below 0 falls up.", -1, 3, .05); f.Slider("homing", "Homing", "Curves toward the nearest enemy.", 0, 1, .05, 0); f.Slider("shots", "Birds per shot", null, 1, 9, 1);
        f.Slider("bounce", "Bounce", null, 0, 1.2, .05, MaterialValue(info, "restitution", .2)); f.Slider("friction", "Grip", null, 0, MostGrip(info), .1, MaterialValue(info, "friction", .5));
        f.Heading("Impact");
        f.Slider("damage", "Damage", "How hard it hits every material.", .1, 10, .1); f.Slider("explodeOnHit", "Explodes on its first hit", "0 is off.", 0, 4, .1, 0);
        f.Choice("trail", "Trail", null, Trails, "none"); f.Pick("icon", "Badge", "The small sign above the bird.", Badges, null, "Chosen for you", show: id => Catalog.Pretty(id.Replace("ABILITY_", "").Replace("_LIGHT", "").Replace("_DARK", "")));
        f.Heading("Sounds"); var s = Sub(doc.Data, "sounds", doc.Touch);
        foreach (var (key, name) in new[] { ("launch", "Launch"), ("special", "Power"), ("collision", "Hit"), ("idle", "Waiting"), ("destroy", "Gone") }) s.Pick(key, name, null, ModSounds, null, $"Same as {c.Name}", show: SoundLabel);
        f.Add(s.Panel); return f.Panel;
    }
    static IEnumerable<PickItem> Badges() => State.Sprites.Names.Where(n => n.StartsWith("ABILITY_") && !n.EndsWith("_BIG")).Order().Select(n => new PickItem(n, Catalog.Pretty(n.Replace("ABILITY_", "").Replace("_LIGHT", "").Replace("_DARK", "") + "_"), n));
    IEnumerable<PickItem> ModSounds() => mod.Sounds.Select(f => new PickItem(ModStore.Slug(Path.GetFileNameWithoutExtension(f)), Path.GetFileNameWithoutExtension(f), Group: "This mod")).Concat(Picker.Sounds());
    static string SoundLabel(string id) => Picker.SoundName(id);
    void RefreshPicture(string file)
    {
        if (list.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == file)?.Content is not Grid g) return;
        var i = Picker.OwnItem(mod, mod, tab, file); g.Children.RemoveAt(0); g.Children.Insert(0, Thumbs.FileOr(i.File, i.Sprite, 36, 36));
    }

    FrameworkElement EnemyEditor(Doc doc)
    {
        var f = new Form(doc.Data, doc.Touch); var info = Catalog.Blocks.GetValueOrDefault(Game.Same(doc.Data.Text("base", ""))) ?? Catalog.Blocks[Game.Now.Enemy];
        f.Add(new Pics(mod, doc.File, "enemies", info.Name, () => RefreshPicture(doc.File), Try("enemies", doc)));
        NameBox(f, doc); f.Pick("base", "Based on", "Everything you don't change comes from this one.", Picker.Enemies, null, after: Edit);
        f.Heading("Body"); f.Slider("size", "Size", null, .4, 4, .05); f.Slider("toughness", "Toughness", "How much it can take.", .1, 40, .1); f.Slider("weight", "Weight", null, .1, 12, .1);
        f.Slider("bounce", "Bounce", null, 0, 1.2, .05, MaterialValue(info, "restitution", .05)); f.Slider("friction", "Grip", null, 0, MostGrip(info), .1, MaterialValue(info, "friction", .7)); f.Slider("score", "Points", null, 0, 50000, 500, 5000);
        f.Add(Behaviours(doc, "enemies"));
        f.Heading("In the game's own levels"); var extra = new StackPanel();
        void Extra()
        {
            extra.Children.Clear(); if (doc.Data["spawn"] is not JsonObject o) return;
            var s = new Form(o, doc.Touch); s.Slider("chance", "Chance", "How often a level gets it.", .05, 1, .05); s.Slider("count", "How many", null, 1, 8, 1); extra.Children.Add(s.Panel);
        }
        f.Add(Ui.Row("Drops in there too", "Lands next to the enemies that already live there.", Ui.Switch(doc.Data["spawn"] is JsonObject x && x.Flag("enabled", true), on => { if (on) doc.Data["spawn"] = new JsonObject { ["chance"] = .35 }; else doc.Data.Remove("spawn"); doc.Touch(); Extra(); })));
        f.Add(extra); Extra(); return f.Panel;
    }
    FrameworkElement BlockEditor(Doc doc)
    {
        var f = new Form(doc.Data, doc.Touch); var info = Catalog.Blocks.GetValueOrDefault(Game.Same(doc.Data.Text("base", ""))) ?? Catalog.Blocks[Game.Now.Box];
        f.Add(new Pics(mod, doc.File, "blocks", info.Name, () => RefreshPicture(doc.File), Try("blocks", doc)));
        NameBox(f, doc); f.Pick("base", "Based on", "Decides its shape and sounds.", Picker.Blocks, null, after: Edit);
        f.Heading("Body"); f.Slider("size", "Size", null, .3, 5, .05); f.Slider("toughness", "Toughness", null, .05, 20, .05); f.Slider("weight", "Weight", null, .05, 12, .05);
        f.Slider("bounce", "Bounce", null, 0, 1.4, .05, MaterialValue(info, "restitution", .2)); f.Slider("friction", "Grip", "0 is slippery as ice.", 0, MostGrip(info), .1, MaterialValue(info, "friction", 1)); f.Slider("damage", "Damage", "How much it hurts what it falls on.", .1, 10, .1);
        f.Add(Behaviours(doc, "blocks")); return f.Panel;
    }

    /// <summary>Cards for ready-made behaviours, each with its own settings.</summary>
    FrameworkElement Behaviours(Doc doc, string kind)
    {
        var box = new StackPanel(); var own = Library.Own(mod, kind); var library = own.Concat(Library.For(kind)).ToList();
        void Draw()
        {
            box.Children.Clear(); box.Children.Add(Ui.Heading("Behaviour"));
            var all = doc.Data["behaviours"] as JsonArray;
            for (int n = 0; n < (all?.Count ?? 0); n++)
            {
                if (all[n] is JsonValue v) all[n] = new JsonObject { ["type"] = v.ToString() }; // the short way of writing one
                if (all[n] is not JsonObject o) continue;
                var b = library.FirstOrDefault(x => x.Id == o.Text("type")); int at = n; var form = new Form(o, doc.Touch);
                foreach (var s in b?.Settings ?? [])
                    if (s.IsNumber) form.Slider(s.Id, s.Label, null, s.Min, s.Max, s.Step, s.Number);
                    else if (s.Id != "what") form.Text(s.Id, s.Label, s.Default);
                    else form.Pick(s.Id, s.Label, null, () => (s.Default == "current" ? new[] { new PickItem("current", "The bird in flight", Group: "Birds and pigs") } : []).Concat(Picker.Own(new[] { mod }, mod, "enemies", "blocks", "birds")).Concat(Picker.Enemies()).Concat(Picker.Blocks()).Concat(Picker.Characters()), s.Default, show: id => id == "current" ? "The bird in flight" : Picker.NameOf(mod, id));
                box.Children.Add(new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 10, 12, 10), Margin = new Thickness(0, 4, 0, 6), Child = Ui.V(0,
                    Ui.Cols("* auto", Ui.V(1, Ui.Text(b?.Name ?? o.Text("type", "?"), 14, bold: true), Ui.Text(b?.About ?? "This behaviour doesn't exist.", 12.5, soft: true)), Ui.IconButton("\uE711", "Remove " + b?.Name, () => { all.RemoveAt(at); if (all.Count == 0) doc.Data.Remove("behaviours"); doc.Touch(); Draw(); })), form.Panel) }.Use(Border.BackgroundProperty, "Side"));
            }
            var add = Ui.Button("Add a behaviour", () =>
            {
                if (Picker.Show("Add a behaviour", library.Select(b => new PickItem(b.Id, b.Name, Group: own.Count == 0 ? null : own.Contains(b) ? "This mod's scripts" : "Ready-made", About: b.About))) is not { } id) return;
                if (doc.Data["behaviours"] is not JsonArray a) doc.Data["behaviours"] = a = new JsonArray();
                a.Add(new JsonObject { ["type"] = id }); doc.Touch(); Draw();
            }, null, "\uE710"); add.HorizontalAlignment = HorizontalAlignment.Left; box.Children.Add(add.Pad(0, 6));
        }
        Draw(); return box;
    }

    FrameworkElement TextEditor(string id)
    {
        var texts = mod.Info["text"].AsObject(); var was = GameTexts.Of(State.Profile.GamePath).GetValueOrDefault(id, "");
        var t = Ui.Input(texts.Text(id, ""), "New text", s => { texts[id] = s; labels[id].Text = s; mod.SaveInfo(); }, true);
        var back = Ui.Button("Use the original again", () => { texts.Remove(id); if (texts.Count == 0) mod.Info.Remove("text"); mod.SaveInfo(); Fill(); }); back.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.V(6, Ui.Text("The game says", 14, bold: true), Ui.Text(was, soft: true), Ui.Text("Your version", 14, bold: true).Pad(0, 14), t, Ui.Text($"Shown in every language. Its name for scripts is {id}.", 12.5, soft: true), back.Pad(0, 12));
    }
}
