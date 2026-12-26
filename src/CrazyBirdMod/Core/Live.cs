using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

/// <summary>
/// The small files that CrazyBirdMod and the running game leave for each other in the save folder: numbered commands go in,
/// numbered log files come out, each finished by a marker file. The numbers start again with every start of the game.
/// </summary>
public static class Mail
{
    static string File_(GameCopy c, string kind, int n) => Path.Combine(c.SaveDir, $"cbm_{kind}_{n}.lua");
    /// <summary>Throws away what is left of the last session.</summary>
    public static void Clear(GameCopy c) { if (Directory.Exists(c.SaveDir)) foreach (var f in Directory.EnumerateFiles(c.SaveDir, "cbm_*")) File.Delete(f); }
    public static void Send(GameCopy c, string lua)
    {
        // Another program may have sent something in the meantime, so the next free number counts.
        int n = 1; while (File.Exists(File_(c, "cmd", n))) n++; var file = File_(c, "cmd", n); File.WriteAllBytes(file + ".tmp", Rovio.EncodeSave("code = " + Lua.Str(lua) + "\n")); File.Move(file + ".tmp", file, true);
    }
    /// <summary>How many log files there are already.</summary>
    public static int Count(GameCopy c) { int n = 0; while (File.Exists(File_(c, "mark", n + 1))) n++; return n; }
    /// <summary>The lines of a log file, or null when the game hasn't finished it yet.</summary>
    public static List<string> Read(GameCopy c, int n)
    {
        if (!File.Exists(File_(c, "mark", n))) return null;
        try
        {
            return Regex.Matches(Rovio.DecodeSave(File.ReadAllBytes(File_(c, "log", n))), "l(\\d+) = \"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Singleline).OrderBy(m => int.Parse(m.Groups[1].Value))
                .Select(m => Regex.Replace(m.Groups[2].Value, @"\\(.)", x => x.Groups[1].Value == "n" ? "\n" : x.Groups[1].Value, RegexOptions.Singleline)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return null; } // still being written
    }

    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    /// <summary>The game stops while another window is in front. This tells it to carry on.</summary>
    public static void Wake(IntPtr window) { if (window == 0) return; PostMessageW(window, 0x1C, 1, 0); PostMessageW(window, 6, 1, 0); PostMessageW(window, 7, 0, 0); }
}

/// <summary>Talks to the modded game while it runs.</summary>
public sealed class LiveLink : IDisposable
{
    readonly System.Threading.Timer timer;
    readonly Process game; readonly GameCopy copy = GameCopy.Main;
    int read, busy;
    public event Action<string> Line;
    public event Action Closed;
    public bool Running => !game.HasExited;

    public LiveLink(Process game) { this.game = game; timer = new(_ => Poll(), null, 400, 400); }

    public void Send(string lua)
    {
        if (!Running || !Directory.Exists(copy.SaveDir)) throw new ModException("The modded game isn't running.");
        Mail.Send(copy, lua);
    }
    public static string FeatureCode(string id, object value) => $"CBM.set({Lua.Str(id)}, {(value is bool b ? b ? "true" : "false" : value is double d ? Lua.Num(d) : Lua.Str(value.ToString()))})";
    public void SetFeature(string id, object value) => Send(FeatureCode(id, value));
    public void Trigger(string id) => Send($"CBM.trigger({Lua.Str(id)})");

    public void Stop() => Stop(game);
    /// <summary>Closes the game the friendly way, and firmly when it doesn't answer.</summary>
    public static void Stop(Process game)
    {
        if (game.HasExited) return;
        game.CloseMainWindow();
        if (!game.WaitForExit(3000)) { game.Kill(); game.WaitForExit(3000); }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    // While CrazyBirdMod is the window in front, commands and tools should take effect right away.
    void StayAwake()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid); if (pid != Environment.ProcessId) return;
        game.Refresh(); Mail.Wake(game.MainWindowHandle);
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    /// <summary>Brings the game to the front.</summary>
    public void Show() { if (game.HasExited) return; game.Refresh(); var h = game.MainWindowHandle; if (h == 0) return; if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); }

    void Poll()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        try
        {
            if (!game.HasExited) StayAwake();
            while (Mail.Read(copy, read + 1) is { } lines) { read++; foreach (var l in lines) Line?.Invoke(l); }
            if (game.HasExited) { timer.Change(Timeout.Infinite, Timeout.Infinite); Closed?.Invoke(); }
        }
        catch (IOException) { } // next tick
        finally { busy = 0; }
    }
    public void Dispose() => timer.Dispose();
}
