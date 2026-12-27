using System.IO;
using System.Text.Json.Nodes;
using CrazyBirdMod.Core;
using CrazyBirdMod.UI;
using Out = System.Console;
using static CrazyBirdMod.Commands.Shared;

namespace CrazyBirdMod.Commands;

/// <summary>Finding out what there is and how things work.</summary>
static class LookCommands
{
    static readonly string[] Kinds = { "birds", "enemies", "blocks", "buildings", "scenery", "surfaces", "music", "sounds", "powers", "behaviours", "tools", "actions", "levels" };
    public static readonly Command[] All =
    {
        new("Find out", "guide", "[topic]", "How to make levels, mods and scripts, with examples", "", Guide, "Topics: " + string.Join(", ", Topics().Select(t => t.Name)) + "."),
        new("Find out", "list", "<what> [words]", "Everything there is, by name", "mod=", List, "What: " + string.Join(", ", Kinds) + ".\nWords narrow it down: cbm list blocks tatooine\n  --mod <mod>        also lists what this mod adds, the way its own levels call it"),
        new("Find out", "info", "<name>", "Everything about one bird, enemy, block, scenery or power", "mod=", Info),
    };

    static List<(string Name, string Text)> Topics() => System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("guide.")).Select(n => n[6..]).OrderBy(n => n == "start" ? "" : n, StringComparer.Ordinal).Select(n => (n, "")).ToList();
    /// <summary>What differs between the games stands in the guide as [[Star Wars II||Seasons]], in the order of the list of games.</summary>
    static string ForGame(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\[\[(.*?)\]\]", m => { var l = m.Groups[1].Value.Split("||"); return l[Math.Clamp(Array.IndexOf(Game.All, Game.Now), 0, l.Length - 1)]; }, System.Text.RegularExpressions.RegexOptions.Singleline);
    static int Guide(Args a)
    {
        var name = a.Maybe()?.ToLowerInvariant() ?? "start"; a.Done(); var t = Topics().FirstOrDefault(x => x.Name == name || x.Name.StartsWith(name)).Name;
        if (t == null) throw new UsageException($"There is no topic called {name}."); var text = ForGame(Catalog.Resource("guide." + t).Replace("\r", ""));
        if (t == "scripts") text += "\n\nREADY-MADE EXAMPLES\n" + string.Concat(ScriptHelp.Examples.Select(e => $"\n---- {e.Name}: {e.About}\n{e.Code.Trim()}\n"));
        if (a.Json) Program.Print(new JsonObject { ["ok"] = true, ["topic"] = t, ["text"] = text }); else Out.WriteLine(text.TrimEnd()); return 0;
    }

    sealed record Row(string Name, string About, string Group, string Id);
    static IEnumerable<Row> Rows(string kind, Mod mod)
    {
        string Low(string s) => s.ToLowerInvariant();
        IEnumerable<Row> Own(string folder, string one) => mod == null ? [] : mod.Items(folder).Select(f => new Row(Title(f), Json.ReadObject(f).Text("about", ""), mod.Name, $"{one}:{Path.GetFileNameWithoutExtension(f)}"));
        switch (kind)
        {
            case "birds": return Own("birds", "bird").Concat(Catalog.Characters.Select(c => new Row(c.Name, Power(c.Id), !Game.Now.Sides ? "Birds" : c.Dark ? "Dark side (pigs)" : "Light side (birds)", c.Id)));
            case "enemies": { var p = Painter(null); return Own("enemies", "enemy").Concat(Names.Enemies.Select(b => new Row(Low(Names.Of(b.Name)), Sized(p, b), Names.Kind(b) + (!Game.Now.Sides ? "" : Names.Kind(b) switch { "Pigs" => ", for the light side", "Birds" => ", for the dark side", _ => "" }), b.Name))); }
            case "blocks": { var p = Painter(null); return Own("blocks", "block").Concat(Names.Blocks.Select(b => new Row(Low(Names.Of(b.Name)), Sized(p, b), Names.Group(b), b.Name))).Concat(Names.Special.Where(s => Catalog.Blocks.ContainsKey(s.Id)).Select(s => new Row(Low(s.Name), s.About, "Special", s.Id))); }
            case "buildings": return Architect.Kinds.Select(k => new Row(k.Id, k.Name, "Ready-made", k.Id)).Concat(Directory.Exists(Stamp.Folder) ? Directory.EnumerateFiles(Stamp.Folder, "*.json").Select(f => new Row(Low(Path.GetFileNameWithoutExtension(f)), Json.ReadObject(f).Text("structure", ""), "Saved in the editor", Path.GetFileNameWithoutExtension(f))) : []);
            case "scenery": return Own("themes", "theme").Concat(Catalog.Themes.Select(t => new Row(Catalog.ThemeName(t), "", "Sceneries", t)));
            case "surfaces": return LevelText.SurfaceNames.Select(t => new Row(LevelText.ShortSurface(t), "", "For ground pieces", t));
            case "music": return (mod?.Sounds ?? []).Select(f => new Row(Path.GetFileNameWithoutExtension(f), "", mod.Name, ModStore.Slug(Path.GetFileNameWithoutExtension(f)))).Concat(Names.Tunes.Select(t => new Row(Names.Tune(t), "", "Music", t)));
            case "sounds": return Catalog.Sounds.Keys.Select(s => new Row(s, "", Names.SoundGroup(s), s));
            case "powers": return Library.Powers.Select(p => new Row(p.Id, $"{p.Name}: {p.About}", "Bird powers", p.Id)).Concat(Library.Own(mod, "birds").Select(p => new Row(p.Id, $"{p.Name}: {p.About}", mod?.Name, p.Id)));
            case "behaviours": return new[] { ("Enemy behaviours", Library.Enemies, "enemies"), ("Block behaviours", Library.Blocks, "blocks") }.SelectMany(g => g.Item2.Concat(Library.Own(mod, g.Item3)).Select(b => new Row(b.Id, $"{b.Name}: {b.About}{(b.Settings.Count > 0 ? $" [{string.Join(", ", b.Settings.Select(s => $"{s.Id}={s.Default}"))}]" : "")}", g.Item1, b.Id)));
            case "tools": return Features.All.Select(f => new Row(f.Id, $"{f.Name}. {f.About} {(f.Choices != null ? $"({string.Join(", ", f.Choices.Take(12))}{(f.Choices.Length > 12 ? ", ..." : "")})" : f.IsToggle ? "(on or off)" : $"({N(f.Min)} to {N(f.Max)}, normally {N(f.Default)})")}{(Shared.Profile.Features.TryGetValue(f.Id, out var v) ? $"  NOW {v}" : "")}", f.Group, f.Id));
            case "actions": return Features.Actions.Select(x => new Row(x.Id, $"{x.Name}. {x.About}.", "Things to do in a running level", x.Id));
            case "levels":
            {
                var mine = Mods.SelectMany(m => m.Items("levels").Select(f => new Row($"{m.Id}/{Path.GetFileNameWithoutExtension(f)}", Title(f), m.Name, f))); var game = Originals.All.GroupBy(l => l.Id[..l.Id.IndexOf('/')]).SelectMany(g => g.Select((l, i) => Catalog.LevelNames.TryGetValue(l.Id, out var called) ? new Row(LevelCommands.Short(l.Chapter, called), "", l.Chapter, l.Id) : new Row(Path.GetFileName(l.Id), $"{Short(g.Key)}-{i + 1}", l.Chapter, l.Id))); return mine.Concat(game);
            }
            default: throw new UsageException($"I can't list {kind}.");
        }
    }
    static string Short(string chapter) { var p = chapter.Split('_'); return (p[1] == "bonus" ? "B" : p[1]) + (p[2] == "dark" ? "D" : "L"); }
    static string Sized(Painter p, BlockInfo b) { var k = p.GetLook(b.Name); if (k == null || !k.Round && k.Outline == null) return ""; if (k.Round) return $"ball {N(k.Radius * 2)}{(b.Fixed ? ", fixed" : "")}"; var r = Shapes.Bounds(k.Outline); return $"{N(r.Width)} x {N(r.Height)}{(b.Fixed ? ", fixed" : "")}{(b.Ghost ? ", only for show" : "")}{(b.Explodes && b.Name.Contains("TNT") ? ", explodes" : "")}"; }
    static readonly Dictionary<string, string> Abilities = new()
    {
        ["ragdoll afterburner"] = "speeds up on a vehicle", ["sword"] = "lightsaber", ["yoda sword"] = "spins from target to target", ["multisword"] = "several lightsabers", ["saber boomerang"] = "throws a lightsaber that comes back",
        ["robot 3cpo"] = "falls apart into pieces", ["robot r2d2"] = "electric shock", ["lazer shot"] = "blaster shot", ["tongue swing"] = "swings on something", ["bomb"] = "Force push", ["vader force"] = "lifts things with the Force",
        ["gravity disruptor"] = "pulls things together", ["multi split"] = "splits up", ["three split explosion"] = "splits into three", ["rocket launcher"] = "missile", ["force lightning"] = "lightning", ["sniper"] = "aimed shot",
    };
    static string Power(string id)
    {
        if (Game.Now == Game.Seasons) return id switch
        {
            "Red" => "no power, only a loud shout", "Blues" => "splits into three", "Chuck" => "speeds up", "Bomb" => "explodes", "Matilda" => "drops an egg bomb", "Hal" => "comes back like a boomerang", "Terence" => "very large and heavy", "Bubbles" => "blows up like a balloon",
            "Stella" => "lifts things in bubbles", "Wingman" => "large and strong", _ => "",
        };
        if (Catalog.Blocks.GetValueOrDefault(Catalog.Characters.First(c => c.Id == id).Def)?.Ability is not { } ability) return "";
        var s = Catalog.Pretty(ability.Replace("ABILITY_", "").Replace("_BIG", "")).ToLowerInvariant(); return Abilities.GetValueOrDefault(s, s);
    }

    static string Kind(string s)
    {
        s = s.ToLowerInvariant(); s = s switch { "bird" or "characters" or "character" or "pigs" => "birds", "enemy" => "enemies", "block" or "pieces" or "piece" or "objects" => "blocks", "building" or "structures" => "buildings", "sceneries" or "themes" or "theme" or "backgrounds" => "scenery", "surface" => "surfaces", "tunes" or "songs" => "music", "sound" => "sounds", "power" or "abilities" => "powers", "behaviour" or "behaviors" or "behavior" => "behaviours", "tool" or "features" or "cheats" => "tools", "action" => "actions", "level" => "levels", _ => s };
        return Kinds.Contains(s) ? s : throw new UsageException($"I can't list {s}. There are {string.Join(", ", Kinds)}.");
    }
    static int List(Args a)
    {
        var kind = Kind(a.Next("what to list: " + string.Join(", ", Kinds))); var words = a.Rest(); var mod = a["mod"] is { } m ? Mod(m) : null;
        var rows = Rows(kind, mod).Where(r => words.All(w => $"{r.Name} {r.About} {r.Group} {r.Id}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (a.Json) { Program.Print(new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["name"] = r.Name, ["about"] = r.About, ["group"] = r.Group, ["id"] = r.Id }).ToArray())); return rows.Count > 0 ? 0 : 1; }
        if (rows.Count == 0) { Out.Error.WriteLine($"No {kind} with {string.Join(" ", words)}."); return 1; }
        int wide = Math.Min(44, rows.Max(r => r.Name.Length)); foreach (var g in rows.GroupBy(r => r.Group)) { Out.WriteLine($"{g.Key}"); foreach (var r in g) Out.WriteLine($"  {r.Name.PadRight(wide)}{(r.About == "" ? "" : "  " + r.About)}".TrimEnd()); } return 0;
    }

    static int Info(Args a)
    {
        var name = string.Join(' ', a.Rest()); if (name == "") throw new UsageException("What do you want to know about?"); var mod = a["mod"] is { } m ? Mod(m) : null; if (mod == null && name.IndexOf('/') is > 0 and var cut && !name.Contains(':') && Mods.Any(x => x.Id == name[..cut])) { mod = Mod(name[..cut]); name = name[(cut + 1)..]; } var find = Finder(mod); var o = new JsonObject(); var p = Painter(mod);
        void Mat(BlockInfo b) { if (b.Material != null && Catalog.Materials.TryGetValue(b.Material, out var t)) o["material"] = new JsonObject(t.Select(x => KeyValuePair.Create(x.Key, (JsonNode)x.Value)).Prepend(KeyValuePair.Create("name", (JsonNode)b.Material))); if (b.Strength > 0) o["toughness"] = b.Strength; }
        if (find.Bird(name) is { } bird && !bird.Contains(':'))
        {
            var c = Catalog.Characters.First(x => x.Id == bird); o["kind"] = "bird"; o["name"] = c.Name; o["id"] = c.Id; if (Game.Now.Sides) o["side"] = c.Dark ? "dark" : "light"; o["power"] = Power(c.Id); Mat(Catalog.Blocks[c.Def]); o["size"] = Sized(p, Catalog.Blocks[c.Def]);
        }
        else if (find.Piece(name) is { } piece && !piece.Contains(':'))
        {
            var b = Catalog.Blocks[piece]; o["kind"] = b.Goal ? "enemy" : b.Material == "sensor" ? "region" : "block"; o["name"] = Names.Of(piece); o["id"] = piece; o["size"] = Sized(p, b); if (!b.Goal) o["group"] = Names.Group(b); o["fixed"] = b.Fixed; if (Names.Special.FirstOrDefault(s => s.Id == piece).About is { } about) o["about"] = about; Mat(b); if (b.Extras != null) o["settings"] = b.Extras.DeepClone();
        }
        else if (find.Scenery(name) is { } scene && !scene.Contains(':')) { var s = Catalog.Scenery[scene]; o["kind"] = "scenery"; o["name"] = Catalog.ThemeName(scene); o["id"] = scene; o["music"] = s.Music; o["surface"] = LevelText.ShortSurface(s.Texture); o["water"] = s.Back.Concat(s.Front).Any(l => l.Tide); }
        else if ((find.Bird(name) ?? find.Piece(name) ?? find.Scenery(name)) is { } own)
        {
            int at = own.IndexOf(':'); var path = own[(at + 1)..].Split('/'); var from = path.Length == 2 ? Mod(path[0]) : mod; var folder = own[..at] switch { "bird" => "birds", "enemy" => "enemies", "block" => "blocks", _ => "themes" }; o["kind"] = own[..at]; o["id"] = own; o["file"] = Path.Combine(from.Dir, folder, path[^1] + ".json"); o["settings"] = Json.ReadObject(o["file"].GetValue<string>());
        }
        else if (Library.Powers.Concat(Library.Enemies).Concat(Library.Blocks).FirstOrDefault(b => b.Id.Equals(name, StringComparison.OrdinalIgnoreCase) || b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } way)
        {
            o["kind"] = Library.Powers.Contains(way) ? "bird power" : Library.Enemies.Contains(way) ? "enemy behaviour" : "block behaviour"; o["name"] = way.Name; o["id"] = way.Id; o["about"] = way.About; if (way.Settings.Count > 0) o["settings"] = new JsonArray(way.Settings.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["about"] = s.Label, ["normal"] = s.Default, ["min"] = s.Min, ["max"] = s.Max }).ToArray());
        }
        else if (Features.All.FirstOrDefault(f => f.Id == name.ToLowerInvariant()) is { } tool) { o["kind"] = "tool"; o["name"] = tool.Name; o["id"] = tool.Id; o["about"] = tool.About; }
        else throw new ModException($"I don't know {name}.{find.Like("piece", name)}{find.Like("bird", name)}");
        if (a.Json) { Program.Print(o); return 0; } void Show(JsonObject x, string pad) { foreach (var (k, v) in x) { if (v is JsonObject inner) { Out.WriteLine($"{pad}{k}:"); Show(inner, pad + "  "); } else if (v is JsonArray list) { Out.WriteLine($"{pad}{k}:"); foreach (var i in list) Out.WriteLine($"{pad}  {(i is JsonObject io ? string.Join(", ", io.Select(e => $"{e.Key} {e.Value}")) : i)}"); } else if (v != null) Out.WriteLine($"{pad}{k,-12} {(v is JsonValue j && j.TryGetValue(out bool yes) ? yes ? "yes" : "no" : v)}"); } }
        Show(o, ""); return 0;
    }
}
