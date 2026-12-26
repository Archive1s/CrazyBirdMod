using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace CrazyBirdMod.Core;

/// <summary>Turns JSON into Lua source and reads the table data out of compiled Lua 5.1 files such as levels.</summary>
public static class Lua
{
    static readonly HashSet<string> Words = new("and break do else elseif end false for function if in local nil not or repeat return then true until while".Split(' '));

    public static string Str(string s)
    {
        var b = new StringBuilder("\"");
        foreach (byte c in Encoding.UTF8.GetBytes(s ?? ""))
        {
            if (c == '\\' || c == '"') b.Append('\\').Append((char)c);
            else if (c < 32 || c > 126) b.Append('\\').Append(c.ToString("000"));
            else b.Append((char)c);
        }
        return b.Append('"').ToString();
    }
    public static string Num(double d) => double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "0";
    static bool Ident(string k) => k.Length > 0 && !char.IsDigit(k[0]) && k.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_')) && !Words.Contains(k);

    public static string From(JsonNode n)
    {
        var b = new StringBuilder(); Write(b, n); return b.ToString();
    }
    static void Write(StringBuilder b, JsonNode n)
    {
        switch (n)
        {
            case null: b.Append("nil"); break;
            case JsonArray a:
                b.Append('{');
                foreach (var x in a) { Write(b, x); b.Append(','); }
                b.Append('}'); break;
            case JsonObject o:
                b.Append('{');
                foreach (var (k, v) in o)
                {
                    if (v is null) continue;
                    b.Append(Ident(k) ? k : "[" + Str(k) + "]").Append('='); Write(b, v); b.Append(",\n");
                }
                b.Append('}'); break;
            default:
                var val = n.AsValue();
                if (val.TryGetValue(out bool t)) b.Append(t ? "true" : "false");
                else if (val.TryGetValue(out string s)) b.Append(Str(s));
                else if (val.TryGetValue(out double d)) b.Append(Num(d));
                else b.Append(Num(double.Parse(n.ToJsonString(), CultureInfo.InvariantCulture)));
                break;
        }
    }

    // ---- compiled chunks -----------------------------------------------------------------

    sealed class Tbl { public readonly Dictionary<object, object> M = new(); }

    /// <summary>Runs the straight-line main function of a compiled data file and returns its globals.</summary>
    public static JsonObject ReadData(byte[] bc)
    {
        if (bc.Length < 12 || bc[0] != 0x1b || bc[1] != 'L') throw new InvalidDataException("Not compiled Lua.");
        int p = 12;
        int I() { int v = BitConverter.ToInt32(bc, p); p += 4; return v; }
        string S() { int n = I(); if (n == 0) return null; var s = Encoding.UTF8.GetString(bc, p, n - 1); p += n; return s; }
        S(); I(); I(); p += 4;
        var code = new uint[I()];
        for (int i = 0; i < code.Length; i++) code[i] = (uint)I();
        var k = new object[I()];
        for (int i = 0; i < k.Length; i++)
        {
            byte t = bc[p++];
            k[i] = t switch { 0 => null, 1 => bc[p++] != 0, 3 => Single(), 4 => S(), _ => throw new InvalidDataException("Bad constant.") };
        }
        object Single() { var f = BitConverter.ToSingle(bc, p); p += 4; return (double)f; }

        var g = new Tbl(); var r = new object[256];
        object RK(int x) => (x & 256) != 0 ? k[x & 255] : r[x];
        for (int pc = 0; pc < code.Length; pc++)
        {
            uint ins = code[pc]; int op = (int)(ins & 63), a = (int)(ins >> 6 & 255), c = (int)(ins >> 14 & 511), b = (int)(ins >> 23), bx = (int)(ins >> 14);
            switch (op)
            {
                case 0: r[a] = r[b]; break;
                case 1: r[a] = k[bx]; break;
                case 2: r[a] = b != 0; if (c != 0) pc++; break;
                case 3: for (int i = a; i <= b; i++) r[i] = null; break;
                case 5: r[a] = g.M.GetValueOrDefault(k[bx]); break;
                case 6: r[a] = r[b] is Tbl t6 && RK(c) is { } k6 ? t6.M.GetValueOrDefault(k6) : null; break;
                case 7: if (r[a] != null) g.M[k[bx]] = r[a]; break;
                case 9: if (r[a] is Tbl t9 && RK(b) is { } k9 && RK(c) is { } v9) t9.M[k9] = v9; break;
                case 10: r[a] = new Tbl(); break;
                case 18: r[a] = r[b] is double d ? -d : null; break;
                case 34:
                    if (c == 0) c = (int)code[++pc];
                    if (r[a] is Tbl t34 && b > 0) for (int i = 1; i <= b; i++) if (r[a + i] != null) t34.M[(double)((c - 1) * 50 + i)] = r[a + i];
                    break;
                case 30: pc = code.Length; break;
                default: throw new InvalidDataException($"This script contains code (opcode {op}), not just data.");
            }
        }
        return (JsonObject)Json(g, true);
    }

    static JsonNode Json(object o, bool forceObject = false)
    {
        switch (o)
        {
            case null: return null;
            case string s: return JsonValue.Create(s);
            case bool b: return JsonValue.Create(b);
            case double d: return JsonValue.Create(Math.Round(d, 6));
        }
        var t = (Tbl)o;
        if (!forceObject && t.M.Count > 0 && t.M.Keys.All(x => x is double) && Enumerable.Range(1, t.M.Count).All(i => t.M.ContainsKey((double)i)))
            return new JsonArray(Enumerable.Range(1, t.M.Count).Select(i => Json(t.M[(double)i])).ToArray());
        var r = new JsonObject();
        foreach (var (k, v) in t.M) r[k is double n ? Num(n) : k.ToString()] = Json(v);
        return r;
    }
}
