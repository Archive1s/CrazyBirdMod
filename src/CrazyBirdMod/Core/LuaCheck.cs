using System.Text.RegularExpressions;

namespace CrazyBirdMod.Core;

/// <summary>Finds the first mistake in a Lua 5.1 script and says it in words a beginner understands.</summary>
public static class LuaCheck
{
    sealed class Wrong(int line, string text) : Exception(text) { public int Line => line; }
    readonly record struct Token(char Kind, string Text, int Line); // n name, k keyword, v number, s text, o sign, e end of the script

    public static (int Line, string Text)? Problem(string src)
    {
        try { var t = Read(src); new Parser(t).Run(); return Names(t); }
        catch (Wrong w) { return (w.Line, w.Message); }
    }

    static readonly HashSet<string> Keywords = "and break do else elseif end false for function if in local nil not or repeat return then true until while".Split(' ').ToHashSet();
    static readonly string[] Signs = { "...", "..", "==", "~=", "<=", ">=", "+", "-", "*", "/", "%", "^", "#", "<", ">", "=", "(", ")", "{", "}", "[", "]", ";", ":", ",", "." };

    static List<Token> Read(string s)
    {
        var list = new List<Token>(); int i = 0, line = 1;
        // The number of = in [==[, or -1 when it isn't a long bracket.
        int Long(int at) { int n = at + 1; while (n < s.Length && s[n] == '=') n++; return n < s.Length && s[n] == '[' ? n - at - 1 : -1; }
        void SkipLong(int level, string what)
        {
            int start = line; var close = "]" + new string('=', level) + "]"; int to = s.IndexOf(close, i, StringComparison.Ordinal);
            if (to < 0) throw new Wrong(start, $"The {what} that starts here never ends. {close} is missing.");
            line += s.AsSpan(i, to - i).Count('\n'); i = to + close.Length;
        }
        if (s.StartsWith('#')) while (i < s.Length && s[i] != '\n') i++;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\n') { line++; i++; continue; }
            if (char.IsWhiteSpace(c) || c == '\uFEFF') { i++; continue; }
            if (c == '-' && i + 1 < s.Length && s[i + 1] == '-')
            {
                i += 2; if (i < s.Length && s[i] == '[' && Long(i) is >= 0 and var l) SkipLong(l, "comment"); else while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '_' || c < 128 && char.IsLetter(c))
            {
                int from = i; while (i < s.Length && (s[i] == '_' || s[i] < 128 && char.IsLetterOrDigit(s[i]))) i++;
                var w = s[from..i]; list.Add(new(Keywords.Contains(w) ? 'k' : 'n', w, line)); continue;
            }
            if (char.IsAsciiDigit(c) || c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]))
            {
                int from = i; while (i < s.Length && (s[i] == '.' || s[i] == '_' || s[i] < 128 && char.IsLetterOrDigit(s[i]) || s[i] is '+' or '-' && s[i - 1] is 'e' or 'E' && !s[from..i].StartsWith("0x", StringComparison.OrdinalIgnoreCase))) i++;
                var w = s[from..i]; if (!Regex.IsMatch(w, @"^(0[xX][0-9a-fA-F]+|(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?)$")) throw new Wrong(line, $"\"{w}\" isn't a number. Names can't start with a digit.");
                list.Add(new('v', w, line)); continue;
            }
            if (c is '"' or '\'')
            {
                int start = line; i++;
                while (true)
                {
                    if (i >= s.Length || s[i] == '\n') throw new Wrong(start, $"The text that starts here has no closing {c}.");
                    if (s[i] == '\\') { if (i + 1 < s.Length && s[i + 1] == '\n') line++; i += s.AsSpan(i).StartsWith("\\\r\n") ? 3 : 2; if (i > 2 && s[i - 1] == '\n' && s[i - 2] == '\r') line++; continue; }
                    if (s[i++] == c) break;
                }
                list.Add(new('s', "", start)); continue;
            }
            if (c == '[' && Long(i) is >= 0 and var level) { int start = line; SkipLong(level, "text"); list.Add(new('s', "", start)); continue; }
            var sign = Signs.FirstOrDefault(x => string.CompareOrdinal(s, i, x, 0, x.Length) == 0);
            if (sign == null)
                throw new Wrong(line, c switch
                {
                    '!' => "Lua writes ~= for \"is not\", and the word not instead of !.", '&' => "Lua uses the word and instead of &&.", '|' => "Lua uses the word or instead of ||.",
                    '\u201C' or '\u201D' or '\u201E' or '\u2018' or '\u2019' => "Use straight quotes: \" or '.", '~' => "~ needs a = after it: ~= means \"is not\".", _ => $"The character {c} doesn't belong here.",
                });
            if (sign == "/" && i + 1 < s.Length && s[i + 1] == '/') throw new Wrong(line, "Comments start with -- in Lua, not with //.");
            list.Add(new('o', sign, line)); i += sign.Length;
        }
        list.Add(new('e', "", line)); return list;
    }

    sealed class Parser(List<Token> all)
    {
        int at, loops; bool dots = true; Token T => all[at];
        bool Is(string s) => T.Kind is 'k' or 'o' && T.Text == s;
        bool Take(string s) { if (!Is(s)) return false; at++; return true; }
        string Here => T.Kind switch { 'e' => "the end of the script", 's' => "a text", 'v' => $"the number {T.Text}", _ => $"\"{T.Text}\"" };
        Wrong Bad(string text) => new(T.Line, text);
        void Need(string s, string text = null)
        {
            if (Take(s)) return;
            // What is missing at the end of a line is that line's mistake, not the next one's.
            if (at > 0 && all[at - 1].Line < T.Line) throw new Wrong(all[at - 1].Line, $"\"{s}\" is missing at the end of this line.");
            throw Bad(text ?? $"\"{s}\" is missing before {Here}.");
        }
        void Close(string s, string what, int line) { if (!Take(s)) throw T.Kind == 'e' || T.Line != line ? new Wrong(line, $"The {what} on this line has no \"{s}\".") : Bad($"\"{s}\" is missing before {Here}."); }
        void Name(string what) { if (T.Kind != 'n') throw Bad(T.Kind == 'k' ? $"\"{T.Text}\" is a word of the language, so it can't be a name here." : $"{what} is missing before {Here}."); at++; }

        public void Run()
        {
            Block(); if (T.Kind != 'e') throw Bad(Is("end") ? "There is an \"end\" too many." : $"\"{T.Text}\" doesn't belong here.");
        }
        bool BlockEnds => T.Kind == 'e' || Is("end") || Is("else") || Is("elseif") || Is("until");
        void Block()
        {
            while (!BlockEnds)
            {
                bool last = Is("return") || Is("break"); var word = T.Text; Statement(); Take(";");
                if (last && !BlockEnds) throw Bad($"Nothing can come after \"{word}\" before the next \"end\".");
            }
        }
        void Statement()
        {
            int line = T.Line;
            if (Take("if"))
            {
                Condition("then"); Block(); while (Take("elseif")) { Condition("then"); Block(); }
                if (Take("else")) Block(); Close("end", "\"if\"", line);
            }
            else if (Take("while")) { Condition("do"); Loop(); Close("end", "\"while\"", line); }
            else if (Take("do")) { Block(); Close("end", "\"do\"", line); }
            else if (Take("for"))
            {
                Name("A name"); if (Take("=")) { Expression(); Need(","); Expression(); if (Take(",")) Expression(); }
                else { while (Take(",")) Name("A name"); Need("in", $"\"in\" or \"=\" is missing before {Here}."); Expressions(); }
                Need("do"); Loop(); Close("end", "\"for\"", line);
            }
            else if (Take("repeat")) { Loop(); Close("until", "\"repeat\"", line); Expression(); }
            else if (Take("function")) { Name("A name"); while (Take(".")) Name("A name"); if (Take(":")) Name("A name"); Body(line); }
            else if (Take("local"))
            {
                if (Take("function")) { Name("A name"); Body(line); }
                else { Name("A name"); while (Take(",")) Name("A name"); if (Take("=")) Expressions(); }
            }
            else if (Take("return")) { if (!BlockEnds && !Is(";")) Expressions(); }
            else if (Take("break")) { if (loops == 0) throw new Wrong(line, "\"break\" only works inside a loop."); }
            else if (Is(";")) throw Bad("There is a ; too many.");
            else
            {
                bool call = Prefix();
                if (Is("=") || Is(","))
                {
                    if (call) throw Bad("The result of a function can't be changed with =.");
                    while (Take(",")) if (Prefix()) throw Bad("The result of a function can't be changed with =.");
                    Need("="); if (Is("=")) throw Bad("One = is enough here."); Expressions();
                }
                else if (!call)
                {
                    if (T.Kind == 'o' && T.Text is "+" or "-" or "*" or "/" && all[at + 1].Text == "=") throw Bad($"Lua has no {T.Text}=. Write x = x {T.Text} 1.");
                    if (Is("+") && all[at + 1].Text == "+") throw Bad("Lua has no ++. Write x = x + 1.");
                    throw new Wrong(line, $"This line doesn't do anything. A = or ( is probably missing before {Here}.");
                }
            }
        }
        void Loop() { loops++; Block(); loops--; }
        void Condition(string word) { Expression(); if (Is("=")) throw Bad("Use == to compare. A single = changes a value."); Need(word); }
        void Expressions() { do Expression(); while (Take(",")); }
        void Expression()
        {
            while (true)
            {
                while (Take("not") || Take("-") || Take("#")) { }
                Simple();
                if (!(Take("and") || Take("or") || T.Kind == 'o' && T.Text is "+" or "-" or "*" or "/" or "%" or "^" or ".." or "<" or ">" or "<=" or ">=" or "==" or "~=" && Take(T.Text))) return;
            }
        }
        void Simple()
        {
            int line = T.Line;
            if (T.Kind is 'v' or 's' || Is("nil") || Is("true") || Is("false")) { at++; return; }
            if (Is("...")) { if (!dots) throw Bad("\"...\" only works in functions that have it in their brackets."); at++; return; }
            if (Is("{")) { Table(); return; }
            if (Take("function")) { Body(line); return; }
            Prefix();
        }
        void Table()
        {
            int line = T.Line; Need("{");
            while (!Is("}"))
            {
                if (Take("[")) { Expression(); Need("]"); Need("="); Expression(); }
                else if (T.Kind == 'n' && all[at + 1] is { Kind: 'o', Text: "=" }) { at += 2; Expression(); }
                else Expression();
                if (Take(",") || Take(";")) continue;
                if (!Is("}")) { if (T.Kind == 'e') throw new Wrong(line, "The { on this line has no }."); throw Bad($"A comma is missing before {Here}."); }
            }
            at++;
        }
        void Body(int line)
        {
            var (l, d) = (loops, dots); loops = 0; dots = false; Need("(");
            if (!Is(")")) do { if (Take("...")) { dots = true; break; } Name("A name"); } while (Take(","));
            Need(")"); Block(); Close("end", "function", line); (loops, dots) = (l, d);
        }
        /// <summary>A name or bracket with everything that hangs on it. True when it ends in a call.</summary>
        bool Prefix()
        {
            if (T.Kind == 'n') at++;
            else if (Is("(")) { int line = T.Line; at++; Expression(); Close(")", "(", line); }
            else throw Bad(T.Kind == 'e' ? "Something is missing at the end of the script." : Is("end") || Is("then") || Is("do") || Is(")") || Is(",") || Is("}") ? $"Something is missing before {Here}." : $"{Here} doesn't belong here.");
            bool call = false;
            while (true)
            {
                if (Take(".")) { Name("A name"); call = false; }
                else if (Take("[")) { Expression(); Need("]"); call = false; }
                else if (Take(":")) { Name("A name"); if (!Arguments()) throw Bad("( is missing after the function's name."); call = true; }
                else if (Arguments()) call = true;
                else return call;
            }
        }
        bool Arguments()
        {
            if (T.Kind == 's') { at++; return true; }
            if (Is("{")) { Table(); return true; }
            if (!Is("(")) return false;
            int line = T.Line; if (all[at - 1].Line != line) throw Bad("Lua can't tell if this ( belongs to the line above. Put a ; at the end of that line.");
            at++; if (Take(")")) return true;
            Expressions(); if (!Take(")")) throw T.Kind == 'e' || T.Line != line && T.Kind is 'k' or 'n' ? new Wrong(line, "A ( on this line has no )." ) : Bad($"\")\" or a comma is missing before {Here}."); return true;
        }
    }

    // ---- names ------------------------------------------------------------------------------------
    static readonly Lazy<(HashSet<string> Functions, HashSet<string> Events)> Known = new(() =>
    {
        var src = Catalog.Resource("core.lua") + Catalog.Resource("powers.lua") + Catalog.Resource("kit.lua") + Catalog.Resource("menu.lua");
        return (Regex.Matches(src, @"\bCBM\.(\w+)").Select(m => m.Groups[1].Value).ToHashSet(), Regex.Matches(src, @"\b(?:emit\(|emit, )""(\w+)""").Select(m => m.Groups[1].Value).ToHashSet());
    });
    /// <summary>Misspelled functions of the runtime, unknown events, and Lua parts the game doesn't have.</summary>
    static (int, string)? Names(List<Token> t)
    {
        var (functions, events) = Known.Value; var own = new HashSet<string>();
        for (int i = 0; i + 3 < t.Count; i++) if (t[i].Text == "CBM" && t[i + 1].Text is "." or ":" && t[i + 3].Text == "=") own.Add(t[i + 2].Text);
        for (int i = 0; i + 2 < t.Count; i++)
        {
            bool first = i == 0 || t[i - 1].Text is not ("." or ":" or "local" or "function");
            if (t[i].Kind == 'n' && first && t[i].Text is "io" or "debug" && t[i + 1].Text == ".") return (t[i].Line, $"{t[i].Text} doesn't exist inside the game.");
            if (t[i].Kind == 'n' && t[i].Text == "require" && first && t[i + 1].Text == "(") return (t[i].Line, "require doesn't exist inside the game. All scripts of a mod are loaded by themselves.");
            if (t[i].Text != "CBM" || t[i + 1].Text != "." || t[i + 2].Kind != 'n' || !first) continue;
            var name = t[i + 2].Text; if (functions.Contains(name) || own.Contains(name)) continue;
            if (functions.Select(f => (f, D: Distance(f.ToLowerInvariant(), name.ToLowerInvariant()))).Where(x => x.D <= 2 && x.D < name.Length / 2).OrderBy(x => x.D).FirstOrDefault().f is { } close) return (t[i].Line, $"CBM.{name} doesn't exist. Did you mean CBM.{close}?");
        }
        return null;
    }
    static int Distance(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++) { int p = d[0]; d[0] = i; for (int j = 1; j <= b.Length; j++) { int n = Math.Min(Math.Min(d[j], d[j - 1]) + 1, p + (a[i - 1] == b[j - 1] ? 0 : 1)); p = d[j]; d[j] = n; } }
        return d[b.Length];
    }
}
