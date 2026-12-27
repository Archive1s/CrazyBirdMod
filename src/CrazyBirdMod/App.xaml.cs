using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Threading;
using CrazyBirdMod.Core;
using CrazyBirdMod.UI;

namespace CrazyBirdMod;

/// <summary>
/// CrazyBirdMod.exe                     opens the window
/// CrazyBirdMod.exe my.cbm              adds a mod, then opens the window
/// CrazyBirdMod.exe --play [level]      builds and starts the game without a window
/// CrazyBirdMod.exe --build             only builds the modded copy; problems end up in build.log
/// --game seasons                       with any of these: works with this game (sw2, seasons) instead of the last one
/// </summary>
public partial class App : Application
{
    const string Pipe = "CrazyBirdMod.open";
    Mutex only;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Crash(x.Exception); x.Handled = true; };
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        if (e.Args.Contains("--build") || e.Args.Contains("--play")) { Shutdown(Quiet(e.Args)); return; }

        // Changing the game starts the program again. The new one waits until the old one has saved everything and is gone.
        if (After(e.Args, "--wait") is { } old && int.TryParse(old, out var id)) try { using var p = System.Diagnostics.Process.GetProcessById(id); if (p.ProcessName == "CrazyBirdMod") p.WaitForExit(8000); } catch (Exception x) when (x is ArgumentException or InvalidOperationException) { }
        only = new Mutex(true, "CrazyBirdMod.single", out var first);
        if (!first && Forward(e.Args)) { Shutdown(); return; }
        var warning = State.Start();
        Palette.Apply(State.Profile.Theme); Lettering.Apply(State.Profile.GamePath);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (State.Profile.Theme == "system") Palette.Apply("system"); });
        var w = new MainWindow(); MainWindow = w; Place(w, After(e.Args, "--at")); w.Show();
        if (first) Listen(w);
        if (warning != null) Dialogs.Message("Settings were reset", warning);
        w.Import(Files(e.Args));
    }
    /// <summary>What follows an option such as --game.</summary>
    static string After(string[] args, string option) { int at = Array.IndexOf(args, option); return at >= 0 && at + 1 < args.Length ? args[at + 1] : null; }
    static IEnumerable<string> Files(string[] args) => args.Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i - 1] is not ("--game" or "--wait" or "--at")));
    static void Place(Window w, string at)
    {
        if (Environment.GetEnvironmentVariable("CBM_ASIDE") != null) { w.ShowActivated = w.ShowInTaskbar = false; at = "-4000,100,1160,760"; } // for tests: open, but out of sight
        if (at == "max") { w.WindowState = WindowState.Maximized; return; }
        var n = at?.Split(',').Select(x => double.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 20000 ? v : double.NaN).ToArray(); if (n is not { Length: 4 } || n.Any(double.IsNaN)) return;
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = n[0]; w.Top = n[1]; w.Width = Math.Max(n[2], w.MinWidth); w.Height = Math.Max(n[3], w.MinHeight);
    }
    protected override void OnExit(ExitEventArgs e) { if (State.Profile != null) State.Flush(); base.OnExit(e); }

    static int Quiet(string[] args)
    {
        try
        {
            var p = Profile.Load(out _); if (!GameFinder.IsGame(p.GamePath)) p.GamePath = GameFinder.Find();
            int at = Array.IndexOf(args, "--play"); var level = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--") ? args[at + 1] : null;
            var r = new Builder(p, ModStore.LoadAll(p).Where(m => p.Enabled.Contains(m.Id)).ToList(), () => new SpriteLibrary(p.GamePath)).Build(level);
            File.WriteAllLines(Path.Combine(Profile.Root, "build.log"), r.Warnings.Prepend(r.Summary));
            if (at >= 0) Builder.Launch();
            return 0;
        }
        catch (ModException e) { File.WriteAllText(Path.Combine(Profile.Root, "build.log"), "Failed: " + e.Message); return 1; }
    }

    static void Crash(Exception e)
    {
        try { File.AppendAllText(Path.Combine(Profile.Root, "crash.log"), $"{DateTime.Now:s}\n{e}\n\n"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        Dialogs.Message("Something went wrong", $"{e.Message}\n\nYour mods and settings are safe. The details were saved to crash.log next to the program.");
    }

    // A second start hands its files to the window that is already open.
    static bool Forward(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Pipe, PipeDirection.Out); c.Connect(800);
            using var w = new StreamWriter(c); foreach (var a in args.DefaultIfEmpty("")) w.WriteLine(a);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException) { return false; }
    }
    static void Listen(MainWindow window) => new Thread(() =>
    {
        while (true)
            try
            {
                using var s = new NamedPipeServerStream(Pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly); s.WaitForConnection();
                using var r = new StreamReader(s); var files = r.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                window.Dispatcher.BeginInvoke(() => { if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); if (Game.Find(After(files, "--game")) is { } g && g != Game.Now) State.Switch(g); else window.Import(Files(files)); });
            }
            catch (IOException) { Thread.Sleep(500); }
    }) { IsBackground = true, Name = "open files" }.Start();
}
