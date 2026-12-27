-- CrazyBirdMod runtime, part 1: core.
-- Runs inside the game's own script environment. _G is the raw Lua global table; game functions and
-- game state live in the environment this file is loaded into.
--
-- Two rules learned the hard way:
--   * never call engine functions from inside a coroutine (the game crashes)
--   * never move, create or destroy objects inside a collision callback (the game locks up): use CBM.later
local g = _G
local pairs, ipairs, type, tostring, pcall, unpack = g.pairs, g.ipairs, g.type, g.tostring, g.pcall, g.unpack
local math, string, table = g.math, g.string, g.table
local env = g.getfenv(1)
local GAME = CBM_GAME or {} -- what is different from Star Wars II in another game, see classic.lua
local U = GAME.unit or 1    -- how much larger lengths and speeds are there

CBM = {
  version = "1.1", game = GAME.id or "sw2", U = U, mods = {}, characters = {}, enemies = {}, blocks = {}, levels = {}, texts = {},
  powers = {}, enemyBehaviours = {}, blockBehaviours = {}, actions = {}, timeScales = {},
}
local CBM = CBM
local C = CBM_CONFIG or {}
local F = C.features or {}
CBM.config, CBM.features = C, F

---------------------------------------------------------------- log
-- Each flush is a new numbered file followed by a marker file, so the loader never opens a file the
-- game is still writing.
local logLines, logFile = {}, 0
function CBM.log(...)
  local parts = {}
  for i = 1, g.select("#", ...) do parts[i] = tostring((g.select(i, ...))) end
  if #logLines < 200 then logLines[#logLines + 1] = string.sub(table.concat(parts, " "), 1, 1500) end
end
function CBM.flush()
  if #logLines == 0 then return end
  logFile = logFile + 1
  local o = { count = #logLines, lines = {} }
  for i, l in ipairs(logLines) do o.lines["l" .. i] = l end
  logLines = {}
  env.CBM_LOG = o
  savePersistentLuaFile("cbm_log_" .. logFile .. ".lua", "CBM_LOG")
  env.CBM_LOG = { ok = true }
  savePersistentLuaFile("cbm_mark_" .. logFile .. ".lua", "CBM_LOG")
end
local seenErr = {}
function CBM.error(what, err)
  local e = what .. ": " .. tostring(err)
  if not seenErr[e] then seenErr[e] = true; CBM.log("ERROR " .. e); CBM.flush() end
end
-- Calls fn; a mistake inside it is logged once instead of stopping the game.
local function guard(what, fn, ...)
  local r = { pcall(fn, ...) }
  if not r[1] then CBM.error(what, r[2]); return nil end
  return unpack(r, 2)
end
CBM.guard = guard

---------------------------------------------------------------- helpers
local function copy(t)
  if type(t) ~= "table" then return t end
  local o = {}
  for k, v in pairs(t) do o[k] = copy(v) end
  return o
end
local function merge(dst, src)
  for k, v in pairs(src or {}) do
    if type(v) == "table" and type(dst[k]) == "table" then merge(dst[k], v) else dst[k] = copy(v) end
  end
  return dst
end
CBM.copy, CBM.merge = copy, merge
local function num(id, d) local v = F[id]; if type(v) == "number" then return v end return d end
local function on(id) return F[id] == true end
CBM.num, CBM.enabled = num, on
local function world() return objects and objects.world or {} end
local function alive(o) return o and o.name and objects.world[o.name] and true or false end
CBM.alive = alive
local playing = false -- true from entering a level until leaving it
local function inLevel()
  return playing and worldScale ~= nil and levelStartPosition ~= nil and guard("isInGameplay", isInGameplay) == true
end
CBM.inLevel = inLevel
function CBM.random(a, b) return a + math.random() * (b - a) end
function CBM.pick(list) return list[math.random(1, #list)] end
function CBM.setting(mod, key, d)
  local m = CBM.mods[mod]
  local v = m and m.settings and m.settings[key]
  if v == nil then return d end
  return v
end

---------------------------------------------------------------- events, hooks, queued work
local listeners = {}
function CBM.on(ev, fn)
  listeners[ev] = listeners[ev] or {}
  table.insert(listeners[ev], { fn = fn, mod = CBM.currentMod })
end
local state
local function emit(ev, ...)
  local l, own = listeners[ev], state and state.listeners[ev]
  if own then for _, h in ipairs(own) do guard("level script/" .. ev, h, ...) end end
  if not l then return end
  for _, h in ipairs(l) do
    local before = CBM.currentMod
    CBM.currentMod = h.mod
    guard((h.mod or "cbm") .. "/" .. ev, h.fn, ...)
    CBM.currentMod = before
  end
end
CBM.emit = emit
-- Replaces a game function. fn receives the original as its first argument.
function CBM.hook(name, fn, tbl)
  local t = tbl or env
  local orig = t[name]
  if type(orig) ~= "function" then CBM.log("ERROR hook: there is no function called " .. tostring(name)); return end
  t[name] = function(...) return fn(orig, ...) end
end
local hook = CBM.hook
-- The engine shows an error box and stops when one of the functions it calls fails, so those are run
-- protected and the mistake is logged instead.
function CBM.protect(name)
  if type(env[name]) ~= "function" then return end
  hook(name, function(orig, ...)
    local r = { pcall(orig, ...) }
    if not r[1] then CBM.error(name, r[2]); return end
    return unpack(r, 2)
  end)
end
for _, n in ipairs({ "birdCollision", "blockCollision", "enterCollision", "exitCollision", "exitTriggerCollision", "lua_onBeforeJointRemove", "lua_addParticlesToJoint", "draw" }) do CBM.protect(n) end
local queue = {}
function CBM.later(fn, ...) queue[#queue + 1] = { fn, { ... }, CBM.currentMod } end
local function runQueue()
  if #queue == 0 then return end
  local q = queue
  queue = {}
  for _, j in ipairs(q) do
    CBM.currentMod = j[3]
    guard("queued", j[1], unpack(j[2]))
    CBM.currentMod = nil
  end
end

-- Mod scripts and live commands see the game's names first, then the standard Lua ones.
local scriptEnv = g.setmetatable({ print = CBM.log }, {
  __index = function(_, k) local v = env[k]; if v == nil then v = g[k] end return v end,
  __newindex = function(_, k, v) env[k] = v end,
})
g.rawset(scriptEnv, "setPosition", function(n, x, y, ...)
  env.setPosition(n, x, y, ...)
  local o = objects.world[n]
  if o then CBM.clear(o, x, y) end
end)
local function compile(code, name)
  local fn, err = g.loadstring(code, name)
  if fn then g.setfenv(fn, scriptEnv) end
  return fn, err
end

---------------------------------------------------------------- level state, timed work
local function newState()
  state = { listeners = {}, t = 0, launches = 0, exploded = {}, timers = {}, tasks = {}, paint = {}, tracked = {}, known = {}, hits = {}, boost = 1 }
  CBM.state = state
  CBM.timeScales = {}
end
newState()
-- Runs fn(dt, elapsed) every frame for a while, then done(). Return false from fn to stop early.
function CBM.task(seconds, fn, done) table.insert(state.tasks, { seconds = seconds, t = 0, fn = fn, done = done, mod = CBM.currentMod }) end
function CBM.after(seconds, fn) CBM.task(seconds, nil, fn) end
-- Calls fn(progress 0..1) every frame while drawing, for the given time.
function CBM.paint(seconds, fn) table.insert(state.paint, { seconds = seconds, t = 0, fn = fn }) end
-- True once every so many seconds.
function CBM.every(id, seconds, dt)
  local t = (state.timers[id] or 0) + dt
  if t >= seconds then state.timers[id] = 0; return true end
  state.timers[id] = t
  return false
end
local every = CBM.every
local function runTasks(dt)
  local s, list, keep = state, state.tasks, {}
  s.tasks = {}
  for _, t in ipairs(list) do
    t.t = t.t + dt
    CBM.currentMod = t.mod
    local more = t.t < t.seconds
    if t.fn and guard("task", t.fn, dt, t.t) == false then more = false end
    if more then keep[#keep + 1] = t elseif t.done then guard("task end", t.done) end
    CBM.currentMod = nil
    if s ~= state then return end -- the level changed under us
  end
  for _, t in ipairs(s.tasks) do keep[#keep + 1] = t end
  s.tasks = keep
end

---------------------------------------------------------------- block data: tuning
local pristine
local isBird, isEnemy = {}, {}
CBM.isBird, CBM.isEnemy = isBird, isEnemy
local function scaleField(b, k, m) if type(b[k]) == "number" and m ~= 1 then b[k] = b[k] * m end end
local MATERIAL = GAME.materialField or "material"
local function material(b) return blockTable.materials[b[MATERIAL]] or {} end
local function own(b, k) if b[k] == nil then b[k] = material(b)[k] end return b[k] end
local function resize(b, s)
  if GAME.resize then return GAME.resize(b, s) end
  for _, k in ipairs({ "radius", "width", "height", "scale", "scaleX", "scaleY" }) do scaleField(b, k, s) end
end

-- Pictures made at 2 or 3 times the game's own resolution are drawn that much smaller.
local function sharpen(b, detail)
  if GAME.sharpen then return GAME.sharpen(b, detail) end
  if not detail or detail == 1 then return end
  if not b.scaleX or not b.scaleY then b.scale = (b.scale or 1) / detail end
  if b.scaleX then b.scaleX = b.scaleX / detail end
  if b.scaleY then b.scaleY = b.scaleY / detail end
end

local PHYSICAL = { "density", "friction", "restitution", "strength", "defence" }
-- One slider of the tuning pages. Things without any bounce or armour of their own can get some as well.
local function tuneKey(b, k, v)
  if type(b[k]) ~= "number" then return end
  if k == "restitution" then b[k] = math.min(1.4, (v > 1 and math.max(b[k], 0.12) or b[k]) * v)
  elseif k == "defence" and b[k] < 1 and v > 1 then b[k] = (v - 1) * 5
  else scaleField(b, k, v) end
end
-- World-wide and per-material settings, for a material or for a block made of it.
local function tuneSubstance(x, name, fixed)
  if name and not string.find(name, "^material") and not string.find(name, "^CBM_") and name ~= "levelgoal" and name ~= "sensor" then
    scaleField(x, "friction", num("world_friction", 1))
    if type(x.restitution) == "number" then x.restitution = math.min(1.4, x.restitution + num("world_bounce", 0)) end
    if not fixed then
      scaleField(x, "density", num("block_weight", 1))
      scaleField(x, "strength", num("block_toughness", 1))
      scaleField(x, "defence", num("block_armor", 1))
    end
  end
  local t = C.tuning and C.tuning.materials and C.tuning.materials[name]
  if t then for k, v in pairs(t) do tuneKey(x, k, v) end end
end
local function applyTuning()
  local B, M = blockTable.blocks, blockTable.materials
  for name, src in pairs(pristine.materials) do
    local m = M[name]
    for _, k in ipairs(PHYSICAL) do m[k] = src[k] end
    tuneSubstance(m, name)
  end
  for name, src in pairs(pristine.blocks) do
    local b = B[name]
    for _, k in ipairs(pristine.keys) do b[k] = src[k] end
    if isBird[name] then
      local s = num("bird_size", 1)
      if GAME.resize then GAME.resize(b, s) else scaleField(b, "radius", s); scaleField(b, "scale", s) end
      scaleField(b, "density", num("bird_weight", 1))
      if b.restitution then b.restitution = math.min(1.4, b.restitution + num("bird_bounce", 0)) end
    elseif isEnemy[name] then
      if b.type == "circle" then
        local s = num("enemy_size", 1)
        if GAME.resize then GAME.resize(b, s) else scaleField(b, "radius", s); scaleField(b, "scale", s) end
      end
      scaleField(b, "strength", num("enemy_toughness", 1))
      scaleField(b, "density", num("enemy_weight", 1))
      scaleField(b, "destroyedScoreInc", num("enemy_score", 1))
      if b.restitution then b.restitution = math.min(1.4, b.restitution + num("enemy_bounce", 0)) end
      if on("one_hit") then b.strength = 0.01; b.defence = 0 end
    else tuneSubstance(b, b[MATERIAL], src.density == 0) end
    local t = C.tuning and C.tuning.blocks and C.tuning.blocks[name]
    if t then
      for k, v in pairs(t) do
        if k == "size" then resize(b, v)
        elseif k == "power" then b.cbmPower = (src.cbmPower or 1) * v
        else tuneKey(b, k, v) end
      end
    end
    if b.explosionForce then
      local s, r = num("explosion_power", 1), num("explosion_radius", 1)
      for _, k in ipairs({ "explosionForce", "explosionMinForce", "explosionDamage", "smallExplosionForce" }) do scaleField(b, k, s) end
      for _, k in ipairs({ "explosionRadius", "explosionDamageRadius", "smallExplosionRadius" }) do scaleField(b, k, r) end
    end
  end
  for k, v in pairs(pristine.world or {}) do worldAttributes[k] = v end
  if worldAttributes and type(worldAttributes.simulationIterations) == "number" then
    worldAttributes.simulationIterations = math.floor(worldAttributes.simulationIterations * num("aim_length", 1))
  end
end
-- Objects that are already in the level change along with their kind.
local function applyToLevel()
  for _, o in pairs(objects.world) do
    local d = o.definition and blockTable.blocks[o.definition]
    local was = o.cbmWas
    if d and was then
      if d.friction and d.friction ~= was.friction then pcall(setFriction, o.name, d.friction); was.friction = d.friction; o.friction = d.friction end
      if d.restitution and d.restitution ~= was.restitution then pcall(setRestitution, o.name, d.restitution); was.restitution = d.restitution; o.restitution = d.restitution end
      if type(d.strength) == "number" and type(o.strength) == "number" and d.strength ~= was.strength and (was.strength or 0) > 0 then
        o.strength = o.strength / was.strength * d.strength; was.strength = d.strength
        if o.cbmLanding then o.cbmLanding = d.strength end
      end
      if d.defence ~= was.defence then if o.defence == was.defence then o.defence = d.defence end was.defence = d.defence end
      if (was.density or 0) > 0 and (d.density or 0) > 0 and d.density ~= was.density and (o.mass or 0) > 0 then
        local m = o.mass * d.density / was.density
        pcall(native_setMass, o.name, m); o.mass, o.density, was.density = m, d.density, d.density
      end
      if d.type == "circle" and d.radius and d.radius ~= was.radius and CBM.resize then
        was.radius = d.radius
        local size = o.cbmSize or 1
        o.cbmSize = size * 1.0001 -- the shape follows the new radius
        CBM.resize(o, 1 / 1.0001)
      end
    end
  end
end
function CBM.retune()
  if not pristine then return end
  guard("tuning", applyTuning)
  if playing and objects and objects.world then guard("tuning the level", applyToLevel) end
end
-- What one kind of bird does: set in the cheat menu, or by the mod that made the bird.
CBM.traits = {}
local function trait(def, k)
  local t = CBM.traits[def]
  if t and t[k] ~= nil then return t[k] end
  local d = blockTable.blocks[def]
  return d and d.cbmBird and d.cbmBird[k]
end
CBM.trait = trait

---------------------------------------------------------------- block data: add-ons
local PREFIX = { bird = "CBMBird_", enemy = "LEVELGOAL_CBM_", block = "CBM_BLOCK_" }
-- Turns "enemy:slime", "bird:meteor", "block:rubber", a character name or a real object name into an
-- object name. Names are looked up in the mod that is running first.
function CBM.resolve(id)
  if type(id) ~= "string" then return nil end
  if blockTable.blocks[id] then return id end
  if GAME.same and GAME.same[id] then return GAME.same[id] end
  if Characters.list[id] then return Characters.list[id].def end
  local kind, name = string.match(id, "^(%a+):(.+)$")
  name = name or id
  local own = CBM.currentMod and (CBM.currentMod .. "_" .. name)
  for k, p in pairs(PREFIX) do
    if not kind or kind == k then
      if own and blockTable.blocks[p .. own] then return p .. own end
      if blockTable.blocks[p .. name] then return p .. name end
    end
  end
end

local function swapSprites(t, map, prefix)
  for k, v in pairs(t) do
    if type(v) == "table" then swapSprites(v, map, prefix)
    elseif type(v) == "string" and string.sub(v, 1, #prefix) == prefix then
      if string.find(v, "DAMAGE") then t[k] = map.damaged or map.normal
      elseif string.find(v, "BLINK") or string.find(v, "SHUT") then t[k] = map.blink or map.normal
      else t[k] = map.normal end
    end
  end
end

-- Private material and damage table, so an add-on never changes the thing it is based on.
local function privateMaterial(b, id, dmg)
  if GAME.damage then return GAME.damage(b, "CBM_" .. id, dmg) end
  local src = blockTable.materials[b.material]
  if not src then return end
  local m = copy(src)
  local f = type(m.damageFactors) == "string" and blockTable.damageFactors[m.damageFactors]
  if f and dmg and dmg ~= 1 then
    f = copy(f)
    for k, v in pairs(f.damageMultiplier or {}) do f.damageMultiplier[k] = v * dmg end
    blockTable.damageFactors["CBM_" .. id] = f
    m.damageFactors = "CBM_" .. id
  end
  blockTable.materials["CBM_" .. id] = m
  b.material = "CBM_" .. id
  b.damageFactors = nil
end

function CBM.addCharacter(c)
  local base = Characters.list[c.base]
  if not base then CBM.log("ERROR bird " .. tostring(c.id) .. ": no character called " .. tostring(c.base)); return end
  local def = PREFIX.bird .. c.id
  local b = copy(blockTable.blocks[base.def])
  b.definition = def
  privateMaterial(b, c.id, c.damage)
  own(b, "density")
  if c.size then resize(b, c.size) end
  sharpen(b, c.detail)
  if c.weight then b.density = (b.density or 1) * c.weight end
  if c.bounce then b.restitution = c.bounce end
  if c.friction then b.friction = c.friction end
  b.cbmBird = { id = c.id, power = c.abilityPower or 1, explode = c.explodeOnHit, trail = c.trail, shots = c.shots, gravity = c.gravity, homing = c.homing, mod = c.mod }
  b.cbmPower = c.power
  if GAME.dressBird then
    local power, from = CBM.powers[c.ability], c.ability and Characters.list[c.ability]
    if power then b.cbmBird.ability = c.ability end
    GAME.dressBird(b, c, power, not power and from and blockTable.blocks[from.def])
  elseif c.ability == "none" then b.specialty = nil
  elseif CBM.powers[c.ability] then
    for k in pairs(b) do if string.find(k, "^specialty") then b[k] = nil end end
    b.specialty = "CBM_POWER"
    b.cbmBird.ability = c.ability
    b.specialParticles = nil
    if b.sounds then b.sounds.special = CBM.powers[c.ability].sound end
    if CBM.powers[c.ability].icon then b.iconSprite = CBM.powers[c.ability].icon end
  elseif c.ability and Characters.list[c.ability] then
    local from = blockTable.blocks[Characters.list[c.ability].def]
    for k in pairs(b) do if string.find(k, "^specialty") then b[k] = nil end end
    for k, v in pairs(from) do if string.find(k, "^specialty") then b[k] = copy(v) end end
    b.iconSprite = from.iconSprite
    if b.sounds and from.sounds then b.sounds.special = from.sounds.special end
  end
  if c.icon then b.iconSprite = c.icon end
  local s = c.sprites
  if s and not GAME.dressBird then
    local n = s.normal
    b.sprites = merge(copy(b.sprites or {}), { default = n, flying = s.flying or n, action = s.action or s.flying or n, collision = s.damaged or n, yell = s.flying or n, blink = s.blink or n })
    if b.sprites.timer then b.sprites.timer = { n, n, n } end
    if b.sprites.cheer then b.sprites.cheer = s.flying or n end
    b.sprites.mainMenu = s.menu or n
    b.sprite, b.states, b.animations = nil, nil, nil
  end
  if c.sounds then b.sounds = merge(b.sounds or {}, c.sounds) end
  if c.particles then b.particlesDestroyed, b.particlesCollision = c.particles, c.particles end
  merge(b, c.override)
  blockTable.blocks[def] = b
  isBird[def] = true
  local entry = copy(base)
  entry.def, entry.cbm, entry.text = def, true, "CBM_NAME_" .. c.id
  CBM.texts["CBM_NAME_" .. c.id] = c.name or c.id
  if c.button then entry.button = c.button; entry.bigButton = c.bigButton or c.button; entry.portrait = c.portrait or c.button end
  entry.isSith = c.side == "dark" or nil
  Characters.list[c.id] = entry
  local function add(list) for _, v in ipairs(list) do if v == c.id then return end end table.insert(list, c.id) end
  if c.side ~= "dark" then add(Characters.lightSideChars) end
  if c.side ~= "light" then add(Characters.darkSideChars) end
  CBM.characters[c.id] = c
end

function CBM.addEnemy(e)
  local src = blockTable.blocks[e.base]
  if not src then CBM.log("ERROR enemy " .. tostring(e.id) .. ": no object called " .. tostring(e.base)); return end
  local def = PREFIX.enemy .. e.id
  local b = copy(src)
  b.definition = def
  if e.sprites and GAME.dressEnemy then GAME.dressEnemy(b, e.sprites)
  elseif e.sprites then swapSprites(b, e.sprites, string.sub(b.sprite or b.spriteFreeze or "TARGET_", 1, 7)) end
  own(b, "strength"); own(b, "defence"); own(b, "density")
  if e.size then resize(b, e.size) end
  sharpen(b, e.detail)
  if e.toughness then b.strength = (b.strength or 20) * e.toughness end
  if e.weight then b.density = (b.density or 1) * e.weight end
  if e.score then b.destroyedScoreInc = e.score end
  if e.bounce then b.restitution = e.bounce end
  if e.friction then b.friction = e.friction end
  b.trophy = nil
  merge(b, e.override)
  b.cbmEnemy = e
  blockTable.blocks[def] = b
  isEnemy[def] = true
  CBM.enemies[e.id] = e
end

function CBM.addBlock(x)
  local src = blockTable.blocks[x.base]
  if not src then CBM.log("ERROR block " .. tostring(x.id) .. ": no object called " .. tostring(x.base)); return end
  local b = copy(src)
  b.definition = PREFIX.block .. x.id
  if x.sprites then
    b.sprite = x.sprites.normal
    if type(b.damageSprites) == "table" then
      for _, d in pairs(b.damageSprites) do
        if type(d) == "table" then d.sprite = (d.max or 100) < 100 and x.sprites.damaged or x.sprites.normal end
      end
    end
    if GAME.dressBlock then GAME.dressBlock(b) end
  end
  if x.size then resize(b, x.size) end
  sharpen(b, x.detail)
  privateMaterial(b, "BLOCK_" .. x.id, x.damage)
  for k in pairs(b) do if string.find(k, "^definition.") then b[k] = nil end end
  own(b, "strength"); own(b, "defence"); own(b, "density")
  if x.toughness then b.strength = (b.strength or 1) * x.toughness; b.defence = (b.defence or 0) * math.min(1, x.toughness) end
  if x.weight then b.density = (b.density or 1) * x.weight end
  if x.bounce then b.restitution = x.bounce end
  if x.friction then b.friction = x.friction end
  merge(b, x.override)
  if x.behaviour or x.behaviours then b.cbmBlock = x end
  blockTable.blocks[b.definition] = b
  CBM.blocks[x.id] = x
end

function CBM.addTheme(t)
  local base = t.base or GAME.theme or "theme_naboo_surface_2"
  local src = blockTable.themes[base]
  if not src then CBM.log("ERROR theme " .. tostring(t.id) .. ": no theme called " .. tostring(t.base)); return end
  local n = copy(src)
  if GAME.dressTheme then
    GAME.dressTheme(n, t, base)
    blockTable.themes[t.id] = merge(n, t.override)
    return
  end
  if t.sky then n.skyColor = { r = t.sky[1], g = t.sky[2], b = t.sky[3] } end
  if t.music then n.music = t.music end
  if t.layers then
    n.bgLayers = {}
    for _, l in ipairs(t.layers) do
      local x = copy(l)
      x.zDistance = math.max(0.02, math.min(1, x.zDistance or 0.8)) -- 1 is the horizon, 0 is right behind the level
      x.scale, x.alpha, x.offsetX, x.offsetY = x.scale or 1, x.alpha or 1, x.offsetX or 0, x.offsetY or 0
      x.flags = x.flags or { "", "H_REPEAT" }
      n.bgLayers[#n.bgLayers + 1] = x
    end
    for id in pairs(CBM.groupsIn(n.bgLayers)) do table.insert(n.loadListGroup, id) end
  end
  if t.keepFront == false then n.fgLayers = {} end
  merge(n, t.override)
  blockTable.themes[t.id] = n
  if type(themes) == "table" and themes ~= blockTable.themes then themes[t.id] = n end
end

local function patchTarget(name)
  local kind, id = string.match(name, "^(%a+):(.+)$")
  if kind == "theme" then return blockTable.themes[id] end
  if kind == "particle" then return particleTable and particleTable.particles[id] end
  if kind == "damage" then return blockTable.damageFactors[id] end
  if kind == "material" then return blockTable.materials[id] end
  if kind == "sound" then return audioData and audioData.sounds[id] end
  if kind == "world" then return worldAttributes end
  return blockTable.blocks[name] or (Characters.list[name] and blockTable.blocks[Characters.list[name].def]) or blockTable.materials[name]
end

local late = {} -- changes to particles and sounds, in a game that loads those after the blocks
hook("loadBlockData", function(orig, ...)
  orig(...)
  -- The victory screen uses these for every bird, and add-on birds have no quests. This script is loaded
  -- again together with the block data, so it is hooked here.
  hook("getBirdQuestProgress", function(quest, def) local have, goal = quest(def); return have or 1, goal or 1 end)
  hook("addScoreToBirdQuest", function(quest, def, ...)
    local d = blockTable.blocks[def]
    if d and not d.cbmBird then return quest(def, ...) end
  end)
  guard("block data", function()
    for n, b in pairs(blockTable.blocks) do
      if b.controllable and b.group == "birds" and not (GAME.notBird and GAME.notBird(n)) then isBird[n] = true end
      if b.levelGoal then isEnemy[n] = true end
    end
    local counts = { 0, 0, 0, 0 }
    for _, m in ipairs(C.mods or {}) do
      CBM.currentMod = m.id
      local function each(list, i, add)
        for _, x in ipairs(list or {}) do
          x = copy(x); x.mod = m.id
          guard(m.id .. "/" .. tostring(x.id), add, x)
          counts[i] = counts[i] + 1
        end
      end
      each(m.characters, 1, CBM.addCharacter)
      each(m.enemies, 2, CBM.addEnemy)
      each(m.blocks, 3, CBM.addBlock)
      each(m.themes, 4, CBM.addTheme)
      for n, p in pairs(m.patches or {}) do
        local t = patchTarget(n)
        if t then merge(t, p)
        elseif GAME.id and (string.find(n, "^particle:") or string.find(n, "^sound:")) then late[#late + 1] = { m.id, n, p }
        else CBM.log("ERROR " .. m.id .. ": nothing called " .. n .. " to patch") end
      end
    end
    CBM.currentMod = nil
    emit("data", blockTable)
    pristine = { blocks = {}, materials = {}, world = copy(worldAttributes),
      keys = { "radius", "width", "height", "scale", "scaleX", "scaleY", "cbmSize", "density", "restitution", "friction", "strength", "defence", "destroyedScoreInc", "cbmPower",
        "explosionForce", "explosionMinForce", "explosionDamage", "smallExplosionForce", "explosionRadius", "explosionDamageRadius", "smallExplosionRadius" } }
    for n, b in pairs(blockTable.blocks) do
      -- The game copies these from the material when it first creates an object. Doing it now means
      -- changing a tool in the middle of a level never takes them away again.
      for _, k in ipairs(PHYSICAL) do own(b, k) end
      local p = {}
      for _, k in ipairs(pristine.keys) do p[k] = b[k] end
      pristine.blocks[n] = p
    end
    for n, m in pairs(blockTable.materials) do pristine.materials[n] = copy(m) end
    pcall(populateCharacterParticles)
    applyTuning()
    CBM.log(string.format("added %d birds, %d enemies, %d blocks, %d themes", counts[1], counts[2], counts[3], counts[4]))
  end)
end)

---------------------------------------------------------------- text
local function overrideText(id) return type(id) == "string" and CBM.texts[id] or nil end
if getText then hook("getText", function(orig, id, ...) return overrideText(id) or orig(id, ...) end) end
if getLocalizedText then hook("getLocalizedText", function(orig, id, ...) return overrideText(id) or orig(id, ...) end) end
do
  local gs = g.res.getString
  if gs then g.res.getString = function(group, id, ...) return overrideText(id) or gs(group, id, ...) end end
end

---------------------------------------------------------------- sprites, sounds
hook("createAssets", function(orig, ...)
  orig(...)
  if GAME.id then GAME.particleTable = particleTable end
  for _, l in ipairs(late) do
    local t = patchTarget(l[2])
    if t then merge(t, l[3]) else CBM.log("ERROR " .. l[1] .. ": nothing called " .. l[2] .. " to patch") end
  end
  for _, s in ipairs(C.sheets or {}) do
    guard("sheet " .. s, GAME.addSheet or function() g.ResourceManager.native_createSpriteSheet(imagePath .. "/pc/" .. s) end, s)
  end
  for _, m in ipairs(C.mods or {}) do
    for id, a in pairs(m.sounds or {}) do
      guard("sound " .. id, GAME.addSound or function()
        g.ResourceManager.native_createAudio(audioPath .. "/" .. a.path, id, false, false)
        audioData.sounds[id] = { path = audioPath .. "/" .. a.path, name = id, flag = a.loop or false, channel = a.channel or 3, volume = a.volume or 1 }
      end, id, a)
    end
  end
  emit("assets")
end)
-- Plays a game sound or one of the running mod's own ("sounds/boing.mp3" is "boing").
function CBM.play(id, volume)
  local own = CBM.currentMod and (CBM.currentMod .. "_" .. id)
  if own and audioData.sounds[own] then id = own end
  if GAME.sounds then id = getAudioName(GAME.sounds[id] or id) end
  playAudio(id, volume)
end
-- One of the game's own sounds. The scripts here use the names of Star Wars II for them.
function CBM.sound(id)
  if GAME.sounds then return playAudio(getAudioName(GAME.sounds[id] or id), 1, false) end
  g.res.playAudio(id)
end

---------------------------------------------------------------- characters: availability
hook("getUnlimitedAmount", function(orig, id)
  if CBM.characters[id] or on("all_characters") then return 1 end
  return orig(id)
end)
hook("isCharacterVisible", function(orig, id) if CBM.characters[id] then return true end return orig(id) end)
if SettingsWrapper then
  if SettingsWrapper.isTutorialShown then
    hook("getHintsEnabled", function(orig, ...) if on("no_offers") then return false end return orig(...) end, SettingsWrapper)
    hook("isTutorialShown", function(orig, self, def, ...)
      local d = def and blockTable and blockTable.blocks[def]
      if on("skip_tutorials") or (d and d.cbmBird) then return true end
      return orig(self, def, ...)
    end, SettingsWrapper)
  end
  hook("isOppositeSideCharacterEnabledForSide", function(orig, ...) return on("both_sides") or orig(...) end, SettingsWrapper)
end

---------------------------------------------------------------- physics
local GRAVITY = GAME.gravity or 1.11 -- acceleration per unit of world gravity, measured in the running game
local NORMAL = GAME.normalGravity or 1.7 -- the world gravity of an ordinary level
local WIND = NORMAL / 1.7
local rawGravity, baseWX, baseWY = setWorldGravity, 0, NORMAL
CBM.normalGravity = NORMAL
function setWorldGravity(x, y)
  baseWX, baseWY = x or 0, y or 0
  return rawGravity(baseWX + num("wind", 0) * WIND, baseWY * num("gravity", 1) * (state.gravityFactor or 1))
end
function CBM.setGravityFactor(f) state.gravityFactor = f; setWorldGravity(baseWX, baseWY) end
-- How fast things in the air gain speed downwards.
function CBM.fall() return baseWY * num("gravity", 1) * (state.gravityFactor or 1) end
function CBM.gravity() return baseWY * num("gravity", 1) * (state.gravityFactor or 1) * GRAVITY end

local rawTime, baseTime = setDeltaTimeMultiplier, 1
-- Named slow-downs stack, so slow motion from two sources ends when both have ended. What the player and mods choose
-- counts inside a level only: a frozen clock would also stop the start of the game and the screens in between.
local ANYWHERE, usedScale = { menu = true, boot = true, trial = true }, 1
function CBM.timeScale()
  local level = inLevel()
  local s = level and num("game_speed", 1) or 1
  for id, v in pairs(CBM.timeScales) do if level or ANYWHERE[id] then s = s * v end end
  return s
end
function setDeltaTimeMultiplier(m) baseTime = m; usedScale = CBM.timeScale(); return rawTime(m * usedScale) end
local rawGetTime = getDeltaTimeMultiplier
function getDeltaTimeMultiplier() local v = rawGetTime(); return v ~= 0 and v or 1 end
function CBM.setTimeScale(id, v) CBM.timeScales[id] = v; setDeltaTimeMultiplier(baseTime) end

local function velocity(o)
  if type(o) == "string" then o = world()[o] end
  if alive(o) and o.x then return getLinearVelocity(o.name) end
  return 0, 0
end
-- The game only keeps xVel and yVel of birds up to date. Mods want them for everything that moves.
local function readSpeeds()
  for n, o in pairs(world()) do
    if o.x and (o.density or 0) > 0 and o ~= flyingBird then o.xVel, o.yVel = getLinearVelocity(n) end
  end
end
CBM.velocity = velocity
function CBM.setVelocity(o, vx, vy)
  if not alive(o) then return end
  pcall(setSleeping, o.name, false)
  setVelocity(o.name, vx, vy)
  o.xVel, o.yVel = vx, vy
end
function CBM.push(o, vx, vy) local x, y = velocity(o); CBM.setVelocity(o, x + vx, y + vy) end
local push = CBM.push
-- Every object that can move, except birds.
function CBM.loose(fn)
  local l = {}
  for _, o in pairs(world()) do
    if o.x and o.name and (o.mass or 0) > 0 and (o.density or 0) > 0 and not o.controllable then l[#l + 1] = o end
  end
  for _, o in ipairs(l) do if alive(o) then fn(o) end end
end
local loose = CBM.loose
function CBM.near(x, y, radius, fn)
  loose(function(o)
    local dx, dy = o.x - x, o.y - y
    local d = math.sqrt(dx * dx + dy * dy)
    if d < radius then
      if d < 0.02 * U then fn(o, 0, 0, -1) else fn(o, d, dx / d, dy / d) end
    end
  end)
end
function CBM.enemiesAlive()
  local l = {}
  for n, o in pairs(levelGoals or {}) do if o.levelGoal and o.x and objects.world[n] then l[#l + 1] = o end end
  return l
end
function CBM.eachEnemy(fn) local l = CBM.enemiesAlive(); for _, o in ipairs(l) do if alive(o) then fn(o) end end return #l end
function CBM.nearestEnemy(x, y, skip)
  local best, bd
  for _, o in ipairs(CBM.enemiesAlive()) do
    if not (skip and skip[o.name]) then
      local d = (o.x - x) ^ 2 + (o.y - y) ^ 2
      if not bd or d < bd then best, bd = o, d end
    end
  end
  return best, bd and math.sqrt(bd)
end
function CBM.objectAt(x, y)
  local best, bd
  for _, o in pairs(world()) do
    if o.x and (o.density or 0) > 0 then
      local d = (o.x - x) ^ 2 + (o.y - y) ^ 2
      if d < 0.12 * U * U and (not bd or d < bd) then best, bd = o, d end
    end
  end
  return best
end
function CBM.cursorWorld()
  if not cursor then return 0, 0 end
  return screenToPhysicsTransform(cursor.x, cursor.y)
end

---------------------------------------------------------------- effects other code builds on
function CBM.particles(name, x, y, amount)
  name = GAME.particles and GAME.particles[name] or name
  if not particleTable or not particleTable.particles[name] then return end
  local wx, wy = physicsToWorldTransform(x, y)
  putParticles({ particles = name, amount = amount or 1, worldX = wx, worldY = wy })
end
function CBM.shake(strength, seconds)
  if addCameraShake then pcall(addCameraShake, cameraShakeModeSine, 150, 3 * (strength or 1), seconds or 0.4) end
end
-- Takes health from an object and breaks it at zero. Returns true when it broke.
function CBM.hurt(o, amount)
  if not alive(o) or o.controllable or type(o.strength) ~= "number" then return false end
  if o.cbmShield and o.cbmShield > 0 then return false end
  o.strength = o.strength - amount
  if o.strength <= 0 then destroyObject(o.name); return true end
  pcall(function()
    local d = getDamageSprite(o, blockTable.blocks)
    if d and d.sprite then o.damageSprite = d.sprite; o.sprite = d.sprite; setSprite(o.name, d.sprite) end
  end)
  return false
end
-- The game's own makeClickExplosion divides by distance and locks up when it goes off exactly on an
-- object, so this is a replacement for it.
local function explodeNow(x, y, power, radius, quiet)
  if not quiet then CBM.sound("tnt_explodes") end
  CBM.particles("explosion", x, y, 1)
  CBM.particles("explosionBuff", x, y, quiet and 3 or 8)
  if power >= 1.5 then CBM.shake(math.min(3, power), 0.45) end
  CBM.near(x, y, radius, function(o, d, dx, dy)
    local f = 1 - d / radius
    push(o, dx * f * 4 * U * power, dy * f * 4 * U * power)
    local hit = 60 * power * f
    if hit > (o.defence or 0) * 0.5 then CBM.hurt(o, hit) end
  end)
end
function CBM.explode(x, y, power, radius, quiet) if x and y then CBM.later(explodeNow, x, y, power or 1, radius or 1.2 * U, quiet) end end

---------------------------------------------------------------- pictures that belong to one scenery
-- The game only keeps the current scenery's sprite sheets in memory and crashes when an object needs a
-- picture from another one, so those are loaded the moment something needs them.
local groupsOf = {} -- sprite name -> sheet groups
for id, names in pairs(C.spriteGroups or {}) do
  for n in string.gmatch(names, "%S+") do groupsOf[n] = groupsOf[n] or {}; table.insert(groupsOf[n], id) end
end
local loaded, borrowed, needs, borrowedFor = {}, {}, {}, nil
function CBM.markLoaded(list, value)
  for _, id in ipairs(type(list) == "table" and list or {}) do
    loaded[id] = value
    if not value then for i = #borrowed, 1, -1 do if borrowed[i] == id then table.remove(borrowed, i) end end end
  end
end
for name, value in pairs(GAME.loadPictures and {} or { loadAssets = true, loadImages = true, loadCompoSprites = true, releaseAssets = false, releaseImages = false, releaseCompoSprites = false }) do
  hook(name, function(orig, list, ...) CBM.markLoaded(list, value); return orig(list, ...) end)
end
local collectGroups
function collectGroups(t, out, depth)
  for _, v in pairs(t) do
    if type(v) == "string" then
      for _, id in ipairs(groupsOf[v] or {}) do out[id] = true end
      local p = depth < 5 and particleTable and particleTable.particles and particleTable.particles[v]
      if type(p) == "table" and p ~= t then collectGroups(p, out, depth + 1) end
    elseif type(v) == "table" and depth < 5 then collectGroups(v, out, depth + 1) end
  end
  return out
end
function CBM.groupsIn(t) return collectGroups(t, {}, 0) end
local function loadGroups(key, t)
  if not needs[key] then needs[key] = collectGroups(t or {}, {}, 0) end
  for id in pairs(needs[key]) do
    if not loaded[id] then borrowed[#borrowed + 1] = id; guard("pictures", GAME.loadPictures or loadImages, { id }) end
  end
end
function CBM.loadPictures(def) loadGroups(def, blockTable.blocks[def]) end
function CBM.loadParticlePictures(name) if type(name) == "string" then loadGroups("particles/" .. name, { name }) end end
hook("checkAndLoadTheme", function(orig, theme, ...)
  if #borrowed > 0 and borrowedFor ~= levelName then
    local list = {}
    for i, id in ipairs(borrowed) do list[i] = id end
    guard("pictures", GAME.releasePictures or releaseImages, list)
  end
  borrowedFor = levelName
  local r = orig(theme, ...)
  -- Ground textures belong to one scenery as well, and levels name them for single objects.
  loadGroups("theme/" .. tostring(theme), blockTable.themes[theme])
  for _, o in pairs(loadedObjects and loadedObjects.world or {}) do
    if type(o) == "table" and o.definition then
      CBM.loadPictures(o.definition)
      if o.themeTexture then loadGroups("texture/" .. tostring(o.themeTexture), { o.themeTexture }) end
    end
  end
  return r
end)

-- Tying something to an object that isn't there crashes the game, e.g. plates that hang on the floor in a level without one.
hook("createJoint", function(orig, j, ...)
  if type(j) == "table" and not (objects.world[j.end1] and objects.world[j.end2]) then return end
  return orig(j, ...)
end)

---------------------------------------------------------------- creating objects while playing
CBM.someBehaviour = {} -- eb and bb say whether the cheat menu gives enemies or blocks a behaviour
local BASIC = GAME.basic or { wood = true, glass = true, stone = true }
function CBM.isBasicBlock(d) return d.group ~= "birds" and not d.levelGoal and BASIC[d[MATERIAL]] and (d.density or 0) > 0 end
hook("createObject", function(orig, tbl, def, ...)
  CBM.loadPictures(def)
  local n = orig(tbl, def, ...)
  local d = n and tbl.blocks[def]
  if d and objects.world[n] and (d.cbmEnemy or d.cbmBlock
    or (isEnemy[def] and (CBM.enemyBehaviours[F.enemy_behaviour] or CBM.someBehaviour.eb))
    or ((CBM.blockBehaviours[F.block_effect] or CBM.someBehaviour.bb) and CBM.isBasicBlock(d))) then state.tracked[n] = objects.world[n] end
  if d and objects.world[n] then
    objects.world[n].cbmWas = { friction = d.friction, restitution = d.restitution, density = d.density, strength = d.strength, defence = d.defence, radius = d.radius }
    emit("create", objects.world[n], d)
  end
  return n
end)
-- The engine takes seconds for each picture when something loose sits deep inside something fixed or appears in a portal,
-- where it divides by its speed. What mods put there goes up until it is free.
local function halves(o)
  local b, s = blockTable.blocks[o.definition], o.cbmSize or 1
  if not b then return 0, 0 end
  -- Seasons says it itself, with -1 for what a shape doesn't have.
  if GAME.id and (o.radius or 0) > 0 then return o.radius, o.radius elseif GAME.id and (o.width or 0) > 0 then return o.width / 2, o.height / 2 end
  if type(b.radius) == "number" then return b.radius * s, b.radius * s end
  local w, h = b.width, b.height
  if type(w) == "number" and type(h) == "number" then return w / 2 * s, h / 2 * s end
  if not b.sprite or b.sprite == "" then return 0, 0 end
  if GAME.id then w, h = g.res.getSpriteBounds("", b.sprite) else w, h = res.getSpriteBounds(b.sprite) end
  s = s * physicsScale * (o.density == 0 and 0.5 or 0.46)
  return (w or 0) * s * (b.scaleX or b.scale or 1), (h or 0) * s * (b.scaleY or b.scale or 1)
end
CBM.halves = halves
-- How far a ball goes from its middle, or nil if it isn't one.
function CBM.radius(o) if (o.radius or 0) > 0 then return o.radius end end
local function isFixed(o)
  local b = blockTable.blocks[o.definition]
  if not b or not o.x or (o.density or 0) ~= 0 or b.controllable then return false end
  if GAME.isPortal and GAME.isPortal(o) then return true end
  local m = blockTable.materials and blockTable.materials[b.material] or {}
  return not (b.sensor or b.isSensor or o.isSensor or m.isSensor or b.cbmGhost or b.collision == false or m.collision == false)
end
local function isInside(f, o, x, y)
  local w, h = halves(o)
  local r = GAME.isPortal and GAME.isPortal(f) and math.max(w, h) + 0.1 * U or math.min(w, h) * 0.5
  w, h = halves(f)
  local dx, dy, c, s = x - f.x, y - f.y, math.cos(f.angle or 0), math.sin(f.angle or 0)
  return math.abs(dx * c + dy * s) < w + r and math.abs(dy * c - dx * s) < h + r
end
local function lift(o, x, y)
  local top = y
  for _ = 1, 100 do
    local hit
    for _, f in pairs(objects.world) do if f ~= o and isFixed(f) and isInside(f, o, x, top) then hit = true; break end end
    if not hit then break end
    top = top - 0.2 * U
  end
  if top ~= y then setPosition(o.name, x, top); o.x, o.y = x, top end
end
function CBM.clear(o, x, y)
  x, y = x or o.x, y or o.y
  if not x or not y then return end
  if (o.density or 0) > 0 then return lift(o, x, y) end
  if not isFixed(o) then return end
  o.x, o.y = x, y
  for _, l in pairs(objects.world) do if l.x and (l.density or 0) > 0 and isInside(o, l, l.x, l.y) then lift(l, l.x, l.y) end end
end
-- CBM.spawn("enemy:slime", x, y, { vx = 1, vy = -2, angle = 0, life = 5 })
function CBM.spawn(id, x, y, o)
  local def = CBM.resolve(id)
  if not def then CBM.error("spawn", "no object called " .. tostring(id)); return end
  o = o or {}
  local n = createObject(blockTable, def, nil, x, y)
  local obj = n and objects.world[n]
  if not obj then return end
  local d = blockTable.blocks[def]
  if o.angle then setRotation(n, o.angle); obj.angle = o.angle end
  CBM.clear(obj)
  if d.controllable then
    obj.cbmCopy = true
    if GAME.asCopy then GAME.asCopy(obj) else obj.controllable = false; obj.damageDone = 0 end
  end
  if d.levelGoal then obj.levelGoal = true; levelGoals[n] = obj; timeWithoutLevelGoals = 0 end
  if GAME.asNew then GAME.asNew(obj, d) end
  pcall(startAnimations, n)
  pcall(setSleeping, n, false)
  if o.vx or o.vy then setVelocity(n, o.vx or 0, o.vy or 0); obj.xVel, obj.yVel = o.vx or 0, o.vy or 0 end
  if o.life then CBM.after(o.life, function() if alive(obj) then CBM.particles("smokeBuff", obj.x, obj.y, 4); destroyObject(n, true, true) end end) end
  return obj
end
local spawn = CBM.spawn

---------------------------------------------------------------- level lifecycle
local function visibleBirdPool()
  local p = {}
  for _, id in ipairs(loadedObjects and loadedObjects.isDarkSideLevel and Characters.darkSideChars or Characters.lightSideChars) do p[#p + 1] = Characters.list[id].def end
  return p
end
local function swapLoadedLevel()
  if not loadedObjects or not loadedObjects.world then return end
  if type(F.force_theme) == "string" and blockTable.themes[F.force_theme] then loadedObjects.theme = F.force_theme end
  local birdPool = visibleBirdPool()
  local enemyPool = copy(GAME.enemyPool) or { "LEVELGOAL_PIG_BATTLEDROID", "LEVELGOAL_PIG_TUSKENRAIDER", "LEVELGOAL_PIG_ZAMWESELL", "LEVELGOAL_PIG_GUNRAY", "LEVELGOAL_PIG_SEBULBA_NORMAL" }
  for id in pairs(CBM.enemies) do enemyPool[#enemyPool + 1] = PREFIX.enemy .. id end
  for _, o in pairs(loadedObjects.world) do
    local d = o.definition and blockTable.blocks[o.definition]
    if d and isBird[o.definition] and on("random_birds") then o.definition = CBM.pick(birdPool)
    elseif d and d.type == "circle" and isEnemy[o.definition] and on("random_enemies") and (GAME.enemyPool or string.find(o.definition, "^LEVELGOAL_")) then o.definition = CBM.pick(enemyPool) end
  end
end
-- filterLoadedLevel runs after the level file is read and before any object is created.
hook("filterLoadedLevel", function(orig, ...)
  local r = orig(...)
  guard("level swap", swapLoadedLevel)
  emit("levelFile", loadedObjects)
  return r
end)

-- Newcomers drop in from just above. Until they have landed (or the first bird flies) nothing can hurt an enemy.
local function landSafely()
  local list = CBM.enemiesAlive()
  for _, o in ipairs(list) do if type(o.strength) == "number" and not o.cbmLanding then o.cbmLanding = o.strength; o.strength = 1e6 end end
  local function finish()
    for _, o in ipairs(list) do if o.cbmLanding then o.strength = o.cbmLanding; o.cbmLanding = nil end end
  end
  CBM.after(2.5, finish)
  state.landed = finish
end
local function spawnExtras()
  local goals = {}
  for _, o in ipairs(CBM.enemiesAlive()) do
    local d = blockTable.blocks[o.definition]
    if d and d.type == "circle" and not d.cbmEnemy then goals[#goals + 1] = o end
  end
  if #goals == 0 then return end
  local before = #CBM.enemiesAlive()
  if currentFolder ~= "cbm" then
    for id, e in pairs(CBM.enemies) do
      local s = e.spawn
      if s and s.enabled ~= false and math.random() <= (s.chance or 1) then
        for _ = 1, (s.count or 1) do
          local a = CBM.pick(goals)
          spawn(PREFIX.enemy .. id, a.x + CBM.random(-0.5, 0.5) * U, a.y - CBM.random(0.35, 0.6) * U)
        end
      end
    end
  end
  for i = 1, math.floor(num("enemy_copies", 0)) do
    for _, a in ipairs(goals) do spawn(a.definition, a.x + CBM.random(-0.2, 0.2) * U, a.y - 0.4 * U * i) end
  end
  if #CBM.enemiesAlive() > before then landSafely() end
end

-- The game remembers what was collected in a level and leaves it out the next time. The level for trying things
-- out is a different one every time.
if SettingsWrapper and SettingsWrapper.getCollectableBlock then
  hook("getCollectableBlock", function(orig, self, level, ...) if level == "cbm_test" then return nil end return orig(self, level, ...) end, SettingsWrapper)
end

if GameScene and GameScene.onEntry then
  hook("onEntry", function(orig, ...)
    newState()
    local r = orig(...)
    playing = true
    state.level = levelName
    pcall(setDeltaTimeMultiplier, baseTime)
    guard("level script", CBM.runLevelScript)
    emit("levelStart", levelName)
    return r
  end, GameScene)
  hook("onExit", function(orig, ...)
    playing = false
    emit("levelEnd", levelName)
    newState()
    return orig(...)
  end, GameScene)
end

-- Notices enemies that are gone since the last frame.
local function watchEnemies()
  local goals = {}
  for _, o in ipairs(CBM.enemiesAlive()) do goals[o.name] = o end
  for n, o in pairs(state.known) do
    if not goals[n] and not o.cbmQuiet then
      emit("enemyDestroyed", o)
      if on("explosive_enemies") and o.x then CBM.explode(o.x, o.y, num("explosion_power", 1), 1.2 * U * num("explosion_radius", 1)) end
    end
  end
  state.known = goals
end

---------------------------------------------------------------- the slingshot and birds in flight
hook("calculateImpulseVectorForBird", function(orig, x, y, bird)
  local v = orig(x, y, bird)
  local m = num("launch_power", 1)
  local d = bird and bird.definition and blockTable.blocks[bird.definition]
  if d and d.cbmPower then m = m * d.cbmPower end
  -- The engine caps speed, so power beyond the cap turns into a flatter, longer flight instead.
  state.boost = math.max(1, m * math.min(1, math.sqrt(x * x + y * y)) * (GAME.full and GAME.full / GAME.fastest or 0.84))
  if v and m ~= 1 then v.x = v.x * m; v.y = v.y * m end
  if v and CBM.aimFix then v = guard("aim", CBM.aimFix, v, x, y, bird) or v end
  return v
end)
if not GAME.ownScore then hook("addScore", function(orig, s, ...) return orig(math.floor((s or 0) * num("score_multiplier", 1)), ...) end) end

function CBM.addBird(id)
  local def = CBM.resolve(id)
  if not def then return end
  local last = 0
  for _, v in pairs(birds) do if v.startNumber and v.startNumber > last then last = v.startNumber end end
  local n = createObject(blockTable, def, nil, levelStartPosition.x - 0.35 * U, levelStartPosition.y + 0.3 * U)
  local o = n and objects.world[n]
  if not o then return end
  if GAME.id then last = math.max(last, currentBirdIndex or 0) end
  o.startNumber = last + 1
  o.controlRadius = 5.5 * slingshotScale; o.damageDone = 0; o.controllable = true
  birds[n] = o
  if GAME.asBird then GAME.asBird(o); GAME.moreBirds() end
  pcall(startAnimations, n)
  return o
end

-- Extra copies of a bird in a fan around its current direction.
function CBM.fan(bird, count, spread, life)
  local vx, vy = velocity(bird)
  for i = 1, count do
    local side = i % 2 == 0 and 1 or -1
    local a = math.ceil(i / 2) * (spread or 0.12) * side
    spawn(bird.definition, bird.x, bird.y + math.ceil(i / 2) * 0.22 * U * side,
      { vx = vx * math.cos(a) - vy * math.sin(a), vy = vx * math.sin(a) + vy * math.cos(a), life = life or 7 })
  end
end

hook("applyForceToSelectedBird", function(orig, bird, ...)
  local r = orig(bird, ...)
  if not bird then return r end
  state.launches = state.launches + 1
  state.slowed = nil
  guard("launch", function()
    local d = blockTable.blocks[bird.definition]
    local extra = math.floor(num("multishot", 1) * (trait(bird.definition, "shots") or 1)) - 1
    if extra > 0 then CBM.after(0.06, function() if alive(bird) then CBM.fan(bird, extra, num("fan_spread", 0.12), num("fan_life", 7)) end end) end
    if on("infinite_birds") and not getNextBird((bird.startNumber or 1) + 1) then CBM.addBird(bird.definition) end
  end)
  emit("launch", bird)
  return r
end)
hook("checkLevelFailed", function(orig, ...)
  if on("never_fail") or on("infinite_birds") then return false end
  return orig(...)
end)

-- Called once per use of a bird's power, just before the game runs its own version.
hook("addBirdSpecialParticles", function(orig, bird, ...)
  local d = bird and blockTable.blocks[bird.definition]
  if d and d.cbmBird and d.cbmBird.ability then
    local x, y = CBM.cursorWorld()
    CBM.later(CBM.usePower, d.cbmBird.ability, bird, x, y, (d.cbmBird.power or 1) * num("power_strength", 1))
  end
  if bird then
    local x, y = CBM.cursorWorld()
    local list = CBM.extraPowers and CBM.extraPowers(bird) or {}
    if CBM.powers[F.extra_power] then list[#list + 1] = F.extra_power end
    for _, id in ipairs(list) do CBM.later(CBM.usePower, id, bird, x, y, num("power_strength", 1)) end
  end
  CBM.later(emit, "ability", bird)
  return orig(bird, ...)
end)

hook("birdCollision", function(orig, a, b, force, damage, x, y, ...)
  local r = orig(a, b, force, damage, x, y, ...)
  local oa, ob = objects.world[a], objects.world[b]
  local bird, other = oa, ob
  if ob and (ob.shot or ob.cbmCopy) then bird, other = ob, oa end
  if bird and (bird.shot or bird.cbmCopy) then
    local key = bird.name .. "/" .. tostring(other and other.name)
    if not state.hits[key] or state.t - state.hits[key] > 0.25 then
      state.hits[key] = state.t
      CBM.later(emit, "birdHit", bird, other, force or 0)
    end
  end
  return r
end)
CBM.on("birdHit", function(bird, other)
  local first = not state.exploded[bird.name]
  state.exploded[bird.name] = true
  local d = blockTable.blocks[bird.definition]
  if first and on("impact_slowmo") and bird == flyingBird then
    CBM.setTimeScale("impact", num("slowmo_amount", 0.25))
    CBM.after(0.12, function() CBM.setTimeScale("impact", nil) end)
  end
  if first and on("explosive_birds") then CBM.explode(bird.x, bird.y, num("explosion_power", 1), 1.3 * U * num("explosion_radius", 1)) end
  local boom = trait(bird.definition, "explode")
  if first and type(boom) == "number" and boom > 0 then CBM.explode(bird.x, bird.y, boom * num("explosion_power", 1), 1.3 * U * num("explosion_radius", 1)) end
end)

-- Not every contact raises a collision event for copies, so flight ends for them when they slow down.
local function steer(dt)
  local b = flyingBird
  if not alive(b) or not b.x or not b.xVel then return end
  local def = b.definition
  local hit = b.hasCollided or b.collision
  if on("endless_ability") then birdSpecialtyAvailable = true end
  if on("fly_mode") then
    local sp, x, y = num("fly_speed", 4) * U, 0, 0
    if keyHold.LEFT or keyHold.A then x = -sp end
    if keyHold.RIGHT or keyHold.D then x = sp end
    if keyHold.UP or keyHold.W then y = -sp end
    if keyHold.DOWN or keyHold.S then y = sp end
    if x ~= 0 or y ~= 0 then CBM.setVelocity(b, x, y); return end
  end
  if hit then return end
  local lift = 0
  if state.boost > 1 then lift = 1 - 1 / state.boost ^ 2 end
  lift = lift + (1 - (trait(def, "gravity") or 1) * num("bird_gravity", 1))
  if lift ~= 0 then push(b, 0, -CBM.gravity() * lift * dt) end
  local trail = F.bird_trail ~= "none" and F.bird_trail or trait(def, "trail")
  if trail and every("trail", 0.05, dt) then CBM.particles(trail, b.x, b.y, 1) end
  if num("bird_spin", 0) ~= 0 then pcall(setAngularVelocity, b.name, num("bird_spin", 0)) end
  if on("bomb_trail") and every("bomb_trail", 0.18, dt) then CBM.explode(b.x, b.y, 0.35, 0.6 * U, true) end
  local h = math.max(num("homing", 0), trait(def, "homing") or 0)
  if h > 0 then
    local t = CBM.nearestEnemy(b.x, b.y)
    if t then
      local vx, vy = velocity(b)
      local s = math.sqrt(vx * vx + vy * vy)
      local dx, dy = t.x - b.x, t.y - b.y
      local l = math.sqrt(dx * dx + dy * dy)
      if s > 0.5 * U and l > 0.01 * U then
        local k = math.min(1, h * dt * 4)
        CBM.setVelocity(b, vx + (dx / l * s - vx) * k, vy + (dy / l * s - vy) * k)
      end
    end
  end
end

---------------------------------------------------------------- mod levels
function CBM.playLevel(id)
  local idx
  for i, l in ipairs(CBM.levels) do if l.id == id or i == id then idx = i end end
  if not idx then CBM.log("ERROR no level called " .. tostring(id)); return end
  local l = CBM.levels[idx]
  if GAME.playLevel then CBM.log("loading level " .. l.name); return GAME.playLevel(l, idx) end
  if objects then objects.previousLevel = nil end
  SettingsWrapper:setIsDarkSide(l.side == "dark")
  setCurrentFolder("cbm")
  setCurrentLevel(idx)
  levelFolder = nil
  setLevelFolder(levelPath .. "/cbm/")
  setLevelName(l.id)
  CBM.log("loading level " .. l.name)
  eventManager:notify({ id = events.EID_CHANGE_SCENE, target = "GameScene" })
end
-- The script of a level runs each time the level starts. What it listens to ends with the level.
function CBM.runLevelScript()
  local l = currentFolder == "cbm" and CBM.levels[currentLevel]
  if not l or not l.script then return end
  local fn, err = compile("local level, on, piece, pieces, after = ...; " .. l.script, "=script of " .. l.name)
  if not fn then CBM.log("ERROR " .. tostring(err)); return end
  local function pieces(name)
    local r = {}
    for _, n in ipairs(l.groups and l.groups[name] or { name }) do r[#r + 1] = objects.world[n] end
    return r
  end
  fn(l, function(ev, f) state.listeners[ev] = state.listeners[ev] or {}; table.insert(state.listeners[ev], f) end, function(name) return pieces(name)[1] end, pieces, CBM.after)
end
local levelNames = {}
for _, m in ipairs(C.mods or {}) do
  for _, l in ipairs(m.levels or {}) do l.mod = m.name; CBM.levels[#CBM.levels + 1] = l; levelNames[#levelNames + 1] = l.id end
end
local chapterOnly = { unlockedAsDefault = 1, comicRequiredBeforeLevel = 1, isAlternativePathLevel = 1, levelPage = 1, levelNumberSuffix = 1, lastLevelOfEpisode = 1, isShopPromoPromptLevel = 1, showAccountPromo = 1 }
-- Lists the mod levels as one more level pack. The game rebuilds its lists whenever a level loads
-- (initializeEventSystem), so this runs again after that; it does nothing while the entries are there.
local function registerLevels()
  if GAME.registerLevels then return GAME.registerLevels() end
  if #levelNames == 0 or not actions or not actions.myLevels or not actions.myLevelsMetadata or not actions.myEpisodesMetadata then return end
  if not actions.myLevels.cbm or not actions.myEpisodesMetadata.cbm or not actions.myLevelsMetadata[levelNames[1]] then
    actions.myLevels.cbm = levelNames
    actions.myEpisodesMetadata.cbm = { levelNumberPrefix = "MOD", levelsAvailableInFree = #levelNames, unlockedAsDefault = true, PCCreditsPerStar = { 0, 0, 0 },
      mainMenuTheme = "theme_menu_main_city", starsToUnlockOtherSide = 0,
      alternativeRouteFirstLevelNumber = {}, alternativeRouteLastLevelNumber = {}, alternativeRouteStartLevelNumber = {}, alternativeRouteEndLevelNumber = {} }
    if actions.myPages then actions.myPages.cbm = { #levelNames } end
    for _, l in ipairs(CBM.levels) do
      -- A level that started as one of the game's own keeps what makes that one special, such as a boss fight.
      local md = { cbm = true, musicName = l.music }
      for k, v in pairs(l.from and actions.myLevelsMetadata[l.from] or {}) do if not chapterOnly[k] and md[k] == nil then md[k] = v end end
      actions.myLevelsMetadata[l.id] = md
    end
  end
  if starTable and not starTable[levelNames[1]] then
    for _, l in ipairs(CBM.levels) do
      local s = l.stars or { 30000, 60000 }
      starTable[l.id] = { silverScore = s[1], goldScore = s[2], eagleScore = s[2] }
    end
  end
end
hook("initializeEventSystem", function(orig, ...) local r = orig(...); guard("levels", registerLevels); return r end)
-- The level editor tells the running game what is new about a level before loading it again.
function CBM.updateLevel(l)
  for _, o in ipairs(CBM.levels) do
    if o.id == l.id then o.name, o.side, o.stars, o.from, o.music, o.script, o.groups = l.name, l.side, l.stars, l.from, l.music, l.script, l.groups end
  end
  if starTable then starTable[levelNames[1]] = nil end
  if actions and actions.myLevels then actions.myLevels.cbm = nil end
  if GAME.id and g_episodes then g_episodes.cbm = nil end
  guard("levels", registerLevels)
end
-- After a win the game offers to switch sides once per chapter; mod levels have no other side.
hook("isEpisodeEpicSelectionShown", function(orig, self, id, ...) return id == "cbm" or orig(self, id, ...) end, SettingsWrapper)
-- Mod levels have no level selection screen of their own: leaving one goes to the main menu.
hook("returnToLevelSelection", function(orig, ...)
  if currentFolder ~= "cbm" then return orig(...) end
  CBM.showLevels = true
  gotoMenuLevel("MainMenu")
end)
hook("gotoNextLevel", function(orig, ...) if currentFolder == "cbm" then return setNextLevel() end return orig(...) end)
hook("setNextLevel", function(orig, ...)
  if currentFolder ~= "cbm" then return orig(...) end
  if currentLevel < #CBM.levels then CBM.playLevel(currentLevel + 1) else returnToLevelSelection() end
end)

---------------------------------------------------------------- quick actions
local A = CBM.actions
A.win = function() CBM.eachEnemy(function(o) o.cbmShield = nil; destroyObject(o.name) end) end
A.restart = function() setLevelLoadingAfterRestartFromGame() end
A.coins = function() SettingsWrapper:addAmount("credits", 10000); CBM.log("added 10,000 coins") end
A.boom_all = function() CBM.eachEnemy(function(o) CBM.explode(o.x, o.y, 1.2, 1.3 * U) end) end
A.shake = function() CBM.shake(2, 0.6); loose(function(o) push(o, CBM.random(-1.4, 1.4) * U, -CBM.random(0.6, 1.8) * U) end) end
A.clear_blocks = function()
  loose(function(o)
    local d = blockTable.blocks[o.definition]
    if d and CBM.isBasicBlock(d) then destroyObject(o.name, true) end
  end)
end
A.flip_gravity = function() F.gravity = -num("gravity", 1); setWorldGravity(baseWX, baseWY) end
A.bird_refill = function()
  local b = currentBirdName and objects.world[currentBirdName] or flyingBird
  if b then CBM.addBird(b.definition) end
end
A.tnt_drop = function() CBM.eachEnemy(function(o) spawn("BLOCK_TNT_3X3", o.x, o.y - 1.5 * U) end) end
A.clone_enemies = function() CBM.eachEnemy(function(o) spawn(o.definition, o.x + 0.1 * U, o.y - 0.5 * U) end) end
A.freeze_all = function() loose(function(o) setVelocity(o.name, 0, 0); setAngularVelocity(o.name, 0) end) end
A.launch_all = function() loose(function(o) push(o, CBM.random(-1, 1) * U, -4 * U) end) end
A.ice_all = function() loose(function(o) if not o.levelGoal then pcall(actions.freezeObject, o.name) end end) end

function CBM.set(id, v)
  local r = CBM.rows and CBM.rows[id]
  local was = F[id]
  F[id] = v
  if not r or r.tune then CBM.retune() end
  if not r or r.tune or r.world then
    pcall(setWorldGravity, baseWX, baseWY)
    pcall(setDeltaTimeMultiplier, baseTime)
  end
  if id == "music_volume" or id == "effects_volume" then CBM.applyVolume() end
  if r and r.apply then guard(id, r.apply, v, was) end
  emit("feature", id, v)
end
-- Something may bend gravity for a while: a function that returns its direction every frame, or nil.
function CBM.bendGravity(id, fn) CBM.bends[id] = fn end
CBM.bends = {}
local bent
local function bendGravity(dt)
  local x, y
  for id, fn in pairs(CBM.bends) do local a, b = guard(id, fn, dt); if a then x, y = (x or 0) + a, (y or 0) + b end end
  if x then
    rawGravity(x, y)
    if not bent or every("bend", 0.5, dt) then loose(function(o) pcall(setSleeping, o.name, false) end) end
    bent = true
  elseif bent then bent = nil; setWorldGravity(baseWX, baseWY) end
end

---------------------------------------------------------------- live link with the loader
local cmdNext = 1
local function poll()
  local file = "cbm_cmd_" .. cmdNext .. ".lua"
  if not fileExistsInAppData(file) then return end
  cmdNext = cmdNext + 1
  env.CBM_IN = {}
  loadTableFromFile(file, "CBM_IN")
  local fn, err = compile(env.CBM_IN.code or "", "=live")
  if not fn then CBM.log("ERROR " .. tostring(err)); return end
  local r = { pcall(fn) }
  if not r[1] then CBM.log("ERROR " .. tostring(r[2])) elseif r[2] ~= nil then CBM.log("= " .. tostring(r[2])) end
end

---------------------------------------------------------------- mouse and keyboard tools, chaos
local function toward(x, y, strength, dt)
  CBM.near(x, y, 4 * U, function(o, d, dx, dy) if d > 0.05 * U then push(o, -dx * strength * U * dt, -dy * strength * U * dt) end end)
end
local function randomGoal() local l = CBM.enemiesAlive(); if #l > 0 then return CBM.pick(l) end end
local function mouseTools(dt)
  local x, y = CBM.cursorWorld()
  if on("click_explode") and keyPressed.RBUTTON then CBM.explode(x, y, num("explosion_power", 1), 1.2 * U * num("explosion_radius", 1)) end
  if on("click_spawn") and keyPressed.MBUTTON then spawn(F.spawn_object or "BLOCK_TNT_3X3", x, y) end
  if on("delete_key") and keyPressed.X then local o = CBM.objectAt(x, y); if o then destroyObject(o.name) end end
  if on("clone_key") and keyPressed.C then local o = CBM.objectAt(x, y); if o then spawn(o.definition, x + 0.25 * U, y - 0.25 * U) end end
  if on("pull_key") and keyHold.B then toward(x, y, 9, dt) end
  if on("push_key") and keyHold.V then toward(x, y, -9, dt) end
  if on("brake_key") and keyPressed.Z then A.freeze_all() end
  if on("teleport_key") and keyPressed.Y and alive(flyingBird) then setPosition(flyingBird.name, x, y) end
  if on("grab_key") then
    if keyHold.G then
      state.grab = state.grab or CBM.objectAt(x, y)
      local o = state.grab
      if alive(o) then CBM.setVelocity(o, (x - o.x) * 12, (y - o.y) * 12) end
    else state.grab = nil end
  end
  if on("slowmo_key") then
    local want = keyHold.SHIFT and num("slowmo_amount", 0.25) or nil
    if want ~= CBM.timeScales.key then CBM.setTimeScale("key", want) end
  end
  if on("freeze_key") and keyPressed.T then CBM.setTimeScale("freeze", not CBM.timeScales.freeze and 0.0001 or nil) end
end
local function chaos(dt)
  if on("random_gravity") and every("random_gravity", 6, dt) then rawGravity(baseWX + CBM.random(-1, 1) * WIND, baseWY * CBM.random(-0.5, 1.5)) end
  if on("tnt_rain") and every("tnt_rain", 1.6, dt) then local a = randomGoal(); if a then spawn("BLOCK_TNT_3X3", a.x + CBM.random(-1.5, 1.5) * U, a.y - 4 * U) end end
  if on("rock_rain") and every("rock_rain", 1.1, dt) then local a = randomGoal(); if a then spawn("BLOCK_ROCK_ROUND_4X4_1", a.x + CBM.random(-2, 2) * U, a.y - 4 * U, { life = 12 }) end end
  if on("enemy_rain") and every("enemy_rain", 5, dt) then local a = randomGoal(); if a then spawn(a.definition, a.x + CBM.random(-1.5, 1.5) * U, a.y - 3 * U) end end
  if on("earthquake") and every("earthquake", 4, dt) then CBM.shake(1.5, 0.5); loose(function(o) push(o, CBM.random(-1.2, 1.2) * U, -0.9 * U) end) end
  if on("tornado") then
    state.tornado = (state.tornado or 3 * U) + dt * 0.7 * U
    if state.tornado > 9 * U then state.tornado = 2 * U end
    loose(function(o) local dx = state.tornado - o.x; if math.abs(dx) < U then push(o, dx * 5 * dt, -5.5 * U * dt) end end)
  end
  if on("enemy_hop") and every("enemy_hop", 2.5, dt) then CBM.eachEnemy(function(o) push(o, CBM.random(-0.8, 0.8) * U, -2.4 * U) end) end
  if on("enemy_float") then CBM.eachEnemy(function(o) push(o, 0, -(CBM.gravity() + 0.15 * U) * dt) end) end
  local b = flyingBird
  if on("bird_magnet") and alive(b) and b.x then
    CBM.near(b.x, b.y, 1.2 * U, function(o, d, dx, dy) if d > 0.05 * U then push(o, -dx * 14 * U * dt, -dy * 14 * U * dt) end end)
  end
end
hook("addCameraShake", function(orig, mode, speed, distortion, time)
  -- Always make one, even when shaking is off: the game keeps the one it asks for when a level starts.
  return orig(mode, speed, (distortion or 2) * math.max(0, num("shake_amount", 1)), time)
end)
hook("putParticles", function(orig, p, ...)
  if type(p) == "table" then CBM.loadParticlePictures(p.particles) end
  local k = GAME.ownParticles and 1 or num("particle_amount", 1)
  if k ~= 1 and type(p) == "table" then
    p.amount = math.floor((p.amount or (particleTable.particles[p.particles] or {}).amount or 1) * k + 0.5)
    if p.amount < 1 then return end
  end
  return orig(p, ...)
end)
-- For everything that breaks.
function CBM.broke(o)
  if not o.x or (o.density or 0) <= 0 or o.levelGoal or o.controllable then return end
  if (o.strength or 0) <= 0 or not o.cbmBroken then o.cbmBroken = true; CBM.later(emit, "broken", { definition = o.definition, x = o.x, y = o.y, angle = o.angle, name = o.name }) end
  if on("popping_blocks") and math.random() < 0.5 then CBM.explode(o.x, o.y, 0.4, 0.6 * U, true) end
end
hook("destroyObject", function(orig, n, quiet, ...)
  local o = n and objects.world[n]
  if o and not quiet and not GAME.ownBroken then CBM.broke(o) end
  return orig(n, quiet, ...)
end)

---------------------------------------------------------------- every frame
local booted, bootT, cmdTimer, logTimer = false, 0, 0, 0
CBM.fps = 0
local fpsN, fpsT = 0, 0
local clock = g.os and g.os.clock
local lastClock = clock and clock() or 0
hook("update", function(orig, dt, ...)
  local real = dt
  if clock then local c = clock(); real = math.max(0, math.min(0.25, c - lastClock)); lastClock = c end
  CBM.realDt = real
  if CBM.timeScale() ~= usedScale then setDeltaTimeMultiplier(baseTime) end
  -- While the in-game menu is open the game must not see the keys and clicks meant for it.
  local kp, kh, kr = keyPressed, keyHold, keyReleased
  if CBM.menu.open then keyPressed, keyHold, keyReleased = {}, {}, {} end
  -- A click on a point of the level that nobody made with the mouse.
  local click, cx, cy = CBM.fakeClick, cursor and cursor.x, cursor and cursor.y
  if click and cursor then
    CBM.fakeClick = nil
    cursor.x, cursor.y = physicsToScreenTransform(click[1], click[2])
    keyPressed = g.setmetatable({ LBUTTON = true }, { __index = keyPressed })
  end
  -- An error inside the game's own update would freeze it silently, so report it and carry on.
  local ok, err = pcall(orig, dt, ...)
  keyPressed, keyHold, keyReleased = kp, kh, kr
  if click and cursor then cursor.x, cursor.y = cx, cy end
  if not ok then CBM.error("game update", err) end
  if not booted then
    booted = true
    CBM.log("runtime " .. CBM.version .. " ready: " .. #(C.mods or {}) .. " mods, " .. #CBM.levels .. " levels")
    emit("ready")
  end
  guard("levels", registerLevels)
  bootT = bootT + real
  if C.autoLevel and g_inMainMenu and bootT > 1.5 then local l = C.autoLevel; C.autoLevel = nil; guard("auto level", CBM.playLevel, l) end
  fpsT, fpsN = fpsT + real, fpsN + 1
  if fpsT >= 0.5 then CBM.fps = fpsN / fpsT; fpsT, fpsN = 0, 0 end
  cmdTimer, logTimer = cmdTimer + real, logTimer + real
  if cmdTimer > 0.3 then cmdTimer = 0; guard("live link", poll) end
  if logTimer > 0.6 then logTimer = 0; CBM.flush() end
  guard("menu", CBM.menuUpdate)
  runQueue()
  if inLevel() then
    state.t = state.t + dt
    guard("speeds", readSpeeds)
    if not state.extras and state.t > 0.25 and levelGoals then state.extras = true; guard("extra enemies", spawnExtras) end
    runTasks(dt)
    if state.landed and birdFired then state.landed(); state.landed = nil end
    guard("watch", watchEnemies)
    guard("steer", steer, dt)
    guard("behaviours", CBM.runBehaviours, dt)
    guard("chaos", chaos, dt)
    guard("gravity", bendGravity, dt)
    if not CBM.menu.open then guard("tools", mouseTools, dt) end
  end
  emit("update", dt)
end)

---------------------------------------------------------------- audio
do
  local mv, ev = 1, 1
  if setMusicVolume then hook("setMusicVolume", function(orig, v, ...) mv = v or mv; return orig(mv * num("music_volume", 1), ...) end) end
  if setEffectsVolume then hook("setEffectsVolume", function(orig, v, ...) ev = v or ev; return orig(ev * num("effects_volume", 1), ...) end) end
  function CBM.applyVolume() pcall(setMusicVolume, mv); pcall(setEffectsVolume, ev) end
end

---------------------------------------------------------------- small saved table for each mod
-- CBM.store("best").score = 5; CBM.saveStore()
if fileExistsInAppData("cbmstore.lua") then pcall(loadTableFromFile, "cbmstore.lua", "CBM_STORE") end
CBM_STORE = CBM_STORE or {}
function CBM.store(name)
  local k = (CBM.currentMod or "cbm") .. "_" .. (name or "data")
  CBM_STORE[k] = CBM_STORE[k] or {}
  return CBM_STORE[k]
end
function CBM.saveStore() savePersistentLuaFile("cbmstore.lua", "CBM_STORE") end

---------------------------------------------------------------- mods
function CBM.startMods()
  for _, m in ipairs(C.mods or {}) do
    CBM.mods[m.id] = m
    for k, v in pairs(m.texts or {}) do CBM.texts[k] = v end
  end
  for _, m in ipairs(C.mods or {}) do
    for _, s in ipairs(m.scripts or {}) do
      CBM.currentMod = m.id
      local fn, err = compile(s.code, "=" .. m.id .. "/" .. s.name)
      if fn then guard("script " .. s.name, fn, m) else CBM.log("ERROR " .. tostring(err)) end
      CBM.currentMod = nil
    end
  end
  CBM.log("runtime loaded")
  CBM.flush()
end
