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

        only = new Mutex(true, "CrazyBirdMod.single", out var first);
        if (!first && Forward(e.Args)) { Shutdown(); return; }
        var warning = State.Start();
        Palette.Apply(State.Profile.Theme); Lettering.Apply(State.Profile.GamePath);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (State.Profile.Theme == "system") Palette.Apply("system"); });
        var w = new MainWindow(); MainWindow = w; w.Show();
        if (first) Listen(w);
        if (warning != null) Dialogs.Message("Settings were reset", warning);
        w.Import(e.Args.Where(a => !a.StartsWith("--")));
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
                window.Dispatcher.BeginInvoke(() => { if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); window.Import(files); });
            }
            catch (IOException) { Thread.Sleep(500); }
    }) { IsBackground = true, Name = "open files" }.Start();
}
