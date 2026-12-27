using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

/// <summary>What every page shares: settings, the installed mods, the game's pictures and the running game.</summary>
public static class State
{
    public static Profile Profile { get; private set; }
    public static List<Mod> Mods { get; private set; } = new();
    public static LiveLink Live { get; private set; }
    public static BuildResult LastBuild { get; private set; }
    public static readonly List<string> Log = new();
    public static event Action ModsChanged, LiveChanged, LogChanged, FeaturesChanged;
    static DispatcherTimer saver;

    public static IReadOnlyList<Mod> Enabled => Mods.Where(m => Profile.Enabled.Contains(m.Id)).ToList();
    public static bool HasGame => GameFinder.IsGame(Profile.GamePath);

    public static string Start()
    {
        Profile = Profile.Load(out var warning);
        if (!HasGame && GameFinder.Find() is { } found) { Profile.GamePath = found; Profile.Save(); }
        saver = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; saver.Tick += (_, _) => Flush();
        ReloadMods(); return warning;
    }
    /// <summary>Works on with another game. One run of the program only knows one, so this starts it again where the window is now.</summary>
    public static async void Switch(Game g, string dir = null)
    {
        if (g == Game.Now) return; var w = Application.Current.MainWindow;
        if (Live != null) { if (!Dialogs.Confirm($"Close {Game.Now.Short}?", $"The game is still running. It has to close before CrazyBirdMod can work with {g.Short}.", "Close it")) { Switched?.Invoke(); return; } await Stop(); }
        try
        {
            Flush(); if (dir != null) { var p = Profile.Load(g, out _); p.GamePath = dir; p.Save(); }
            g.Remember(); var a = w.WindowState == WindowState.Maximized ? "max" : string.Join(",", new[] { w.Left, w.Top, w.Width, w.Height }.Select(x => Math.Round(x).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Process.Start(new ProcessStartInfo(Environment.ProcessPath) { ArgumentList = { "--game", g.Id, "--wait", Environment.ProcessId.ToString(), "--at", a } });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Dialogs.Message("That didn't work", e.Message); Switched?.Invoke(); return; }
        Application.Current.Shutdown();
    }
    /// <summary>Somebody wanted another game and then stayed with this one.</summary>
    public static event Action Switched;
    public static void Save() { saver.Stop(); saver.Start(); }
    public static void Flush() { Doc.FlushAll(); if (saver.IsEnabled) { saver.Stop(); Ui.Guard(Profile.Save); } }

    public static void ReloadMods() { Mods = ModStore.LoadAll(Profile); ModsChanged?.Invoke(); }
    public static void Enable(Mod m, bool on)
    {
        Profile.Enabled.Remove(m.Id); if (on) Profile.Enabled.Add(m.Id);
        Save(); ModsChanged?.Invoke();
    }
    public static void Move(Mod m, int to)
    {
        Mods.Remove(m); Mods.Insert(Math.Clamp(to, 0, Mods.Count), m); Profile.Order = Mods.Select(x => x.Id).ToList();
        Save(); ModsChanged?.Invoke();
    }

    // ---- tools ----
    public static JsonNode Feature(Feature f) => Profile.Features.GetValueOrDefault(f.Id) ?? Features.DefaultValue(f);
    public static bool Changed(Feature f) => Profile.Features.ContainsKey(f.Id);
    public static void SetFeature(Feature f, JsonNode v)
    {
        bool normal = f.Choices != null ? v.GetValue<string>() == f.Choices[0] : f.IsToggle ? !v.GetValue<bool>() : Math.Abs(v.Number() - f.Default) < 1e-6;
        if (normal) Profile.Features.Remove(f.Id); else Profile.Features[f.Id] = v;
        Save(); FeaturesChanged?.Invoke();
        if (Live != null) Live.SetFeature(f.Id, f.Choices != null ? v.GetValue<string>() : f.IsToggle ? v.GetValue<bool>() : v.Number());
    }

    // ---- playing ----
    public static async Task Play(string level, IProgress<string> progress, Level test = null)
    {
        if (Live != null) throw new ModException("The game is already running. Close it first.");
        Flush();
        var mods = Enabled;
        LastBuild = await OnBuilder(() => new Builder(Profile, mods, () => Sprites) { Test = test }.Build(level, progress));
        progress.Report("Starting the game");
        Log.Clear(); Note(LastBuild.Summary); foreach (var w in LastBuild.Warnings) Note("Warning: " + w);
        var link = new LiveLink(Builder.Launch()); Live = link;
        var ui = Application.Current.Dispatcher;
        link.Line += s => ui.BeginInvoke(() => Note(s));
        link.Closed += () => ui.BeginInvoke(() => { Note("The game was closed."); link.Dispose(); Live = null; LiveChanged?.Invoke(); });
        LiveChanged?.Invoke();
        if (Profile.CloseOnLaunch) Application.Current.Shutdown();
    }
    /// <summary>Loads a level that was just edited into the running game. False when the game has to be started for it.</summary>
    public static async Task<bool> Reload(string level)
    {
        if (Live is not { Running: true } link) return false;
        Flush(); var mods = Enabled; var notes = new List<string>();
        var changed = await OnBuilder(() => new Builder(Profile, mods, () => Sprites).Relevel(notes)); if (changed == null || !link.Running) return false;
        foreach (var n in notes) Note("Warning: " + n);
        foreach (var l in changed) link.Send($"CBM.updateLevel({Lua.From(l)})");
        link.Send($"CBM.playLevel({Lua.Str(level)})"); link.Show(); return true;
    }
    /// <summary>Closes the game the friendly way, and firmly if it doesn't answer.</summary>
    public static async Task Stop()
    {
        var link = Live; if (link == null) return;
        await Task.Run(link.Stop);
        for (int i = 0; i < 40 && Live == link; i++) await Task.Delay(50);
    }
    // Drawing pictures needs a thread of its own kind.
    static Task<T> OnBuilder<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        var t = new Thread(() => { try { done.SetResult(work()); } catch (Exception e) { done.SetException(e); } }) { IsBackground = true, Name = "builder" };
        t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
    }
    public static void Note(string s) { Log.Add(s); if (Log.Count > 2000) Log.RemoveRange(0, 500); LogChanged?.Invoke(); }

    // ---- pictures ----
    static SpriteLibrary sprites; static string spritesFrom; static readonly object gate = new();
    /// <summary>The game's sprites, read on first use (about a second).</summary>
    public static SpriteLibrary Sprites
    {
        get { lock (gate) { if (sprites == null || spritesFrom != Profile.GamePath) { spritesFrom = Profile.GamePath; sprites = new SpriteLibrary(Profile.GamePath); } return sprites; } }
    }
    /// <summary>Draws levels and sceneries. self is the mod whose own things have no mod name in front.</summary>
    public static Painter Painter(Mod self) { var mods = Mods; return new(Sprites, self?.Dir, id => mods.FirstOrDefault(m => m.Id == id)?.Dir); }
}

/// <summary>Fills Image controls with game sprites without holding up the window.</summary>
public static class Thumbs
{
    static readonly System.Collections.Concurrent.BlockingCollection<Action> queue = new(new System.Collections.Concurrent.ConcurrentStack<Action>());
    static Thumbs()
    {
        var t = new Thread(() => { foreach (var a in queue.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "pictures", Priority = ThreadPriority.BelowNormal }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    /// <summary>Draws something on the picture thread and hands it over on the window's thread. The newest wish comes first.</summary>
    public static void Run(Func<BitmapSource> make, Action<BitmapSource> done) => queue.Add(() =>
    {
        BitmapSource b = null;
        try { b = make(); if (b is { CanFreeze: true, IsFrozen: false }) b.Freeze(); } catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or NotSupportedException or System.Text.Json.JsonException or ModException) { }
        if (b != null) Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => done(b));
    });
    public static Image Image(string sprite, double w, double h)
    {
        var i = new Image { Width = w, Height = h, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        Show(i, sprite); return i;
    }
    public static void Show(Image i, string sprite)
    {
        i.Tag = sprite; i.Source = null;
        if (sprite == null || !State.HasGame) return;
        var weak = new WeakReference<Image>(i); Run(() => weak.TryGetTarget(out _) ? State.Sprites.Render(sprite) : null, b => { if (weak.TryGetTarget(out var t) && (string)t.Tag == sprite) t.Source = b; });
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BitmapSource> drawn = new();
    /// <summary>A picture that has to be drawn first, such as a whole level. It is kept under its name.</summary>
    public static Image Drawing(string name, Func<BitmapSource> draw, double w, double h)
    {
        var i = new Image { Width = w, Height = h, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); var weak = new WeakReference<Image>(i);
        if (drawn.TryGetValue(name, out var now)) i.Source = now;
        else if (State.HasGame) Run(() => weak.TryGetTarget(out _) ? drawn.GetOrAdd(name, _ => draw()) : null, b => { if (weak.TryGetTarget(out var t)) t.Source = b; });
        return i;
    }
    /// <summary>A picture from disk, or the sprite when there is none.</summary>
    public static Image FileOr(string file, string sprite, double w, double h)
    {
        var own = file == null ? null : Imaging.TryLoad(file);
        if (own == null) return Image(sprite, w, h);
        var i = new Image { Width = w, Height = h, Stretch = Stretch.Uniform, Source = own }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i;
    }
}
