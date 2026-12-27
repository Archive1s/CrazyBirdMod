using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

public sealed class ToolsPage : ContentControl
{
    readonly StackPanel rows = new(); readonly ScrollViewer scroll;
    readonly TextBox search; readonly TextBlock count; readonly ComboBox presets; readonly Button reset;
    string group = "All"; bool quiet;

    static readonly (string Name, string About, string Values)[] Builtin =
    {
        ("Sandbox", "Unlimited birds and every mouse tool", "infinite_birds endless_ability never_fail all_characters both_sides click_explode click_spawn grab_key delete_key clone_key pull_key push_key slowmo_key freeze_key health_bars no_offers"),
        ("Total chaos", "Something falls, shakes or explodes at all times", "random_birds random_enemies tnt_rain earthquake random_gravity popping_blocks explosive_birds multishot=3 extra_power=rainbow"),
        ("Moon base", "Low gravity and springy blocks", "gravity=0.4 launch_power=0.8 bird_bounce=0.35 world_bounce=0.2 block_weight=0.6 aim_length=2"),
        ("Bigger booms", "Everything explodes, and harder", "explosive_birds explosive_enemies popping_blocks explosion_power=2.5 explosion_radius=1.8 shake_amount=2 particle_amount=2 bird_trail=tatooineFire"),
        ("Hard mode", "Shielded, tougher and more of them", "enemy_behaviour=shield enemy_toughness=2.5 enemy_copies=1 enemy_size=1.1 enemy_score=3"),
        ("Giants", "Huge birds against tiny enemies", "bird_size=2.6 bird_weight=2 enemy_size=0.7 shake_amount=2"),
        ("Ice rink", "Nothing has any grip", "world_friction=0 bird_bounce=0.3 bird_trail=iceExplosion tint_strength=0.1 tint_blue=1 tint_green=0.6"),
        ("Action film", "Slow motion, cinema bars and a warm filter", "impact_slowmo cinema_bars slowmo_amount=0.2 shake_amount=1.75 particle_amount=1.75 tint_strength=0.1 tint_red=1 tint_green=0.45"),
        ("Upside down", "Everything falls up", "gravity=-0.6 infinite_birds aim_length=2 bird_trail=gravityBuff"),
    };

    public ToolsPage()
    {
        Focusable = false;
        search = Ui.Input("", "Search tools", _ => Fill()); search.Width = 210;
        count = Ui.Text("", 12.5, soft: true).Pad(0, 3);
        presets = new ComboBox { Width = 170, Margin = new Thickness(8, 0, 0, 0) }.Name("Presets"); presets.SelectionChanged += (_, _) => Preset();
        reset = Ui.Button("Turn all off", () => { if (Dialogs.Confirm("Turn all tools off?", "Every tool goes back to normal. Keys you chose stay.", "Turn off")) Apply(new()); });
        var head = Ui.Cols("* auto auto auto", Ui.V(0, Ui.Title("Tools"), count), search, presets, reset.Pad(8));
        foreach (UIElement c in head.Children) if (c is FrameworkElement f and not StackPanel) f.VerticalAlignment = VerticalAlignment.Top;
        var tabs = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var g in Features.Groups.Prepend("All").Append("Quick actions"))
        {
            var t = new RadioButton { Style = (Style)Application.Current.FindResource("Tab"), Content = g, GroupName = "tool groups", IsChecked = g == group };
            t.Checked += (_, _) => { group = g; Fill(); }; tabs.Children.Add(t);
        }
        scroll = Ui.Scroll(rows.Pad(0, 0, 18, 24)); scroll.CanContentScroll = false;
        Content = Ui.Rows("auto auto auto *", head, tabs, Ui.Line(), scroll).Pad(32, 26, 14, 0);
        FillPresets(); Fill(); State.FeaturesChanged += Count; State.LiveChanged += () => { if (group is "Quick actions") Fill(); };
    }

    void Count()
    {
        int n = Features.All.Count(State.Changed);
        count.Text = n == 0 ? $"{Features.All.Length} tools and {Features.Actions.Length} actions. In the game, {State.Profile.MenuKey} opens this list." : $"{n} of {Features.All.Length} switched on or changed. In the game, {State.Profile.MenuKey} opens this list.";
        reset.IsEnabled = n > 0;
    }

    void Fill()
    {
        rows.Children.Clear(); Count(); scroll?.ScrollToTop();
        var q = search.Text.Trim(); bool Hit(string s) => q == "" || s.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        foreach (var g in Features.Groups.Where(g => q != "" || group == "All" || group == g))
        {
            var list = Features.All.Where(f => f.Group == g && Hit($"{f.Name} {f.About} {g}")).ToList();
            if (list.Count == 0) continue;
            rows.Children.Add(Ui.Heading(g));
            foreach (var f in list) rows.Children.Add(Row(f));
        }
        var acts = Features.Actions.Where(a => (q != "" || group is "All" or "Quick actions") && Hit($"{a.Name} {a.About} quick actions")).ToList();
        if (acts.Count > 0)
        {
            rows.Children.Add(Ui.Heading("Quick actions"));
            foreach (var a in acts)
            {
                var now = Ui.Button("Do it now", () => State.Live?.Trigger(a.Id)); now.IsEnabled = State.Live != null; now.MinHeight = 30;
                rows.Children.Add(Ui.Row(a.Name, a.About, State.Live != null ? now : new Grid(), KeyButton(a.Id, a.Name)));
            }
        }
        if (rows.Children.Count == 0) rows.Children.Add(Ui.Text("No tool matches your search.", soft: true).Pad(0, 24));
    }

    FrameworkElement Row(Feature f)
    {
        var v = State.Feature(f);
        FrameworkElement c = f.Choices != null ? Ui.Choice(f.Choices.Select(x => (x, f.LabelFor(x))), v.GetValue<string>(), x => State.SetFeature(f, x), 210)
            : f.IsToggle ? Ui.Switch(v.GetValue<bool>(), x => State.SetFeature(f, x)) : new NumberSlider(v.Number(), f.Min, f.Max, f.Step, f.Default, x => State.SetFeature(f, x));
        return Ui.Row(f.Name, f.About, c, f.IsToggle ? KeyButton(f.Id, f.Name) : new Border { Width = 58 });
    }

    /// <summary>Shows and changes the key that switches a tool in the game.</summary>
    FrameworkElement KeyButton(string id, string name)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("Ghost"), Width = 48, Margin = new Thickness(10, 0, 0, 0), MinHeight = 30 };
        void Show()
        {
            var k = State.Profile.Hotkeys.FirstOrDefault(h => h.Value == id).Key;
            b.Content = k == null ? Ui.Icon("\uE765", 15).Use(TextBlock.ForegroundProperty, "Scroll") : Ui.Text(k, 12.5, bold: true, wrap: false);
            b.Tip(k == null ? "Choose a key for this" : $"{k} switches this in the game").Name(k == null ? $"Choose a key for {name}" : $"Key for {name}: {k}");
        }
        b.Click += (_, _) =>
        {
            var k = Dialogs.Key(name, "Press a letter, number or F key.");
            if (k == null) return;
            var h = State.Profile.Hotkeys; foreach (var old in h.Where(x => x.Value == id).Select(x => x.Key).ToList()) h.Remove(old);
            if (k == State.Profile.MenuKey) { Dialogs.Message("That key is taken", $"{k} opens the in-game menu. Choose another key, or change the menu key in Settings."); k = ""; }
            if (k != "") h[k] = id;
            State.Save(); Fill();
        };
        Show(); return b;
    }

    // ---- presets ----
    void FillPresets()
    {
        quiet = true; presets.Items.Clear();
        presets.Items.Add(new ComboBoxItem { Content = "Presets", Visibility = Visibility.Collapsed });
        foreach (var (n, about, _) in Builtin) presets.Items.Add(new ComboBoxItem { Content = n, ToolTip = about });
        foreach (var n in State.Profile.Presets.Keys) presets.Items.Add(new ComboBoxItem { Content = n, Tag = "own" });
        presets.Items.Add(new ComboBoxItem { Content = "Save as preset\u2026", Tag = "save" });
        if (State.Profile.Presets.Count > 0) presets.Items.Add(new ComboBoxItem { Content = "Delete a preset\u2026", Tag = "delete" });
        presets.SelectedIndex = 0; quiet = false;
    }
    void Preset()
    {
        if (quiet || presets.SelectedItem is not ComboBoxItem i || presets.SelectedIndex <= 0) return;
        var name = (string)i.Content;
        Dispatcher.BeginInvoke(() =>
        {
            if (i.Tag as string == "save")
            {
                if (Dialogs.Ask("Save as preset", "Name", "", "Save") is { } n) { State.Profile.Presets[n] = State.Profile.Features.ToDictionary(k => k.Key, k => k.Value.DeepClone()); State.Save(); }
            }
            else if (i.Tag as string == "delete")
            {
                if (Picker.Show("Delete a preset", State.Profile.Presets.Keys.Select(k => new PickItem(k, k)), null) is { } n) { State.Profile.Presets.Remove(n); State.Save(); }
            }
            else if (i.Tag as string == "own") Apply(State.Profile.Presets[name].ToDictionary(k => k.Key, k => k.Value.DeepClone()));
            else Apply(Parse(Builtin.First(b => b.Name == name).Values));
            FillPresets();
        });
    }
    public static Dictionary<string, JsonNode> Parse(string values)
    {
        var d = new Dictionary<string, JsonNode>();
        foreach (var p in values.Split(' '))
        {
            var kv = p.Split('='); var f = Features.All.FirstOrDefault(x => x.Id == kv[0]); if (f == null || f.Choices != null && !f.Choices.Contains(kv[1])) continue; // not every game has every tool
            d[f.Id] = f.IsToggle ? true : f.Choices != null ? kv[1] : double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        return d;
    }
    public static IEnumerable<string> BuiltinPresets => Builtin.Select(b => b.Values);
    void Apply(Dictionary<string, JsonNode> values)
    {
        foreach (var f in Features.All)
        {
            var v = values.GetValueOrDefault(f.Id) ?? Features.DefaultValue(f);
            if (v.ToJsonString() != State.Feature(f).ToJsonString()) State.SetFeature(f, v);
        }
        Fill();
    }
}

/// <summary>Sliders for every single bird, enemy and material.</summary>
public sealed class TuningPage : ContentControl
{
    readonly ListBox list = new() { Margin = new Thickness(-10, 0, 0, 0) }; readonly ContentControl panel = new() { Focusable = false }; readonly TextBox search; readonly TextBlock count;
    string tab = "Birds and pigs";
    sealed record Item(string Id, string Name, string Sprite, string File, string From, Feature[] Fields, Dictionary<string, Dictionary<string, double>> Store);

    public TuningPage()
    {
        Focusable = false;
        search = Ui.Input("", "Search", _ => Fill()); search.Width = 210; search.VerticalAlignment = VerticalAlignment.Top;
        count = Ui.Text("", 12.5, soft: true).Pad(0, 3);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var g in new[] { "Birds and pigs", "Enemies", "Materials" })
        {
            var t = new RadioButton { Style = (Style)Application.Current.FindResource("Tab"), Content = g == "Birds and pigs" && !Game.Now.Sides ? "Birds" : g, GroupName = "tuning", IsChecked = g == tab };
            t.Checked += (_, _) => { tab = g; Fill(); }; tabs.Children.Add(t);
        }
        VirtualizingPanel.SetIsVirtualizing(list, true); list.SelectionChanged += (_, _) => Details();
        Content = Ui.Rows("auto auto auto *", Ui.Cols("* auto", Ui.V(0, Ui.Title("Tuning"), count), search), tabs, Ui.Line(), Ui.Cols("300 *", list, Ui.Scroll(panel).Pad(34))).Pad(32, 26, 24, 0);
        State.ModsChanged += Fill; Fill();
    }

    static IEnumerable<Item> Items(string tab)
    {
        var p = State.Profile;
        IEnumerable<Item> Own(string kind, string prefix, Feature[] fields, string from) => State.Enabled.SelectMany(m => m.Items(kind).Select(f =>
        {
            var id = ModStore.Slug(System.IO.Path.GetFileNameWithoutExtension(f)); string name = null, sprite = null;
            try { var o = Json.ReadObject(f); name = o.Text("name"); sprite = kind == "birds" ? BaseSprite(o.Text("base", Game.Now.Bird)) : Catalog.Blocks.GetValueOrDefault(Game.Same(o.Text("base", Game.Now.Enemy)))?.Sprite; } catch (System.Text.Json.JsonException) { }
            return new Item($"{prefix}{m.Id}_{id}", name ?? Catalog.Pretty(id), sprite, System.IO.Path.Combine(m.Dir, "art", id + ".png"), m.Name, fields, p.TuneBlocks);
        }));
        return tab switch
        {
            "Birds and pigs" => Own("birds", "CBMBird_", Features.BirdTuning, null).Concat(Catalog.Characters.Select(c => new Item(c.Def, c.Name, Catalog.Blocks[c.Def].Sprite, null, !Game.Now.Sides ? null : c.Dark ? "Pork side" : "Bird side", Features.BirdTuning, p.TuneBlocks))),
            "Enemies" => Own("enemies", "LEVELGOAL_CBM_", Features.EnemyTuning, null).Concat(Catalog.Blocks.Values.Where(b => b.Goal).OrderBy(b => Features.ObjectName(b.Name)).Select(b => new Item(b.Name, Features.ObjectName(b.Name), b.Sprite, null, null, Features.EnemyTuning, p.TuneBlocks))),
            _ => Catalog.Materials.Keys.Where(m => m != "levelgoal" && m != "sensor" && !m.StartsWith("materialBird") && !m.StartsWith("materialPig")).OrderBy(m => m is "wood" or "glass" or "stone" or "light" or "rock" ? "" : Catalog.Pretty(m)).Select(m => new Item(m, Catalog.Pretty(m), Sample(m), null, null, Features.MaterialTuning, p.TuneMaterials)),
        };
    }
    static string Sample(string material) => material switch { "wood" => Look("BLOCK_WOOD_4X4_1"), "glass" or "light" => Look("BLOCK_LIGHT_4X4_1"), "stone" or "rock" => Look("BLOCK_ROCK_4X4_1"), _ => Catalog.Blocks.Values.FirstOrDefault(b => b.Material == material && b.Sprite != null && !b.Bird)?.Sprite };
    static string Look(string block) => Catalog.Blocks.GetValueOrDefault(Game.Same(block))?.Sprite;
    public static string BaseSprite(string character) => Catalog.Characters.FirstOrDefault(c => c.Id == Game.Same(character)) is { } c ? Catalog.Blocks[c.Def].Sprite : null;

    void Fill()
    {
        var keep = (list.SelectedItem as ListBoxItem)?.Tag as Item; list.Items.Clear(); var q = search.Text.Trim();
        foreach (var x in Items(tab).Where(i => q == "" || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
        {
            var pic = Thumbs.FileOr(x.File, x.Sprite, 34, 34); var name = Ui.Text(x.Name, 14, wrap: false); name.VerticalAlignment = VerticalAlignment.Center;
            var words = x.From == null ? (FrameworkElement)name : Ui.V(0, name, Ui.Text(x.From, 12, soft: true, wrap: false)); words.VerticalAlignment = VerticalAlignment.Center;
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Visibility = x.Store.GetValueOrDefault(x.Id)?.Count > 0 ? Visibility.Visible : Visibility.Hidden }.Use(System.Windows.Shapes.Shape.FillProperty, "Accent").Tip("Changed");
            list.Items.Add(new ListBoxItem { Content = Ui.Cols("42 * auto", pic, words.Pad(8), dot), Tag = x, Padding = new Thickness(8, 6, 12, 6) }.Name(x.Name));
        }
        list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Item)i.Tag).Id == keep?.Id) ?? (list.Items.Count > 0 ? list.Items[0] : null);
        Details();
        int total = Items("Birds and pigs").Sum(i => i.Fields.Length) + Items("Enemies").Sum(i => i.Fields.Length) + Items("Materials").Sum(i => i.Fields.Length), changed = State.Profile.TuneBlocks.Values.Concat(State.Profile.TuneMaterials.Values).Sum(d => d.Count);
        count.Text = $"{total} sliders, multiplying each thing's own value" + (changed > 0 ? $". {changed} changed." : ".") + " They apply the next time you press Play.";
    }

    void Details()
    {
        if ((list.SelectedItem as ListBoxItem)?.Tag is not Item x) { panel.Content = Ui.Text("Nothing matches your search.", soft: true).Pad(0, 24); return; }
        var row = (ListBoxItem)list.SelectedItem; var pic = Thumbs.FileOr(x.File, x.Sprite, 96, 96); pic.HorizontalAlignment = HorizontalAlignment.Left;
        var p = Ui.V(0, pic, Ui.Text(x.Name, 19, bold: true).Pad(0, 12), x.From == null ? null : Ui.Text(x.From, 12.5, soft: true), new Border { Height = 12 });
        void Mark() => ((Grid)row.Content).Children[2].Visibility = x.Store.GetValueOrDefault(x.Id)?.Count > 0 ? Visibility.Visible : Visibility.Hidden;
        foreach (var f in x.Fields)
        {
            var v = x.Store.GetValueOrDefault(x.Id)?.GetValueOrDefault(f.Id, f.Default) ?? f.Default;
            p.Children.Add(Ui.Row(f.Name, null, new NumberSlider(v, f.Min, f.Max, f.Step, f.Default, n =>
            {
                if (!x.Store.TryGetValue(x.Id, out var d)) x.Store[x.Id] = d = new();
                if (Math.Abs(n - f.Default) < 1e-6) d.Remove(f.Id); else d[f.Id] = n;
                if (d.Count == 0) x.Store.Remove(x.Id);
                State.Save(); Mark();
            })));
        }
        var reset = Ui.Button("Back to normal", () => { x.Store.Remove(x.Id); State.Save(); Mark(); Details(); }); reset.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(reset.Pad(0, 18));
        p.MaxWidth = 560; p.HorizontalAlignment = HorizontalAlignment.Left; p.MinWidth = 420; panel.Content = p.Pad(0, 20, 0, 24);
    }
}
