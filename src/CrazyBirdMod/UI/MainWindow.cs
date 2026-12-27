using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

public sealed class MainWindow : Window
{
    readonly Dictionary<string, RadioButton> nav = new();
    readonly Dictionary<string, UIElement> pages = new();
    readonly ContentControl host = new() { Focusable = false };
    readonly Button play, stop;
    readonly TextBlock status; readonly UIElement shell;
    bool building;

    static readonly (string Id, string Name, string Icon, Func<UIElement> Make)[] Pages =
    {
        ("mods", "Mods", "\uE7B8", () => new ModsPage()), ("create", "Create", "\uE70F", () => new CreatePage()), ("tools", "Tools", "\uE9E9", () => new ToolsPage()), ("tuning", "Tuning", "\uE7F1", () => new TuningPage()),
        ("compiler", "Compiler", "\uE8B7", () => new CompilerPage()), ("live", "Live", "\uE945", () => new LivePage()), ("settings", "Settings", "\uE713", () => new SettingsPage()),
    };
    public static MainWindow Current => Application.Current.MainWindow as MainWindow;

    public MainWindow()
    {
        Title = "CrazyBirdMod"; Width = 1160; Height = 760; MinWidth = 940; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterScreen; AllowDrop = true;
        Dialogs.Dress(this);
        SourceInitialized += (_, _) => Palette.Caption(this, "Side"); Palette.Changed += () => Palette.Caption(this, "Side");

        var logo = Ui.H(10, new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Data/logo.png")), Width = 36, Height = 36 }, Ui.Text("CrazyBirdMod", 16, bold: true, wrap: false));
        ((FrameworkElement)logo.Children[1]).VerticalAlignment = VerticalAlignment.Center;
        var game = Ui.Choice(Game.All.Select(g => (g.Id, g.Short)), Game.Now.Id, id => { if (id != Game.Now.Id) State.Switch(Game.Find(id)); }, double.NaN).Name("Game"); game.HorizontalAlignment = HorizontalAlignment.Stretch; State.Switched += () => game.Pick(Game.Now.Id);
        var menu = new StackPanel();
        foreach (var (id, name, icon, _) in Pages)
        {
            var b = new RadioButton { Style = (Style)FindResource("Nav"), GroupName = "nav", Content = Ui.H(13, Ui.Icon(icon, 16), new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }) }.Name(name);
            b.Checked += (_, _) => Show(id); b.Click += (_, _) => { if (host.Content != pages.GetValueOrDefault(id)) Show(id); }; nav[id] = b; menu.Children.Add(b);
        }
        status = Ui.Text("", 12.5, soft: true); status.TextAlignment = TextAlignment.Center;
        play = Ui.Button("Play", OnPlay, "Primary", "\uE768"); play.Height = 48; play.FontSize = 16;
        stop = Ui.Button("Close game", CloseGame, "Ghost"); stop.Visibility = Visibility.Collapsed;
        var foot = Ui.V(8, status, play, stop);
        var side = new Border { Padding = new Thickness(14, 12, 14, 16), Child = Ui.Rows("auto auto * auto", logo, game.Pad(0, 16, 0, 0), menu.Pad(0, 14, 0, 0), foot) }.Use(Border.BackgroundProperty, "Side");
        Content = shell = Ui.Cols("212 *", side, host);

        State.LiveChanged += UpdatePlay; State.ModsChanged += UpdatePlay; UpdatePlay();
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (!e.Handled && Content == shell && e.Data.GetData(DataFormats.FileDrop) is string[] f) Import(f); };
        nav[State.HasGame ? "mods" : "settings"].IsChecked = true;
    }

    public void Go(string page) => nav[page].IsChecked = true;
    public T Page<T>(string id) where T : UIElement { Go(id); return (T)pages[id]; }
    void Show(string id)
    {
        if (!pages.TryGetValue(id, out var p)) pages[id] = p = Pages.First(x => x.Id == id).Make();
        host.Content = p;
    }
    /// <summary>Fills the whole window, for example with the level editor. null goes back.</summary>
    public void Cover(UIElement content) => Content = content ?? shell;
    /// <summary>What is going on with the game, as shown above the Play button.</summary>
    public TextBlock Status => status;

    void UpdatePlay()
    {
        bool live = State.Live != null; int n = State.Enabled.Count;
        SetLabel(live ? "Restart game" : "Play", live ? "\uE72C" : "\uE768");
        stop.Visibility = live ? Visibility.Visible : Visibility.Collapsed; play.IsEnabled = !building;
        if (!building) status.Text = live ? "The game is running" : n == 0 ? "No mods switched on" : n == 1 ? "1 mod switched on" : $"{n} mods switched on";
    }
    void SetLabel(string text, string icon) { var p = (StackPanel)play.Content; ((TextBlock)p.Children[0]).Text = icon; ((TextBlock)p.Children[1]).Text = text; play.Name(text); }

    void OnPlay() => Start(null, null);

    /// <summary>Builds and starts the game, straight into a level when one is given. Restarts a running game.</summary>
    public async void Start(string level, Level test)
    {
        if (building) return;
        var clashes = ModStore.Clashes(State.Enabled).ToList();
        if (clashes.Count > 0 && !Dialogs.Confirm("Some mods have problems", string.Join("\n", clashes), "Play anyway")) return;
        building = true; UpdatePlay(); status.Text = "Preparing the game";
        try
        {
            if (State.Live != null) await State.Stop();
            await State.Play(level, new Progress<string>(s => { if (building) status.Text = s; }), test);
            if (State.LastBuild?.Warnings.Count > 0) { building = false; UpdatePlay(); status.Text = State.LastBuild.Warnings.Count == 1 ? "Running, with 1 warning on the Live page" : $"Running, with {State.LastBuild.Warnings.Count} warnings on the Live page"; }
        }
        catch (ModException e) { Dialogs.Message("The game couldn't start", e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { Dialogs.Message("The game couldn't start", e.Message); }
        finally { if (building) { building = false; UpdatePlay(); } }
    }
    /// <summary>Plays one level of a mod. When the game is running already and nothing else has changed, it just loads the level.</summary>
    public async void Try(Mod mod, string file)
    {
        if (building) return; Doc.FlushAll(); if (!State.Profile.Enabled.Contains(mod.Id)) State.Enable(State.Mods.First(m => m.Id == mod.Id), true);
        var id = $"{mod.Id}_{ModStore.Slug(Path.GetFileNameWithoutExtension(file))}"; building = true; UpdatePlay(); status.Text = "Loading the level"; bool done = false;
        try { done = await State.Reload(id); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException) { } // a normal start tells what is wrong
        building = false; UpdatePlay(); if (!done) Start(id, null);
    }
    async void CloseGame() { stop.IsEnabled = false; await State.Stop(); stop.IsEnabled = true; }

    public void Import(IEnumerable<string> files)
    {
        Mod last = null; int n = 0; var away = new List<Mod>();
        foreach (var f in files)
        {
            if (!File.Exists(f) && !Directory.Exists(f)) continue;
            Ui.Guard(() =>
            {
                var m = ModStore.Import(f, (old, now) => Dialogs.Confirm($"Replace {old.Name}?", $"{old.Name} {old.Version} is already installed. Replace it with version {now.Version}? Changes you made to the installed one are lost.", "Replace"));
                if (m == null) return;
                if (!m.Fits() && m.Games.Count > 0) { away.Add(m); return; }
                last = m; n++; if (m.Fits() && !State.Profile.Enabled.Contains(m.Id)) State.Profile.Enabled.Add(m.Id);
            });
        }
        // Those for other games are there now as well, but only show up with their game.
        foreach (var g in away.Select(m => m.Games.FirstOrDefault()).Where(g => g != null).Distinct())
        {
            var theirs = away.Where(m => m.Games.FirstOrDefault() == g).ToList(); var p = Profile.Load(g, out _); p.Enabled.AddRange(theirs.Select(m => m.Id).Except(p.Enabled).ToList()); p.Save();
            if (Dialogs.Confirm(theirs.Count == 1 ? $"{theirs[0].Name} is for {theirs[0].GameNames}" : $"{theirs.Count} mods are for {g.Short}", $"{(theirs.Count == 1 ? "It was" : "They were")} added there, because {(theirs.Count == 1 ? "it doesn't" : "they don't")} work with {Game.Now.Short}.", $"Switch to {g.Short}", "Stay here")) { State.Switch(g); return; }
        }
        if (last == null) { if (away.Count > 0) State.ReloadMods(); return; }
        State.Save(); State.ReloadMods(); Page<ModsPage>("mods").Select(last.Id);
        if (State.Live == null) status.Text = n == 1 ? $"{last.Name} was added" : $"{n} mods were added";
    }
}
