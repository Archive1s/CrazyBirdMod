using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrazyBirdMod.Core;
using Out = System.Console;
using static CrazyBirdMod.Commands.Shared;

namespace CrazyBirdMod.Commands;

static class GameCommands
{
    public static readonly Command[] All =
    {
        new("Trying it out", "test", "<level>", "Plays a level by itself in the real game, in the background", "mod= tries= games= seconds= photos= speed= seed= shots= set-stars path", Test, LevelCommands.Which + """

              --tries 12         how often it is played (0 only looks whether everything stands still)
              --games 3          how many games share the work, up to 8
              --seconds 4        how long it is only watched before the first bird
              --photos <folder>  photos from the real game: before the first bird, and one per bird of the first try
              --speed 3          how fast the game runs meanwhile. Up to 5 the birds land in the same places
              --set-stars        takes the scores for two and three stars from the points that were reached
              --shots "35 50"    shoots at these angles instead of aiming by itself
            Hidden copies of the game do this. They have no window to see, no sound and their own save folder.
            """),
        new("Trying it out", "play", "[level]", "Starts the modded game, right in a mod's level if you name one", "", Play, "The level is written as <mod>/<level>. The mod is switched on if it wasn't."),
        new("Trying it out", "stop", "", "Closes the modded game", "", Stop),
        new("Trying it out", "build", "", "Builds the modded copy of the game without starting it", "", Build),
        new("Trying it out", "run", "<lua>", "Runs a line of Lua in the game that is open and prints what it returns", "", RunLua, "For example: cbm run \"return CBM.enemiesAlive()[1].name\"\nWrite - to type or pipe the code in. \"cbm guide scripts\" lists what scripts can do."),
        new("Trying it out", "photo", "<file.png>", "Takes a photo of the game that is open", "", Photo),
        new("Trying it out", "log", "", "Shows what the game has reported since it started", "", Log),
        new("Tools", "tools", "[word]", "Lists the tools and what they are set to", "", Tools),
        new("Tools", "set", "<tool> <value>", "Changes a tool, also while the game is open", "", Set, "On and off work for switches, a number for sliders and a name for choices. \"normal\" sets it back."),
        new("Tools", "do", "<action>", "Does one of the quick actions in the game that is open", "", Do),
        new("Tools", "game", "[name or folder]", "Shows or changes which Angry Birds game this is about and where it is", "", Where, $"""
              cbm game               shows the game that is in use and the others
              cbm game seasons       from now on it is about Seasons. The names are {string.Join(" and ", Game.All.Select(g => g.Id))}
              cbm game "D:\\Games\\X"  the folder of a game. It finds out by itself which one it is
            To use another game for one command only, put --game and its name behind any command. Every game has its own settings and its own list of mods that are on.
            """),
        new("Tools", "batch", "<file>", "Runs several commands, one per line", "keep-going", Batch, "Lines are written like on the command line, with or without the word cbm in front. Lines that start with # are skipped. Use - to pipe them in.\n  --keep-going  carries on after a command that failed"),
    };

    static int Test(Args a)
    {
        var c = LevelCommands.Open(a.Next("the level"), a["mod"]); a.Done(); if (c.Text?.Problems.Count > 0) { foreach (var p in c.Text.Problems) Out.Error.WriteLine(p); throw new ModException("The text needs another look before the game can load it."); }
        var o = new TrialOptions { Tries = (int)Math.Clamp(a.Number("tries", 12), 0, 1000), Games = (int)Math.Clamp(a.Number("games", 3), 1, 8), Seconds = Math.Clamp(a.Number("seconds", 4), .5, 60), Speed = Math.Clamp(a.Number("speed", 3), .1, 8), Path = a.Has("path"), Seed = (int)a.Number("seed", 1), Photos = a["photos"] == null ? null : Path.GetFullPath(a["photos"]) };
        if (a["shots"] is { } shots) { o.Shots = shots.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, out var d) ? new[] { d * Math.PI / 180 } : throw new UsageException("Write the angles as numbers: --shots \"35 50\"")).ToList(); if (a["tries"] == null) o.Tries = 1; }
        o.Self = c.Mod; var mods = Needed(c.Mod); var t = Trial.Run(Shared.Profile, mods, () => Sprites, c.Level, o, a.Json || Out.IsErrorRedirected ? null : new Progress<string>(s => Out.Error.WriteLine("  " + s))); var won = t.Tries.Where(x => x.Won).ToList();
        // Two stars for a normal win, three for a good one.
        int[] stars = null; if (won.Count > 0) { var points = won.Select(x => x.Score).Order().ToList(); int Round(double v) => (int)(Math.Round(v / 1000) * 1000); int gold = Round(points[(int)Math.Floor((points.Count - 1) * .75)] * .97), silver = Round(Math.Min(points[(points.Count - 1) / 4] * .97, gold * .8)); stars = new[] { Math.Max(1000, silver), Math.Max(2000, gold) }; }
        string saved = null; if (a.Has("set-stars")) saved = stars == null ? "The stars were left as they are, because the level was never won." : LevelCommands.SetStars(c, stars);
        bool ok = t.Started && t.Errors.Count == 0;
        if (a.Json)
        {
            string S(LevelObject x) => c.Describe(x);
            Program.Print(new JsonObject
            {
                ["ok"] = ok, ["errors"] = new JsonArray(t.Errors.Concat(t.Warnings).Select(e => (JsonNode)e).ToArray()), ["pieces"] = t.Pieces, ["enemies"] = t.Goals, ["enemiesAfterWaiting"] = t.GoalsAfter, ["movedByMotors"] = t.Driven,
                ["brokenByThemselves"] = new JsonArray(t.Gone.Select(g => (JsonNode)S(g)).ToArray()), ["movedByThemselves"] = new JsonArray(t.Moved.Select(m => (JsonNode)new JsonObject { ["piece"] = S(m.Object), ["x"] = Math.Round(m.X, 3), ["height"] = Math.Round(m.Y, 3), ["turned"] = Math.Round(m.Turn, 1), ["stillMoving"] = !m.Still }).ToArray()),
                ["tries"] = t.Tries.Count, ["won"] = won.Count, ["scores"] = new JsonArray(won.Select(w => (JsonNode)w.Score).ToArray()), ["birdsUsed"] = new JsonArray(won.Select(w => (JsonNode)w.Birds).ToArray()), ["stars"] = stars == null ? null : new JsonArray(stars.Select(s => (JsonNode)s).ToArray()),
                ["bestTry"] = t.Tries.OrderByDescending(x => x.Won).ThenByDescending(x => x.Score).FirstOrDefault() is { } best ? new JsonArray(best.Shots.Select(s => (JsonNode)new JsonObject { ["bird"] = Bird(s.Bird, mods), ["angle"] = Math.Round(s.Angle, 1), ["enemies"] = s.Hit, ["points"] = s.Points }).ToArray()) : null,
                ["photos"] = new JsonArray(t.Photos.Select(p => (JsonNode)p).ToArray()), ["seconds"] = Math.Round(t.Seconds, 1),
            }); return ok ? 0 : 1;
        }
        foreach (var e in t.Errors) Out.WriteLine("Problem: " + e); foreach (var w in t.Warnings) Out.WriteLine("Worth a look: " + w); if (!t.Started) return 1;
        Out.WriteLine($"{c.Level.Name}, tried in the real game ({t.Seconds:0} seconds)"); int quiet = t.Pieces - t.Gone.Count - t.Moved.Count;
        var driven = t.Driven == 0 ? "" : $" ({Count(t.Driven, "piece", "pieces")} moved by motors not counted)";
        if (t.Gone.Count + t.Moved.Count == 0) Out.WriteLine($"All {t.Pieces - t.Driven} loose pieces stay where they are until the first bird{driven}.");
        else
        {
            Out.WriteLine($"Before the first bird, {t.Moved.Count} of {t.Pieces - t.Driven} loose pieces moved and {t.Gone.Count} broke{driven}:"); foreach (var g in t.Gone.Take(10)) Out.WriteLine($"  {c.Describe(g)}: broke"); if (t.Gone.Count > 10) Out.WriteLine($"  and {t.Gone.Count - 10} more broke");
            foreach (var m in t.Moved.OrderByDescending(m => Math.Abs(m.X) + Math.Abs(m.Y) + Math.Abs(m.Turn) / 60).Take(12)) Out.WriteLine($"  {c.Describe(m.Object)}: {How(m)}"); if (t.Moved.Count > 12) Out.WriteLine($"  and {t.Moved.Count - 12} more moved");
        }
        if (t.GoalsAfter < t.Goals) Out.WriteLine($"{Count(t.Goals - t.GoalsAfter, "enemy", "enemies")} of {t.Goals} died before the first bird.");
        if (t.Tries.Count > 0)
        {
            Out.WriteLine($"Won {won.Count} of {Count(t.Tries.Count, "try", "tries")}.{(won.Count == 0 ? $" The closest left {Count(t.Tries.Min(x => x.Left), "enemy", "enemies")}." : $" It took {won.Min(w => w.Birds)}{(won.Min(w => w.Birds) == won.Max(w => w.Birds) ? "" : $" to {won.Max(w => w.Birds)}")} of {Count(c.Level.Birds.Count, "bird", "birds")} and gave {won.Min(w => w.Score):#,0} to {won.Max(w => w.Score):#,0} points.")}{(won.Count == t.Tries.Count && won.Count > 4 ? " That may be too easy." : won.Count == 0 && t.Tries.Count > 8 ? " That may be too hard." : "")}");
            if (t.Tries.OrderByDescending(x => x.Won).ThenByDescending(x => x.Score).First() is var best) { Out.WriteLine("Best try:"); foreach (var s in best.Shots) Out.WriteLine($"  {Bird(s.Bird, mods)} at {s.Angle:0} degrees: {(s.Hit == 0 ? "no enemy" : Count(s.Hit, "enemy", "enemies"))}, {s.Points:#,0} points"); }
        }
        if (saved != null) Out.WriteLine(saved); else if (stars != null) Out.WriteLine($"Fitting stars: {stars[0]} {stars[1]} (now {c.Level.Stars[0]} {c.Level.Stars[1]}). --set-stars uses them."); if (t.Photos.Count > 0) Out.WriteLine($"Photos: {string.Join(", ", t.Photos.Select(Path.GetFileName))} in {o.Photos}"); return ok ? 0 : 1;
    }
    static string Bird(string def, List<Mod> mods)
    {
        if (Catalog.Characters.FirstOrDefault(c => c.Def == def) is { } known) return known.Name;
        foreach (var m in mods) foreach (var f in m.Items("birds")) if (def == Builder.DefOf("birds", m, f)) return Shared.Title(f);
        return Catalog.Pretty(def);
    }
    static string How(Moved m)
    {
        var l = new List<string>(); if (m.Y < -.05) l.Add($"fell {N(-m.Y)}"); else if (m.Y > .05) l.Add($"rose {N(m.Y)}"); if (Math.Abs(m.X) > .05) l.Add($"went {N(Math.Abs(m.X))} to the {(m.X < 0 ? "left" : "right")}"); if (Math.Abs(m.Turn) > 5) l.Add($"turned {Math.Abs(m.Turn):0} degrees"); if (l.Count == 0) l.Add("moved a little"); return string.Join(", ", l) + (m.Still ? "" : ", still moving");
    }
    /// <summary>The mod a level belongs to, and what that one needs.</summary>
    static List<Mod> Needed(Mod m) { var l = new List<Mod>(); void Add(Mod x) { if (x == null || l.Contains(x)) return; foreach (var r in x.Requires) Add(Mods.FirstOrDefault(y => y.Id == r)); l.Add(x); } Add(m); return l; }

    // ---- the game the player sees -----------------------------------------------------------------

    static System.Diagnostics.Process Open => GameCopy.Main.Running() ?? throw new ModException("The modded game isn't open. Start it with: cbm play");
    static Builder For(Level test = null) => new(Shared.Profile, Mods.Where(m => Shared.Profile.Enabled.Contains(m.Id)).OrderBy(m => Shared.Profile.Order.IndexOf(m.Id)).ToList(), () => Sprites) { Test = test };
    static BuildResult Make(string level, Level test = null) { _ = GameDir; return For(test).Build(level); }
    static int Build(Args a) { a.Done(); var r = Make(null); if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["summary"] = r.Summary, ["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode)w).ToArray()) }); else { foreach (var w in r.Warnings) Out.WriteLine("Worth a look: " + w); Out.WriteLine($"{r.Summary}. Ready to play."); } return 0; }
    static int Play(Args a)
    {
        var name = a.Maybe(); a.Done(); string id = null;
        if (name != null) { int at = name.IndexOfAny(new[] { '/', '\\' }); if (at < 0) throw new UsageException("Write the level as <mod>/<level>."); var m = Mod(name[..at]); var f = Item(m, "levels", name[(at + 1)..], "level"); id = $"{m.Id}_{ModStore.Slug(Path.GetFileNameWithoutExtension(f))}"; if (!Shared.Profile.Enabled.Contains(m.Id)) { Shared.Profile.Enabled.Add(m.Id); Shared.Profile.Save(); if (!a.Json) Out.WriteLine($"Switched {m.Name} on."); } }
        if (id != null && GameCopy.Main.Running() != null)
        {
            // Only levels changed since it was started, so the open game can go on.
            var notes = new List<string>(); List<JsonObject> changed; try { changed = For().Relevel(notes); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { changed = null; }
            if (changed != null)
            {
                foreach (var l in changed) Mail.Send(GameCopy.Main, $"CBM.updateLevel({Lua.From(l)})"); Ask($"CBM.playLevel({Lua.Str(id)})");
                if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["updated"] = changed.Count, ["warnings"] = new JsonArray(notes.Select(w => (JsonNode)w).ToArray()) }); else { foreach (var w in notes) Out.WriteLine("Worth a look: " + w); Out.WriteLine($"The open game shows {name} now."); } return 0;
            }
        }
        if (GameCopy.Main.Running() is { } old) LiveLink.Stop(old); var r = Make(id); var p = Builder.Launch(); if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["process"] = p.Id, ["summary"] = r.Summary, ["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode)w).ToArray()) }); else { foreach (var w in r.Warnings) Out.WriteLine("Worth a look: " + w); Out.WriteLine($"{r.Summary}. The game is starting{(name == null ? "" : $" in {name}")}."); } return 0;
    }
    /// <summary>Opens the game in a small level made for one bird, enemy, block or scenery.</summary>
    public static int Watch(Args a, Mod m, Level level)
    {
        if (!Shared.Profile.Enabled.Contains(m.Id)) { Shared.Profile.Enabled.Add(m.Id); Shared.Profile.Save(); } if (GameCopy.Main.Running() is { } old) LiveLink.Stop(old); var r = Make("cbm_test", level); var p = Builder.Launch();
        if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["process"] = p.Id, ["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode)w).ToArray()) }); else { foreach (var w in r.Warnings) Out.WriteLine("Worth a look: " + w); Out.WriteLine("The game is starting."); } return 0;
    }
    public static int TryIt(Args a, Mod m, Level level, string name, string kind)
    {
        var o = new TrialOptions { Tries = (int)Math.Clamp(a.Number("tries", 2), 1, 50), Games = 1, Seconds = 3, Photos = a["photos"] is { } dir ? Path.GetFullPath(dir) : null, Shots = Angles(a["shots"]), Self = m }; var t = Trial.Run(Shared.Profile, Needed(m), () => Sprites, level, o); bool ok = t.Started && t.Errors.Count == 0; var first = t.Tries.FirstOrDefault();
        if (a.Json) { Program.Print(new JsonObject { ["ok"] = ok, ["errors"] = new JsonArray(t.Errors.Concat(t.Warnings).Select(e => (JsonNode)e).ToArray()), ["enemies"] = t.Goals, ["enemiesAfterWaiting"] = t.GoalsAfter, ["tries"] = new JsonArray(t.Tries.Select(x => (JsonNode)new JsonObject { ["won"] = x.Won, ["points"] = x.Score, ["shots"] = new JsonArray(x.Shots.Select(s => (JsonNode)new JsonObject { ["angle"] = Math.Round(s.Angle, 1), ["powerAfter"] = s.Power > 0 ? Math.Round(s.Power.Value, 2) : null, ["enemies"] = s.Hit, ["points"] = s.Points }).ToArray()) }).ToArray()), ["photos"] = new JsonArray(t.Photos.Select(p => (JsonNode)p).ToArray()) }); return ok ? 0 : 1; }
        foreach (var e in t.Errors) Out.WriteLine("Problem: " + e); foreach (var w in t.Warnings) Out.WriteLine("Worth a look: " + w); if (!t.Started) return 1; Out.WriteLine($"{name}, tried in the real game ({t.Seconds:0} seconds){(ok ? "" : ", with problems")}"); if (t.GoalsAfter != t.Goals) Out.WriteLine($"Before the first bird, {Count(t.Goals, "enemy", "enemies")} became {t.GoalsAfter}.");
        foreach (var x in t.Tries) { Out.WriteLine($"Try {t.Tries.IndexOf(x) + 1}, {(x.Won ? "won" : $"{Count(x.Left, "enemy", "enemies")} left")}, {x.Score:#,0} points:"); foreach (var s in x.Shots) Out.WriteLine($"  at {s.Angle:0} degrees{(s.Power > 0 ? $", power after {s.Power:0.0} s" : "")}: {(s.Hit == 0 ? "no enemy" : Count(s.Hit, "enemy", "enemies"))}, {s.Points:#,0} points"); }
        if (t.Photos.Count > 0) Out.WriteLine($"Photos: {string.Join(", ", t.Photos.Select(Path.GetFileName))} in {Path.GetDirectoryName(t.Photos[0])}"); return ok ? 0 : 1;
    }
    static List<double[]> Angles(string shots) => shots?.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, out var d) ? new[] { d * Math.PI / 180 } : throw new UsageException("Write the angles as numbers: --shots \"35 50\"")).ToList();
    static int Stop(Args a) { a.Done(); if (GameCopy.Main.Running() is { } p) { LiveLink.Stop(p); Out.WriteLine("The modded game is closed."); } else Out.WriteLine("The modded game wasn't open."); return 0; }
    /// <summary>Sends Lua to the open game and waits for what it says.</summary>
    static (string Answer, List<string> Lines) Ask(string lua)
    {
        var p = Open; int seen = Mail.Count(GameCopy.Main); var marker = "cbm-" + Guid.NewGuid().ToString("N")[..8]; Mail.Send(GameCopy.Main, lua); Mail.Send(GameCopy.Main, $"CBM.log({Lua.Str(marker)})"); var lines = new List<string>(); var until = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < until && !p.HasExited) { p.Refresh(); Mail.Wake(p.MainWindowHandle); Thread.Sleep(120); while (Mail.Read(GameCopy.Main, seen + 1) is { } more) { seen++; lines.AddRange(more); } int end = lines.IndexOf(marker); if (end >= 0) { lines.RemoveRange(end, lines.Count - end); return (lines.LastOrDefault(l => l.StartsWith("= "))?[2..], lines); } }
        throw new ModException(p.HasExited ? "The game closed." : "The game doesn't answer. It may show a message or still be loading.");
    }
    static int RunLua(Args a)
    {
        var code = string.Join(" ", a.Rest()); if (code == "-") code = Out.In.ReadToEnd(); if (code.Trim().Length == 0) throw new UsageException("Something is missing: the code."); if (LuaCheck.Problem(code) is { } bad) throw new ModException($"Line {bad.Line}: {bad.Text}");
        var (answer, lines) = Ask(code); var error = lines.FirstOrDefault(l => l.StartsWith("ERROR ")); if (a.Json) Program.Print(new JsonObject { ["ok"] = error == null, ["answer"] = answer, ["error"] = error?[6..], ["log"] = new JsonArray(lines.Where(l => !l.StartsWith("= ")).Select(l => (JsonNode)l).ToArray()) }); else foreach (var l in lines) Out.WriteLine(l.StartsWith("= ") ? l[2..] : l); return error == null ? 0 : 1;
    }
    static int Log(Args a) { a.Done(); var l = new List<string>(); for (int n = 1; Mail.Read(GameCopy.Main, n) is { } more; n++) l.AddRange(more); if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["log"] = new JsonArray(l.Select(x => (JsonNode)x).ToArray()) }); else foreach (var x in l) Out.WriteLine(x); return 0; }
    static int Photo(Args a)
    {
        var file = a.Next("the picture file"); a.Done(); if (Path.GetExtension(file).ToLowerInvariant() != ".png") throw new UsageException("The photo must be a .png file."); var p = Open; p.Refresh(); var s = HiddenGame.Photo(p.MainWindowHandle) ?? throw new ModException("The game has no window yet."); Imaging.SavePng(s, file); if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["file"] = Path.GetFullPath(file) }); else Out.WriteLine(Path.GetFullPath(file)); return 0;
    }

    // ---- tools ------------------------------------------------------------------------------------

    static string Value(JsonNode n) => n is JsonValue v ? v.TryGetValue(out bool b) ? b ? "on" : "off" : v.TryGetValue(out string s) ? s : N(n.Number()) : "";
    static string Range(Feature f) => f.IsToggle ? "on or off" : f.Choices == null ? $"{N(f.Min)} to {N(f.Max)}" : string.Join(", ", f.Choices.Take(6)) + (f.Choices.Length > 6 ? $" and {f.Choices.Length - 6} more" : "");
    static int Tools(Args a)
    {
        var word = string.Join(" ", a.Rest()); var all = Features.All.Where(f => word == "" || $"{f.Id} {f.Name} {f.About} {f.Group}".Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
        if (a.Json) { Program.Print(new JsonObject { ["ok"] = true, ["tools"] = new JsonArray(all.Select(f => (JsonNode)new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["about"] = f.About, ["group"] = f.Group, ["values"] = Range(f), ["now"] = Shared.Profile.Features.TryGetValue(f.Id, out var v) ? v.DeepClone() : null }).ToArray()), ["actions"] = new JsonArray(Features.Actions.Select(x => (JsonNode)new JsonObject { ["id"] = x.Id, ["name"] = x.Name }).ToArray()) }); return 0; }
        foreach (var g in all.GroupBy(f => f.Group)) { Out.WriteLine(g.Key); foreach (var f in g) Out.WriteLine($"  {f.Id,-22} {(Shared.Profile.Features.TryGetValue(f.Id, out var v) ? $"[{Value(v)}] " : "")}{f.Name}{(string.IsNullOrEmpty(f.About) ? "" : ": " + f.About.TrimEnd('.'))} ({Range(f)})"); Out.WriteLine(); }
        if (word == "") { Out.WriteLine("Quick actions for cbm do"); foreach (var x in Features.Actions) Out.WriteLine($"  {x.Id,-22} {x.Name}"); } return 0;
    }
    static int Set(Args a)
    {
        var id = a.Next("the tool"); var text = a.Next("the value"); a.Done(); var f = Features.All.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || f.Name.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw new ModException($"There is no tool called {id}. \"cbm tools {id[..Math.Min(4, id.Length)]}\" may find it.");
        object v; bool Is(string x) => x != null && x.Equals(text, StringComparison.OrdinalIgnoreCase); var usual = Features.DefaultValue(f);
        if (Is("normal")) v = f.IsToggle ? false : f.Choices != null ? usual.GetValue<string>() : usual.Number();
        else if (f.IsToggle) v = text.ToLowerInvariant() switch { "on" or "yes" or "true" or "1" => true, "off" or "no" or "false" or "0" => false, _ => throw new UsageException($"{f.Name} can be on or off.") };
        else if (f.Choices == null) v = double.TryParse(text, out var d) && d >= f.Min && d <= f.Max ? d : throw new UsageException($"{f.Name} goes from {N(f.Min)} to {N(f.Max)}.");
        else v = f.Choices.FirstOrDefault(c => Is(c) || Is(f.LabelFor(c))) ?? throw new UsageException($"{f.Name} can be {string.Join(", ", f.Choices)}.");
        if (JsonNode.DeepEquals(JsonSerializer.SerializeToNode(v), usual)) Shared.Profile.Features.Remove(f.Id); else Shared.Profile.Features[f.Id] = JsonSerializer.SerializeToNode(v); Shared.Profile.Save(); bool live = GameCopy.Main.Running() != null; if (live) Mail.Send(GameCopy.Main, LiveLink.FeatureCode(f.Id, v));
        if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["tool"] = f.Id, ["value"] = JsonSerializer.SerializeToNode(v), ["live"] = live }); else Out.WriteLine($"{f.Name} is now {(v is bool b ? b ? "on" : "off" : v is double x ? N(x) : v)}{(live ? ", also in the open game" : "")}."); return 0;
    }
    static int Do(Args a)
    {
        var id = string.Join(" ", a.Rest()); var x = Features.Actions.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(id, StringComparison.OrdinalIgnoreCase)); if (x == null) throw new UsageException($"The quick actions are {string.Join(", ", Features.Actions.Select(x => x.Id))}."); var (_, lines) = Ask($"CBM.trigger({Lua.Str(x.Id)})"); foreach (var l in lines) Out.WriteLine(l); if (lines.Count == 0) Out.WriteLine($"Done: {x.Name}"); return lines.Any(l => l.StartsWith("ERROR")) ? 1 : 0;
    }
    static int Where(Args a)
    {
        var said = string.Join(" ", a.Rest()).Trim('"'); var g = Game.Now; var p = Shared.Profile;
        if (said != "")
        {
            // The name of a game, or a folder. The folder may belong to another game than the current one.
            string dir = null; if (!Path.Exists(said) && Game.Find(said) is { } named) g = named; else (g, dir) = GameFinder.Which(said);
            if (g != Game.Now) p = CrazyBirdMod.Core.Profile.Load(g, out _); dir ??= GameFinder.IsGame(p.GamePath, g) ? p.GamePath : GameFinder.Find(g); if (dir != p.GamePath && dir != null) { p.GamePath = dir; p.Save(); } g.Remember();
        }
        bool there = GameFinder.IsGame(p.GamePath, g);
        if (a.Json) Program.Print(new JsonObject { ["ok"] = there, ["id"] = g.Id, ["name"] = g.Name, ["game"] = there ? p.GamePath : null, ["mods"] = CrazyBirdMod.Core.Profile.ModsDir, ["games"] = new JsonArray(Game.All.Select(x => (JsonNode)x.Id).ToArray()) });
        else { Out.WriteLine($"Game: {g.Name} ({g.Id}){(g != Game.Now ? ", from the next command on" : "")}\nFolder: {(there ? p.GamePath : "not found. Tell me where it is: cbm game \"C:\\folder of the game\"")}\nMods: {CrazyBirdMod.Core.Profile.ModsDir}"); foreach (var x in Game.All) if (x != g) Out.WriteLine($"Also there: {x.Name}, cbm game {x.Id}"); }
        return there ? 0 : 1;
    }

    /// <summary>Splits a line the way a command prompt does. Quotes hold words together, also in the middle: base="Luke pilot".</summary>
    static List<string> Words(string line)
    {
        var words = new List<string>(); var w = new System.Text.StringBuilder(); bool quoted = false, any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i]; if (c == '\\' && i + 1 < line.Length && line[i + 1] == '"') { w.Append('"'); any = true; i++; }
            else if (c == '"') { quoted = !quoted; any = true; } else if (char.IsWhiteSpace(c) && !quoted) { if (any) words.Add(w.ToString()); w.Clear(); any = false; } else { w.Append(c); any = true; }
        }
        if (any) words.Add(w.ToString()); return words;
    }
    static int Batch(Args a)
    {
        var text = ReadText(a.Next("the file")); a.Done(); int failed = 0, n = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            n++; var line = raw.Trim(); if (line.Length == 0 || line[0] == '#') continue; var words = Words(line); if (words[0] is "cbm" or "cbm.exe") words.RemoveAt(0); if (words.Count == 0) continue; if (words[0] == "batch") throw new ModException($"Line {n}: a batch can't start another one.");
            if (!a.Json) Out.WriteLine("> " + line); Reload(); if (Program.Run(words) != 0) { failed++; if (!a.Has("keep-going")) { Out.Error.WriteLine($"Stopped at line {n}."); return 1; } }
        }
        return failed == 0 ? 0 : 1;
    }
}
