using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;

namespace CrazyBirdMod.Core;

/// <summary>A mistake in the text of a level.</summary>
public sealed record TextProblem(int Line, string Text) { public override string ToString() => Line > 0 ? $"line {Line}: {Text}" : Text; }

/// <summary>
/// Reads levels that are written as text. Every line puts something down, and whatever has no height falls onto the things below it.
/// Heights count upwards from the floor, x to the right from the slingshot. The guide in "cbm guide level" explains the language.
/// </summary>
public sealed class LevelText
{
    sealed class Mistake(string text) : Exception(text);
    sealed class Vars(Vars up = null)
    {
        readonly Dictionary<string, double> own = new(StringComparer.OrdinalIgnoreCase);
        public bool Get(string n, out double v) => own.TryGetValue(n, out v) || up != null && up.Get(n, out v);
        /// <summary>Changes the variable where it was made, so a loop can count something outside of it.</summary>
        public void Set(string n, double v) { for (var s = this; s != null; s = s.Parent) if (s.own.ContainsKey(n)) { s.own[n] = v; return; } own[n] = v; }
        public void Make(string n, double v) => own[n] = v;
        Vars Parent => up;
        public IEnumerable<string> Names => up == null ? own.Keys : own.Keys.Concat(up.Names);
    }

    // ---- lines and blocks -------------------------------------------------------------------------

    record Node(int Line, List<string> Words);
    sealed record Loop(int Line, List<string> Words, List<Node> Body) : Node(Line, Words);
    sealed record Choice(int Line, List<string> Words, List<Node> Then, List<Node> Else) : Node(Line, Words);
    sealed record Drawing(int Line, List<string> Words, List<string> Rows) : Node(Line, Words);
    sealed record Building(string Name, List<string> Inputs, List<Node> Body, int Line);

    /// <summary>One set of pieces that are put together: the level, or a building on its way into it.</summary>
    sealed class Site
    {
        public readonly Level L; public readonly bool Inner; public readonly Dictionary<string, List<LevelObject>> Named = new(StringComparer.OrdinalIgnoreCase); public readonly List<Solid> Solids = new(); public List<LevelObject> Last;
        public Site(Level l, bool inner) { L = l; Inner = inner; }
    }
    readonly record struct Solid(LevelObject O, Point[] P, Rect B);

    readonly Finder find; readonly Painter painter; readonly List<TextProblem> problems = new(); readonly Dictionary<string, Building> buildings = new(); readonly Dictionary<char, List<string>> keys = new();
    readonly Level level = new() { Birds = new(), Stars = null }; readonly StringBuilder script = new(); Random random = new(1); Scene scene; int line, depth, made;
    const int MaxPieces = 3000;

    LevelText(Finder find, Painter painter) { this.find = find; this.painter = painter; }
    public static LevelText Read(string text, Finder find, Painter painter) { var t = new LevelText(find, painter); t.Run(text); return t; }
    public Level Level => level;
    public IReadOnlyList<TextProblem> Problems => problems;
    /// <summary>The line that put an object into the level, or 0.</summary>
    public int LineOf(LevelObject o) => lines.GetValueOrDefault(o); readonly Dictionary<LevelObject, int> lines = new(); void Mark(Site s, IEnumerable<LevelObject> l) { if (!s.Inner) foreach (var o in l) lines[o] = line; }
    void Problem(int at, string s) { if (problems.Count < 40) problems.Add(new(at, s)); }

    string whole = ""; bool Later(string name) => Regex.IsMatch(whole, $@"\bas\s+""?{Regex.Escape(name.Split('.')[0])}\b", RegexOptions.IgnoreCase);

    void Run(string text)
    {
        whole = text;
        var lines = text.Replace("\r", "").Split('\n'); int at = 0; var body = Block(lines, ref at, null, 0);
        // Everything else depends on these, so they count wherever they are written.
        foreach (var n in body) if (Header(n)) continue;
        var site = new Site(level, false); level.Birds.Clear(); var vars = new Vars();
        foreach (var n in body) if (Header(n)) Guard(n, () => Head(n)); if (level.Birds.Count == 0) level.Birds.AddRange(level.Side == "dark" ? new[] { "DarthMaul", "DarthVader", "BobaFett" } : Game.Now.Birds);
        scene = painter.GetScene(level.Theme); Do(body.Where(n => !Header(n)).ToList(), site, vars);
        level.Stars ??= Architect.Scores(level); if (script.Length > 0)
        {
            // The script asks for things by the names they have in the text.
            level.Script = script.ToString(); level.Groups = new JsonObject(); foreach (var (n, l) in site.Named) if (level.Script.Contains(n, StringComparison.OrdinalIgnoreCase)) level.Groups[n] = new JsonArray(l.Select(o => (JsonNode)Stamp.NameOf(level, o)).ToArray());
        }
        if (level.Name == "New level" && problems.Count == 0 && !body.Any(n => Header(n) && n.Words[0].StartsWith("name", StringComparison.OrdinalIgnoreCase))) Problem(0, "The level has no name. Start with a line such as \"name: Droid fortress\".");
    }
    void Guard(Node n, Action a)
    {
        line = n.Line; try { a(); }
        catch (Mistake e) { Problem(n.Line, e.Message); }
        catch (Exception e) when (e is FormatException or InvalidOperationException or JsonException or OverflowException) { Problem(n.Line, e.Message); }
    }

    static readonly Regex HeaderLine = new(@"^\s*(name|side|scenery|theme|music|birds|gravity|floor|water|stars|sling|source|world)\s*:\s*(.*)$", RegexOptions.IgnoreCase);
    // The colon may be missing where nothing else can be meant.
    static readonly Regex LooseLine = new(@"^\s*(name|side|scenery|theme|music|birds|stars|sling|source|world)\s+(?![=+\-]|at\b)(\S.*)$|^\s*(gravity)\s+(-?[\d.]+)\s*$|^\s*(floor)\s+(yes|no|on|off|true|false)\s*$", RegexOptions.IgnoreCase);
    static bool Header(Node n) => n.Words.Count == 2 && n.Words[0].EndsWith(':');

    /// <summary>Cuts a line into words. Brackets and quotes keep things together.</summary>
    static List<string> Words(string s)
    {
        var l = new List<string>(); var b = new StringBuilder(); int deep = 0; char quote = '\0';
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0') { b.Append(c); if (c == '\\' && i + 1 < s.Length) b.Append(s[++i]); else if (c == quote) quote = '\0'; continue; }
            if (c == '#' && deep == 0 && (i == 0 || char.IsWhiteSpace(s[i - 1]))) break;
            if (c == '"') quote = c; else if (c is '(' or '{' or '[') deep++; else if (c is ')' or '}' or ']') deep--;
            if (char.IsWhiteSpace(c) && deep <= 0) { if (b.Length > 0) { l.Add(b.ToString()); b.Clear(); } } else b.Append(c);
        }
        if (b.Length > 0) l.Add(b.ToString()); return l;
    }
    /// <summary>Puts sums and lists back together that are written with spaces, such as "8 + i * 2" or "4, 5, 6". "5 -1" stays two numbers.</summary>
    static List<string> Joined(List<string> w)
    {
        if (w.Count < 3 || w[0].Equals("key", StringComparison.OrdinalIgnoreCase)) return w;
        static bool Plain(string x) => x[0] is not ('"' or '{') && !x.EndsWith('='); static bool Open(string x) => Plain(x) && x[^1] is '+' or '-' or '*' or '/' or '%' or ','; static bool Goes(string x) => Plain(x) && (x[0] is '+' or '*' or '/' or '%' or ',' || x == "-");
        var l = new List<string> { w[0] };
        for (int i = 1; i < w.Count; i++) if (l.Count > 1 && (Goes(w[i]) || Open(l[^1]))) l[^1] += w[i]; else l.Add(w[i]);
        return l;
    }
    static string Bare(string w) => w.Length > 1 && w[0] == '"' && w[^1] == '"' ? w[1..^1] : w;

    List<Node> Block(string[] lines, ref int at, string what, int from)
    {
        var body = new List<Node>();
        while (at < lines.Length)
        {
            int no = ++at; var s = lines[at - 1]; while (s.EndsWith('\\') && at < lines.Length) s = s[..^1] + " " + lines[at++].Trim();
            if (what == null && LooseLine.Match(s) is { Success: true } loose) { int g = loose.Groups[1].Success ? 1 : loose.Groups[3].Success ? 3 : 5; s = $"{loose.Groups[g].Value}: {loose.Groups[g + 1].Value}"; }
            if (HeaderLine.Match(s) is { Success: true } h && what == null) { body.Add(new(no, new() { h.Groups[1].Value.ToLowerInvariant() + ":", h.Groups[2].Value.Trim() })); continue; }
            var w = Joined(Words(s)); if (w.Count == 0) continue; var first = w[0].ToLowerInvariant();
            switch (first)
            {
                case "end" when what != null: return body;
                case "else" when what == "if": at--; return body;
                case "end": case "else": Problem(no, $"There is nothing to {(first == "end" ? "end" : "choose between")} here. This \"{first}\" is one too many."); continue;
                case "repeat": case "for": body.Add(new Loop(no, w, Block(lines, ref at, first, no))); continue;
                case "if":
                {
                    var then = Block(lines, ref at, "if", no); var other = new List<Node>();
                    if (at < lines.Length && Words(lines[at]) is [var e, ..] rest && e.Equals("else", StringComparison.OrdinalIgnoreCase))
                    {
                        // "else if" is a new question inside the else, and both close with the same "end".
                        if (rest.Count > 1 && rest[1].Equals("if", StringComparison.OrdinalIgnoreCase)) { lines = (string[])lines.Clone(); lines[at] = string.Join(' ', rest.Skip(1)); int start = at; other = Chain(lines, ref at); }
                        else { at++; other = Block(lines, ref at, "else", no); }
                    }
                    body.Add(new Choice(no, w, then, other)); continue;
                }
                case "define":
                    if (w.Count < 2) { Problem(no, "Give the building a name: define gate"); Block(lines, ref at, first, no); continue; }
                    { var inside = Block(lines, ref at, first, no); var name = Bare(w[1]); if (what != null) Problem(no, "Buildings can only be defined on their own, not inside something else."); buildings[Key(name)] = new(name, w.Skip(2).ToList(), inside, no); } continue;
                case "map":
                {
                    var rows = new List<string>(); while (at < lines.Length && !lines[at].Trim().Equals("end", StringComparison.OrdinalIgnoreCase)) rows.Add(lines[at++].TrimEnd()); if (at >= lines.Length) Problem(no, "This map has no \"end\"."); at++;
                    body.Add(new Drawing(no, w, rows)); continue;
                }
                case "script":
                    while (at < lines.Length && !Regex.IsMatch(lines[at], @"^\s*end\s+script\s*$", RegexOptions.IgnoreCase)) script.Append(lines[at++]).Append('\n'); if (at >= lines.Length) Problem(no, "The script needs a last line that says \"end script\"."); at++; continue;
            }
            body.Add(new(no, w));
        }
        if (what != null) Problem(from, $"This \"{what}\" has no \"end\"."); return body;
    }
    List<Node> Chain(string[] lines, ref int at)
    {
        int no = at + 1; var w = Words(lines[at++]); var then = Block(lines, ref at, "if", no); var other = new List<Node>();
        if (at < lines.Length && Words(lines[at]) is [var e, ..] rest && e.Equals("else", StringComparison.OrdinalIgnoreCase))
        {
            if (rest.Count > 1 && rest[1].Equals("if", StringComparison.OrdinalIgnoreCase)) { lines[at] = string.Join(' ', rest.Skip(1)); other = Chain(lines, ref at); } else { at++; other = Block(lines, ref at, "else", no); }
        }
        return new() { new Choice(no, w, then, other) };
    }

    // ---- the first lines --------------------------------------------------------------------------

    void Head(Node n)
    {
        string k = n.Words[0].TrimEnd(':'), v = n.Words[1]; if (k is not ("source" or "world" or "name")) v = Regex.Replace(v, @"(^|\s)#.*$", "").Trim(); if (k == "name") v = Regex.Replace(v, @"\s#.*$", "").Trim(); v = k == "world" ? v : Bare(v);
        if (v == "") throw new Mistake($"There is nothing after \"{k}:\"."); bool YesNo() => v.ToLowerInvariant() switch { "yes" or "on" or "true" => true, "no" or "off" or "none" or "false" => false, _ => throw new Mistake($"\"{k}\" is yes or no.") };
        switch (k)
        {
            case "name": level.Name = v; break;
            case "side" when !Game.Now.Sides: break; // here it is always birds against pigs
            case "side": level.Side = v.ToLowerInvariant() switch { "light" or "birds" or "bird side" => "light", "dark" or "pigs" or "pork side" or "pig side" => "dark", _ => throw new Mistake("The side is light (birds against pigs) or dark (pigs against birds).") }; break;
            case "scenery": case "theme": level.Theme = find.Scenery(v) ?? throw new Mistake($"There is no scenery called {v}.{find.Like("scenery", v)}"); break;
            case "music": level.Music = v.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : find.Music(v) ?? throw new Mistake($"There is no music called {v}.{find.Like("music", v)}"); break;
            case "gravity": level.Gravity = Math.Clamp(Value(v, new Vars()), -5, 10) * Game.Now.Gravity; break;
            case "water" when !Game.Now.Sides: if (v.ToLowerInvariant() is "no" or "none") level.Water = null; else { double high = Value(v, new Vars()); if (high is < 0 or > 50) throw new Mistake("The water is how high it stands above the ground, such as 2.4."); level.Water = high; } break;
            case "floor": level.Ground = YesNo(); break;
            case "stars": if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) break; { var s = Regex.Matches(v.Replace(",", " "), @"\d+").Select(m => int.Parse(m.Value)).ToArray(); if (s.Length != 2 || s[0] > s[1]) throw new Mistake("Write the scores for two and three stars, such as 40000 65000, or auto."); level.Stars = s; } break;
            case "sling": { var w = Words(v); if (w.Count is 0 or > 2) throw new Mistake("Write where the slingshot stands: x, and the height if it isn't 0."); level.SlingX = Value(w[0], new Vars()); level.SlingY = w.Count > 1 ? -Value(w[1], new Vars()) : 0; } break;
            case "source": level.Source = v; break;
            case "world": level.World = JsonNode.Parse(v) as JsonObject ?? throw new Mistake("This must be a { } object."); break;
            case "birds":
                foreach (var one in v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var m = Regex.Match(one, @"^(?:(\d+)\s*x?\s+)?(.*?)(?:\s+[x*]\s*(\d+))?$", RegexOptions.IgnoreCase); var name = m.Groups[2].Value; int count = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 1;
                    if (find.Bird(one) is { } whole) { name = one; count = 1; _ = whole; } var id = find.Bird(name) ?? throw new Mistake($"There is no bird called {name}.{find.Like("bird", name)}"); for (int i = 0; i < Math.Clamp(count, 1, 30); i++) level.Birds.Add(id);
                }
                break;
        }
    }

    // ---- sums -------------------------------------------------------------------------------------

    double Value(string s, Vars v, Site site = null) => new Sum(this, s, v, site).All();
    bool IsValue(string s, Vars v, Site site) { try { Value(s, v, site); return true; } catch (Mistake) { return false; } }
    /// <summary>Works out numbers such as 4+i*0.4 or (top(castle) + 1).</summary>
    sealed class Sum(LevelText t, string s, Vars v, Site site)
    {
        int at;
        public double All() { double r = Or(); Skip(); if (at < s.Length) throw new Mistake($"\"{s}\" isn't a number."); return r; }
        void Skip() { while (at < s.Length && char.IsWhiteSpace(s[at])) at++; }
        bool Take(string what)
        {
            Skip(); if (string.CompareOrdinal(s, at, what, 0, what.Length) != 0) return false;
            if (char.IsLetter(what[0]) && at + what.Length < s.Length && (char.IsLetterOrDigit(s[at + what.Length]) || s[at + what.Length] == '_')) return false; at += what.Length; return true;
        }
        static double B(bool b) => b ? 1 : 0;
        double Or() { double a = And(); while (Take("or")) { double b = And(); a = B(a != 0 || b != 0); } return a; }
        double And() { double a = Compare(); while (Take("and")) { double b = Compare(); a = B(a != 0 && b != 0); } return a; }
        double Compare()
        {
            double a = Add(); const double e = 1e-9;
            if (Take("<=")) return B(a <= Add() + e); if (Take(">=")) return B(a >= Add() - e); if (Take("!=") || Take("<>")) return B(Math.Abs(a - Add()) > e); if (Take("==") || Take("=")) return B(Math.Abs(a - Add()) <= e); if (Take("<")) return B(a < Add() - e); if (Take(">")) return B(a > Add() + e); return a;
        }
        double Add() { double a = Times(); while (true) if (Take("+")) a += Times(); else if (Take("-")) a -= Times(); else return a; }
        double Times()
        {
            double a = Sign(); while (true) if (Take("*")) a *= Sign(); else if (Take("/")) { double b = Sign(); if (b == 0) throw new Mistake($"\"{s}\" divides by zero."); a /= b; } else if (Take("%")) { double b = Sign(); if (b == 0) throw new Mistake($"\"{s}\" divides by zero."); a -= b * Math.Floor(a / b); } else return a;
        }
        double Sign() => Take("-") ? -Sign() : Take("not") ? B(Sign() == 0) : Take("+") ? Sign() : Atom();
        double Atom()
        {
            Skip(); if (Take("(")) { double r = Or(); if (!Take(")")) throw new Mistake($"\"{s}\" has a bracket that isn't closed."); return r; }
            int from = at; while (at < s.Length && (char.IsAsciiDigit(s[at]) || s[at] == '.')) at++;
            if (at > from) return double.TryParse(s.AsSpan(from, at - from), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new Mistake($"\"{s}\" isn't a number.");
            while (at < s.Length && (char.IsLetterOrDigit(s[at]) || s[at] == '_')) at++; if (at == from) throw new Mistake($"\"{s}\" isn't a number."); var n = s[from..at];
            if (Take("("))
            {
                var name = n.ToLowerInvariant();
                if (name is "left" or "right" or "top" or "bottom" or "middle" or "x") { int close = s.IndexOf(')', at); if (close < 0) throw new Mistake($"\"{s}\" has a bracket that isn't closed."); var who = Bare(s[at..close].Trim()); at = close + 1; return t.Side(site, name, who); }
                var a = new List<double>(); if (!Take(")")) { do a.Add(Or()); while (Take(",")); if (!Take(")")) throw new Mistake($"\"{s}\" has a bracket that isn't closed."); }
                double A(int i) => i < a.Count ? a[i] : throw new Mistake($"{n}( ) needs {(i == 0 ? "a number" : "two numbers")}.");
                const double r = Math.PI / 180;
                return name switch
                {
                    "sin" => Math.Sin(A(0) * r), "cos" => Math.Cos(A(0) * r), "abs" => Math.Abs(A(0)), "sqrt" => Math.Sqrt(Math.Max(0, A(0))), "floor" => Math.Floor(A(0) + 1e-9), "ceil" => Math.Ceiling(A(0) - 1e-9), "round" => Math.Round(A(0)), "min" => a.Count == 0 ? A(0) : a.Min(), "max" => a.Count == 0 ? A(0) : a.Max(),
                    "random" => A(0) + t.random.NextDouble() * (A(1) - A(0)), "chance" => B(t.random.NextDouble() * 100 < A(0)), "angle" => Math.Atan2(A(1), A(0)) / r, _ => throw new Mistake($"There is no {n}( ). There are sin, cos, abs, sqrt, min, max, floor, ceil, round, random, chance, angle, left, right, top, bottom, middle."),
                };
            }
            if (v.Get(n, out var x)) return x; if (n.Equals("pi", StringComparison.OrdinalIgnoreCase)) return Math.PI; throw new Mistake($"I don't know what {n} is.");
        }
    }
    /// <summary>Where something that was already put down ends.</summary>
    double Side(Site site, string side, string who)
    {
        var l = Get(site, who) ?? new() { }; if (l.Count == 0) throw new Mistake(Later(who) ? $"{who} is only made further down. Write this line below it." : $"Nothing is called {who}."); var b = Rect.Empty; foreach (var o in l) if (painter.GetLook(o, scene) is { } k) b.Union(Shapes.Bounds(Shapes.Outline(k, o.X, o.Y, o.Angle)));
        return side switch { "left" => b.Left, "right" => b.Right, "top" => -b.Top, "bottom" => -b.Bottom, "middle" => -(b.Top + b.Bottom) / 2, _ => (b.Left + b.Right) / 2 };
    }

    // ---- doing what the lines say -----------------------------------------------------------------

    static string Key(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "");
    void Do(List<Node> body, Site site, Vars v) { foreach (var n in body) Guard(n, () => One(n, site, v)); }
    void One(Node n, Site site, Vars v)
    {
        var w = n.Words;
        switch (n)
        {
            case Choice c: Do(Value(string.Join(' ', w.Skip(1)), v, site) != 0 ? c.Then : c.Else, site, new Vars(v)); return;
            case Loop l:
            {
                double from = 0, to, step = 1; string name = "i";
                if (w[0].Equals("repeat", StringComparison.OrdinalIgnoreCase))
                {
                    int a = w.FindIndex(x => x.Equals("as", StringComparison.OrdinalIgnoreCase)); if (a > 0) { if (a + 1 >= w.Count) throw new Mistake("Give the counter a name: repeat 5 as k"); name = w[a + 1]; w = w.Take(a).ToList(); }
                    var count = string.Join(' ', w.Skip(1).Where(x => !x.Equals("times", StringComparison.OrdinalIgnoreCase))); if (count == "") throw new Mistake("How often? Write: repeat 5"); to = Math.Floor(Value(count, v, site) + 1e-9) - 1;
                }
                else
                {
                    // for x from 4 to 8 step 0.5     for x = 4 to 8
                    var m = Regex.Match(string.Join(' ', w.Skip(1)), @"^(\w+)\s*(?:=|\sfrom\s|\sin\s)\s*(.+?)\s+to\s+(.+?)(?:\s+step\s+(.+))?$", RegexOptions.IgnoreCase); if (!m.Success) throw new Mistake("Write it like this: for x from 4 to 8 step 0.5");
                    name = m.Groups[1].Value; from = Value(m.Groups[2].Value, v, site); to = Value(m.Groups[3].Value, v, site); step = m.Groups[4].Success ? Value(m.Groups[4].Value, v, site) : from <= to ? 1 : -1; if (step == 0) throw new Mistake("The step can't be 0.");
                }
                if (Option.Contains(name)) throw new Mistake($"\"{name}\" already means something else. Call it something different."); int turns = 0, wrong = problems.Count;
                for (double i = from; step > 0 ? i <= to + 1e-9 : i >= to - 1e-9; i += step) { if (++turns > 2000) throw new Mistake("This goes round more than 2000 times."); var inner = new Vars(v); inner.Make(name, i); Do(l.Body, site, inner); if (problems.Count > wrong) break; } // the same mistake a hundred times helps nobody
                return;
            }
            case Drawing d: { var p = new Put(); var c = new Cursor(w, 1); Options(p, c, site, v); Place(site, p, v, Map(d, p, v), d.Words); return; }
        }
        // x = 4+2
        if (w.Count >= 2 && Regex.Match(string.Join(' ', w), @"^([A-Za-z_]\w*)\s*(\+=|-=|=)\s*(.+)$") is { Success: true } set && !set.Groups[3].Value.StartsWith('='))
        {
            var name = set.Groups[1].Value; if (Option.Contains(name)) throw new Mistake($"\"{name}\" already means something else. Call it something different."); double x = Value(set.Groups[3].Value, v, site), old = 0; if (set.Groups[2].Value != "=" && !v.Get(name, out old)) throw new Mistake($"I don't know what {name} is yet."); v.Set(name, set.Groups[2].Value switch { "+=" => old + x, "-=" => old - x, _ => x }); return;
        }
        var word = w[0].ToLowerInvariant(); var cur = new Cursor(w, 1);
        switch (IsPiece(site, w, v) ? "" : word)
        {
            case "seed": random = new Random((int)Value(cur.Next("a number"), v, site)); return;
            case "key":
            {
                if (w.Count < 3 || w[1].Length != 1) throw new Mistake("Write a letter and what it stands for: key B big tnt"); var what = w.Skip(2).ToList(); if (what[0] == "=") what.RemoveAt(0); keys[w[1][0]] = what; return;
            }
            case "ground" or "platform" when w.Count > 1 && IsValue(w[1], v, site): Terrain(site, word, cur, v); return;
            case "slope": Slope(site, cur, v); return;
            case "group" when w.Count > 2: site.Named[Bare(cur.Next("a name"))] = cur.Rest().SelectMany(n => Get(site, Bare(n)) ?? throw new Mistake("The background can't be part of a group.")).Distinct().ToList(); return;
            case "glue": case "hinge": case "pin": case "glide": case "spring": case "chain": case "rope": case "fuse": case "joint": Tie(site, word, cur, v); return;
        }
        Piece(site, w, v);
    }

    /// <summary>"chain link at 5" is a piece, "chain crane to ball" isn't.</summary>
    bool IsPiece(Site site, List<string> w, Vars v) { for (int n = Math.Min(8, w.Count - 1); n > 1; n--) if ((w[n].ToLowerInvariant() is "at" or "around" || IsValue(w[n], v, site)) && find.Piece(string.Join(' ', w.Take(n).Select(Bare))) != null) return true; return false; }

    sealed class Cursor(List<string> w, int at)
    {
        public bool End => at >= w.Count; public string Peek => End ? null : w[at]; public int At => at;
        public string Next(string what) => End ? throw new Mistake($"Something is missing at the end of this line: {what}.") : w[at++];
        public bool Take(params string[] any) { if (End || !any.Contains(w[at], StringComparer.OrdinalIgnoreCase)) return false; at++; return true; }
        public void Back(int to) => at = to;
        public List<string> Rest() { var r = w.Skip(at).ToList(); at = w.Count; return r; }
    }
    double Number(Cursor c, Vars v, Site s, string what) => Value(c.Next(what), v, s);

    // ---- where things go --------------------------------------------------------------------------

    static readonly HashSet<string> Option = new(StringComparer.OrdinalIgnoreCase) { "at", "up", "mid", "from", "turn", "stand", "flat", "mirrored", "times", "step", "as", "size", "radius", "force", "towards", "level", "blast", "reach", "damage", "pattern", "surface", "glued", "grid", "with", "around", "cell", "to", "by", "on", "speed", "motor", "swing", "breaks", "thick", "height", "round", "stiffness", "damping", "small", "light", "hidden" };
    sealed class Put
    {
        public List<double> X = new(); public double? Up, Mid, From, Radius; public (double W, double H)? Size; public double Turn, StepX, StepY, Cell = .4; public bool Mirrored, Glued, Grid, Step; public int Times = 1;
        public string As; public JsonObject Extra; public List<string> With = new(); public (double X, double Y, double R, double Angle)? Around; public double? Towards;
        public JsonObject More => Extra ??= new JsonObject();
        public Put Copy() => (Put)MemberwiseClone();
    }
    void Options(Put p, Cursor c, Site site, Vars v)
    {
        void Where()
        {
            foreach (var x in Split(c.Next("where it goes"))) p.X.Add(Value(x, v, site)); if (!c.End && !Option.Contains(c.Peek) && !c.Peek.StartsWith('{')) { if (IsValue(c.Peek, v, site)) p.Up = Number(c, v, site, "the height"); else Unknown(c.Peek); }
        }
        double N(string what) => Number(c, v, site, what);
        while (!c.End)
        {
            var w = c.Next(""); if (w.StartsWith('{')) { if (JsonNode.Parse(w, null, new JsonDocumentOptions { AllowTrailingCommas = true }) is not JsonObject o) throw new Mistake("The part in { } can't be read."); foreach (var (k, x) in o) p.More[k] = x?.DeepClone(); continue; }
            switch (w.ToLowerInvariant())
            {
                case "at": Where(); break;
                case "up": p.Up = N("the height"); break;
                case "mid": p.Mid = N("the height of its middle"); break;
                case "from": p.From = N("the height it falls from"); break;
                case "turn": p.Turn = N("how many degrees"); break;
                case "stand": p.Turn = 90; break;
                case "flat": p.Turn = 0; break;
                case "mirrored": p.Mirrored = true; break;
                case "glued": p.Glued = true; break;
                case "grid": p.Grid = true; break;
                case "times": p.Times = (int)Math.Clamp(N("how often"), 0, 500); break;
                case "step": p.Step = true; p.StepX = N("how far to the right"); if (!c.End && !Option.Contains(c.Peek) && IsValue(c.Peek, v, site)) p.StepY = N("how far up"); break;
                case "as": p.As = Bare(c.Next("a name")); if (Regex.IsMatch(p.As, "^(background|floor|sky)$", RegexOptions.IgnoreCase)) throw new Mistake($"\"{p.As}\" always means the background. Choose another name."); break;
                case "size": { double a = N("how wide"), b = N("how high"); p.Size = (a, b); break; }
                case "radius": p.Radius = N("the radius"); break;
                case "force": { double f = N("how strong"); p.More["gravitationMinForce"] = f; p.More["gravitationMaxForce"] = f; break; }
                case "level": p.More["waterDensityZeroLevel"] = N("how well things float"); break;
                case "towards": p.Towards = Direction(c.Next("a direction"), v, site); break;
                case "blast": p.More["explosionForce"] = N("how strong"); break;
                case "reach": { double r = N("how far"); p.More["explosionRadius"] = r; p.More["explosionDamageRadius"] = Math.Round(r * .7, 3); break; }
                case "damage": p.More["explosionDamage"] = N("how much"); break;
                case "pattern": p.More["shotPattern"] = (int)Math.Clamp(N("1 to 4"), 1, 4); break;
                case "surface": p.More["themeTexture"] = Surface(c); break;
                case "cell": p.Cell = N("0.4, 0.2 or 0.1"); if (!new[] { .4, .2, .1 }.Any(x => Math.Abs(x - p.Cell) < 1e-6)) throw new Mistake("One square of a map can be 0.4, 0.2 or 0.1 wide."); break;
                case "around": { double x = N("the middle"), y = N("the height of the middle"), r = N("the radius"), a = N("the angle"); p.Around = (x, y, r, a); break; }
                case "with":
                    foreach (var e in string.Join(' ', Rest(c)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) p.With.Add(Find(e)); break;
                default: if (p.X.Count == 0 && p.Around == null && w.Length > 0 && Split(w).All(x => IsValue(x, v, site))) { foreach (var x in Split(w)) p.X.Add(Value(x, v, site)); if (!c.End && !Option.Contains(c.Peek) && !c.Peek.StartsWith('{')) { if (IsValue(c.Peek, v, site)) p.Up = N("the height"); else Unknown(c.Peek); } } else Unknown(w); break;
            }
        }
    }
    static IEnumerable<string> Rest(Cursor c) { while (!c.End && !(Option.Contains(c.Peek) && c.Peek.ToLowerInvariant() is "at" or "as" or "turn" or "times" or "glued" or "mirrored" or "around" or "from")) yield return Bare(c.Next("")); }
    static void Unknown(string w)
    {
        var like = Option.FirstOrDefault(o => o.Length > 2 && w.Length > 2 && (o.StartsWith(w, StringComparison.OrdinalIgnoreCase) || w.StartsWith(o, StringComparison.OrdinalIgnoreCase) || o.Length == w.Length && o.Zip(w.ToLowerInvariant()).Count(x => x.First != x.Second) <= 2));
        throw new Mistake($"I don't understand \"{w}\" here.{(like == null ? "" : $" Did you mean {like}?")}");
    }
    static IEnumerable<string> Split(string s) { int deep = 0, from = 0; for (int i = 0; i < s.Length; i++) { if (s[i] == '(') deep++; else if (s[i] == ')') deep--; else if (s[i] == ',' && deep == 0) { yield return s[from..i]; from = i + 1; } } yield return s[from..]; }
    double Direction(string w, Vars v, Site site) => w.ToLowerInvariant() switch { "up" => 0, "right" => 90, "down" => 180, "left" => 270, _ => Value(w, v, site) };
    static string Surface(Cursor c)
    {
        // Their names have several words, so as many as possible belong to it.
        var name = Bare(c.Next("a surface")); int at = c.At; var words = c.Rest(); string best = null; int used = 0;
        for (int n = 0; n <= words.Count; n++) { var k = Key(string.Join(" ", words.Take(n).Prepend(name))); foreach (var t in SurfaceNames) if (Key(t) == k || Key(ShortSurface(t)) == k) { best = t; used = n; } }
        c.Back(at + used); return best ?? throw new Mistake($"There is no surface called {name}. Look at: cbm list surfaces");
    }
    public static string ShortSurface(string t) => Catalog.Pretty(t.Replace("_TEXTURE", "").Replace("THEME_", "")).ToLowerInvariant();
    public static readonly string[] SurfaceNames = Catalog.Scenery.Values.Select(s => s.Texture).Concat(Catalog.Blocks.Values.Select(b => b.ThemeTexture)).Where(t => t != null).Distinct().Order(StringComparer.Ordinal).ToArray();

    string Find(string name)
    {
        if (Key(name) is "enemy" or "enemies") return level.Side == "dark" ? "LEVELGOAL_BIRD_SHOCKTROOPER" : Game.Now.Enemy;
        return find.Piece(name) ?? throw new Mistake($"There is no piece or building called {name}.{find.Like("piece", name, Architect.Kinds.Select(k => k.Id).Concat(buildings.Values.Select(b => b.Name)))}");
    }
    bool Known(string name) => Key(name) is "enemy" or "enemies" || buildings.ContainsKey(Key(name)) || Kind(name) != null || find.Piece(name) != null || find.Building(name) != null;
    static string Kind(string name) { var k = Key(name); foreach (var x in Architect.Kinds) if (Key(x.Id) == k || Key(x.Name) == k) return x.Id; return null; }

    void Piece(Site site, List<string> w, Vars v)
    {
        int at = w.FindIndex(x => x.ToLowerInvariant() is "at" or "around"), n; var p = new Put(); string name;
        // Own buildings can take numbers, which come right after their name: gate 1.2 3 at 5
        if (buildings.TryGetValue(Key(Bare(w[0])), out var own) && own.Inputs.Count > 0)
        {
            var c = new Cursor(w, 1); var inner = new Vars(); foreach (var i in own.Inputs) { var part = i.Split('=', 2); inner.Make(part[0], !c.End && !Option.Contains(c.Peek) && IsValue(c.Peek, v, site) ? Value(c.Next(""), v, site) : part.Length > 1 ? Value(part[1], inner, site) : throw new Mistake($"{own.Name} needs a number for {part[0]}.")); }
            Options(p, c, site, v); Place(site, p, v, () => Make(own, inner), w); return;
        }
        if (at > 0) { n = at; name = string.Join(' ', w.Take(n).Select(Bare)); if (!Known(name)) { while (n > 1 && !Known(string.Join(' ', w.Take(n).Select(Bare)))) n--; name = string.Join(' ', w.Take(n).Select(Bare)); if (!Known(name)) Find(string.Join(' ', w.Take(at).Select(Bare))); } }
        else
        {
            for (n = w.Count; n > 0 && !Known(string.Join(' ', w.Take(n).Select(Bare))); n--) { } if (n == 0) { int stop = w.FindIndex(1, x => Option.Contains(x) || IsValue(x, v, site)); Find(string.Join(' ', w.Take(stop < 0 ? w.Count : stop).Select(Bare))); }
            name = string.Join(' ', w.Take(n).Select(Bare));
            // "laser pistol 2 5" could be the second laser pistol at 5, or the first at 2 and 5 high.
            if (n > 1 && Regex.IsMatch(w[n - 1], @"^\d+$")) { var shorter = string.Join(' ', w.Take(n - 1).Select(Bare)); if (n == w.Count) { if (Known(shorter)) { n--; name = shorter; } } else if (Known(shorter) && IsValue(w[n], v, site)) throw new Mistake($"This could mean two things. Write {name} at {w[n]}, or {shorter} at {w[n - 1]} {w[n]}."); }
        }
        Options(p, new Cursor(w, n), site, v);
        if (buildings.TryGetValue(Key(name), out own)) { Place(site, p, v, () => Make(own, new Vars()), w); return; }
        if (find.Piece(name) == null && Kind(name) is { } kind) { Place(site, p, v, () => (Ready(kind, p), null), w); return; }
        if (find.Piece(name) == null && find.Building(name) is { } saved) { Place(site, p, v, () => (saved(), null), w); return; }
        Place(site, p, v, () => (Single(Find(name), p), null), w, true);
    }
    Stamp Ready(string kind, Put p) => new Architect(random) { Enemies = p.With.Count > 0 ? p.With.ToArray() : new[] { Find("enemy") } }.Build(kind);
    (Stamp, Site) Make(Building b, Vars v)
    {
        if (++depth > 30) { depth = 0; throw new Mistake($"{b.Name} is built out of itself."); }
        var inner = new Site(new Level { Birds = new(), Theme = level.Theme }, true); int at = line; Do(b.Body, inner, v); line = at; depth--; return (new Stamp { Name = b.Name, Objects = inner.L.Objects, Joints = inner.L.Joints }, inner);
    }
    /// <summary>One piece that stands on y = 0.</summary>
    Stamp Single(string type, Put p)
    {
        var o = Stamp.Make(type); if (p.Extra != null) { o.Extra ??= new JsonObject(); foreach (var (k, x) in p.Extra) o.Extra[k] = x?.DeepClone(); } var info = painter.GetLook(o, scene)?.Info ?? throw new Mistake($"{Names.Of(type)} can't be used in a level."); double turn = p.Turn;
        if (p.Size is { } s) { if (o.Extra?["width"] == null) throw new Mistake("Only regions such as water or wind have a size. Blocks come in fixed sizes."); if (p.Towards is { } t && Math.Abs(t % 180) == 90) s = (s.H, s.W); o.Extra["width"] = s.W; o.Extra["height"] = s.H; }
        if (p.Radius is { } r) { if (o.Extra?["radius"] == null) throw new Mistake("Only round regions such as planet gravity have a radius."); o.Extra["radius"] = r; }
        if (p.Towards is { } way) turn += way; o.Angle = Turned(turn); var look = painter.GetLook(o, scene); o.Y = -Shapes.Bounds(Shapes.Outline(look, 0, 0, o.Angle)).Bottom; _ = info;
        return new Stamp { Name = type, Objects = { o } };
    }
    static double Turned(double degrees) { double a = degrees % 360; if (a < 0) a += 360; return a * Math.PI / 180; }

    static bool Hard(Look k) => k != null && !k.Area && !k.Veil && !k.Info.Ghost && k.Info.Material is not ("sensor" or "missing");
    Solid Outline(LevelObject o, Look k) { var p = Shapes.Outline(k, o.X, o.Y, o.Angle); return new(o, p, Shapes.Bounds(p)); }

    void Place(Site site, Put p, Vars v, Func<(Stamp, Site)> make, List<string> w, bool single = false)
    {
        if (p.X.Count == 0 && p.Around == null) throw new Mistake($"Where should this go? Write: {string.Join(' ', w.TakeWhile(x => !Option.Contains(x)))} at 5"); if (p.Around != null) p.X = new() { 0 };
        var all = new List<LevelObject>(); int count = 0; bool many = p.X.Count * p.Times > 1;
        foreach (var x in p.X)
            for (int i = 0; i < p.Times; i++)
            {
                var (stamp, inner) = make(); if (stamp.Objects.Count == 0) return; if ((made += stamp.Objects.Count) > MaxPieces) throw new Mistake($"The level has more than {MaxPieces} pieces. The game can't handle that.");
                if (p.Mirrored) { Stamp.Mirror(stamp.Objects, stamp.Joints, 0, o => painter.GetLook(o, scene)); if (single) { var o = stamp.Objects[0]; o.Y -= Shapes.Bounds(Shapes.Outline(painter.GetLook(o, scene), 0, o.Y, o.Angle)).Bottom; } }
                if (!single && p.Turn != 0) stamp.Turn(p.Turn * Math.PI / 180); double px = x + (p.Step ? i * p.StepX : 0), py;
                if (p.Around is { } c) { double a = (c.Angle + (p.Step ? i * p.StepX : 0)) * Math.PI / 180, r = c.R + (p.Up ?? 0); stamp.Turn(a); px = c.X + Math.Sin(a) * r; py = -c.Y - Math.Cos(a) * r; }
                else if (p.Mid is { } mid) { var o = stamp.Objects[0]; py = -(mid + i * p.StepY) - (single ? o.Y : 0); }
                else if (p.Up is { } up) py = -(up + i * p.StepY);
                else { py = Rest(site, stamp, px, p.From, !single && p.Turn != 0) ?? throw new Mistake($"There is nothing under {(single ? "it" : stamp.Name)} to rest on. Give it a height, such as \"at {px.ToString("0.##", CultureInfo.InvariantCulture)} 2\"."); if (p.Step) py -= i * p.StepY; }
                var added = stamp.PutInto(site.L, px, py); foreach (var o in added) if (painter.GetLook(o, scene) is var k && Hard(k)) site.Solids.Add(Outline(o, k)); all.AddRange(added); Mark(site, added); count++;
                if (p.Glued) Glue(site, added);
                if (inner != null) foreach (var (n, l) in inner.Named) { var mine = l.Select(o => inner.L.Objects.IndexOf(o)).Where(k => k >= 0).Select(k => added[k]).ToList(); site.Named[$"{(many && p.As != null ? p.As + count : p.As ?? stamp.Name)}.{n}"] = mine; }
                if (p.As != null && many) site.Named[p.As + count] = added;
            }
        if (p.As != null) site.Named[p.As] = all; site.Last = all;
    }
    /// <summary>How far down something can go before it lands. Null when it falls past everything.</summary>
    double? Rest(Site site, Stamp s, double x, double? from, bool turned)
    {
        var mine = s.Objects.Select(o => (O: o, K: painter.GetLook(o, scene))).Where(o => o.K != null).ToList(); var hard = mine.Where(o => Hard(o.K)).ToList(); if (hard.Count == 0) hard = mine; double low = 0;
        var outlines = hard.Select(o => Shapes.Outline(o.K, o.O.X + x, o.O.Y, o.O.Angle)).ToList(); if (turned) low = outlines.Max(p => p.Max(q => q.Y)); else outlines = outlines.Select(p => Shapes.Above(p, 0)).Where(p => p.Length > 2).ToList();
        var parts = outlines.Select(p => (P: p, B: Shapes.Bounds(p))).ToList(); double start = from is { } f ? -f - low : Math.Min(0, site.Solids.Count == 0 ? 0 : site.Solids.Min(q => q.B.Top)) - 60, best = site.L.Ground || site.Inner ? -low - start : double.PositiveInfinity;
        foreach (var (p, b) in parts)
        {
            Point[] high = null; foreach (var q in site.Solids) if (q.B.Left < b.Right - 1e-6 && q.B.Right > b.Left + 1e-6 && q.B.Bottom > b.Top + start) { high ??= p.Select(r => new Point(r.X, r.Y + start)).ToArray(); best = Math.Min(best, Shapes.Gap(high, q.P)); }
        }
        return double.IsInfinity(best) ? null : start + best;
    }

    // ---- maps -------------------------------------------------------------------------------------

    static readonly Dictionary<char, (string Stuff, char Shape)> Marks = new() { ['W'] = ("WOOD", 'b'), ['G'] = ("LIGHT", 'b'), ['S'] = ("ROCK", 'b'), ['='] = ("WOOD", 'h'), ['-'] = ("LIGHT", 'h'), ['_'] = ("ROCK", 'h'), ['|'] = ("WOOD", 'v'), ['!'] = ("LIGHT", 'v'), ['I'] = ("ROCK", 'v') };
    Func<(Stamp, Site)> Map(Drawing d, Put p, Vars v)
    {
        var rows = d.Rows.ToList(); while (rows.Count > 0 && rows[0].Trim() == "") rows.RemoveAt(0); while (rows.Count > 0 && rows[^1].Trim() == "") rows.RemoveAt(rows.Count - 1); if (rows.Count == 0) throw new Mistake("This map is empty.");
        if (rows.Any(r => r.Contains('\t'))) throw new Mistake("Use spaces instead of tabs in a map."); int indent = rows.Where(r => r.Trim() != "").Min(r => r.Length - r.TrimStart().Length); rows = rows.Select(r => r.Length > indent ? r[indent..] : "").ToList(); int wide = rows.Max(r => r.Length), high = rows.Count; double cell = p.Cell;
        return () =>
        {
            var inner = new Site(new Level { Birds = new(), Theme = level.Theme }, true); var used = new bool[high, wide]; char At(int r, int c) => r >= 0 && r < high && c >= 0 && c < rows[r].Length ? rows[r][c] : ' '; bool Own(char c) => keys.ContainsKey(c);
            double X(double c) => (c - wide / 2.0) * cell; double Bottom(int r) => (high - 1 - r) * cell;
            LevelObject Add(string type, double x, double turn, double up, List<string> options = null)
            {
                var q = new Put { Turn = turn }; if (options != null) Options(q, new Cursor(options, 0), inner, v); if (options != null && options.Count > 0 && turn != 0 && q.Turn == 0) q.Turn = turn; var s = Single(type, q); double y = p.Grid ? -up : Rest(inner, s, x, null, false) ?? -up;
                var o = s.PutInto(inner.L, x, y)[0]; var k = painter.GetLook(o, scene); if (Hard(k)) inner.Solids.Add(Outline(o, k)); return o;
            }
            void Tie(LevelObject a, LevelObject b) { var (_, at) = Shapes.Touch(Points(a), Points(b)); inner.L.Join(Joint.Make(2, a, b, at), a, b); }
            for (int r = high - 1; r >= 0; r--)
                for (int c = 0; c < wide; c++)
                {
                    char ch = At(r, c); if (ch is ' ' or '.' || used[r, c]) continue; used[r, c] = true; double x = X(c + .5), up = Bottom(r);
                    if (Own(ch)) { var what = keys[ch]; int n = what.Count; while (n > 0 && !Known(string.Join(' ', what.Take(n).Select(Bare)))) n--; if (n == 0) Find(string.Join(' ', what)); var name = string.Join(' ', what.Take(n).Select(Bare)); if (find.Piece(name) == null && Key(name) is not ("enemy" or "enemies")) throw new Mistake($"The letter {ch} must stand for a single piece, not for a building."); Add(Find(name), x, 0, up, what.Skip(n).ToList()); continue; }
                    if (Marks.TryGetValue(ch, out var m))
                    {
                        if (m.Shape == 'b')
                        {
                            // Smaller squares are joined into bricks, and every other row is moved by half a brick.
                            int run = 1; if (cell < .3 && At(r, c + 1) == ch && !used[r, c + 1] && (c + (high - 1 - r)) % 2 == 0) { run = 2; used[r, c + 1] = true; } string size = cell > .3 ? "4X4" : cell > .15 ? run == 2 ? "2X4" : "2X2" : run == 2 ? "1X2" : "1X1"; Add($"BLOCK_{m.Stuff}_{size}_1", X(c + run / 2.0), 0, up); continue;
                        }
                        int to = m.Shape == 'h' ? c : r; if (m.Shape == 'h') while (At(r, to + 1) == ch) used[r, ++to] = true; else while (At(to - 1, c) == ch) used[--to, c] = true;
                        var parts = Lengths((m.Shape == 'h' ? to - c + 1 : r - to + 1) * cell); double total = parts.Sum(), at = m.Shape == 'h' ? X((c + to + 1) / 2.0) - total / 2 : up; LevelObject last = null;
                        foreach (var l in parts) { var type = $"BLOCK_{m.Stuff}_1X{(int)Math.Round(l * 10)}_1"; var o = m.Shape == 'h' ? Add(type, at + l / 2, 0, up + (p.Grid ? (cell - .1) / 2 : 0)) : Add(type, x, 90, at); if (last != null) Tie(last, o); last = o; at += l; } continue;
                    }
                    switch (ch)
                    {
                        case 'E': Add(Find("enemy"), x, 0, up); break;
                        case 'T': Add("BLOCK_TNT_3X3", x, 0, up); break;
                        case 'B': Add("BLOCK_TNT_4X4", x, 0, up); break;
                        case 'O': Add("BLOCK_ROCK_ROUND_4X4_1", x, 0, up); break;
                        case 'o': Add("BLOCK_WOOD_ROUND_2X2_1", x, 0, up); break;
                        case '^': Add("BLOCK_WOOD_TRIANGLE_E_4X4_1", x, 0, up); break;
                        case '$': { var o = Stamp.Make("BLOCK_COIN", x, -up - cell / 2); inner.L.Objects.Add(o); break; }
                        case '#':
                        {
                            // Solid ground: runs become as few pieces as possible.
                            int to = c; while (At(r, to + 1) == '#' && !used[r, to + 1]) used[r, ++to] = true; int down = r; bool Row(int k) { for (int q = c; q <= to; q++) if (At(k, q) != '#' || used[k, q]) return false; return true; } while (Row(down - 1)) { down--; for (int q = c; q <= to; q++) used[down, q] = true; }
                            foreach (var o in Fill(X(c), X(to + 1), Bottom(down) + cell, up, up <= 0)) { inner.L.Objects.Add(o); inner.Solids.Add(Outline(o, painter.GetLook(o, scene))); } break;
                        }
                        default: throw new Mistake($"The map has a \"{ch}\", which means nothing yet. Explain it above the map: key {ch} wood 2x4");
                    }
                }
            return (new Stamp { Name = "map", Objects = inner.L.Objects, Joints = inner.L.Joints }, null);
        };
    }
    Point[] Points(LevelObject o) => Shapes.Outline(painter.GetLook(o, scene), o.X, o.Y, o.Angle);
    static List<double> Lengths(double l)
    {
        var r = new List<double>(); if (Math.Abs(l - 1.2) < 1e-6 || Math.Abs(l - 1) < 1e-6) { r.Add(1); if (l > 1.1) r.Add(.2); return r; }
        while (l > .05) { double s = new[] { 1, .8, .4, .2, .1 }.First(x => x <= l + 1e-6 && (l - x < 1e-6 || l - x > .15)); r.Add(s); l -= s; } return r;
    }

    // ---- ground -----------------------------------------------------------------------------------

    static LevelObject Fixed(string size, double x, double y, double angle = 0) => Stamp.Make("BLOCK_STATIC_" + size, x, y, angle);
    /// <summary>Solid ground from left to right. Heights count upwards. Ground that stands on the floor may reach below it.</summary>
    static List<LevelObject> Fill(double left, double right, double top, double bottom, bool floor)
    {
        var l = new List<LevelObject>(); double w = right - left, h = floor ? Math.Max(top - bottom, .2) : top - bottom; if (w < .19 || h < .19) throw new Mistake("Ground must be at least 0.2 wide and 0.2 thick.");
        // As many equal pieces as it takes. The last one moves back so that it ends where it should.
        static IEnumerable<double> Steps(double from, double to, double size) { for (int i = 0, n = Math.Max(1, (int)Math.Ceiling((to - from) / size - 1e-6)); i < n; i++) yield return Math.Min(from + i * size, Math.Max(from, to - size)) + size / 2; }
        double least = floor ? w : Math.Min(w, h);
        if (least < .4 - 1e-6)
        {
            bool lying = w >= h; double len = new[] { 3.2, 1.6, .8, .4, .2 }.First(x => x <= Math.Max(w, h) + 1e-6); string size = len > .3 ? $"2X{(int)Math.Round(len * 10)}" : "2X2";
            if (lying) foreach (var y in Steps(-top, -bottom, .2)) foreach (var x in Steps(left, right, len)) l.Add(Fixed(size, x, y, Math.PI / 2)); else foreach (var x in Steps(left, right, .2)) foreach (var y in Steps(-top, -bottom, len)) l.Add(Fixed(size, x, y)); return l; // the long ones stand upright by themselves
        }
        double s = new[] { 2.4, 1.6, 1.2, .8, .4 }.First(x => x <= least + 1e-6 || x == .4); var name = $"{(int)Math.Round(s * 10)}X{(int)Math.Round(s * 10)}";
        foreach (var x in Steps(left, right, s)) if (floor) for (double y = -top; y < -bottom - 1e-6; y += s) l.Add(Fixed(name, x, y + s / 2)); else foreach (var y in Steps(-top, -bottom, s)) l.Add(Fixed(name, x, y)); return l;
    }
    /// <summary>A slanted surface between two points, as long pieces that follow the line.</summary>
    static List<LevelObject> Slab(double x1, double h1, double x2, double h2)
    {
        var l = new List<LevelObject>(); var d = new Vector(x2 - x1, -(h2 - h1)); double len = d.Length, a = Math.Atan2(d.Y, d.X); if (len < .19) throw new Mistake("A slope must be at least 0.2 long."); d.Normalize(); var down = new Vector(-d.Y, d.X); double size = new[] { 3.2, 1.6, .8, .4, .2 }.First(x => x <= len + 1e-6); int n = Math.Max(1, (int)Math.Ceiling(len / size - 1e-6));
        for (int i = 0; i < n; i++) { double at = Math.Min(i * size, len - size) + size / 2; var p = new Point(x1, -h1) + d * at + down * .1; l.Add(Fixed(size > .3 ? $"2X{(int)Math.Round(size * 10)}" : "2X2", p.X, p.Y, a + Math.PI / 2)); } return l;
    }
    /// <summary>What is under a slanted surface: columns that end just below it, narrow where it is steep, so that no holes stay open.</summary>
    static IEnumerable<LevelObject> Under(double left, double right, bool floor, Func<double, double> height)
    {
        for (double x = left; x < right - .02;)
        {
            double size = .2, top = 0; if (right - x < .2) x = Math.Max(left, right - .2);
            foreach (var s in new[] { 1.6, .8, .4, .2 })
            {
                if (s > .2 && x + s > right + 1e-6) continue; double low = double.MaxValue, high = double.MinValue; for (int i = 0; i <= 8; i++) { double h = height(Math.Min(right, x + s * i / 8)); low = Math.Min(low, h); high = Math.Max(high, h); }
                if (s > .2 && high - low > .17) continue; size = s; top = low - .01; break;
            }
            x += size; if (top < .08) continue; if (!floor) { if (top >= .2) foreach (var o in Fill(x - size, x, top, 0, false)) yield return o; continue; }
            if (size > .2) { for (double y = -top; y < -1e-6; y += size) yield return Fixed($"{(int)Math.Round(size * 10)}X{(int)Math.Round(size * 10)}", x - size / 2, y + size / 2); continue; }
            double len = new[] { .2, .4, .8, 1.6, 3.2 }.First(l => l >= top - 1e-6 || l == 3.2); for (double y = -top; y < -1e-6; y += len) yield return Fixed(len > .3 ? $"2X{(int)Math.Round(len * 10)}" : "2X2", x - .1, y + len / 2);
        }
    }
    /// <summary>The floor of most sceneries hides what reaches below it. In space, above the clouds and on the sea everything can be seen.</summary>
    bool Hidden => level.Ground && !(level.Theme.StartsWith("theme_space") || level.Theme.StartsWith("theme_kamino") || level.Theme.StartsWith("theme_coruscant") || level.Theme.StartsWith("theme_plasma"));
    void Terrain(Site site, string word, Cursor c, Vars v)
    {
        double left = Number(c, v, site, "where it starts"); c.Take("to"); double right = Number(c, v, site, "where it ends"), height = word == "ground" ? .4 : double.NaN, thick = .2, over = 0; bool round = false; string surface = null, name = null;
        if (right < left) (left, right) = (right, left); if (!c.End && !Option.Contains(c.Peek)) height = Number(c, v, site, "the height");
        while (!c.End)
            switch (c.Next("").ToLowerInvariant())
            {
                case "height": case "up": height = Number(c, v, site, "the height"); break;
                case "thick": thick = Number(c, v, site, "how thick"); break;
                case "round": round = true; break;
                case "surface": surface = Surface(c); break;
                case "as": name = Bare(c.Next("a name")); break;
                case var w: Unknown(w); break;
            }
        if (double.IsNaN(height)) throw new Mistake("How high is the platform? Write: platform 4 to 6 height 2"); if (word == "ground" && height <= over) throw new Mistake("Ground needs a height above 0."); List<LevelObject> l;
        if (round)
        {
            // A wave made of short slopes. Their number is odd, so the one on top is flat and things can stand there.
            int n = Math.Clamp((int)Math.Round((right - left) / .45), 5, 31) | 1; double H(int i) => height * (1 - Math.Cos(i * 2 * Math.PI / n)) / (1 + Math.Cos(Math.PI / n)); double X(int i) => left + (right - left) * i / n;
            l = Under(left, right, Hidden, x => { double at = Math.Clamp((x - left) / (right - left) * n, 0, n - 1e-6); int i = (int)at; return H(i) + (H(i + 1) - H(i)) * (at - i); }).ToList(); for (int i = 0; i < n; i++) l.AddRange(Slab(X(i), H(i), X(i + 1), H(i + 1)));
        }
        else l = word == "ground" ? Fill(left, right, height, 0, Hidden) : Fill(left, right, height, height - thick, false);
        Settle(site, l, surface, name);
    }
    void Settle(Site site, List<LevelObject> l, string surface, string name)
    {
        if ((made += l.Count) > MaxPieces) throw new Mistake($"The level has more than {MaxPieces} pieces. The game can't handle that.");
        foreach (var o in l) { if (surface != null) (o.Extra ??= new JsonObject())["themeTexture"] = surface; site.L.Objects.Add(o); site.Solids.Add(Outline(o, painter.GetLook(o, scene))); } if (name != null) site.Named[name] = l; site.Last = l; Mark(site, l);
    }
    void Slope(Site site, Cursor c, Vars v)
    {
        double x1 = Number(c, v, site, "x"), h1 = Number(c, v, site, "the height there"); c.Take("to"); double x2 = Number(c, v, site, "the other x"), h2 = Number(c, v, site, "the height there"); string surface = null, name = null; bool thin = false; if (x2 < x1) (x1, h1, x2, h2) = (x2, h2, x1, h1);
        while (!c.End) switch (c.Next("").ToLowerInvariant()) { case "surface": surface = Surface(c); break; case "as": name = Bare(c.Next("a name")); break; case "thick": Number(c, v, site, "how thick"); thin = true; break; case var w: Unknown(w); break; }
        var l = thin || h1 < 0 || h2 < 0 ? new() : Under(x1, x2, Hidden, x => h1 + (h2 - h1) * (x - x1) / Math.Max(1e-6, x2 - x1)).ToList(); l.AddRange(Slab(x1, h1, x2, h2)); Settle(site, l, surface, name);
    }

    // ---- joints -----------------------------------------------------------------------------------

    static bool Back(string n) => n.ToLowerInvariant() is "background" or "floor" or "sky";
    /// <summary>What has this name. Null is the background.</summary>
    List<LevelObject> Get(Site site, string name)
    {
        if (Back(name)) return null; if (name.Equals("last", StringComparison.OrdinalIgnoreCase)) return site?.Last ?? throw new Mistake("Nothing was put down before this."); if (site != null && site.Named.TryGetValue(name, out var l)) return l;
        var near = site?.Named.Keys.Where(k => k.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(k, StringComparison.OrdinalIgnoreCase)).Take(4).ToList(); if (Later(name)) throw new Mistake($"{name} is only made further down. Write this line below it."); throw new Mistake($"Nothing is called {name}. Give things a name with \"as\": wood 1x10 at 5 as {(Regex.IsMatch(name, @"^\w+$") ? name : "arm")}{(near?.Count > 0 ? ". There is " + string.Join(", ", near) : "")}");
    }
    /// <summary>The one of several pieces that is closest to a point.</summary>
    LevelObject Nearest(List<LevelObject> l, Point p) => l.MinBy(o => { var q = Points(o); return Shapes.Contains(q, p) ? 0 : Shapes.EdgeDistance(q, p); });
    Point Middle(LevelObject o) => new(o.X, o.Y);
    Point Edge(LevelObject o, Point to) { var p = Points(o); return Shapes.Touch(p, new[] { to, to + new Vector(1e-4, 0), to + new Vector(0, 1e-4) }) is var t && Shapes.Contains(p, to) ? to : Closest(p, to); }
    static Point Closest(Point[] p, Point q)
    {
        var best = p[0]; double d = double.MaxValue; for (int i = 0, j = p.Length - 1; i < p.Length; j = i++) { var e = p[i] - p[j]; double t = e.LengthSquared < 1e-12 ? 0 : Math.Clamp((q - p[j]) * e / e.LengthSquared, 0, 1); var r = p[j] + e * t; if ((q - r).Length < d) { d = (q - r).Length; best = r; } } return best;
    }
    void Glue(Site site, List<LevelObject> l)
    {
        var all = l.Select(o => (O: o, K: painter.GetLook(o, scene))).Where(x => Hard(x.K)).Select(x => Outline(x.O, x.K)).ToList();
        for (int i = 0; i < all.Count; i++) for (int k = i + 1; k < all.Count; k++) { var b = all[i].B; b.Inflate(.03, .03); if (!b.IntersectsWith(all[k].B)) continue; var (d, at) = Shapes.Touch(all[i].P, all[k].P); if (d < .02 && Wide(all[i].P, all[k].P, at)) site.L.Join(Joint.Make(2, all[i].O, all[k].O, at), all[i].O, all[k].O); }
    }
    /// <summary>False when two things only meet with their corners.</summary>
    static bool Wide(Point[] a, Point[] b, Point at) { var ra = Shapes.Bounds(a); var rb = Shapes.Bounds(b); double x = Math.Min(ra.Right, rb.Right) - Math.Max(ra.Left, rb.Left), y = Math.Min(ra.Bottom, rb.Bottom) - Math.Max(ra.Top, rb.Top); return Math.Max(x, y) > .04; }

    void Tie(Site site, string word, Cursor c, Vars v)
    {
        if (word == "joint") { var j = JsonNode.Parse(string.Join(' ', Rest(c))) as JsonObject ?? throw new Mistake("The joint must be a { } object."); LevelObject End(string k) => Get(site, j.Text(k) ?? throw new Mistake($"The joint has no {k}."))?.FirstOrDefault(); var e1 = End("end1"); var e2 = End("end2"); if (e2 == null) throw new Mistake("The second end must be a piece."); site.L.Join(j, e1, e2); return; }
        bool Num() => !c.End && !Option.Contains(c.Peek) && IsValue(c.Peek, v, site) && !(site.Named.ContainsKey(c.Peek)); Point Spot() { double x = Number(c, v, site, "x"), h = Number(c, v, site, "the height"); return new(x, -h); }
        var who = new List<string>(); Point? from = null, to = null, at = null; if (word is "chain" or "rope" or "spring" && Num()) { from = Spot(); who.Add("background"); }
        while (!c.End && !Option.Contains(c.Peek) && !c.Peek.StartsWith('{')) who.Add(Bare(c.Next(""))); if (c.Take("to")) { if (Num()) { to = Spot(); who.Add("background"); } else while (!c.End && !Option.Contains(c.Peek) && !c.Peek.StartsWith('{')) who.Add(Bare(c.Next(""))); }
        double? motor = null, low = null, high = null, breaks = null, stiff = null, damp = null, speed = null; Vector? by = null; bool small = false, light = false, once = false, hidden = false; JsonObject more = null;
        while (!c.End)
        {
            var w = c.Next(""); if (w.StartsWith('{')) { more = JsonNode.Parse(w) as JsonObject; continue; }
            switch (w.ToLowerInvariant())
            {
                case "at": at = Spot(); break;
                case "from": from = Spot(); break;
                case "to": to = Spot(); break;
                case "by": { double x = Number(c, v, site, "how far to the right"), h = Number(c, v, site, "how far up"); by = new(x, -h); break; }
                case "on": who.Add(Bare(c.Next("a name"))); break;
                case "motor": motor = Number(c, v, site, "how fast"); break;
                case "speed": speed = Number(c, v, site, "how fast"); break;
                case "swing": low = Number(c, v, site, "how far back"); high = Number(c, v, site, "how far forward"); if (low > high) (low, high) = (high, low); break;
                case "breaks": breaks = Number(c, v, site, "the force"); break;
                case "stiffness": stiff = Number(c, v, site, "how stiff"); break;
                case "damping": damp = Number(c, v, site, "how much"); break;
                case "small": small = true; break; case "light": light = true; break; case "once": once = true; break; case "hidden": hidden = true; break;
                default: Unknown(w); break;
            }
        }
        void Finish(JsonObject j, LevelObject a, LevelObject b)
        {
            if (breaks is { } f) { j["breakable"] = true; j["breakForce"] = f; } if (more != null) foreach (var (k, x) in more) j[k] = x?.DeepClone(); site.L.Join(j, a, b);
        }
        if (who.Count == 0) throw new Mistake($"What should this hold? Write: {word} {(word is "pin" or "glide" ? "arm" : "arm post")}"); var lists = who.Select(n => Get(site, n)).ToList(); LevelObject Own(List<LevelObject> l) => l == null ? null : l.Count == 0 ? throw new Mistake("There is nothing with that name.") : l[0];
        switch (word)
        {
            case "glue":
                if (lists.Count == 1) { if (lists[0] == null || lists[0].Count < 2) throw new Mistake("Glue needs two things."); Glue(site, lists[0]); return; }
                for (int i = 1; i < lists.Count; i++)
                {
                    var (a, b, p) = Pair(lists[i - 1], lists[i], at); Finish(Joint.Make(2, a, b, p), a, b);
                }
                return;
            case "pin": case "hinge":
            {
                if (lists.Count == 1) { if (word == "hinge") throw new Mistake("A hinge holds two things. To hold one in the air use pin."); lists.Insert(0, null); } else if (lists[1] == null) lists.Reverse();
                LevelObject a, b; Point p; if (lists[0] == null) { p = at ?? Middle(Own(lists[1])); a = null; b = Nearest(lists[1], p); } else (a, b, p) = Pair(lists[0], lists[1], at); var j = Joint.Make(3, a, b, p);
                if (motor is { } m) { j["motor"] = true; j["motorSpeed"] = m; j["backAndForth"] = low != null && !once; } if (low != null) { j["limit"] = true; j["lowerLimit"] = Math.Round(low.Value * Math.PI / 180, 4); j["upperLimit"] = Math.Round(high.Value * Math.PI / 180, 4); } if (!hidden) j["isDrawn"] = true; Finish(j, a, b); return;
            }
            case "glide":
            {
                if (by is not { } d || d.Length < .01) throw new Mistake("How far does it glide? Write: glide lift by 0 2"); var b = Own(lists[0]) ?? throw new Mistake("The background can't glide."); var a = lists.Count > 1 ? Own(lists[1]) : null; var j = Joint.Make(4, a, b, Middle(b)); double len = d.Length; d.Normalize();
                j["worldAxisX"] = Math.Round(d.X, 5); j["worldAxisY"] = Math.Round(d.Y, 5); j["lowerLimit"] = 0; j["upperLimit"] = Math.Round(len, 4); j["motorSpeed"] = speed ?? .5; j["motor"] = (speed ?? .5) != 0; j["backAndForth"] = !once; Finish(j, a, b); return;
            }
            case "spring":
            {
                if (lists.Count < 2) throw new Mistake("A spring needs two ends."); if (lists[1] == null) { lists.Reverse(); (from, to) = (to, from); } var a = Own(lists[0]); var b = Own(lists[1]) ?? throw new Mistake("One end of the spring must be a piece."); var p = from ?? (a == null ? throw new Mistake("Where is the spring tied to the background? Write: spring 5 3 to box") : Middle(a)); var q = to ?? at ?? Middle(b);
                var j = Joint.Make(1, a, b, p); Joint.Anchor(j, 1, a ?? Level.FloorObject, p); Joint.Anchor(j, 2, b, q); if (stiff != null) j["frequency"] = stiff.Value; if (damp != null) j["dampingRatio"] = damp.Value; Finish(j, a, b); return;
            }
            case "fuse": for (int i = 1; i < lists.Count; i++) { var a = Own(lists[0]); var b = Own(lists[i]); if (a == null || b == null) throw new Mistake("Only pieces can break along with each other."); var j = Joint.Make(5, a, b, Middle(a)); if (once) j["oneWayDestroy"] = true; Finish(j, a, b); } if (lists.Count < 2) throw new Mistake("Name the piece that breaks first, then the ones that break along with it."); return;
            default: // a chain
            {
                if (lists.Count < 2) throw new Mistake("A chain needs two ends: chain crane to ball, or chain 5 3 to ball."); if (lists[1] == null) { lists.Reverse(); (from, to) = (to, from); } if (lists[1] == null) throw new Mistake("One end of the chain must be a piece.");
                LevelObject a, b; Point p, q;
                if (lists[0] == null) { p = from ?? throw new Mistake("Where does the chain hang from? Write: chain 5 3 to ball"); a = null; b = Nearest(lists[1], to ?? p); q = to ?? Edge(b, p); }
                else { b = to is { } t ? Nearest(lists[1], t) : Nearest(lists[1], from ?? Middle(lists[0][0])); a = Nearest(lists[0], from ?? to ?? Middle(b)); p = from ?? Edge(a, to ?? Middle(b)); q = to ?? Edge(b, p); }
                if ((q - p).Length < .05) throw new Mistake("The two ends are already touching. Leave some room for the chain."); var links = Stamp.Rope(site.L, a, p, b, q, small ? "ROPE_HEAVY_SMALL" : light || word == "rope" ? "ROPE_LIGHT" : "ROPE_HEAVY"); foreach (var o in links) site.Solids.Add(Outline(o, painter.GetLook(o, scene))); site.Last = links; Mark(site, links); return;
            }
        }
    }
    (LevelObject A, LevelObject B, Point At) Pair(List<LevelObject> a, List<LevelObject> b, Point? at)
    {
        if (a == null || b == null) { var l = a ?? b ?? throw new Mistake("One of the two must be a piece."); var p = at ?? Middle(l[0]); return (null, Nearest(l, p), p); }
        if (at is { } q) return (Nearest(a, q), Nearest(b, q), q);
        var best = a.SelectMany(x => b.Select(y => (X: x, Y: y, T: Shapes.Touch(Points(x), Points(y))))).Where(t => t.X != t.Y).MinBy(t => t.T.Distance); if (best.X == null) throw new Mistake("These are the same piece."); return (best.X, best.Y, best.T.At);
    }

    // ---- writing ----------------------------------------------------------------------------------

    /// <summary>A level as text that Read turns back into the same level.</summary>
    public static string Write(Level l, Finder find, Painter painter)
    {
        var b = new StringBuilder(); static string N(double v) => (Math.Round(v, 4) + 0.0).ToString("0.####", CultureInfo.InvariantCulture); void H(string k, string v) => b.Append(k).Append(": ").Append(v).Append('\n'); var scene = painter.GetScene(l.Theme);
        H("name", l.Name); if (Game.Now.Sides) H("side", l.Side); H("scenery", find.WriteScenery(l.Theme)); if (l.Music != null) H("music", find.WriteMusic(l.Music));
        var birds = new List<string>(); for (int i = 0; i < l.Birds.Count;) { int n = i; while (n < l.Birds.Count && l.Birds[n] == l.Birds[i]) n++; birds.Add(find.WriteBird(l.Birds[i]) + (n - i > 1 ? $" x{n - i}" : "")); i = n; } if (birds.Count > 0) H("birds", string.Join(", ", birds));
        if (l.Gravity != Game.Now.Gravity) H("gravity", N(l.Gravity / Game.Now.Gravity)); if (!l.Ground) H("floor", "no"); if (l.SlingX != 0 || l.SlingY != 0) H("sling", $"{N(l.SlingX)} {N(-l.SlingY)}"); H("stars", $"{l.Stars[0]} {l.Stars[1]}"); if (l.Source != null) H("source", l.Source); if (l.World is { Count: > 0 }) { var world = l.World.DeepClone().AsObject(); if (l.Water != null && Game.Now != Game.StarWars) { world.Remove("water"); world.Remove("waterLevel"); } if (world.Count > 0) H("world", world.ToJsonString()); } if (l.Water is { } water && Game.Now != Game.StarWars) H("water", N(water)); b.Append('\n');
        var used = l.Joints.OfType<JsonObject>().SelectMany(j => new[] { j.Text("end1"), j.Text("end2") }).ToHashSet(); if (l.Script != null && l.Groups != null) foreach (var (_, m) in l.Groups) if (m is JsonArray list) foreach (var x in list) used.Add((string)x); var label = new Dictionary<string, string>(); var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var left = new HashSet<LevelObject>(); string Label(LevelObject o) { if (label.TryGetValue(o.Name, out var n)) return n; var stem = Regex.Replace(find.Write(o.Type).Split(' ')[0], "[^a-z]", ""); if (stem.Length is 0 or > 12 || Option.Contains(stem) || Back(stem)) stem = "p"; for (int i = 1; !taken.Add(n = stem + i); i++) { } return label[o.Name] = n; }
        foreach (var o in l.Objects)
        {
            if (Catalog.Broken.Contains(o.Type) || !o.Type.Contains(':') && !Catalog.Blocks.ContainsKey(o.Type)) { b.Append($"# {o.Type} at {N(o.X)} mid {N(-o.Y)} was left out: the game can't show it\n"); left.Add(o); continue; }
            var k = painter.GetLook(o, scene); var extra = o.Extra?.DeepClone().AsObject() ?? new JsonObject(); var name = find.Write(o.Type); if (Option.Contains(name.Split(' ')[0]) || Regex.IsMatch(name, @"(^|\s)(at|around)(\s|$)")) name = o.Type; b.Append(name).Append(" at ").Append(N(o.X)); double turn = o.Angle * 180 / Math.PI; if (turn < 0) turn += 360;
            if (k != null) b.Append(' ').Append(N(-Shapes.Bounds(Shapes.Outline(k, 0, o.Y, o.Angle)).Bottom)); else b.Append(" mid ").Append(N(-o.Y)); if (Math.Abs(turn) > .001) b.Append(" turn ").Append(N(turn));
            string Take(string key) { if (extra[key] is not JsonValue v || !v.TryGetValue(out double d)) return null; extra.Remove(key); return N(d); }
            if (extra["width"] != null && extra["height"] != null && k?.Info.Extras?["width"] != null) b.Append(" size ").Append(Take("width")).Append(' ').Append(Take("height")); if (extra["radius"] != null && k?.Info.Extras?["radius"] != null) b.Append(" radius ").Append(Take("radius"));
            if (extra["gravitationMinForce"] is { } f && extra.Num("gravitationMaxForce", double.NaN) == f.Number() && k?.Info.Extras?["gravitationMinForce"] != null) { var s = Take("gravitationMinForce"); Take("gravitationMaxForce"); if (k.Info.Extras.Num("gravitationMinForce", 0) != f.Number()) b.Append(" force ").Append(s); }
            // What such a thing always has needs no words.
            if (k?.Info is { Material: "sensor", Extras: { } normal }) foreach (var (key, x) in normal) if (extra[key] != null && JsonNode.DeepEquals(extra[key], x)) extra.Remove(key);
            if (extra["themeTexture"] is JsonValue && extra.Text("themeTexture") is { } t && SurfaceNames.Contains(t)) { b.Append(" surface \"").Append(ShortSurface(t)).Append('"'); extra.Remove("themeTexture"); }
            if (o.Name != null && used.Contains(o.Name)) b.Append(" as ").Append(Label(o)); if (extra.Count > 0) b.Append(' ').Append(extra.ToJsonString()); b.Append('\n');
        }
        if (l.Joints.Count > 0) b.Append('\n'); var named = l.Named(); if (l.Script != null && l.Groups != null) foreach (var (g, m) in l.Groups) if (m is JsonArray list && list.Select(x => (string)x).Where(named.ContainsKey).Select(x => named[x]).Where(o => !left.Contains(o)).ToList() is { Count: > 0 } members) b.Append("group ").Append(g.Contains(' ') ? $"\"{g}\"" : g).Append(' ').AppendJoin(' ', members.Select(Label)).Append('\n');
        foreach (var j in l.Joints.OfType<JsonObject>())
        {
            if (!named.TryGetValue(j.Text("end1", ""), out var one) || !named.TryGetValue(j.Text("end2", ""), out var two) || left.Contains(one) || left.Contains(two)) continue; var first = one == Level.FloorObject ? null : one; var second = two == Level.FloorObject ? null : two; string E(LevelObject o) => o == null ? "background" : Label(o); var p = Joint.Where(j, 1, one);
            string text = second == null ? null : (int)j.Num("type", 0) switch
            {
                2 => $"glue {E(first)} {E(second)} at {N(p.X)} {N(-p.Y)}", 3 when !j.Flag("motor") && !j.Flag("limit") => $"hinge {E(first)} {E(second)} at {N(p.X)} {N(-p.Y)}", 3 when j.Flag("motor") && !j.Flag("limit") => $"hinge {E(first)} {E(second)} at {N(p.X)} {N(-p.Y)} motor {N(j.Num("motorSpeed", 0))}", _ => null,
            };
            if (text != null && j.Flag("breakable")) text += $" breaks {N(j.Num("breakForce", 0))}";
            // The short form leaves out what is normal for such a joint. Whatever differs is added in brackets.
            if (text != null)
            {
                var made = Joint.Make((int)j.Num("type", 0), first, second, p); if (text.StartsWith("hinge")) made["isDrawn"] = true; if (text.Contains(" motor ")) { made["motor"] = true; made["motorSpeed"] = j.Num("motorSpeed", 0); made["backAndForth"] = false; } if (j.Flag("breakable")) { made["breakable"] = true; made["breakForce"] = j.Num("breakForce", 0); }
                var rest = new JsonObject(); foreach (var (k, x) in j) if (k is not ("name" or "end1" or "end2") && !Same(made[k], x)) rest[k] = x?.DeepClone(); if (made.Any(m => j[m.Key] == null && m.Key is not ("motor" or "motorSpeed" or "maxTorque" or "limit" or "lowerLimit" or "upperLimit" or "backAndForth" or "isDrawn" or "breakForce"))) rest = null; if (rest == null) text = null; else if (rest.Count > 0) text += " " + rest.ToJsonString();
            }
            if (text == null) { var raw = j.DeepClone().AsObject(); raw.Remove("name"); raw["end1"] = E(first); raw["end2"] = E(second); text = "joint " + raw.ToJsonString(); if (second == null) text = "# " + text; }
            b.Append(text).Append('\n');
        }
        if (l.Script != null) b.Append("\nscript\n").Append(l.Script.TrimEnd('\n')).Append("\nend script\n"); return b.ToString();
    }
    static bool Same(JsonNode a, JsonNode b) => a is JsonValue x && b is JsonValue y && x.TryGetValue(out double p) && y.TryGetValue(out double q) ? Math.Abs(p - q) < 5e-4 : a is JsonValue && b is JsonValue && a.ToJsonString() == b.ToJsonString() || a == null && b == null;
}
