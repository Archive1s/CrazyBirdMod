namespace CrazyBirdMod.Core;

/// <summary>A small level to try out one bird, enemy, block or scenery.</summary>
public static class Arena
{
    static double Height(string type) => Catalog.Blocks.TryGetValue(Game.Same(type), out var b) && b.H > 0 ? b.H : .4;
    static double Width(string type) => Catalog.Blocks.TryGetValue(Game.Same(type), out var b) && b.W > 0 ? b.W : .4;

    /// <summary>kind is birds, enemies, blocks or themes; id is a reference such as "bird:meteor".</summary>
    public static Level For(string kind, string id, double width = .4, double height = .4, string theme = null)
    {
        var l = new Level { Name = "Test", Theme = theme ?? Game.Now.Scenery, Birds = kind == "birds" ? Enumerable.Repeat(id, 5).ToList() : new[] { "QuiGon", "Yoda", "ObiWan", "Chewbacca", "QuiGon" }.Select(Game.Same).ToList() };
        void Put(string type, double x, double y, double angle = 0) => l.Objects.Add(new LevelObject { Type = Game.Same(type), X = x, Y = y, Angle = angle });
        // A hut: two posts, a roof and whoever lives inside.
        void Hut(double x, double floor, string wall, string roof, string inside)
        {
            double post = Width(wall), plank = Height(roof);
            Put(wall, x - .35, floor - post / 2, Math.PI / 2); Put(wall, x + .35, floor - post / 2, Math.PI / 2); Put(roof, x, floor - post - plank / 2);
            if (inside != null) Put(inside, x, floor - .18);
        }
        const string pig = "LEVELGOAL_PIG_BATTLEDROID", big = "LEVELGOAL_PIG_TUSKENRAIDER";
        string who = kind == "enemies" ? id : pig;
        if (kind == "blocks")
        {
            double w = Math.Max(.1, width), h = Math.Max(.1, height); int high = (int)Math.Clamp(Math.Round(1.6 / h), 1, 6);
            for (int i = 0; i < high; i++) { Put(id, 4.2, -h * (i + .5)); Put(id, 4.2 + Math.Max(w, .5) + .25, -h * (i + .5)); }
            Put(pig, 4.2 + w / 2 + .3, -.18); Hut(6.6, 0, "BLOCK_WOOD_1X8_1", "BLOCK_WOOD_1X10_1", big); Put(id, 6.6, -.9 - h / 2); Put("BLOCK_TNT_3X3", 7.5, -.15);
        }
        else
        {
            Hut(4.2, 0, "BLOCK_WOOD_1X8_1", "BLOCK_WOOD_1X10_1", who); Hut(4.2, -.9, "BLOCK_LIGHT_1X4_1", "BLOCK_WOOD_1X10_1", null);
            Hut(5.7, 0, "BLOCK_ROCK_1X8_1", "BLOCK_ROCK_1X10_1", who); Hut(5.7, -.9, "BLOCK_LIGHT_1X8_1", "BLOCK_LIGHT_1X10_1", kind == "enemies" ? id : big);
            Put("BLOCK_TNT_3X3", 6.9, -.15); Put("BLOCK_ROCK_4X4_1", 7.4, -.2); Put("BLOCK_WOOD_4X4_1", 7.4, -.6); Put(who, 7.4, -.98);
        }
        return l;
    }
}
