using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media.Imaging;

namespace CrazyBirdMod.Core;

/// <summary>A copy of the game that runs in the background: its window never comes to the front and stays outside the screen.</summary>
public sealed class HiddenGame : IDisposable
{
    readonly GameCopy copy; readonly Process process; IntPtr window; DateTime woken; int read;
    public bool Running => !process.HasExited;
    public int ExitCode => process.ExitCode;
    public HiddenGame(GameCopy copy)
    {
        this.copy = copy; process = Begin(copy, 1); Jobs.Add(process);
    }
    /// <summary>Starts a copy of the game. It doesn't get this program's own output, or whoever waits for cbm to end would wait for the game as well.</summary>
    public static Process Begin(GameCopy copy, int quiet = 0)
    {
        Directory.CreateDirectory(copy.SaveDir); Mail.Clear(copy); var info = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = quiet, Show = 4 }; // when quiet: shown, but not activated
        if (!CreateProcessW(null, $"\"{Path.Combine(copy.Dir, GameFinder.Exe)}\"", 0, 0, false, 0, 0, copy.Dir, ref info, out var made)) throw new ModException("The game didn't start. " + new System.ComponentModel.Win32Exception().Message);
        var p = Process.GetProcessById(made.Id); _ = p.Handle; CloseHandle(made.Thread); CloseHandle(made.Process); return p;
    }
    /// <summary>Keeps the game going and returns what it has written since the last call. Call this about ten times a second.</summary>
    public List<string> Poll()
    {
        if (Running && DateTime.UtcNow - woken > TimeSpan.FromSeconds(.7)) { woken = DateTime.UtcNow; Find(); foreach (var h in Windows()) Mail.Wake(h); }
        var lines = new List<string>(); while (Mail.Read(copy, read + 1) is { } more) { read++; lines.AddRange(more); } return lines;
    }
    IEnumerable<IntPtr> Windows()
    {
        var l = new List<IntPtr>(); EnumWindows((h, _) => { GetWindowThreadProcessId(h, out var p); if (p == process.Id && IsWindowVisible(h)) l.Add(h); return true; }, 0); return l;
    }
    void Find()
    {
        if (window != 0) return; var name = new System.Text.StringBuilder(64);
        foreach (var h in Windows()) { GetClassNameW(h, name, 64); if (name.ToString() == "#32770") continue; window = h; SetWindowPos(h, 1, -20000, 0, 0, 0, 0x0001 | 0x0010); SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x80); break; } // no button in the taskbar
    }
    /// <summary>The text of an error box, if the game shows one.</summary>
    public string Complaint()
    {
        var name = new System.Text.StringBuilder(64); foreach (var h in Windows()) { GetClassNameW(h, name, 64); if (name.ToString() != "#32770") continue; var all = new List<string>(); EnumChildWindows(h, (c, _) => { var t = new System.Text.StringBuilder(2000); SendMessageTimeoutW(c, 0x0D, 2000, t, 2, 300, out nint _); if (t.Length > 3) all.Add(t.ToString()); return true; }, 0); return string.Join(" ", all); } return null;
    }
    public void Send(string lua) => Mail.Send(copy, lua);
    /// <summary>Sends a window message, such as a pressed key, to the game.</summary>
    public void Post(uint message, nint a, nint b) { Find(); if (window != 0) PostMessageW(window, message, a, b); }
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, nint w, nint l);
    /// <summary>What the window shows right now, without its frame.</summary>
    public BitmapSource Photo() { Find(); return Photo(window); }
    public static BitmapSource Photo(IntPtr window)
    {
        // The game doesn't know about enlarged screens, so its picture has the size it asked for, not the size on the screen.
        if (window == 0) return null; var before = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(window)); bool there = GetClientRect(window, out var r); SetThreadDpiAwarenessContext(before); if (!there || r.Right < 8) return null; IntPtr screen = GetDC(0), dc = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, r.Right, r.Bottom), old = SelectObject(dc, bitmap);
        try { if (!PrintWindow(window, dc, 3)) return null; SelectObject(dc, old); var s = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); var c = new FormatConvertedBitmap(s, System.Windows.Media.PixelFormats.Bgr24, null, 0); c.Freeze(); return c; }
        finally { DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(0, screen); }
    }
    public void Dispose() { if (Running) { process.Kill(); process.WaitForExit(4000); } process.Dispose(); }

    /// <summary>Hidden games end together with this program, even when it is stopped from outside.</summary>
    static class Jobs
    {
        static readonly IntPtr job = Make();
        static IntPtr Make() { var j = CreateJobObjectW(0, null); var info = new JobLimits { Flags = 0x2000 }; SetInformationJobObject(j, 9, ref info, Marshal.SizeOf<JobLimits>()); return j; }
        public static void Add(Process p) => AssignProcessToJobObject(job, p.Handle);
    }
    [StructLayout(LayoutKind.Sequential)] struct JobLimits { public long ProcessTime, JobTime; public uint Flags; public nuint Min, Max; public uint Active; public nuint Affinity; public uint Priority, Scheduling; public ulong A, B, C, D, E, F; public nuint G, H, I, J; }
    [StructLayout(LayoutKind.Sequential)] struct StartupInfo { public int Size; public nint A, B, C; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, More; public nint D, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public nint Process, Thread; public int Id, ThreadId; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    delegate bool Each(IntPtr h, IntPtr x);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, string command, nint a, nint b, bool inherit, uint flags, nint env, string dir, ref StartupInfo info, out ProcessInfo made);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(nint a, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref JobLimits info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr x);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, Each f, IntPtr x);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeoutW(IntPtr h, uint m, nint w, System.Text.StringBuilder s, uint how, uint time, out nint result);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(IntPtr h, int i, nint v);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Box r);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint c);
    [DllImport("user32.dll")] static extern nint GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}

/// <summary>A piece that moved before the first bird flew. Still: it lies quietly again.</summary>
public sealed record Moved(LevelObject Object, double X, double Y, double Turn, bool Still);
/// <summary>One bird of a try. Hit: how many enemies it took out. Dx and Dy: how far the slingshot was pulled.</summary>
public sealed record Shot(string Bird, double Angle, double Dx, double Dy, double? Power, int Hit, int Points);
/// <summary>One go at a level. How: won, lost, or stuck when neither happened.</summary>
public sealed record Try(string How, int Score, int Birds, int Spare, int Left, List<Shot> Shots) { public bool Won => How == "won"; }

public sealed class TrialOptions
{
    /// <summary>How often the level is played, how many games share that work, and how long it is only watched at first.</summary>
    public int Tries = 12, Games = 3; public double Seconds = 4, Speed = 3; public string Photos; public int Seed = 1; public int Width = 1280, Height = 720; public string View; public List<double[]> Shots; public bool Path; public Mod Self;
}

/// <summary>Tries out a level in the real game, in hidden copies with a save folder of their own.</summary>
public sealed class Trial
{
    public List<Moved> Moved = new(); public List<LevelObject> Gone = new(); public List<Try> Tries = new(); public List<string> Photos = new(), Errors = new(), Warnings = new(); public int Pieces, Goals, GoalsAfter, Driven; public bool Started; public double Seconds;
    public int Wins => Tries.Count(t => t.Won);

    public static Trial Run(Profile player, IReadOnlyList<Mod> mods, Func<SpriteLibrary> sprites, Level level, TrialOptions o, IProgress<string> progress = null, CancellationToken stop = default)
    {
        var time = Stopwatch.StartNew(); var t = new Trial(); level = Level.FromJson(level.ToJson()); var names = new Dictionary<string, int>();
        // Every piece needs a name, so that reports can be matched with the level again. The order stays the same.
        var taken = level.Objects.Select(x => x.Name).Where(n => n != null).ToHashSet(); for (int i = 0; i < level.Objects.Count; i++) { var n = level.Objects[i].Name; if (n == null) { n = "cbm_piece_" + i; while (!taken.Add(n)) n += "x"; level.Objects[i].Name = n; } names[n] = i; }
        // What a motor moves is meant to move, and so is everything tied to it.
        var driven = new HashSet<string>(); var ties = level.Joints.OfType<JsonObject>().Select(j => (A: j.Text("end1", ""), B: j.Text("end2", ""), Motor: j.Flag("motor"))).ToList();
        foreach (var j in ties.Where(j => j.Motor)) { driven.Add(j.A); driven.Add(j.B); } driven.Remove("ground");
        for (int was = -1; was != driven.Count;) { was = driven.Count; foreach (var j in ties.Where(j => j.A != "ground" && j.B != "ground")) if (driven.Contains(j.A)) driven.Add(j.B); else if (driven.Contains(j.B)) driven.Add(j.A); }
        int games = Math.Clamp(Math.Min(o.Games, Math.Max(1, o.Tries)), 1, 8); var copies = new List<GameCopy>(); var locks = new List<FileStream>(); Directory.CreateDirectory(Path.Combine(Profile.Root, "Play"));
        // Another test may run at the same time, so each copy is reserved with a file that only one can hold.
        for (int n = 1; copies.Count < games && n < 40; n++) { var hold = GameCopy.Test(n).Hold(); if (hold == null) continue; if (GameCopy.Test(n).Running() != null) { hold.Dispose(); continue; } locks.Add(hold); copies.Add(GameCopy.Test(n)); }
        if (o.Photos != null) Directory.CreateDirectory(o.Photos); var gate = new object(); int done = 0;
        void One(int g)
        {
            var copy = copies[g]; var profile = new Profile { GamePath = player.GamePath, Width = o.Width, Height = o.Height, MenuKey = "none", ModSettings = player.ModSettings };
            foreach (var (k, v) in new Dictionary<string, object> { ["skip_tutorials"] = true, ["no_offers"] = true, ["music_volume"] = 0.0, ["effects_volume"] = 0.0 }) profile.Features[k] = JsonSerializer.SerializeToNode(v);
            int tries = o.Tries / games + (g < o.Tries % games ? 1 : 0);
            var want = new JsonObject { ["tries"] = tries, ["settle"] = o.Seconds, ["seed"] = o.Seed + g * 101, ["speed"] = o.Speed, ["photos"] = g == 0 && o.Photos != null }; if (o.View != null) want["view"] = o.View; if (o.Path) want["path"] = true; if (o.Shots != null) want["shots"] = new JsonArray(o.Shots.Select(s => (JsonNode)new JsonArray(s.Select(x => (JsonNode)x).ToArray())).ToArray());
            lock (gate) { var made = new Builder(profile, mods, sprites) { Copy = copy, Test = Level.FromJson(Named(level)), TestOf = o.Self, Trial = want }.Build("cbm_test"); if (g == 0) t.Warnings.AddRange(made.Warnings); }
            var record = Environment.GetEnvironmentVariable("CBM_TRIAL_LOG"); using var game = new HiddenGame(copy); var clock = Stopwatch.StartNew(); double heard = 0; bool begun = false;
            while (true)
            {
                Thread.Sleep(80); if (stop.IsCancellationRequested) return; bool alive = game.Running;
                foreach (var line in game.Poll())
                {
                    heard = clock.Elapsed.TotalSeconds; if (record != null) lock (gate) File.AppendAllText(record, $"{g} {heard:0.0} {line}\n"); if (line.StartsWith("ERROR")) { lock (gate) if (!t.Errors.Contains(line[6..])) t.Errors.Add(line[6..]); continue; } if (!line.StartsWith("TRIAL ")) continue; JsonObject x; try { x = JsonNode.Parse(line[6..]) as JsonObject; } catch (JsonException) { continue; } if (x == null) continue;
                    switch (x.Text("t"))
                    {
                        case "start": begun = true; lock (gate) { t.Started = true; if (g == 0) { t.Pieces = (int)x.Num("pieces", 0); t.Goals = (int)x.Num("goals", 0); } } break;
                        case "gone" when g == 0: if (names.TryGetValue(x.Text("n", ""), out var i)) t.Gone.Add(level.Objects[i]); break;
                        case "moved" when g == 0: if (names.TryGetValue(x.Text("n", ""), out var k)) if (driven.Contains(x.Text("n"))) t.Driven++; else t.Moved.Add(new(level.Objects[k], x.Num("x", 0), -x.Num("y", 0), x.Num("turn", 0) * 180 / Math.PI, x.Flag("still"))); break;
                        case "settled" when g == 0: t.GoalsAfter = (int)x.Num("goals", 0); progress?.Report("The level has settled. Now playing it"); break;
                        case "photo": if (game.Photo() is { } p) { var f = Path.Combine(o.Photos, x.Text("name") + ".png"); Imaging.SavePng(p, f); lock (gate) t.Photos.Add(f); } break;
                        case "try":
                            var shots = (x["shots"] as JsonArray ?? []).OfType<JsonObject>().Select(s => new Shot(s.Text("bird"), s.Num("angle", 0), s.Num("dx", 0), s.Num("dy", 0), s["use"] == null ? null : s.Num("use", 0), (int)s.Num("hit", 0), (int)s.Num("points", 0))).ToList();
                            lock (gate) { t.Tries.Add(new(x.Text("how"), (int)x.Num("score", 0), (int)x.Num("birds", 0), (int)x.Num("spare", 0), (int)x.Num("left", 0), shots)); progress?.Report($"Played {++done} of {o.Tries}, won {t.Wins}"); } break;
                        case "broken": lock (gate) t.Errors.Add(x.Text("why")); return;
                        case "done": return;
                    }
                }
                if (!alive) { lock (gate) t.Errors.Add($"The game closed by itself{(begun ? "" : " while the level was loading")} (code {game.ExitCode:X})."); return; }
                if (clock.Elapsed.TotalSeconds - heard > (begun ? 60 : 45)) { var why = game.Complaint(); lock (gate) t.Errors.Add(why != null ? "The game stopped with a message: " + why : "The game stopped answering."); return; }
            }
        }
        progress?.Report(games == 1 ? "Starting the game in the background" : $"Starting {games} games in the background");
        var work = Enumerable.Range(0, games).Select(g => Task.Factory.StartNew(() => One(g), TaskCreationOptions.LongRunning)).ToArray(); try { Task.WaitAll(work); } catch (AggregateException e) { throw e.InnerExceptions[0]; } finally { foreach (var l in locks) l.Dispose(); } stop.ThrowIfCancellationRequested();
        t.Seconds = time.Elapsed.TotalSeconds; return t;
    }
    static JsonObject Named(Level l) { var o = l.ToJson(); var all = o["objects"].AsArray(); for (int i = 0; i < all.Count; i++) all[i]["name"] = l.Objects[i].Name; return o; }
}
