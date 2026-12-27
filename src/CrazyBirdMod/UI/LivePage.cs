using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CrazyBirdMod.Core;
using Microsoft.Win32;

namespace CrazyBirdMod.UI;

public sealed class LivePage : ContentControl
{
    readonly TextBox log = new() { IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top };
    readonly TextBlock status = Ui.Text("", 12.5, soft: true).Pad(0, 3); readonly StackPanel controls; readonly TextBox code;
    readonly List<string> history = new(); int at; string spawn = Game.Same("BLOCK_TNT_3X3"); bool waiting;

    public LivePage()
    {
        Focusable = false;
        code = Ui.Input("", "Lua command", _ => { });
        code.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Ui.Guard(Run); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down && history.Count > 0) { at = Math.Clamp(at + (e.Key == Key.Up ? -1 : 1), 0, history.Count - 1); code.Text = history[at]; code.CaretIndex = code.Text.Length; e.Handled = true; }
        };
        var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        foreach (var a in Features.Actions) { var b = Ui.Button(a.Name, () => State.Live?.Trigger(a.Id)).Tip(a.About); b.Margin = new Thickness(0, 0, 8, 8); actions.Children.Add(b); }
        Button what = null;
        what = Ui.Button(Features.ObjectName(spawn), () =>
        {
            var own = Picker.Own(State.Enabled, null, "birds", "enemies", "blocks");
            if (Picker.Show("Object to spawn", own.Concat(Builder.SpawnList().Select(s => new PickItem(s.Id, s.Name, Catalog.Blocks[s.Id].Sprite, s.Group))), spawn) is { } id) { spawn = id; what.Content = Picker.NameOf(null, id); }
        });
        var drop = Ui.Button("Drop it in", () => State.Live?.Send($"CBM.spawn({Lua.Str(spawn.Contains(':') ? spawn.Replace('/', '_') : spawn)}, 5 * CBM.U, -4 * CBM.U)"));
        controls = Ui.V(0, actions, Ui.H(8, what, drop).Pad(0, 0, 0, 14), Ui.Cols("* auto", code, Ui.Button("Run", Run).Pad(8)));
        Content = Ui.Rows("auto auto *", Ui.V(0, Ui.Title("Live"), status), controls, log.Pad(0, 14)).Pad(32, 26, 24, 24);
        State.LiveChanged += Update; State.LogChanged += Later; Update(); Show();
    }
    void Run()
    {
        var s = code.Text.Trim(); if (s == "" || State.Live == null) return;
        State.Live.Send(s); State.Note("> " + s); history.Add(s); at = history.Count; code.Clear();
    }
    void Update()
    {
        controls.IsEnabled = State.Live != null; controls.Opacity = State.Live != null ? 1 : .5;
        status.Text = State.Live != null ? "The game keeps running while this window is in front. In a level it opens its pause page, so press Resume there to see what happened." : "Press Play to connect. Messages from the game and its mods show up here.";
    }
    async void Later() { if (waiting) return; waiting = true; await Task.Delay(200); waiting = false; Show(); }
    void Show() { log.Text = string.Join("\n", State.Log); log.ScrollToEnd(); }
}

public sealed class SettingsPage : ContentControl
{
    public SettingsPage() { Focusable = false; Fill(); }
    void Fill()
    {
        var p = State.Profile; var rows = new StackPanel { MaxWidth = 740, MinWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        void Add(UIElement e) => rows.Children.Add(e);
        Add(Ui.Title("Settings")); Add(Ui.Heading("Game"));
        Add(Ui.Row(Game.Now.Name, State.HasGame ? p.GamePath : $"Not found yet. Choose the folder that holds {Game.Now.Exe}.", Ui.Button("Choose folder", () =>
        {
            var d = new OpenFolderDialog { Title = "Choose the game's folder", InitialDirectory = State.HasGame ? p.GamePath : Profile.Home }; if (d.ShowDialog() != true) return;
            var (game, dir) = GameFinder.Which(d.FolderName); if (game != Game.Now) { State.Switch(game, dir); return; }
            p.GamePath = dir; State.Save(); Lettering.Apply(p.GamePath); Fill();
        })));
        if (Profile.Root != Profile.Home) Add(Ui.Row("Your mods", $"Windows protects the folder of CrazyBirdMod, so your mods and settings are kept in {Profile.Root}", Ui.Button("Open folder", () => { Directory.CreateDirectory(Profile.ModsDir); Process.Start(new ProcessStartInfo(Profile.Root) { UseShellExecute = true }); })));
        string size = $"{p.Width} x {p.Height}"; var sizes = new[] { "1024 x 768", "1280 x 720", "1366 x 768", "1600 x 900", "1920 x 1080", "2560 x 1440" }.Append(size).Distinct();
        Add(Ui.Row("Window size", null, Ui.Choice(sizes.Select(s => (s, s)), size, s => { var x = s.Split(" x "); p.Width = int.Parse(x[0]); p.Height = int.Parse(x[1]); State.Save(); }, 170)));
        Add(Ui.Row("Full screen", null, Ui.Switch(p.Fullscreen, v => { p.Fullscreen = v; State.Save(); })));
        Add(Ui.Row("Close CrazyBirdMod when the game starts", "The Live page needs it open.", Ui.Switch(p.CloseOnLaunch, v => { p.CloseOnLaunch = v; State.Save(); })));
        Add(Ui.Row("Key for the in-game menu", null, Ui.Button(p.MenuKey, () => { if (Dialogs.Key("In-game menu", "Press a letter, number or F key.") is { Length: > 0 } k) { p.MenuKey = k; p.Hotkeys.Remove(k); State.Save(); Fill(); } })));
        Add(Ui.Heading("Window")); Add(Ui.Row("Colours", null, Ui.Choice(new[] { ("system", "Same as Windows"), ("light", "Light"), ("dark", "Dark") }, p.Theme, v => { p.Theme = v; State.Save(); Palette.Apply(v); }, 170)));
        Add(Ui.Heading("Saved games"));
        Add(Ui.Row("Modded progress", "Kept apart from the normal game, so mods can't touch it.", Ui.H(8, Ui.Button("Back up", Backup), Ui.Button("Open folder", () => { Directory.CreateDirectory(Profile.SaveDir); Process.Start(new ProcessStartInfo(Profile.SaveDir) { UseShellExecute = true }); }))));
        Content = Ui.Scroll(rows.Pad(0, 0, 18, 24)).Pad(32, 26, 14, 0);
    }
    static void Backup()
    {
        if (!Directory.Exists(Profile.SaveDir)) throw new ModException("There is no modded progress to back up yet.");
        var to = Path.Combine(Profile.Root, "Backups", $"{DateTime.Now:yyyy-MM-dd HH.mm.ss}"); Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(Profile.SaveDir).Where(f => !Path.GetFileName(f).StartsWith("cbm_cmd") && !Path.GetFileName(f).StartsWith("cbm_log") && !Path.GetFileName(f).StartsWith("cbm_mark"))) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        Dialogs.Message("Backed up", to);
    }
}
