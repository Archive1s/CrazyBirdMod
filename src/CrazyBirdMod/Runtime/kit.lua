-- CrazyBirdMod runtime, part 3: bigger tools for scripts. Names and lists of everything in the game, real resizing,
-- replacing, buildings, aiming, and saving a moment of a level to come back to it.
local g = _G
local pairs, ipairs, type, pcall, tonumber = g.pairs, g.ipairs, g.type, g.pcall, g.tonumber
local math, string, table = g.math, g.string, g.table
local CBM = CBM
local C, alive, spawn, guard, num = CBM.config, CBM.alive, CBM.spawn, CBM.guard, CBM.num
local GAME, U = CBM_GAME or {}, CBM.U

---------------------------------------------------------------- names and lists: { { id, name }, ... }
CBM.names, CBM.pieces, CBM.sounds = {}, {}, {}
local function parse(s) local l = {}; for id, name in string.gmatch(s or "", "([^=;]+)=([^;]*)") do l[#l + 1] = { id, name } end return l end
for _, p in ipairs(C.pieces or {}) do
  local l = parse(p.list)
  for _, x in ipairs(l) do CBM.names[x[1]] = x[2] end
  CBM.pieces[#CBM.pieces + 1] = { name = p.group, list = l }
end
CBM.birdList = {}
for _, b in ipairs(C.birdList or {}) do CBM.names[b.def] = b.name; CBM.birdList[#CBM.birdList + 1] = b end
for _, s in ipairs(C.soundList or {}) do CBM.sounds[#CBM.sounds + 1] = { name = s.group, list = parse(s.list) } end
CBM.sceneries, CBM.tunes, CBM.materialNames = parse(C.themeList), parse(C.tuneList), parse(C.materialList)
function CBM.nameOf(def)
  if CBM.names[def] then return CBM.names[def] end
  local d = blockTable and blockTable.blocks[def]
  local e = d and (d.cbmEnemy or d.cbmBlock or (d.cbmBird and CBM.characters[d.cbmBird.id]))
  return e and e.name or def
end
-- The level coordinates of the screen's edges: left, top, right, bottom.
function CBM.screenBox()
  local x1, y1 = screenToPhysicsTransform(0, 0)
  local x2, y2 = screenToPhysicsTransform(screenWidth, screenHeight)
  return x1, y1, x2, y2
end

---------------------------------------------------------------- changing objects
local SIZES = { "radius", "width", "height", "scale", "scaleX", "scaleY", "cbmSize" }
-- Takes something away without points, effects or anybody noticing.
function CBM.vanish(o) if alive(o) then o.cbmQuiet = true; birds[o.name] = nil; destroyObject(o.name, true, true) end end
-- Puts a new object where the old one is, with its speed. size is compared to how the new one normally is.
function CBM.remake(o, def, size)
  local d = blockTable.blocks[def]
  if not alive(o) or not d then return end
  local x, y, a = o.x, o.y, o.angle or 0
  local vx, vy = CBM.velocity(o)
  local part = type(o.strength) == "number" and type(o.cbmFull or blockTable.blocks[o.definition].strength) == "number" and o.strength / math.max(0.01, o.cbmFull or blockTable.blocks[o.definition].strength) or 1
  CBM.vanish(o)
  local keep = {}
  if size and size ~= 1 then
    for _, k in ipairs(SIZES) do keep[k] = d[k] or false; if not GAME.resize and type(d[k]) == "number" then d[k] = d[k] * size end end
    if GAME.resize then GAME.resize(d, size) end
  end
  local n = guard("remake", spawn, def, x, y, { angle = a, vx = vx, vy = vy })
  for k, v in pairs(keep) do d[k] = v or nil end
  if n then
    n.cbmSize = size or 1
    if type(n.strength) == "number" and part < 1 then n.strength = n.strength * math.max(0.02, part) end
  end
  return n
end
-- Shows the picture of an object larger or smaller, without changing its shape.
function CBM.scalePicture(o, sx, sy)
  local d = blockTable.blocks[o.definition] or {}
  local s, plain = o.cbmSize or 1, not GAME.id and d.scale or 1
  pcall(setScale, o.name, (d.scaleX or plain) * s * sx, (d.scaleY or plain) * s * (sy or sx))
end
-- Makes any object really larger or smaller. Square ones are made again, so use what this returns.
function CBM.resize(o, f)
  if not alive(o) then return end
  local d = blockTable.blocks[o.definition]
  local size = math.max(0.15, math.min(8, (o.cbmSize or 1) * f))
  if not d or size == (o.cbmSize or 1) then return o end
  if d.type ~= "circle" or not d.radius then return CBM.remake(o, o.definition, size) end
  o.cbmSize = size
  o.radius = d.radius * size
  local vx, vy = CBM.velocity(o)
  native_resizeRadius(o.name, o.radius, o.density or d.density or 1, o.friction or d.friction or 0.5, o.restitution or d.restitution or 0, 0)
  CBM.scalePicture(o, 1)
  CBM.setVelocity(o, vx, vy)
  return o
end
-- Hangs an object where it is, until it is let go again.
function CBM.hold(o, yes) if alive(o) then o.cbmHeld = yes or nil; pcall(setActive, o.name, not yes) end end

---------------------------------------------------------------- buildings
-- CBM.build("castle", x, y): y is the ground it stands on. Returns the pieces.
local builds = 0
function CBM.build(id, x, y)
  for _, b in ipairs(C.buildings or {}) do
    if b.id == id then
      builds = builds + 1
      local list, names = {}, {}
      for part in string.gmatch(b.parts, "[^;]+") do
        local n, def, px, py, a = string.match(part, "(%S+) (%S+) (%S+) (%S+) (%S+)")
        local o = spawn(def, x + tonumber(px) * U, y + tonumber(py) * U, { angle = tonumber(a) })
        if o then list[#list + 1] = o; names[n] = o.name end
      end
      for i, j in ipairs(b.joints or {}) do
        j = CBM.copy(j)
        for _, k in ipairs({ "x1", "y1", "x2", "y2" }) do if type(j[k]) == "number" then j[k] = j[k] * U end end
        j.end1, j.end2, j.name = names[j.end1], names[j.end2], "cbm_" .. builds .. "_" .. i
        if j.end1 and j.end2 then guard("joint", createJoint, j) end
      end
      return list
    end
  end
end

-- Ties two objects together. kind is "glue", "hinge" or "spring"; without x, y they are tied in the middle between them.
local ties = 0
function CBM.tie(a, b, kind, x, y)
  if not alive(a) or not alive(b) or a == b then return end
  x, y = x or (a.x + b.x) / 2, y or (a.y + b.y) / 2
  ties = ties + 1
  local j = { type = kind == "spring" and 1 or kind == "hinge" and 3 or 2, coordType = 2, breakable = false, breakForce = 0, collideConnected = false, end1 = a.name, end2 = b.name, name = "cbm_tie_" .. ties }
  for i, o in ipairs({ a, b }) do
    local t, dx, dy = -(o.angle or 0), x - o.x, y - o.y
    if kind == "spring" then dx, dy = 0, 0 end
    j["x" .. i], j["y" .. i] = dx * math.cos(t) - dy * math.sin(t), dx * math.sin(t) + dy * math.cos(t)
  end
  if kind == "spring" then j.frequency, j.dampingRatio = 3, 0.4 else j.isDrawn = false end
  if kind == "hinge" then j.motor, j.motorSpeed, j.maxTorque, j.limit, j.lowerLimit, j.upperLimit, j.backAndForth = false, 0, 10000, false, 0, 3.1415, true end
  guard("joint", createJoint, j)
  return j.name
end

---------------------------------------------------------------- aiming
local FULL, BACK = GAME.full or 4.06, GAME.back or 0.45
-- The angle that brings a bird to x, y. high takes the steep way. The second value says whether it can get there.
function CBM.aimAt(def, x, y, high, pull)
  local d = blockTable.blocks[def] or {}
  local m = num("launch_power", 1) * (d.cbmPower or 1) * (pull or 1)
  local v, boost = math.min(GAME.fastest or 4.79, FULL * m), math.max(1, m * (GAME.full and FULL / GAME.fastest or 0.84))
  local fall = CBM.fall() * (1 / boost ^ 2 + (CBM.trait(def, "gravity") or 1) * num("bird_gravity", 1) - 1)
  local a = high and 1 or 0.5
  for _ = 1, 5 do
    local dx, up = x - (levelStartPosition.x - BACK * math.cos(a)), (levelStartPosition.y + BACK * math.sin(a)) - y
    if fall < 0.05 * U or math.abs(dx) < 0.1 * U then a = math.atan2(up, dx)
    else
      local root = v ^ 4 - fall * (fall * dx * dx + 2 * up * v * v)
      if root < 0 then return dx > 0 and math.pi / 4 or math.pi * 0.75, false end
      a = math.atan((v * v + (high and 1 or -1) * math.sqrt(root)) / (fall * math.abs(dx)))
      if dx < 0 then a = math.pi - a end
    end
  end
  return a, true
end
-- True when a bird sits on the slingshot and waits.
function CBM.canShoot() return CBM.inLevel() and currentBirdName and objects.world[currentBirdName] and birdReady and not birdSelected and not isLevelEnded() end
-- Shoots the bird on the slingshot. a is the angle upwards, pull is 0 to 1.
function CBM.shoot(a, pull)
  if not CBM.canShoot() then return false end
  if GAME.shoot then return GAME.shoot(a, pull) end
  g_savedBirdShotData = { x = levelStartPosition.x - math.cos(a) * (pull or 1), y = levelStartPosition.y + math.sin(a) * (pull or 1) }
  GameScene.relaunchBird(menuManager:getRoot())
  -- The game sets this a step later, but some abilities look at it right away.
  if flyingBird and not flyingBird.isReadyForRemoveTimer then flyingBird.isReadyForRemoveTimer = 2 end
  return true
end
-- Uses the flying bird's ability, aimed at x, y.
function CBM.useAbility(x, y)
  local b = flyingBird
  if not (alive(b) and b.x) then return false end
  if not (x and y) then local vx, vy = CBM.velocity(b); x, y = b.x + vx * 0.4, b.y + vy * 0.4 end
  CBM.fakeClick = { x, y }
  return true
end
-- Puts another bird on the slingshot, in place of the one that sits there.
function CBM.putOnSlingshot(id)
  local def, old = CBM.resolve(id), currentBirdName and objects.world[currentBirdName]
  if not def or not old or birdSelected or not CBM.canShoot() then return end
  local n = createObject(blockTable, def, nil, old.x, old.y)
  local o = n and objects.world[n]
  if not o then return end
  o.startNumber, o.controlRadius, o.damageDone, o.controllable = old.startNumber, 5.5 * slingshotScale, 0, true
  birds[n] = o
  birds[old.name] = nil
  currentBirdName = n
  destroyObject(old.name, true)
  if GAME.asBird then GAME.asBird(o); pcall(setObjectParameter, n, 2, 1); currentBirdName = n end
  pcall(startAnimations, n)
  return o
end

---------------------------------------------------------------- a moment of the level
function CBM.snapshot()
  local s = { score = score, list = {} }
  local l = s.list
  CBM.loose(function(o)
    local vx, vy = CBM.velocity(o)
    l[#l + 1] = { o = o, def = o.definition, x = o.x, y = o.y, a = o.angle or 0, vx = vx, vy = vy, w = o.angularVelocity or 0, health = o.strength, size = o.cbmSize }
  end)
  return s
end
-- Everything goes back to how it was. What broke since then is made again, what is new goes away.
local madeAgain = g.setmetatable({}, { __mode = "k" })
function CBM.restore(s)
  local there = {}
  for _, e in ipairs(s.list) do
    while e.o and not alive(e.o) and madeAgain[e.o] do e.o = madeAgain[e.o] end
    if not alive(e.o) then
      local o = guard("restore", spawn, e.def, e.x, e.y, { angle = e.a })
      if o and e.size and e.size ~= 1 then o = CBM.resize(o, e.size) end
      if e.o and o then madeAgain[e.o] = o end
      e.o = o
    end
    local o = e.o
    if o then
      there[o.name] = true
      setPosition(o.name, e.x, e.y)
      setRotation(o.name, e.a)
      o.x, o.y, o.angle, o.strength = e.x, e.y, e.a, e.health
      CBM.setVelocity(o, e.vx, e.vy)
      pcall(setAngularVelocity, o.name, e.w)
    end
  end
  CBM.loose(function(o) if not there[o.name] then CBM.vanish(o) end end)
  if s.score then if GAME.setScore then GAME.setScore(s.score) else score = s.score end end
  timeWithoutLevelGoals = 0
end
