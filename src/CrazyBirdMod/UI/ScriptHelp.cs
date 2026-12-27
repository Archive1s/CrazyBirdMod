using System.Globalization;
using System.Text.RegularExpressions;
using CrazyBirdMod.Core;

namespace CrazyBirdMod.UI;

public sealed record Snippet(string Group, string Name, string About, string Code);

/// <summary>What the script editor offers: whole scripts to start from, and single pieces to paste.</summary>
public static class ScriptHelp
{
    // §1.5 is a length or a speed. Games count differently, so it becomes 15 in Seasons. Objects of Star Wars II turn into the ones that are like them.
    static Snippet S(string group, string name, string about, string code) => new(group, name, Here(about), Here(code.Trim('\r', '\n').ReplaceLineEndings("\n") + "\n"));
    static string Here(string s) => Regex.Replace(Regex.Replace(s, @"§(-?[\d.]+)", m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * Game.Now.Unit).ToString("0.###", CultureInfo.InvariantCulture)),
        @"\bBLOCK_[A-Z0-9_]+\b", m => Game.Same(m.Value) is { Length: > 0 } id ? id : Game.Same("BLOCK_LIGHT_2X2_1"));

    public static readonly Snippet[] Examples =
    {
        S(null, "Empty", "Start from nothing.", """
            -- This runs once when the game starts. CBM.log shows up on the Live page.
            CBM.log("Hello from my mod")
            """),
        S(null, "New power", "A power you can pick for any bird of this mod.", """
            -- Pick it in the bird editor under Power. The first line has to stay on one line.
            -- Id, name, what it does, sound, badge.
            CBM.addPower("boing", "Boing", "Hops up, then shoots to where you clicked", "birds_R2D2_special_activate_1", "ABILITY_SPIN_LIGHT", function(bird, x, y, k)
              -- bird is the flying bird, x and y the place you clicked, k the power strength (1 is normal)
              CBM.setVelocity(bird, 0, §-3)
              CBM.particles("gravityBuff", bird.x, bird.y, 8)
              CBM.after(0.35, function()
                if not CBM.alive(bird) then return end
                local dx, dy = x - bird.x, y - bird.y
                local d = math.max(§0.1, math.sqrt(dx * dx + dy * dy))
                CBM.setVelocity(bird, dx / d * §4 * k, dy / d * §4 * k)
              end)
            end)
            """),
        S(null, "New enemy behaviour", "Something enemies of this mod can do.", """
            -- Pick it in the enemy editor under Behaviour. The settings show up there as sliders:
            -- name=normal:lowest:highest Label, separated by semicolons.
            CBM.addEnemyBehaviour("dodge", "Dodges", "Jumps away when a bird comes close", "reach=§1.5:§0.5:§5 Distance; jump=§2.5:§0.5:§4 Jump height", {
              -- o is the enemy, c its settings, dt the seconds since last time, m a table to remember things in
              start = function(o, c, m)
                m.wait = 0
              end,
              update = function(o, c, dt, m)
                m.wait = m.wait - dt
                local bird = flyingBird
                if m.wait <= 0 and CBM.alive(bird) and math.abs(bird.x - o.x) < c.reach and math.abs(bird.y - o.y) < c.reach then
                  m.wait = 1
                  CBM.push(o, bird.x < o.x and §1 or §-1, -c.jump)
                end
              end,
              hit = function(o, c, m, other, force)
                -- other touched it
              end,
              gone = function(o, c, m)
                CBM.particles("iceExplosion", o.x, o.y, 3)
              end,
            })
            """),
        S(null, "New block behaviour", "Something blocks of this mod can do.", """
            -- Pick it in the block editor under Behaviour.
            CBM.addBlockBehaviour("bell", "Bell", "Gives points every time a bird hits it", "points=1000:100:5000 Points", {
              hit = function(o, c, m, other, force)
                if other.controllable then
                  addScore(c.points, o.x, o.y)
                  CBM.play("star_1")
                  CBM.paint(0.4, function(p) CBM.ring(o.x, o.y, §1 * p, 5, 255, 220, 90, 255 * (1 - p)) end)
                end
              end,
            })
            """),
        S(null, "Boss with two phases", "An enemy that gets angry at half health.", """
            CBM.addEnemyBehaviour("angry", "Gets angry", "Changes its attack at half health", "every=3:1:8 Seconds between attacks", {
              start = function(o, c, m)
                m.full, m.t = o.strength, 0
              end,
              update = function(o, c, dt, m)
                if not m.angry and o.strength < m.full / 2 then
                  m.angry = true
                  CBM.toast("Now it is angry")
                  CBM.shockwave(o.x, o.y, 0.8, §2)
                end
                m.t = m.t + dt
                if m.t > c.every then
                  m.t = 0
                  if m.angry then
                    for i = -1, 1 do CBM.spawn("BLOCK_TNT_3X3", o.x - §0.6, o.y - §0.6, { vx = §-1.5 + i * §0.7, vy = §-2.5 }) end
                  else
                    CBM.spawn("BLOCK_ROCK_2X2_1", o.x - §0.5, o.y - §0.5, { vx = §-2, vy = §-2 })
                  end
                end
              end,
            })
            """),
        S(null, "Do something with a key", "K makes an explosion at the mouse.", """
            CBM.on("update", function(dt)
              if CBM.inLevel() and keyPressed.K then
                local x, y = CBM.cursorWorld()
                CBM.explode(x, y, 1, §1.5)
              end
            end)
            """),
        S(null, "Do something every few seconds", "Drops a block on the enemies.", """
            CBM.on("update", function(dt)
              if CBM.inLevel() and CBM.every("my_rain", 4, dt) then
                local enemy = CBM.nearestEnemy(§6, §-1)
                if enemy then CBM.spawn("BLOCK_WOOD_2X2_1", enemy.x, enemy.y - §3) end
              end
            end)
            """),
        S(null, "Combo counter", "Extra points for quick hits, with text on the screen.", """
            local combo, left = 0, 0

            CBM.on("levelStart", function() combo, left = 0, 0 end)

            CBM.on("enemyDestroyed", function(enemy)
              combo, left = combo + 1, 2
              if combo > 1 then addScore(500 * combo, enemy.x, enemy.y) end
            end)

            CBM.on("update", function(dt)
              left = left - dt
              if left <= 0 then combo = 0 end
            end)

            CBM.on("draw", function()
              if combo > 1 then CBM.text("Combo " .. combo, screenWidth / 2, screenHeight * 0.16, 1, "HCENTER") end
            end)
            """),
        S(null, "Rules for one level", "Changes gravity in a level of this mod.", """
            CBM.on("levelStart", function(name)
              if name ~= "mymod_mylevel" then return end -- the mod's folder name, _, and the level's file name
              CBM.setGravityFactor(0.4)
              CBM.toast("Low gravity")
            end)
            """),
        S(null, "Remember something", "Counts how many levels were played.", """
            local save = CBM.store("counts")

            CBM.on("levelStart", function()
              save.levels = (save.levels or 0) + 1
              CBM.saveStore()
              CBM.toast("Levels played: " .. save.levels)
            end)
            """),
        S(null, "Change every block", "Makes all wood bouncy.", """
            -- Runs when the game has read its lists of objects, before any level starts.
            CBM.on("data", function(blockTable)
              for name, block in pairs(blockTable.blocks) do
                if (block.material or block.materialName) == "wood" then block.restitution = 0.9 end
              end
            end)
            """),
        S(null, "Change a function of the game", "Doubles every score.", """
            -- orig is the game's own function. Call it, or leave it out to replace it.
            CBM.hook("addScore", function(orig, score, ...)
              return orig(score * 2, ...)
            end)
            """),
    };

    public static readonly Snippet[] Parts =
    {
        S("When", "A level starts", "name is the level's name.", """
            CBM.on("levelStart", function(name)

            end)
            """),
        S("When", "A level ends", "Also when the player leaves it.", """
            CBM.on("levelEnd", function(name)

            end)
            """),
        S("When", "A bird is launched", "", """
            CBM.on("launch", function(bird)

            end)
            """),
        S("When", "A bird uses its power", "", """
            CBM.on("ability", function(bird)

            end)
            """),
        S("When", "A bird hits something", "force tells how hard.", """
            CBM.on("birdHit", function(bird, other, force)

            end)
            """),
        S("When", "An enemy is destroyed", "", """
            CBM.on("enemyDestroyed", function(enemy)

            end)
            """),
        S("When", "Every frame", "dt is the time since the last one, about 0.017 seconds.", """
            CBM.on("update", function(dt)
              if CBM.inLevel() then

              end
            end)
            """),
        S("When", "The screen is drawn", "Text and shapes only show when they are drawn here.", """
            CBM.on("draw", function()

            end)
            """),
        S("When", "A level file is read", "Change it before anything is built.", """
            CBM.on("levelFile", function(level)
              for name, object in pairs(level.world) do
                -- object.definition, object.x, object.y, object.angle
              end
            end)
            """),
        S("When", "The game has read its objects", "Change numbers of any block, enemy or bird.", """
            CBM.on("data", function(blockTable)
              local bird = blockTable.blocks.BLOCK_WOOD_2X2_1
            end)
            """),
        S("When", "A key is pressed", "Letters, F2 to F12, SPACE, LEFT, RIGHT, UP, DOWN. keyHold tells if it is held.", """
            if keyPressed.K then

            end
            """),

        S("Do", "Explosion", "x, y, power, reach", "CBM.explode(x, y, 1, §1.2)"),
        S("Do", "Shockwave", "x, y, strength, reach, damage", "CBM.shockwave(x, y, 1, §2, 30)"),
        S("Do", "Lightning", "Jumps between enemies. x, y, how many, damage, reach", "CBM.lightning(x, y, 3, 40, §4)"),
        S("Do", "Laser beam", "Start, direction, length, damage, width", "CBM.beam(x, y, 1, 0, §8, 40, §0.1)"),
        S("Do", "Black hole", "x, y, strength, reach, seconds, blast at the end", "CBM.blackHole(x, y, 1, §2.5, 2, 1)"),
        S("Do", "Freeze everything nearby", "x, y, reach", "CBM.freezeArea(x, y, §1.5)"),
        S("Do", "Turn gravity around", "Seconds", "CBM.gravityFlip(2)"),
        S("Do", "Change gravity", "1 is normal, 0 none, -1 upside down.", "CBM.setGravityFactor(0.5)"),
        S("Do", "Slow motion", "Speed, seconds", "CBM.slowTime(0.3, 2)"),
        S("Do", "Shake the camera", "Strength, seconds", "CBM.shake(1, 0.4)"),
        S("Do", "Use a power", "Any ready-made power: its id, the bird, a place, strength", """CBM.usePower("shockwave", bird, bird.x, bird.y, 1)"""),
        S("Do", "Add points", "Shows the number at that place.", "addScore(5000, x, y)"),

        S("Objects", "Create something", "A block of the game, or enemy:, block: or bird: and its name.", """local object = CBM.spawn("BLOCK_TNT_3X3", x, y, { vx = 0, vy = §-1, life = 10 })"""),
        S("Objects", "Add a bird to the queue", "", $"""CBM.addBird("{Game.Same("Yoda")}")"""),
        S("Objects", "Push", "The speed is added. Down and right are positive.", "CBM.push(object, §1, §-2)"),
        S("Objects", "Set the speed", "Nothing gets faster than about " + (Game.Now == Game.StarWars ? "4.8" : "60") + ".", "CBM.setVelocity(object, §3, §-1)"),
        S("Objects", "Read the speed", "", "local vx, vy = CBM.velocity(object)"),
        S("Objects", "Damage", "Breaks it when nothing is left.", "CBM.hurt(object, 50)"),
        S("Objects", "Remove", "", "destroyObject(object.name)"),
        S("Objects", "Is it still there?", "Check this before using an object later.", """
            if CBM.alive(object) then

            end
            """),
        S("Objects", "Everything nearby", "d is the distance, dx and dy point away from the middle.", """
            CBM.near(x, y, §1.5, function(object, d, dx, dy)

            end)
            """),
        S("Objects", "Every enemy", "", """
            CBM.eachEnemy(function(enemy)

            end)
            """),
        S("Objects", "Nearest enemy", "Nothing when there is none.", "local enemy, distance = CBM.nearestEnemy(x, y)"),
        S("Objects", "Under the mouse", "", """
            local x, y = CBM.cursorWorld()
            local object = CBM.objectAt(x, y)
            """),

        S("Screen", "Short message", "Goes away by itself.", """CBM.toast("Well done")"""),
        S("Screen", "Text", "Only inside draw. Screen place, size, LEFT, HCENTER or RIGHT", """CBM.text("Hello", screenWidth / 2, screenHeight * 0.1, 0.8, "HCENTER")"""),
        S("Screen", "Text on an object", "Only inside draw.", """CBM.label("Boss", object.x, object.y - §0.4, 0.4)"""),
        S("Screen", "Box", "Only inside draw. Red, green, blue, visibility from 0 to 1, then x, y, width, height", "CBM.rect(0, 0, 0, 0.5, 20, 20, 300, 60)"),
        S("Screen", "Circle", "Only inside draw. Place, radius, width, colour and visibility from 0 to 255", "CBM.ring(object.x, object.y, §0.5, 4, 255, 120, 30, 255)"),
        S("Screen", "Filled circle", "Only inside draw.", "CBM.disc(object.x, object.y, §0.2, 255, 120, 30, 200)"),
        S("Screen", "Line", "Only inside draw.", "CBM.line(x1, y1, x2, y2, 4, 255, 255, 255, 255)"),
        S("Screen", "Draw for a moment", "p runs from 0 to 1.", """
            CBM.paint(0.5, function(p)
              CBM.ring(x, y, §1 * p, 5, 255, 210, 120, 255 * (1 - p))
            end)
            """),
        S("Screen", "Sparks and smoke", "smokeBuff, explosionBuff, iceExplosion, lightningSparks, gravityBuff, coinBuff ...", """CBM.particles("explosionBuff", x, y, 6)"""),

        S("Sound", "Play a sound", "One of the game's, or a file from this mod without .mp3", """CBM.play("star_1")"""),

        S("Time", "Later", "Seconds", """
            CBM.after(2, function()

            end)
            """),
        S("Time", "For a while", "Runs every frame. Return false to stop early.", """
            CBM.task(3, function(dt, elapsed)

            end, function()
              -- it is over
            end)
            """),
        S("Time", "Every few seconds", "Inside update. Give each one its own name.", """
            if CBM.every("my_timer", 3, dt) then

            end
            """),

        S("Chance", "Random number", "Between the two.", "local n = CBM.random(-1, 1)"),
        S("Chance", "Pick one", "", """local id = CBM.pick({ "BLOCK_TNT_3X3", "BLOCK_ROCK_2X2_1", "BLOCK_COIN" })"""),
        S("Chance", "Sometimes", "Here in 3 of 10 cases.", """
            if math.random() < 0.3 then

            end
            """),

        S("Mod", "Read a setting", "The mod's folder name, the setting, and what counts without it.", """local n = CBM.setting("mymod", "amount", 5)"""),
        S("Mod", "Remember something", "Stays after closing the game.", """
            local save = CBM.store("data")
            save.best = math.max(save.best or 0, 100)
            CBM.saveStore()
            """),
        S("Mod", "Start a level", "The mod's folder name, _, and the level's file name.", """CBM.playLevel("mymod_mylevel")"""),
        S("Mod", "Switch a tool", "Any tool from the Tools page.", """CBM.set("gravity", 0.5)"""),
        S("Mod", "Change a function of the game", "", """
            CBM.hook("addScore", function(orig, ...)
              return orig(...)
            end)
            """),
        S("Mod", "Work in every game", "Games count lengths and speeds differently. CBM.U is 1 in Star Wars II and 10 in Seasons, CBM.game is sw2 or seasons.", """
            CBM.push(object, 1 * CBM.U, -2 * CBM.U)
            if CBM.game == "seasons" then

            end
            """),
        S("Mod", "Write to the log", "Shows up on the Live page.", """CBM.log("value", x)"""),
    };
}
