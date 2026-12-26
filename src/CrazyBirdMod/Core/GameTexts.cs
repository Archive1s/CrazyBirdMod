using System.IO;

namespace CrazyBirdMod.Core;

/// <summary>Everything the game says, in English.</summary>
public static class GameTexts
{
    static Dictionary<string, string> all; static string from;
    public static Dictionary<string, string> Of(string gamePath)
    {
        if (all != null && from == gamePath) return all;
        all = new(); from = gamePath; var file = Path.Combine(from ?? "", "data", "localization", "TEXTS_BASIC.dat"); if (!File.Exists(file)) return all;
        var d = File.ReadAllBytes(file); int p = 18; List<string> ids = null;
        string S() { int n = d[p] << 8 | d[p + 1]; var s = System.Text.Encoding.UTF8.GetString(d, p + 2, n); p += 2 + n; return s; }
        while (p < d.Length - 8)
        {
            var tag = System.Text.Encoding.ASCII.GetString(d, p, 4); int size = d[p + 4] << 24 | d[p + 5] << 16 | d[p + 6] << 8 | d[p + 7], next = p + 8 + size; p += 8;
            if (tag == "LIDS") { int n = d[p] << 8 | d[p + 1]; p += 2; ids = Enumerable.Range(0, n).Select(_ => S()).ToList(); }
            else if (tag == "TXGP" && ids != null) { foreach (var id in ids) all[id] = S(); break; } // the first language is English
            p = next;
        }
        return all;
    }
}
