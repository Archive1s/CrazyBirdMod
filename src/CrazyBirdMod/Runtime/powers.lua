-- CrazyBirdMod runtime, part 2: ready-made bird powers, enemy behaviours and block behaviours.
-- The loader fills its pickers from the power(...), enemy(...) and block(...) lines below, so keep the
-- id, name, description and settings of each one on a single line.
-- Settings look like "every=2.5:0.5:10 Seconds between hops; what=BLOCK_TNT_3X3 What it throws".
local g = _G
local pairs, ipairs, type, pcall = g.pairs, g.ipairs, g.type, g.pcall
local math, string, table = g.math, g.string, g.table
local cos, sin, sqrt, pi = math.cos, math.sin, math.sqrt, math.pi
local CBM = CBM
local alive, push, spawn, random = CBM.alive, CBM.push, CBM.spawn, CBM.random
local GAME, U = CBM_GAME or {}, CBM.U -- lengths and speeds below are those of Star Wars II, U makes them fit another game
local HIT = GAME.force or 1

local function defaults(s)
  local d = {}
  for part in string.gmatch(s or "", "[^;]+") do
    local k, v = string.match(part, "^%s*(%w+)=(%S+)")
    if k then d[k] = g.tonumber((string.match(v, "^[^:]+"))) or v end
  end
  return d
end
-- k is the strength chosen for the bird, 1 by default.
local function power(id, name, about, sound, icon, run) CBM.powers[id] = { name = name, about = about, sound = sound, icon = icon, run = run, mod = CBM.currentMod } end
local function enemy(id, name, about, settings, b) b = CBM.merge({}, b); b.name, b.about, b.settings, b.defaults, b.mod = name, about, settings, defaults(settings), CBM.currentMod; CBM.enemyBehaviours[id] = b end
local function block(id, name, about, settings, b) b = CBM.merge({}, b); b.name, b.about, b.settings, b.defaults, b.mod = name, about, settings, defaults(settings), CBM.currentMod; CBM.blockBehaviours[id] = b end

-- The same for scripts in mods. The loader reads the names out of the script to show them in its editors,
-- so everything up to the function or the last { has to stay on one line.
local function own(id) return CBM.currentMod and (CBM.currentMod .. "_" .. id) or id end
function CBM.addPower(id, ...) power(own(id), ...) end
function CBM.addEnemyBehaviour(id, ...) enemy(own(id), ...) end
function CBM.addBlockBehaviour(id, ...) block(own(id), ...) end

function CBM.usePower(id, bird, x, y, k)
  local p = CBM.powers[id] or CBM.powers[own(id)]
  if not p or not alive(bird) or not bird.x then return end
  local before = CBM.currentMod
  CBM.currentMod = p.mod or before
  CBM.guard("power " .. id, p.run, bird, x, y, k or 1)
  CBM.currentMod = before
end

---------------------------------------------------------------- building blocks shared below
local function dir(ax, ay, bx, by)
  local dx, dy = bx - ax, by - ay
  local d = sqrt(dx * dx + dy * dy)
  if d < 0.001 then return 1, 0, 0 end
  return dx / d, dy / d, d
end
local function speedOf(o) local x, y = CBM.velocity(o); return sqrt(x * x + y * y) end
local function fling(o, dx, dy, s) CBM.setVelocity(o, dx * s, dy * s) end
CBM.fling = fling

function CBM.shockwave(x, y, strength, radius, damage)
  CBM.sound("medium_explosion_01")
  CBM.shake(strength, 0.35)
  CBM.near(x, y, radius, function(o, d, dx, dy)
    local f = 1 - d / radius
    push(o, dx * f * 5 * U * strength, (dy * f * 4 - f) * U * strength)
    if damage then CBM.hurt(o, damage * f) end
  end)
  CBM.paint(0.4, function(p) CBM.ring(x, y, radius * p, 6 * (1 - p) + 1, 255, 210, 120, 255 * (1 - p)) end)
end
function CBM.zap(x1, y1, x2, y2)
  local paths = {}
  CBM.paint(0.35, function(p)
    local n, a = 7, 255 * (1 - p)
    local dx, dy, d = dir(x1, y1, x2, y2)
    local px, py = x1, y1
    for i = 1, n do
      local t, j = i / n, i < n and random(-0.09, 0.09) * U or 0
      local nx, ny = x1 + dx * d * t - dy * j, y1 + dy * d * t + dx * j
      CBM.line(px, py, nx, ny, 9, 90, 150, 255, a * 0.45)
      CBM.line(px, py, nx, ny, 3, 235, 245, 255, a)
      px, py = nx, ny
    end
  end)
  CBM.particles("lightningSparks", x2, y2, 6)
end
function CBM.lightning(x, y, count, damage, reach)
  local hit = {}
  for i = 1, count do
    local t, d = CBM.nearestEnemy(x, y, hit)
    if not t or d > (reach or 6 * U) then break end
    hit[t.name] = true
    CBM.zap(x, y, t.x, t.y)
    x, y = t.x, t.y
    push(t, 0, -1.2 * U)
    CBM.hurt(t, damage)
  end
  CBM.sound("tnt_explodes")
end
function CBM.freezeArea(x, y, radius)
  CBM.paint(0.5, function(p) CBM.ring(x, y, radius * p, 5, 150, 220, 255, 255 * (1 - p)) end)
  CBM.particles("iceExplosion", x, y, 3)
  CBM.play("block_freeze")
  CBM.near(x, y, radius, function(o)
    if o.levelGoal then
      CBM.setVelocity(o, 0, 0)
      CBM.particles("iceExplosion", o.x, o.y, 1)
      CBM.hurt(o, (blockTable.blocks[o.definition].strength or 20) * 0.6)
    else pcall(actions.freezeObject, o.name) end
  end)
end
function CBM.gravityFlip(seconds)
  CBM.setGravityFactor(-1)
  CBM.loose(function(o) pcall(setSleeping, o.name, false) end)
  CBM.after(seconds, function() CBM.setGravityFactor(1) end)
end
function CBM.slowTime(scale, seconds)
  CBM.setTimeScale("power", scale)
  CBM.after(seconds * scale, function() CBM.setTimeScale("power", nil) end)
end
-- Pulls everything toward a point for a while, then lets go with a blast.
function CBM.blackHole(x, y, strength, radius, seconds, blast)
  CBM.task(seconds, function(dt)
    CBM.near(x, y, radius, function(o, d, dx, dy)
      if d > 0.12 * U then push(o, (-dx * 11 - dy * 4) * U * strength * dt, (-dy * 11 + dx * 4) * U * strength * dt - CBM.gravity() * dt) end
    end)
    if CBM.every("hole", 0.08, dt) then CBM.particles("gravityBuff", x + random(-0.2, 0.2) * U, y + random(-0.2, 0.2) * U, 1) end
  end, function() if blast then CBM.explode(x, y, blast, radius) end end)
  CBM.paint(seconds, function(p)
    CBM.disc(x, y, 0.2 * U, 12, 6, 24, 235)
    for i = 0, 2 do local r = 1 - ((p * 6 + i / 3) % 1); CBM.ring(x, y, 0.2 * U + r * radius * 0.6, 3, 150, 90, 255, 210 * (1 - r)) end
  end)
end
function CBM.beam(x1, y1, dx, dy, length, damage, width)
  CBM.sound("weapons_battledroid_laser_01")
  local x2, y2 = x1 + dx * length, y1 + dy * length
  CBM.loose(function(o)
    local t = (o.x - x1) * dx + (o.y - y1) * dy
    if t > 0 and t < length then
      local off = math.abs((o.x - x1) * -dy + (o.y - y1) * dx)
      if off < width + (CBM.radius(o) or 0.15 * U) then CBM.hurt(o, damage); push(o, dx * 1.8 * U, (dy * 1.8 - 0.3) * U); CBM.particles("energySparkBuff", o.x, o.y, 4) end
    end
  end)
  CBM.paint(0.3, function(p)
    CBM.line(x1, y1, x2, y2, 26 * (1 - p), 255, 60, 40, 110)
    CBM.line(x1, y1, x2, y2, 10 * (1 - p) + 1, 255, 235, 220, 255 * (1 - p))
  end)
end
-- A thrown bomb: explodes on a timer or when it slows down.
local function bomblet(def, x, y, vx, vy, k)
  local o = spawn(def, x, y, { vx = vx, vy = vy, life = 3 })
  if not o then return end
  CBM.task(1.4, function(dt, t) if not alive(o) then return false end if t > 0.15 and speedOf(o) < 0.8 * U then return false end end,
    function() if alive(o) then CBM.explode(o.x, o.y, 0.9 * k, 1.1 * U); destroyObject(o.name, true, true) end end)
end

---------------------------------------------------------------- bird powers
power("blast", "Blast", "Explodes on the spot", "medium_explosion_01", "ABILITY_MISSILE_DARK", function(b, x, y, k)
  CBM.explode(b.x, b.y, 1.7 * k, 1.8 * U)
end)
power("mega_blast", "Mega blast", "Charges for a moment, then a huge explosion", "birds_leia_specialactivate_lvl1", "ABILITY_MISSILE_DARK", function(b, x, y, k)
  CBM.paint(0.6, function(p) if alive(b) then CBM.ring(b.x, b.y, (1.2 * (1 - p) + 0.1) * U, 6, 255, 120, 40, 255) end end)
  CBM.after(0.6, function() if alive(b) then CBM.explode(b.x, b.y, 3.2 * k, 3 * U) end end)
end)
power("cluster", "Cluster bombs", "Scatters bomblets that go off one by one", "birds_hansolo_specialactivate_01", "ABILITY_SPLIT_LIGHT", function(b, x, y, k)
  local vx, vy = CBM.velocity(b)
  for i = -2, 2 do bomblet(b.definition, b.x, b.y, vx * 0.7 + i * 0.7 * U, vy * 0.5 - U + math.abs(i) * 0.25 * U, k) end
end)
power("dash", "Dash", "Shoots to where you click at full speed", "birds_luke_specialactivate_1", "ABILITY_SPEEDER_LIGHT", function(b, x, y, k)
  local dx, dy = dir(b.x, b.y, x, y)
  fling(b, dx, dy, 4.7 * U)
  CBM.task(0.45 * k, function(dt)
    if not alive(b) or b.hasCollided then return false end
    fling(b, dx, dy, 4.7 * U)
    CBM.particles("smokeBuff", b.x, b.y, 1)
  end)
end)
power("split", "Split", "One bird becomes three", "birds_padawan_special_01", "ABILITY_SPLIT_LIGHT", function(b) CBM.fan(b, 2, 0.16) end)
power("swarm", "Swarm", "One bird becomes nine", "birds_padawan_special_01", "ABILITY_SPLIT_LIGHT", function(b, x, y, k) CBM.fan(b, math.floor(8 * math.min(2, k)), 0.09) end)
power("shockwave", "Shockwave", "Throws everything nearby away", "birds_obiwan_young_special_lvl1_01", "ABILITY_FORCE_LIGHT", function(b, x, y, k)
  CBM.shockwave(b.x, b.y, 1.2 * k, 2.4 * U, 25 * k)
end)
power("blackhole", "Black hole", "Opens a black hole where you click", "birds_leia_special_loop_lvl1", "ABILITY_GRAVITY_LIGHT", function(b, x, y, k)
  CBM.blackHole(x, y, k, 2.4 * U, 2.4, 1.5 * k)
end)
power("lightning", "Lightning", "Lightning jumps between enemies", "pigs_darthsidious_special_01", "ABILITY_ELECTRICITY_LIGHT", function(b, x, y, k)
  CBM.lightning(b.x, b.y, 3 + math.floor(k), 30 * k, 5 * U)
end)
power("freeze", "Deep freeze", "Turns everything nearby to ice", "carbonite_launch_01", "ABILITY_FREEZING_LIGHT", function(b, x, y, k)
  CBM.freezeArea(b.x, b.y, 1.7 * U * k)
end)
power("grow", "Giant", "Grows huge and heavy", "birds_3CPO_specialactivate_2", "ABILITY_EARTHQUAKE_LIGHT", function(b, x, y, k)
  local s = 1 + 1.4 * k
  local def = blockTable.blocks[b.definition]
  local r0, vx, vy = def.radius, CBM.velocity(b)
  local scale0 = b.scale or def.scale or 1
  CBM.task(0.35, function(dt, t)
    if not alive(b) then return false end
    local f = 1 + (s - 1) * math.min(1, t / 0.3)
    pcall(native_resizeRadius, b.name, r0 * f, b.density or def.density or 1, b.friction or 0.5, b.restitution or 0, 0)
    b.radius = r0 * f
    b.scale = scale0 * f
    pcall(setScale, b.name, scale0 * f, scale0 * f)
    CBM.setVelocity(b, vx, vy)
  end)
end)
power("teleport", "Teleport", "Jumps to where you click and keeps flying", "pigs_droideka_special_01", "ABILITY_CLOAKING_MODE", function(b, x, y)
  local vx, vy = CBM.velocity(b)
  CBM.particles("telepodEffect1", b.x, b.y, 8)
  setPosition(b.name, x, y)
  CBM.setVelocity(b, vx, vy)
  CBM.particles("telepodEffect1", x, y, 8)
end)
power("meteors", "Meteor shower", "Rocks fall from the sky where you click", "mighty_falcon_fly_63", "ABILITY_EARTHQUAKE_LIGHT", function(b, x, y, k)
  for i = 1, math.floor(6 * k + 0.5) do
    CBM.after(i * 0.16, function()
      local o = spawn("BLOCK_ROCK_ROUND_2X2_1", x + random(-0.9, 0.9) * U, y - 3.6 * U, { vx = random(-0.4, 0.4) * U, vy = 4.2 * U, life = 6 })
      if o then
        CBM.task(1.4, function(dt) if not alive(o) or speedOf(o) < 2 * U then return false end CBM.particles("smokeBuff", o.x, o.y, 1) end,
          function() if o.x then CBM.explode(o.x, o.y, 0.8 * k, 0.9 * U) end end)
      end
    end)
  end
end)
power("bomber", "Bomber", "Drops TNT along the way", "birds_hansolo_specialactivate_02", "ABILITY_MISSILE_DARK", function(b, x, y, k)
  CBM.task(1.2 * k, function(dt)
    if not alive(b) or b.hasCollided then return false end
    if CBM.every("bomber", 0.22, dt) then spawn("BLOCK_TNT_3X3", b.x, b.y + 0.35 * U, { vx = (b.xVel or 0) * 0.3, vy = 1.5 * U }) end
  end)
end)
power("flip", "Gravity flip", "Turns gravity upside down for a moment", "birds_leia_special_loop_lvl1", "ABILITY_GRAVITY_LIGHT", function(b, x, y, k) CBM.gravityFlip(2 * k) end)
power("drill", "Drill", "Smashes straight through blocks", "birds_anakin_special_01", "ABILITY_SPIN_LIGHT", function(b, x, y, k)
  local dx, dy = dir(b.x, b.y, x, y)
  CBM.task(1.3 * k, function(dt)
    if not alive(b) then return false end
    fling(b, dx, dy, 3.6 * U)
    pcall(setAngularVelocity, b.name, 25)
    CBM.near(b.x + dx * 0.15 * U, b.y + dy * 0.15 * U, 0.42 * U, function(o)
      if o.levelGoal then CBM.hurt(o, 300 * dt * k) else destroyObject(o.name) end
    end)
  end)
end)
power("boomerang", "Boomerang", "Turns around and comes back hard", "weapons_lightsaber_boomerang_01", "ABILITY_BOOMERANG_LIGHT", function(b, x, y, k)
  local vx, vy = CBM.velocity(b)
  local side = vx >= 0 and -1 or 1
  CBM.task(0.8, function(dt)
    if not alive(b) or b.hasCollided then return false end
    push(b, side * 13 * U * dt * k, -CBM.gravity() * dt)
    pcall(setAngularVelocity, b.name, 20)
  end)
end)
power("stomp", "Stomp", "Slams straight down with a shockwave", "birds_chewbacca_specialactivate_1", "ABILITY_EARTHQUAKE_LIGHT", function(b, x, y, k)
  CBM.setVelocity(b, 0, 4.7 * U)
  CBM.task(2, function()
    if not alive(b) then return false end
    if b.hasCollided or b.collision then return false end
    CBM.setVelocity(b, 0, 4.7 * U)
  end, function() if alive(b) then CBM.shockwave(b.x, b.y, 1.5 * k, 2.2 * U, 60 * k) end end)
end)
power("glide", "Glide", "Flies in a straight line", "birds_padawan_special_01", "ABILITY_SPEEDER_LIGHT", function(b, x, y, k)
  local dx, dy = dir(b.x, b.y, x, y)
  local s = math.max(2.6 * U, speedOf(b))
  CBM.task(2.2 * k, function()
    if not alive(b) or b.hasCollided then return false end
    fling(b, dx, dy, s)
  end)
end)
power("homing", "Homing", "Hunts down the nearest enemy", "birds_hansolo_specialactivate_03", "ABILITY_BLASTER_LIGHT", function(b, x, y, k)
  CBM.task(2.5, function(dt)
    if not alive(b) or b.hasCollided then return false end
    local t = CBM.nearestEnemy(b.x, b.y)
    if not t then return false end
    local dx, dy = dir(b.x, b.y, t.x, t.y)
    local f = math.min(1, dt * 9 * k)
    CBM.setVelocity(b, b.xVel + (dx * 4.6 * U - b.xVel) * f, b.yVel + (dy * 4.6 * U - b.yVel) * f)
    CBM.particles("smokeBuff", b.x, b.y, 1)
  end)
end)
power("laser", "Laser", "Fires a beam through everything", "weapons_battledroid_laser_01", "ABILITY_BLASTER_LIGHT", function(b, x, y, k)
  local dx, dy = dir(b.x, b.y, x, y)
  CBM.beam(b.x, b.y, dx, dy, 9 * U, 60 * k, 0.12 * U)
end)
power("shotgun", "Shotgun", "Blasts six rocks where you click", "weapons_jangofett_rocket_01", "ABILITY_BLASTER_LIGHT", function(b, x, y, k)
  local dx, dy = dir(b.x, b.y, x, y)
  local a = math.atan2(dy, dx)
  for i = -3, 3 do
    if i ~= 0 then
      local t = a + i * 0.07
      spawn("BLOCK_ROCK_1X1_1", b.x + cos(t) * 0.35 * U, b.y + sin(t) * 0.35 * U, { vx = cos(t) * 4.7 * U, vy = sin(t) * 4.7 * U, life = 4 })
    end
  end
  push(b, -dx * 1.5 * U, -dy * 1.5 * U)
end)
power("swap", "Swap", "Trades places with the nearest enemy", "pigs_droideka_special_01", "ABILITY_CLOAKING_MODE", function(b)
  local t = CBM.nearestEnemy(b.x, b.y)
  if not t then return end
  local bx, by, tx, ty = b.x, b.y, t.x, t.y
  local vx, vy = CBM.velocity(b)
  CBM.particles("telepodEffect1", bx, by, 8); CBM.particles("telepodEffect1", tx, ty, 8)
  setPosition(t.name, bx, by); setPosition(b.name, tx, ty)
  CBM.setVelocity(t, vx, vy); CBM.setVelocity(b, 0, 0)
end)
power("bouncy", "Super bounce", "Bounces off everything and speeds up", "bubble_bounce", "ABILITY_SPIN_LIGHT", function(b, x, y, k)
  pcall(setRestitution, b.name, 1.15)
  pcall(setFriction, b.name, 0)
  CBM.task(5 * k, function(dt)
    if not alive(b) then return false end
    local s = speedOf(b)
    if s > 0.6 * U and s < 3.4 * U then local vx, vy = CBM.velocity(b); fling(b, vx / s, vy / s, s + 3 * U * dt) end
  end)
end)
power("weaken", "Weaken", "Makes everything nearby fall apart easily", "pigs_royalguard_special_01", "ABILITY_FORCE_LIGHT", function(b, x, y, k)
  CBM.paint(0.6, function(p) CBM.ring(x, y, 1.8 * U * p, 5, 160, 255, 120, 255 * (1 - p)) end)
  CBM.near(x, y, 1.8 * U, function(o)
    if type(o.strength) == "number" then o.strength = o.strength / (1 + 6 * k); o.defence = 0 end
    CBM.particles("energySparkBuff", o.x, o.y, 2)
  end)
end)
power("levitate", "Levitate", "Lifts everything where you click, then drops it", "birds_obiwan_young_special_lvl1_01", "ABILITY_FORCE_LIGHT", function(b, x, y, k)
  CBM.task(1.6, function(dt, t)
    CBM.near(x, y, 1.9 * U, function(o) push(o, -(o.xVel or 0) * dt * 2, (-CBM.gravity() - 1.6 * U * k) * dt) end)
    if CBM.every("levitate", 0.1, dt) then CBM.particles("gravityBuff", x + random(-1.2, 1.2) * U, y + random(-0.4, 0.8) * U, 1) end
  end, function() CBM.near(x, y, 4 * U, function(o) if (o.yVel or 0) < 0.5 * U then push(o, 0, 3 * U * k) end end) end)
end)
power("tornado", "Tornado", "Leaves a moving tornado behind", "mighty_falcon_fly_63", "ABILITY_SPIN_LIGHT", function(b, x, y, k)
  local tx, side = b.x, (b.xVel or 1) >= 0 and 1 or -1
  local ground = b.y + 1.5 * U
  CBM.task(4.5, function(dt)
    tx = tx + side * 0.9 * U * dt
    CBM.loose(function(o)
      local dx = tx - o.x
      if math.abs(dx) < 0.9 * U and o.y > ground - 4 * U then push(o, dx * 7 * dt * k, -(CBM.gravity() + 3 * U * k) * dt) end
    end)
  end)
  CBM.paint(4.5, function(p)
    for i = 0, 8 do
      local w = (0.12 + i * 0.09) * U
      local ox = sin(p * 60 + i * 0.9) * 0.08 * U * i
      CBM.line(tx - w + ox, ground - i * 0.32 * U, tx + w + ox, ground - (i * 0.32 + 0.05) * U, 8, 190, 200, 215, 150)
    end
  end)
end)
power("slowtime", "Slow time", "Slows the world down", "birds_luke_specialactivate_2", "ABILITY_CLOAKING_MODE", function(b, x, y, k) CBM.slowTime(0.25, 3 * k) end)
power("magnet", "Magnet", "Drags blocks along behind it", "birds_leia_specialactivate_lvl1", "ABILITY_GRAVITY_PUSH_LIGHT", function(b, x, y, k)
  CBM.task(2.4, function(dt)
    if not alive(b) then return false end
    CBM.near(b.x, b.y, 1.6 * U, function(o, d, dx, dy) if d > 0.1 * U then push(o, -dx * 17 * U * k * dt, (-dy * 17 * U * k - CBM.gravity()) * dt) end end)
  end)
  CBM.paint(2.4, function(p) if alive(b) then local r = 1 - (p * 8) % 1; CBM.ring(b.x, b.y, 1.6 * U * r, 3, 255, 90, 90, 200 * (1 - r)) end end)
end)
power("ghost", "Ghost", "Passes through blocks but still hits enemies", "pigs_droideka_special_01", "ABILITY_CLOAKING_MODE", function(b, x, y, k)
  pcall(setCollisionEnabled, b.name, false)
  CBM.task(1.1 * k, function(dt)
    if not alive(b) then return false end
    CBM.near(b.x, b.y, 0.4 * U, function(o) if o.levelGoal then CBM.hurt(o, 400 * dt); push(o, 0, -4 * U * dt) end end)
    CBM.particles("gravityBuff", b.x, b.y, 1)
  end, function() if alive(b) then pcall(setCollisionEnabled, b.name, true) end end)
end)
power("turret", "Turret", "Stops in the air and shoots at enemies", "birds_R2D2_special_activate_1", "ABILITY_BLASTER_LIGHT", function(b, x, y, k)
  local hx, hy = b.x, b.y
  CBM.task(3, function(dt)
    if not alive(b) then return false end
    CBM.setVelocity(b, (hx - b.x) * 5, (hy - b.y) * 5)
    if CBM.every("turret", 0.45, dt) then
      local t = CBM.nearestEnemy(b.x, b.y)
      if t then local dx, dy, d = dir(b.x, b.y, t.x, t.y); CBM.beam(b.x, b.y, dx, dy, d + 0.2 * U, 22 * k, 0.08 * U) end
    end
  end)
end)
power("rainbow", "Party", "Fires a random power every time", "star_1", "ABILITY_SPLIT_LIGHT", function(b, x, y, k)
  local l = {}
  for id in pairs(CBM.powers) do if id ~= "rainbow" then l[#l + 1] = id end end
  CBM.usePower(CBM.pick(l), b, x, y, k)
end)
power("wall", "Wall", "Drops a stone wall where you click", "birds_chewbacca_specialactivate_1", "ABILITY_FORCE_LIGHT", function(b, x, y, k)
  for i = 0, math.floor(2 * k) do spawn("BLOCK_ROCK_4X4_1", x, y - i * 0.42 * U, { vy = U }) end
end)
power("midas", "Midas", "Turns blocks nearby into score", "coin_collect_01", "ABILITY_FORCE_LIGHT", function(b, x, y, k)
  CBM.near(b.x, b.y, 1.5 * U * k, function(o)
    if not o.levelGoal then addScore(1500, o.x, o.y); CBM.particles("coinBuff", o.x, o.y, 6); destroyObject(o.name, true) end
  end)
end)

---------------------------------------------------------------- enemy and block behaviours: running them
-- The settings that are lengths or speeds. For another game they are changed once, when a behaviour begins.
local LONG = { radius = true, distance = true, reach = true, bob = true }
local LONG_ONLY = { thrower = { speed = true }, booster = { speed = true }, mover = { x = true, y = true } }
local function sized(c, id, b)
  if U == 1 or b.mod then return c end
  for k, v in pairs(c) do if type(v) == "number" and (LONG[k] or LONG_ONLY[id] and LONG_ONLY[id][k]) then c[k] = v * U end end
  return c
end
-- Each behaviour may have start(o, c, m), update(o, c, dt, m), hit(o, c, m, other, force), gone(o, c, m)
-- and draw(o, c, m). c holds its settings, m is private memory for one object.
local function minds(o)
  local s = CBM.state
  s.minds = s.minds or {}
  local list = s.minds[o.name]
  if list and list.o == o then return list end
  local d = blockTable.blocks[o.definition] or {}
  local src = d.cbmEnemy or d.cbmBlock or {}
  local lib = d.levelGoal and CBM.enemyBehaviours or CBM.blockBehaviours
  list = { o = o }
  s.minds[o.name] = list
  local wanted = {}
  for _, w in ipairs(src.behaviours or (src.behaviour and { src.behaviour }) or {}) do wanted[#wanted + 1] = w end
  -- tools that give one behaviour to every enemy or every basic block
  local extra = d.levelGoal and CBM.features.enemy_behaviour or CBM.features.block_effect
  if lib[extra] then wanted[#wanted + 1] = extra end
  -- the ones switched on in the cheat menu, with their settings
  if CBM.someBehaviour[d.levelGoal and "eb" or "bb"] and (d.levelGoal or CBM.isBasicBlock(d)) then CBM.chosenBehaviours(d.levelGoal and "eb" or "bb", wanted) end
  for _, w in ipairs(o.cbmGiven or {}) do wanted[#wanted + 1] = w end
  for i, w in ipairs(wanted) do
    if type(w) == "string" then w = { type = w } end
    local b = lib[w.type]
    if b then
      local mind = { b = b, id = w.type, c = sized(CBM.merge(CBM.copy(b.defaults), w), w.type, b), m = {}, mod = src.mod, key = o.name .. "/" .. i }
      list[#list + 1] = mind
      if b.start then CBM.guard(w.type, b.start, o, mind.c, mind.m) end
    else CBM.error("behaviour", "there is no behaviour called " .. g.tostring(w.type)) end
  end
  return list
end
-- Ends what an object's behaviours do to it. They start afresh the next time.
function CBM.forget(o)
  local list = CBM.state.minds and CBM.state.minds[o.name]
  if not list then return end
  CBM.state.minds[o.name] = nil
  for _, x in ipairs(list) do if x.b.stop then CBM.guard(x.id, x.b.stop, o, x.c, x.m) end end
end
-- Gives one object a behaviour: CBM.give(o, "trampoline", { strength = 2 }). Without an id it loses what it was given.
function CBM.give(o, id, settings)
  if not alive(o) then return end
  CBM.forget(o)
  if id then
    o.cbmGiven = o.cbmGiven or {}
    table.insert(o.cbmGiven, CBM.merge({ type = id }, settings))
  else o.cbmGiven = nil end
  CBM.state.tracked[o.name] = o
end
-- Every enemy (goal) or every ordinary block looks again at what it should do.
function CBM.refreshBehaviours(goal)
  for _, o in pairs(objects.world) do
    local d = o.definition and blockTable.blocks[o.definition]
    if d and o.x and (goal and o.levelGoal or not goal and not o.levelGoal and CBM.isBasicBlock(d)) then CBM.forget(o); CBM.state.tracked[o.name] = o end
  end
end
local function each(o, what, ...)
  for _, x in ipairs(minds(o)) do
    if x.b[what] then
      CBM.currentMod = x.mod
      CBM.guard(x.id, x.b[what], o, x.c, ...)
      CBM.currentMod = nil
    end
  end
end
function CBM.runBehaviours(dt)
  local s = CBM.state
  local list = {}
  for _, o in pairs(s.tracked) do list[#list + 1] = o end
  for _, o in ipairs(list) do
    if objects.world[o.name] ~= o then
      s.tracked[o.name] = nil
      for _, x in ipairs(minds(o)) do
        if x.b.gone and o.x then CBM.currentMod = x.mod; CBM.guard(x.id, x.b.gone, o, x.c, x.m); CBM.currentMod = nil end
      end
      s.minds[o.name] = nil
    elseif o.x then
      for _, x in ipairs(minds(o)) do
        if x.b.update and alive(o) then CBM.currentMod = x.mod; CBM.guard(x.id, x.b.update, o, x.c, dt, x.m); CBM.currentMod = nil end
      end
    end
  end
end
function CBM.drawBehaviours()
  for _, o in pairs(CBM.state.tracked) do
    if objects.world[o.name] == o and o.x then
      for _, x in ipairs(minds(o)) do if x.b.draw then CBM.guard(x.id, x.b.draw, o, x.c, x.m) end end
    end
  end
end
local function touched(a, b, force)
  for _, x in ipairs(minds(a)) do
    if x.b.hit and alive(a) then CBM.currentMod = x.mod; CBM.guard(x.id, x.b.hit, a, x.c, x.m, b, force); CBM.currentMod = nil end
  end
end
local function contact(a, b, force)
  local s = CBM.state
  local oa, ob = s.tracked[a], s.tracked[b]
  if not oa and not ob then return end
  local key = a .. "|" .. b
  if s.hits[key] and s.t - s.hits[key] < 0.2 then return end
  s.hits[key] = s.t
  if oa and objects.world[b] then CBM.later(touched, oa, objects.world[b], force or 0) end
  if ob and objects.world[a] then CBM.later(touched, ob, objects.world[a], force or 0) end
end
CBM.hook("birdCollision", function(orig, a, b, force, ...) local r = orig(a, b, force, ...); contact(a, b, force); return r end)
CBM.hook("blockCollision", function(orig, a, b, force, ...) local r = orig(a, b, force, ...); contact(a, b, force); return r end)

-- True once every `seconds`, separately for each object.
local function timer(m, seconds, dt)
  m.t = (m.t or random(0, seconds)) + dt
  if m.t >= seconds then m.t = 0; return true end
end
local function fullHealth(o) return blockTable.blocks[o.definition].strength or 20 end

---------------------------------------------------------------- enemy behaviours
enemy("hop", "Hops", "Jumps around", "every=2.5:0.5:10 Seconds between hops; strength=1:0.2:3 Jump height; side=0.6:0:2 Sideways", {
  update = function(o, c, dt, m) if timer(m, c.every, dt) then push(o, random(-c.side, c.side) * U, -2.2 * U * c.strength) end end })
enemy("float", "Floats", "Hovers in the air", "bob=0.25:0:1 Bobbing", {
  start = function(o, c, m) m.x, m.y, m.a = o.x, o.y, random(0, 6) end,
  update = function(o, c, dt, m)
    if m.fallen then return end
    m.a = m.a + dt * 2
    CBM.setVelocity(o, (m.x - o.x) * 2, (m.y + sin(m.a) * c.bob - o.y) * 3)
  end,
  hit = function(o, c, m, other, force) if other.controllable or other.shot or force > 12 * HIT then m.fallen = true end end })
enemy("patrol", "Flies back and forth", "Patrols from side to side in the air", "distance=1.2:0.2:4 Distance; speed=1:0.2:3 Speed", {
  start = function(o, c, m) m.x, m.y, m.a = o.x, o.y, 0 end,
  update = function(o, c, dt, m)
    if m.fallen then return end
    m.a = m.a + dt * c.speed
    CBM.setVelocity(o, (m.x + sin(m.a) * c.distance - o.x) * 4, (m.y - o.y) * 4)
  end,
  hit = function(o, c, m, other) if other.controllable or other.shot then m.fallen = true end end })
enemy("blink", "Teleports", "Blinks to a new spot nearby", "every=3:0.5:10 Seconds between jumps; distance=1.5:0.3:4 Distance", {
  update = function(o, c, dt, m)
    if timer(m, c.every, dt) then
      CBM.particles("telepodEffect1", o.x, o.y, 8)
      setPosition(o.name, o.x + random(-c.distance, c.distance), o.y - random(0.2 * U, c.distance))
      CBM.setVelocity(o, 0, 0)
      CBM.particles("telepodEffect1", o.x, o.y, 8)
    end
  end })
enemy("shield", "Shield", "A bubble blocks the first few hits", "hits=2:1:8 Hits it takes", {
  start = function(o, c, m) o.cbmShield = c.hits; m.defence = o.defence; o.defence = 1000000 end,
  hit = function(o, c, m, other, force)
    if not o.cbmShield or not (other.controllable or other.shot or other.cbmCopy or force > 8 * HIT) then return end
    if m.last and CBM.state.t - m.last < 0.5 then return end
    m.last = CBM.state.t
    o.cbmShield = o.cbmShield - 1
    CBM.particles("energySparkBuff", o.x, o.y, 8)
    CBM.sound("ingame_lazerdeflected_2")
    if o.cbmShield <= 0 then o.cbmShield = nil; o.defence = m.defence or 0; CBM.particles("bubblePopBuff", o.x, o.y, 8) end
  end,
  stop = function(o, c, m) if o.cbmShield then o.cbmShield = nil; o.defence = m.defence or 0 end end,
  draw = function(o, c)
    if not o.cbmShield then return end
    local r = (CBM.radius(o) or 0.2 * U) * 1.55
    CBM.disc(o.x, o.y, r, 90, 190, 255, 85)
    CBM.ring(o.x, o.y, r, 3 + 2 * o.cbmShield, 170, 235, 255, 235)
  end })
enemy("healer", "Healer", "Heals its friends", "radius=2:0.5:6 Reach; amount=4:1:30 Health per second", {
  update = function(o, c, dt, m)
    m.p = ((m.p or 0) + dt * 0.7) % 1
    CBM.eachEnemy(function(e)
      if e ~= o and (e.x - o.x) ^ 2 + (e.y - o.y) ^ 2 < c.radius ^ 2 and type(e.strength) == "number" then
        e.strength = math.min(fullHealth(e), e.strength + c.amount * dt)
      end
    end)
  end,
  draw = function(o, c, m) CBM.ring(o.x, o.y, c.radius * (m.p or 0), 2, 120, 255, 140, 160 * (1 - (m.p or 0))) end })
enemy("regenerate", "Regenerates", "Heals itself over time", "amount=3:0.5:30 Health per second", {
  update = function(o, c, dt) if type(o.strength) == "number" then o.strength = math.min(fullHealth(o), o.strength + c.amount * dt) end end })
enemy("spawner", "Spawner", "Keeps making more enemies", "every=5:1:20 Seconds between spawns; what=LEVELGOAL_PIG_BATTLEDROID What it makes; max=3:1:10 Most alive at once", {
  update = function(o, c, dt, m)
    if not timer(m, c.every, dt) then return end
    m.list = m.list or {}
    local n = 0
    for _, x in ipairs(m.list) do if alive(x) then n = n + 1 end end
    if n < c.max then
      local x = spawn(c.what, o.x + random(-0.3, 0.3) * U, o.y - (CBM.radius(o) or 0.2 * U) - 0.3 * U, { vx = random(-1.2, 1.2) * U, vy = -1.6 * U })
      if x then m.list[#m.list + 1] = x; CBM.particles("telepodEffect2", x.x, x.y, 6) end
    end
  end })
enemy("thrower", "Thrower", "Throws things at your birds", "every=3:0.5:12 Seconds between throws; what=BLOCK_ROCK_ROUND_2X2_1 What it throws; speed=3.4:1:4.7 Speed", {
  update = function(o, c, dt, m)
    if not timer(m, c.every, dt) then return end
    local b = flyingBird
    local tx, ty = levelStartPosition.x, levelStartPosition.y
    if alive(b) and b.x then tx, ty = b.x, b.y end
    local dx, dy = dir(o.x, o.y, tx, ty)
    spawn(c.what, o.x + dx * ((CBM.radius(o) or 0.2 * U) + 0.25 * U), o.y + (dy * 0.2 - 0.25) * U, { vx = dx * c.speed, vy = dy * c.speed - U, life = 8 })
  end })
enemy("shooter", "Shoots lasers", "Fires a beam at birds in the air", "every=1.5:0.3:8 Seconds between shots; strength=1:0.2:3 Knock back; reach=4:1:9 Reach", {
  update = function(o, c, dt, m)
    local b = flyingBird
    if not alive(b) or not b.x or b.hasCollided then return end
    local dx, dy, d = dir(o.x, o.y, b.x, b.y)
    if d < c.reach and timer(m, c.every, dt) then
      push(b, dx * 2.4 * U * c.strength, dy * 2.4 * U * c.strength)
      CBM.sound("ingame_piglazer_1")
      local x, y, bx, by = o.x, o.y, b.x, b.y
      CBM.paint(0.25, function(p) CBM.line(x, y, bx, by, 14 * (1 - p), 255, 40, 40, 120); CBM.line(x, y, bx, by, 4, 255, 220, 220, 255 * (1 - p)) end)
      CBM.particles("energySparkBuff", bx, by, 5)
    end
  end })
enemy("splitter", "Splits up", "Breaks into smaller enemies", "count=3:1:8 How many; what=LEVELGOAL_PIG_TUSKENRAIDER_SMALL What it becomes", {
  gone = function(o, c)
    for i = 1, c.count do spawn(c.what, o.x + random(-0.2, 0.2) * U, o.y - 0.1 * U, { vx = random(-1.4, 1.4) * U, vy = -random(1, 2.2) * U }) end
  end })
enemy("bomb", "Explodes", "Blows up when defeated", "power=1.4:0.3:5 Power; radius=1.6:0.5:5 Reach", {
  gone = function(o, c) CBM.explode(o.x, o.y, c.power, c.radius) end })
enemy("charger", "Charges", "Rolls at you after every shot", "strength=1:0.2:3 Speed", {
  update = function(o, c, dt, m)
    if m.n ~= CBM.state.launches then m.n = CBM.state.launches; m.go = m.n > 0 and 1.6 or 0 end
    if (m.go or 0) > 0 then
      m.go = m.go - dt
      if (o.xVel or 0) > -2.4 * U * c.strength then push(o, -5 * U * c.strength * dt, 0) end
      pcall(setAngularVelocity, o.name, -8)
    end
  end })
enemy("dodge", "Dodges", "Jumps away when a bird gets close", "distance=1.1:0.3:3 Notices birds from; strength=1:0.2:3 Jump strength", {
  update = function(o, c, dt, m)
    m.wait = (m.wait or 0) - dt
    local b = flyingBird
    if m.wait > 0 or not alive(b) or not b.x or b.hasCollided then return end
    local dx, dy, d = dir(b.x, b.y, o.x, o.y)
    if d < c.distance then m.wait = 1.5; push(o, 1.6 * U * c.strength, -3 * U * c.strength); CBM.particles("smokeBuff", o.x, o.y, 4) end
  end })
enemy("forcefield", "Force field", "Pushes birds away", "radius=1.3:0.4:4 Reach; strength=1:0.2:4 Strength", {
  update = function(o, c, dt, m)
    m.p = ((m.p or 0) + dt) % 1
    local b = flyingBird
    if not alive(b) or not b.x then return end
    local dx, dy, d = dir(o.x, o.y, b.x, b.y)
    if d < c.radius then push(b, dx * 16 * U * c.strength * dt, dy * 16 * U * c.strength * dt) end
  end,
  draw = function(o, c, m) CBM.ring(o.x, o.y, c.radius * (0.4 + 0.6 * (m.p or 0)), 3, 200, 120, 255, 170 * (1 - (m.p or 0))) end })
enemy("magnet", "Pulls birds in", "Drags birds off course", "radius=2:0.5:5 Reach; strength=1:0.2:4 Strength", {
  update = function(o, c, dt)
    local b = flyingBird
    if not alive(b) or not b.x then return end
    local dx, dy, d = dir(o.x, o.y, b.x, b.y)
    if d < c.radius and d > 0.2 * U then push(b, -dx * 12 * U * c.strength * dt, -dy * 12 * U * c.strength * dt) end
  end })
enemy("stomper", "Stomps", "Jumps up and lands with a shockwave", "every=5:1:20 Seconds between stomps; strength=1:0.3:3 Strength", {
  update = function(o, c, dt, m)
    if m.up then
      m.up = m.up + dt
      if m.up > 0.5 and math.abs(o.yVel or 0) < 0.25 * U or m.up > 3 then m.up = nil; CBM.shockwave(o.x, o.y + (CBM.radius(o) or 0.2 * U), 0.7 * c.strength, 1.8 * U) end
    elseif timer(m, c.every, dt) then m.up = 0; push(o, 0, -3.2 * U * c.strength) end
  end })
enemy("electric", "Electric", "Zaps birds that come close", "radius=1.4:0.4:4 Reach; strength=1:0.2:3 Strength", {
  update = function(o, c, dt, m)
    m.wait = (m.wait or 0) - dt
    local b = flyingBird
    if m.wait > 0 or not alive(b) or not b.x then return end
    local dx, dy, d = dir(o.x, o.y, b.x, b.y)
    if d < c.radius then m.wait = 0.8; CBM.zap(o.x, o.y, b.x, b.y); CBM.setVelocity(b, dx * 2.5 * U * c.strength, (dy * 2.5 * c.strength - 1) * U); CBM.sound("pigs_darthsidious_special_02") end
  end })
enemy("angry", "Gets angry", "Shockwaves once it is hurt", "every=2.5:0.5:10 Seconds between waves; strength=1:0.2:3 Strength", {
  update = function(o, c, dt, m)
    if type(o.strength) == "number" and o.strength < fullHealth(o) * 0.55 and timer(m, c.every, dt) then CBM.shockwave(o.x, o.y, 0.8 * c.strength, 1.7 * U) end
  end })
enemy("gravity", "Bends gravity", "Flips gravity now and then", "every=8:2:30 Seconds between flips; seconds=1.2:0.3:5 How long", {
  update = function(o, c, dt, m) if timer(m, c.every, dt) then CBM.particles("gravityBuff", o.x, o.y, 12); CBM.gravityFlip(c.seconds) end end })
enemy("cloak", "Turns invisible", "Fades out until a bird gets close", "distance=1.6:0.3:5 Seen from", {
  update = function(o, c, dt, m)
    local b = flyingBird
    local seen = alive(b) and b.x and (b.x - o.x) ^ 2 + (b.y - o.y) ^ 2 < c.distance ^ 2
    local s = seen and (o.scale or GAME.id and 1 or 0.1) or 0.0001
    if m.s ~= s then m.s = s; pcall(setScale, o.name, s, s) end
  end,
  stop = function(o) if CBM.scalePicture then CBM.scalePicture(o, 1) end end,
  draw = function(o, c, m) if m.s == 0.0001 then CBM.ring(o.x, o.y, CBM.radius(o) or 0.2 * U, 1, 160, 220, 255, 70) end end })
enemy("bodyguard", "Bodyguards", "Rocks circle around it", "count=3:1:8 How many; radius=0.7:0.3:2 Distance; speed=2:0.5:6 Speed", {
  update = function(o, c, dt, m)
    if not m.list then
      m.list, m.a = {}, 0
      for i = 1, c.count do m.list[i] = spawn("BLOCK_ROCK_ROUND_2X2_1", o.x + cos(i / c.count * 2 * pi) * c.radius, o.y + sin(i / c.count * 2 * pi) * c.radius) end
    end
    m.a = m.a + dt * c.speed
    for i, r in pairs(m.list) do
      if alive(r) then
        local a = m.a + i / c.count * 2 * pi
        CBM.setVelocity(r, (o.x + cos(a) * c.radius - r.x) * 9, (o.y + sin(a) * c.radius - r.y) * 9)
      end
    end
  end })
enemy("boss", "Boss", "Big health bar at the top of the screen", "title=BOSS Name on the bar", {
  start = function(o, c, m) m.full = o.cbmLanding or g.tonumber(o.strength) or fullHealth(o); CBM.state.boss = { o = o, c = c, m = m } end,
  stop = function(o) if CBM.state.boss and CBM.state.boss.o == o then CBM.state.boss = nil end end,
  gone = function(o) CBM.state.boss = nil; CBM.shake(3, 1); for i = 1, 5 do CBM.after(i * 0.12, function() CBM.explode(o.x + random(-0.4, 0.4) * U, o.y + random(-0.4, 0.4) * U, 0.8, U, i > 1) end) end end })

---------------------------------------------------------------- block behaviours
block("bomb", "Explodes", "Blows up when it breaks", "power=1:0.2:5 Power; radius=1.3:0.3:5 Reach", { gone = function(o, c) CBM.explode(o.x, o.y, c.power, c.radius) end })
block("surprise", "Surprise inside", "Something falls out when it breaks", "what=BLOCK_TNT_3X3 What is inside; count=1:1:10 How many", {
  gone = function(o, c) for i = 1, c.count do spawn(c.what, o.x + random(-0.15, 0.15) * U, o.y - 0.1 * U * i, { vx = random(-1, 1) * U, vy = -random(0.5, 1.5) * U }) end end })
block("floating", "No gravity", "Floats as if in space", "lift=1:0.8:1.3 Lift", {
  update = function(o, c, dt) push(o, -(o.xVel or 0) * dt, -CBM.gravity() * c.lift * dt - (o.yVel or 0) * dt) end })
block("trampoline", "Trampoline", "Bounces everything into the air", "strength=1:0.3:2 Strength", {
  hit = function(o, c, m, other)
    if (other.density or 0) <= 0 or other.definition == o.definition then return end -- a pile of trampolines stays a pile
    CBM.setVelocity(other, (other.xVel or 0) * 1.05, -3.6 * U * c.strength)
    if other.shot then other.hasCollided = nil end
    CBM.play("bubble_bounce")
    m.p = 1
  end,
  update = function(o, c, dt, m) m.p = math.max(0, (m.p or 0) - dt * 3) end,
  draw = function(o, c, m) if (m.p or 0) > 0 then CBM.ring(o.x, o.y, (0.3 + 0.5 * (1 - m.p)) * U, 4, 255, 255, 255, 220 * m.p) end end })
block("booster", "Booster", "Shoots whatever touches it", "speed=4.7:1:4.7 Speed; angle=0:-180:180 Direction in degrees", {
  hit = function(o, c, m, other)
    if (other.density or 0) <= 0 then return end
    local a = c.angle / 180 * pi
    CBM.setVelocity(other, cos(a) * c.speed, sin(a) * c.speed)
    CBM.sound("weapons_jangofett_rocket_01")
    CBM.particles("smokeBuff", o.x, o.y, 6)
  end })
block("portal", "Portal", "Birds come out of the other portal", "speed=1:0.5:2 Speed when leaving", {
  hit = function(o, c, m, other)
    if (other.density or 0) <= 0 or (other.cbmPortal and CBM.state.t - other.cbmPortal < 0.6) then return end
    for _, p in pairs(CBM.state.tracked) do
      if p ~= o and p.definition == o.definition and alive(p) then
        local vx, vy = CBM.velocity(other)
        local s = math.max(1.5 * U, sqrt(vx * vx + vy * vy)) * c.speed
        local dx, dy = dir(0, 0, vx, vy)
        other.cbmPortal = CBM.state.t
        CBM.particles("telepodEffect1", other.x, other.y, 8)
        setPosition(other.name, p.x + dx * 0.6 * U, p.y + dy * 0.6 * U)
        CBM.setVelocity(other, dx * s, dy * s)
        CBM.particles("telepodEffect1", p.x, p.y, 8)
        CBM.sound("pigs_droideka_special_01")
        return
      end
    end
  end,
  update = function(o, c, dt, m) m.a = ((m.a or 0) + dt) % 1 end,
  draw = function(o, c, m) for i = 0, 1 do local r = ((m.a or 0) + i / 2) % 1; CBM.ring(o.x, o.y, (0.45 * (1 - r) + 0.05) * U, 3, 110, 200, 255, 220 * r) end end })
block("magnet", "Magnet", "Pulls loose things in", "radius=1.6:0.4:5 Reach; strength=1:0.2:4 Strength", {
  update = function(o, c, dt) CBM.near(o.x, o.y, c.radius, function(x, d, dx, dy) if x ~= o and d > 0.2 * U then push(x, -dx * 8 * U * c.strength * dt, -dy * 8 * U * c.strength * dt) end end) end })
block("repeller", "Repeller", "Pushes birds away", "radius=1.4:0.4:4 Reach; strength=1:0.2:4 Strength", CBM.enemyBehaviours.forcefield)
block("regenerate", "Repairs itself", "Heals over time", "amount=10:1:100 Health per second", CBM.enemyBehaviours.regenerate)
block("timer", "Time bomb", "Explodes a few seconds after it is hit", "seconds=2:0.5:10 Seconds; power=1.8:0.3:5 Power; radius=1.8:0.5:5 Reach", {
  hit = function(o, c, m, other, force) if not m.left and (other.controllable or other.shot or force > 5 * HIT) then m.left = c.seconds end end,
  update = function(o, c, dt, m)
    if not m.left then return end
    m.left = m.left - dt
    if m.left <= 0 then m.left = nil; CBM.explode(o.x, o.y, c.power, c.radius); destroyObject(o.name, true) end
  end,
  draw = function(o, c, m) if m.left then CBM.label(string.format("%.1f", m.left), o.x, o.y - 0.45 * U, 0.5) end end })
block("freezer", "Freezes", "Freezes everything around it when it breaks", "radius=1.6:0.4:5 Reach", { gone = function(o, c) CBM.freezeArea(o.x, o.y, c.radius) end })
block("lightning", "Lightning", "Zaps enemies when it breaks", "count=3:1:10 Enemies hit; damage=30:5:300 Damage", { gone = function(o, c) CBM.lightning(o.x, o.y, c.count, c.damage, 5 * U) end })
block("gravity", "Gravity switch", "Flips gravity when it breaks", "seconds=2:0.3:8 How long", { gone = function(o, c) CBM.gravityFlip(c.seconds) end })
block("blackhole", "Black hole", "Turns into a black hole when it breaks", "seconds=2:0.5:6 How long; radius=2:0.5:5 Reach; strength=1:0.3:3 Strength", { gone = function(o, c) CBM.blackHole(o.x, o.y, c.strength, c.radius, c.seconds, 1) end })
block("slowtime", "Slow motion", "Slows time when it breaks", "seconds=2:0.5:8 How long", { gone = function(o, c) CBM.slowTime(0.25, c.seconds) end })
block("extrabird", "Extra bird", "Gives you another bird when it breaks", "what=current Which bird", {
  gone = function(o, c)
    local def = c.what ~= "current" and c.what or (flyingBird and flyingBird.definition)
    if def then CBM.addBird(def) end
    CBM.particles("claimStars", o.x, o.y, 8)
    CBM.sound("star_2")
  end })
block("jackpot", "Jackpot", "Worth a lot of points", "score=10000:500:100000 Score", { gone = function(o, c) addScore(c.score, o.x, o.y); CBM.particles("coinBuff", o.x, o.y, 14); CBM.sound("star_1") end })
block("mover", "Moves", "Slides back and forth", "x=1.0:-5:5 Sideways; y=0.0:-5:5 Up and down; seconds=4:1:20 Seconds for a round trip", {
  start = function(o, c, m) m.x, m.y, m.a = o.x, o.y, 0 end,
  update = function(o, c, dt, m)
    m.a = m.a + dt / c.seconds * 2 * pi
    local f = (1 - cos(m.a)) / 2
    local tx, ty = m.x + c.x * f, m.y + c.y * f
    if (o.density or 0) <= 0 then setPosition(o.name, tx, ty) else CBM.setVelocity(o, (tx - o.x) * 10, (ty - o.y) * 10) end
  end })
block("spinner", "Spins", "Keeps turning", "speed=3:-20:20 Speed", { update = function(o, c) pcall(setSleeping, o.name, false); pcall(setAngularVelocity, o.name, c.speed) end })
block("clone", "Multiplies", "Splits in two when it breaks", "count=2:2:5 How many; times=2:1:4 How many times", {
  gone = function(o, c)
    local n = (o.cbmGeneration or 0) + 1
    if n > c.times then return end
    for i = 1, c.count do
      local x = spawn(o.definition, o.x + (i - 1.5) * 0.3 * U, o.y - 0.15 * U, { vx = (i - 1.5) * 1.5 * U, vy = -1.2 * U })
      if x then x.cbmGeneration = n end
    end
  end })
