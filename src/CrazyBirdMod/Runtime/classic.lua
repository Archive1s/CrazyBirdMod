-- CrazyBirdMod runtime, the bridge for Angry Birds Seasons.
-- The other parts were written for Star Wars II. Seasons runs on an older form of the same engine: many functions have
-- other names or are missing, and everything in it is ten times the size. This part is loaded before core.lua. It
-- supplies what is missing, and CBM_GAME tells the other parts what is different. Without CBM_GAME they behave as in
-- Star Wars II.
local g = _G
local pairs, ipairs, type, tostring, pcall = g.pairs, g.ipairs, g.type, g.tostring, g.pcall
local math, string, table = g.math, g.string, g.table
local env = g.getfenv(1)
local C = CBM_CONFIG or {}
local function nothing() end
local function between(a, b) return a + math.random() * (b - a) end

local GAME = {
  id = "seasons",
  unit = 10,                             -- lengths and speeds compared to Star Wars II
  gravity = 1, normalGravity = 20,       -- acceleration per unit of world gravity, and the usual world gravity
  full = 46.2, back = 5.4, fastest = 60, -- speed of a full shot, how far the slingshot is pulled, the engine's speed limit
  force = 1,                             -- strength of a hit compared to Star Wars II
  materialField = "materialName", basic = { wood = true, light = true, rock = true },
  font = "FONT_BASIC", fontScale = 1.8, theme = "theme1",
  ownScore = true, ownBroken = true, ownParticles = true, sizeFields = { "cbmSize" },
  enemyPool = { "SmallPiglette", "MediumPiglette", "LargePiglette", "HelmetPiglette", "GrandpaPiglette" },
  -- What the shared parts call by the names of Star Wars II.
  same = {
    BLOCK_TNT_3X3 = "ExtraBlockTNT", BLOCK_WOOD_2X2_1 = "WoodBlock3", BLOCK_ROCK_1X1_1 = "StoneBlock1", BLOCK_ROCK_4X4_1 = "StoneBlock9",
    BLOCK_ROCK_ROUND_2X2_1 = "StoneBlock8", BLOCK_ROCK_ROUND_4X4_1 = "StoneBlock7", BLOCK_LIGHT_ROUND_4X4_1 = "LightBlock7",
    LEVELGOAL_PIG_BATTLEDROID = "MediumPiglette", LEVELGOAL_PIG_TUSKENRAIDER_SMALL = "SmallPiglette",
  },
  particles = {
    lightningSparks = "lightBlockSparkle", iceExplosion = "snowBuff", gravityBuff = "portalEffectBuff", energySparkBuff = "powerupBuff",
    telepodEffect1 = "portalTeleportation", telepodEffect2 = "portalEffectBuff", bubblePopBuff = "bubblePop", claimStars = "starExplosion", coinBuff = "money",
    crystalBlueBuff = "blueStarBuff", tatooineFire = "flameBuff", leafExplosion_1 = "flowerPetalBuff",
  },
  sounds = {
    medium_explosion_01 = "special_explosion", weapons_battledroid_laser_01 = "laser_sight", block_freeze = "snowball_breaks_a1", bubble_bounce = "trampoline",
    ingame_lazerdeflected_2 = "pontoon_pop", ingame_piglazer_1 = "radar_beep", pigs_darthsidious_special_01 = "light destroyed a2", pigs_darthsidious_special_02 = "light destroyed a1",
    pigs_droideka_special_01 = "magic_portal_enter_01", weapons_jangofett_rocket_01 = "Rocket_Launch01", birds_leia_specialactivate_lvl1 = "pink_activate_01",
    birds_hansolo_specialactivate_01 = "special_group", birds_hansolo_specialactivate_02 = "special_egg", birds_hansolo_specialactivate_03 = "homing_lock",
    birds_luke_specialactivate_1 = "special_boost", birds_luke_specialactivate_2 = "powerup_intro", birds_padawan_special_01 = "special_group",
    birds_obiwan_young_special_lvl1_01 = "big_brother_special_1", birds_leia_special_loop_lvl1 = "pink_special_01", carbonite_launch_01 = "snowball_breaks_a2",
    birds_3CPO_specialactivate_2 = "Globe_Bird_Special_Activation_1", mighty_falcon_fly_63 = "mighty_eagle_fly", birds_anakin_special_01 = "boomerang_activate",
    weapons_lightsaber_boomerang_01 = "boomerang_swish", birds_chewbacca_specialactivate_1 = "big_brother_select", pigs_royalguard_special_01 = "magic_box_reveal_01",
    birds_R2D2_special_activate_1 = "radar_beep", coin_collect_01 = "star_collect",
  },
}
for k, v in pairs(C.same or {}) do if not GAME.same[k] then GAME.same[k] = v end end
CBM_GAME = GAME

---------------------------------------------------------------- names that Seasons doesn't have
-- Empty ones, so that the shared parts find something to hook. The game's own moments call them further down.
for _, n in ipairs({ "loadBlockData", "populateCharacterParticles", "filterLoadedLevel", "applyForceToSelectedBird", "addBirdSpecialParticles",
  "initializeEventSystem", "startAnimations", "draw", "addScoreToBirdQuest" }) do
  if env[n] == nil then env[n] = nothing end
end
function getBirdQuestProgress() return 1, 1 end
function getUnlimitedAmount() return 1 end
function isCharacterVisible() return true end
SettingsWrapper = SettingsWrapper or { isEpisodeEpicSelectionShown = nothing, isOppositeSideCharacterEnabledForSide = nothing, setIsDarkSide = nothing, addAmount = nothing }
slingshotScale, cameraShakeModeSine = 1, 1

Characters = { list = {}, lightSideChars = {}, darkSideChars = {} }
for _, c in ipairs({ { "Red", "RedBird" }, { "Blues", "SmallBlueBird" }, { "Chuck", "YellowBird" }, { "Bomb", "BlackBird" }, { "Matilda", "BasicBird2" }, { "Hal", "BoomerangBird" },
  { "Terence", "RedBigBird" }, { "Bubbles", "GlobeBird" }, { "Stella", "PinkBird" }, { "Wingman", "Wingman" } }) do
  Characters.list[c[1]] = { def = c[2] }
  table.insert(Characters.lightSideChars, c[1])
end
function GAME.notBird(n) return string.find(n, "^Bait") or string.find(n, "^Mighty") end

function savePersistentLuaFile(file, name) return saveLuaFile(file, name, true) end
-- Loading a file that isn't there gives an empty table and no error.
function fileExistsInAppData(file)
  env.CBM_PROBE = {}
  pcall(loadTableFromFile, file, "CBM_PROBE")
  return g.next(env.CBM_PROBE) ~= nil
end

function isInGameplay() return currentGameMode == updateGame end
function isLevelEnded() return levelCompleted or (levelCompleteTimer or 0) > 0 or currentGameMode ~= updateGame end

---------------------------------------------------------------- objects
native_setAlpha = setAlpha
function getLinearVelocity(n) local o = objects.world[n]; return o and o.xVel or 0, o and o.yVel or 0 end
function getPosition(n) local o = objects.world[n]; if o then return o.x, o.y end end
function getMass(n) local o = objects.world[n]; return o and o.mass or 0 end
function native_setMass(n, mass)
  local o = objects.world[n]
  if o and (o.mass or 0) > 0 then setDensity(n, (o.density or 1) * mass / o.mass) end
end
function native_resizeRadius(n, r) return resizeCircle(n, r) end
function setCollisionEnabled(n, yes) return setSensor(n, not yes) end

-- Seasons can't switch an object off, so one that is held gets put back in its place every frame.
local held = {}
local place, turn = setPosition, setRotation
function setPosition(n, x, y, ...) local h = held[n]; if h then h.x, h.y = x, y end return place(n, x, y, ...) end
function setRotation(n, a, ...) local h = held[n]; if h then h.angle = a end return turn(n, a, ...) end
function setActive(n, yes)
  local o = objects.world[n]
  if yes then
    if held[n] then held[n] = nil; pcall(setGravityEnabled, n, true); pcall(setSleeping, n, false) end
  elseif o and o.x then held[n] = { o = o, x = o.x, y = o.y, angle = o.angle or 0 }; pcall(setGravityEnabled, n, false) end
end
-- Things the game's own debug views use that are missing in the finished game.
local function lines(points, width, red, green, blue, alpha, angle, px, py)
  local c, s, n = math.cos(angle or 0), math.sin(angle or 0), #points
  local function at(p) local x, y = p[1] - (px or 0), p[2] - (py or 0); return (px or 0) + x * c - y * s, (py or 0) + x * s + y * c end
  for i = 1, n do
    local x1, y1 = at(points[i])
    local x2, y2 = at(points[i % n + 1])
    drawLine2D(x1, y1, x2, y2, width or 3, red, green, blue, alpha)
  end
end
if not drawWireFrameRect then
  function drawWireFrameRect(x1, y1, x2, y2, width, _, red, green, blue, alpha, angle, px, py) lines({ { x1, y1 }, { x2, y1 }, { x2, y2 }, { x1, y2 } }, width, red, green, blue, alpha, angle, px, py) end
end
if not drawLine then
  function drawLine(red, green, blue, alpha, x1, y1, x2, y2, _, width) drawLine2D(x1, y1, x2, y2, width or 4, red, green, blue, alpha) end
end
if not drawPolygon then
  function drawPolygon(points, width, _, red, green, blue, alpha, angle, px, py) lines(points, width, red, green, blue, alpha, angle, px, py) end
end
visualizeScreen = visualizeScreen or { x = 0, y = 0 }
if not drawCircle then
  function drawCircle(x, y, r, angle, red, green, blue, alpha, width)
    r = physicsToWorldTransform(r, 0)
    local px, py = x + r, y
    for i = 1, 16 do
      local nx, ny = x + r * math.cos(i / 8 * math.pi), y + r * math.sin(i / 8 * math.pi)
      drawLine2D(px, py, nx, ny, width or 4, red, green, blue, alpha)
      px, py = nx, ny
    end
  end
end
local stiff = {}
function setFixedRotation(n, yes) stiff[n] = yes and objects.world[n] or nil end
local function holdThem()
  for n, o in pairs(stiff) do if objects.world[n] == o then setAngularVelocity(n, 0) else stiff[n] = nil end end
  for n, h in pairs(held) do
    if objects.world[n] ~= h.o then held[n] = nil
    else place(n, h.x, h.y); turn(n, h.angle); setVelocity(n, 0, 0); setAngularVelocity(n, 0) end
  end
end

function removeJointsFromObject(n)
  for _, j in pairs(objects.joints or {}) do if j.end1 == n or j.end2 == n then destroyJointDeferred(j.name) end end
end
function setTopLeft(x, y) setCameraViewport(x, y, x + screenWidth / worldScale, y + screenHeight / worldScale) end

-- How large something is comes from its radius, its width and height or its picture. For the last case the definition
-- carries cbmSize, which counts while the object is being made.
function GAME.resize(b, s)
  if s == 1 then return end
  b.scaleX, b.scaleY = (b.scaleX or 1) * s, (b.scaleY or 1) * s
  if b.type == "circle" and b.radius then b.radius = b.radius * s
  elseif b.type == "box" and b.width and b.height then b.width, b.height = b.width * s, b.height * s
  else b.cbmSize = (b.cbmSize or 1) * s end
end
-- Pictures made at 2 or 3 times the game's own resolution are drawn that much smaller.
function GAME.sharpen(b, detail)
  if not detail or detail == 1 then return end
  b.scaleX, b.scaleY = (b.scaleX or 1) / detail, (b.scaleY or 1) / detail
  if not (b.type == "circle" and b.radius or b.type == "box" and b.width and b.height) then b.cbmSize = (b.cbmSize or 1) / detail end
end
local function fit(b, s)
  local keep = {}
  for _, k in ipairs({ "sizeFactorX", "sizeFactorY", "width", "height", "vertices" }) do keep[k] = b[k] or false end
  if b.type == "circle" or b.density ~= 0 then b.sizeFactorX, b.sizeFactorY = (b.sizeFactorX or 0.92) * s, (b.sizeFactorY or 0.92) * s
  elseif b.type == "polygon" then
    local v = {}
    for i, p in ipairs(b.vertices or {}) do v[i] = { x = (p.x - 0.5) * s + 0.5, y = (p.y - 0.5) * s + 0.5 } end
    b.vertices = v
  else
    local w, h = g.res.getSpriteBounds("", b.sprite or b.damageSprites and b.damageSprites.damage1.sprite or "")
    b.width, b.height = w * physicsScale * s, h * physicsScale * s
  end
  return keep
end
local create = createObject
local function make(tbl, def, ...)
  local b = tbl and tbl.blocks and tbl.blocks[def]
  local keep = b and b.cbmSize and b.cbmSize ~= 1 and fit(b, b.cbmSize)
  local n = create(tbl, def, ...)
  if keep then for k, v in pairs(keep) do b[k] = v or nil end end
  local o = n and objects.world[n]
  if o and b and b.scaleX and b.scaleX == b.scaleY then o.scale = b.scaleX end
  if o and b and b.cbmGhost then pcall(setSensor, n, true) end
  return n
end

-- What goes into a portal comes out of the other one of the same colour. The game crashes when there is no other one. So
-- portals that come later always come in twos, a single one in a level is only a picture, and when one of two goes away
-- the other one goes as well. Portals on the same spot would hand things to and fro for ever, so they keep a distance.
local portals, pictures = {}, {}
local function portalsLike(def)
  local l = {}
  for n, o in pairs(portals) do if objects.world[n] == o and o.definition == def then l[#l + 1] = o end end
  return l
end
function GAME.isPortal(o) return portals[o.name] == o end
local function besidePortals(x, y)
  for _ = 1, 60 do
    local near
    for n, o in pairs(portals) do if objects.world[n] == o and math.abs(o.x - x) < 12 and math.abs(o.y - y) < 14 then near = true end end
    if not near then break end
    x = x + 6
  end
  return x
end
local function pairPortals(def)
  local l = portalsLike(def)
  if #l == 1 then portals[l[1].name] = nil; return destroyObject(l[1].name, true) end
  for i, o in ipairs(l) do if not portals[o.portal.target] or o.portal.target == o.name then o.portal.target = l[i % #l + 1].name end end
end
local function checkPortals()
  local lost
  for n, o in pairs(portals) do if objects.world[n] ~= o then portals[n] = nil; lost = lost or {}; lost[o.definition] = true end end
  for def in pairs(lost or {}) do pairPortals(def) end
  -- One thing without a valid speed would spoil all others it touches.
  if g.next(portals) then
    for n, o in pairs(objects.world) do
      if o.x ~= o.x or o.y ~= o.y then lost = lost or {}; lost[n] = o
      elseif o.xVel ~= o.xVel or o.yVel ~= o.yVel then setVelocity(n, 0, 2); setAngularVelocity(n, 0); o.xVel, o.yVel = 0, 2 end
    end
    for n, o in pairs(lost or {}) do if objects.world[n] == o then destroyObject(n, true) end end
  end
end
local function makePortal(tbl, def, ...)
  -- The game looks at all others of this colour, pictures too.
  for n, o in pairs(pictures) do if objects.world[n] == o then o.portal = {} else pictures[n] = nil end end
  local n = make(tbl, def, ...)
  for _, o in pairs(pictures) do o.portal = nil end
  local o = n and objects.world[n]
  if o and o.portal then portals[n] = o end
  return n
end
function createObject(tbl, def, name, x, y, ...)
  local b = tbl and tbl.blocks and tbl.blocks[def]
  if not b or b.materialName ~= "portal" then return make(tbl, def, name, x, y, ...) end
  if name == nil then
    x = besidePortals(x, y)
    local n = makePortal(tbl, def, nil, x, y, ...)
    local m = makePortal(tbl, def, nil, besidePortals(x + 30, y), y, ...)
    pairPortals(def)
    for _, new in ipairs({ n, m }) do if objects.world[new] then CBM.clear(objects.world[new]) end end
    return n
  end
  local count = 0
  for _, o in pairs(loadedObjects and loadedObjects.world or {}) do if o.definition == def then count = count + 1 end end
  if count > 1 then return makePortal(tbl, def, name, x, y, ...) end
  local collider, sensor = b.collider, b.sensor
  b.collider, b.sensor = 0, true
  local n = make(tbl, def, name, x, y, ...)
  b.collider, b.sensor = collider, sensor
  if n then pictures[n] = objects.world[n] end
  return n
end

-- What the game does itself with the objects of a level, for the ones that come later.
function GAME.asNew(o, d)
  o.outsideBoundaries = false
  if d.levelGoal then
    o.blinkTimer, o.oinkTimer = between(0.5, 3), between(0.5, 3)
    pcall(setObjectParameter, o.name, 1, 1)
  end
  if not d.controllable then
    local s = getDamageSprite(o, blockTable.blocks)
    if type(s) == "table" then o.damageSprite, o.blinkSprite, o.smileSprite = s.sprite, s.blink, s.smile end
  end
end
function GAME.asBird(o)
  o.animTimer, o.jumpTimer, o.outsideBoundaries = between(1, 3), between(1, 3), false
  pcall(setObjectParameter, o.name, 2, 0)
  pcall(onBirdAdded, o.name)
end
function GAME.moreBirds() birdCount = (birdCount or 0) + 1 end
-- A copy of a bird in flight, like the ones the blue bird turns into.
function GAME.asCopy(o)
  o.controllable, o.shot, o.hasCollided, o.levelGoal, o.animTimer, o.jumpTimer, o.outsideBoundaries = true, true, false, false, 1, 10000, false
  birds[o.name] = o
end

function destroyObject(n, quiet)
  local o = n and objects.world[n]
  if not o then return end
  if o.controllable or birds[n] then removeBird(o, quiet and true or false, quiet and 0 or 10)
  elseif quiet then
    local before = g_disable_level_goal_destruction_check
    if not o.levelGoal then g_disable_level_goal_destruction_check = true end
    removePig(n)
    g_disable_level_goal_destruction_check = before
  else o.strength = 0; deadBlocks[n] = o end
  if portals[n] then portals[n] = nil; pairPortals(o.definition) end
end
local destroyed = updateDestroyedBlocksValues
function updateDestroyedBlocksValues(o, ...)
  if o then CBM.guard("broken", CBM.broke, o) end
  return destroyed(o, ...)
end

actions = actions or {}
function actions.freezeObject(n)
  local o = objects.world[n]
  if not o or o.frozenSolid then return end
  local s = getDamageSpriteNames(o, blockTable.blocks)
  if s and s.frozenSprite then setSprite(n, s.frozenSprite); o.frozenSolid = true end
  if type(o.strength) == "number" then o.strength = math.min(o.strength, 4) end
  o.defence = 0
end

---------------------------------------------------------------- score, shaking, particles
function addScore(s, x, y)
  s = math.floor((s or 0) + 0.5)
  scoreTable.cbm = scoreTable.cbm or { score = 0 }
  scoreTable.cbm.score = scoreTable.cbm.score + s
  if x and y and s > 0 then
    addFloatingScore({ x = x, y = y, text = tostring(s), score = s, time = 0, lifetime = 0.6, maxScale = (floatingScoreScaling or 1) * (0.25 + math.min(s, 5000) / 3000), xs = 0 })
  end
end
local count = updateScore
function updateScore(...)
  local r = count(...)
  local k = CBM.num("score_multiplier", 1)
  if k ~= 1 then score = math.floor(score * k / 10 + 0.5) * 10 end
  return r
end
function GAME.setScore(v)
  if not scoreTable then return end
  scoreTable.cbm = scoreTable.cbm or { score = 0 }
  updateScore()
  local k = CBM.num("score_multiplier", 1)
  scoreTable.cbm.score = scoreTable.cbm.score + (v - score) / (k ~= 0 and k or 1)
end

function addCameraShake(_, _, amount, seconds) explosionCameraShakeDuration, explosionCameraShakeAmount = seconds or 0.15, (amount or 2) * 5 end
local explosion = createExplosion
function createExplosion(...)
  local r = explosion(...)
  local k = CBM.num("shake_amount", 1)
  if k ~= 1 and explosionCameraShakeAmount then explosionCameraShakeAmount = explosionCameraShakeAmount * k end
  return r
end

function putParticles(p)
  local d = particleTable and particleTable.particles[p.particles]
  if d then g.particles.addParticles(p.particles, p.amount or d.reference and d.reference.amount or 1, p.worldX, p.worldY, p.w or 1, p.h or 1, p.angle or 0, false, false) end
end
local function particleAmount()
  local P = g.particles
  if not P or P.cbm then return end
  P.cbm = true
  local add = P.addParticles
  function P.addParticles(name, amount, ...)
    local k = CBM.num("particle_amount", 1)
    if k ~= 1 then
      amount = math.floor((amount or 1) * k + 0.5)
      if amount < 1 then return end
    end
    return add(name, amount, ...)
  end
end

---------------------------------------------------------------- time
-- The engine hands over real time. Slower time is made here, for the scripts and for the physics.
local mult, factor, last = 1, 1, nil
function setDeltaTimeMultiplier(m) mult = m or 1 end
function getDeltaTimeMultiplier() return mult end
local function pace()
  if physicsSpeedFactor ~= last then factor = physicsSpeedFactor or 1 end -- the game slows the physics down as well at times
  last = factor * mult
  physicsSpeedFactor = last
end
-- Raises or lowers the engine's speed limit, 60 normally.
function GAME.speedLimit(v) GAME.fastest = v; pcall(setMaxTranslation, v / 30) end

---------------------------------------------------------------- shooting
function calculateImpulseVectorForBird(x, y) return { x = x, y = y } end
local launch = launchBird
function launchBird(vec, len, ...)
  local bird = selectedBird
  if not bird or not len or len <= 0 or eagleBaitLaunched then return launch(vec, len, ...) end
  local x, y = vec.x / shootMaxLength, vec.y / shootMaxLength
  local before = math.sqrt(x * x + y * y)
  local v = calculateImpulseVectorForBird(x, y, bird) or { x = x, y = y }
  local after = math.sqrt(v.x * v.x + v.y * v.y)
  local power = g_slingshot_power
  if before > 0 and after > 0 then
    g_slingshot_power = (power or 1) * after / before
    vec = { x = v.x / after * len, y = v.y / after * len }
  end
  local r = launch(vec, len, ...)
  g_slingshot_power = power
  if flyingBird then applyForceToSelectedBird(flyingBird) end
  return r
end
local ability = triggerSpecialty
function triggerSpecialty(bird, dt, ...)
  if bird then
    addBirdSpecialParticles(bird)
    local d = blockTable.blocks[bird.definition]
    local p = d and d.specialty == "CBM_POWER" and d.cbmBird and CBM.powers[d.cbmBird.ability]
    if p then
      if p.sound then CBM.sound(p.sound) end
      if d.spriteSpecial then pcall(setSprite, bird.name, d.spriteSpecial) end
      if not CBM.enabled("endless_ability") then birdSpecialtyAvailable = false end
      return
    end
  end
  return ability(bird, dt, ...)
end
-- Shoots the bird on the slingshot. a is the angle upwards, pull is 0 to 1.
function GAME.shoot(a, pull)
  local b = currentBirdName and objects.world[currentBirdName]
  if not b then return false end
  local len = shootMaxLength * math.max(0.05, math.min(1, pull or 1))
  rubberBandPos.x, rubberBandPos.y = levelStartPosition.x - math.cos(a) * len, levelStartPosition.y + math.sin(a) * len
  rubberBandLength = len
  selectedBird = b
  launchBird({ x = levelStartPosition.x - rubberBandPos.x, y = levelStartPosition.y - rubberBandPos.y }, len)
  return true
end

---------------------------------------------------------------- pictures
-- Seasons loads its sheets by the names of screens and sceneries, each a list of sheet groups.
local groupsOf, screens = {}, {}
local function mark(names, yes)
  if type(names) ~= "table" then names = { names } end
  local changed = {}
  for _, n in ipairs(names) do
    screens[n] = yes or nil
    for _, id in ipairs(groupsOf[n] or {}) do changed[id] = true end
  end
  for n in pairs(screens) do for _, id in ipairs(groupsOf[n] or {}) do if changed[id] then changed[id] = "stays" end end end
  local there, gone = {}, {}
  for id, v in pairs(changed) do table.insert(v == "stays" and there or gone, id) end
  CBM.markLoaded(there, true)
  CBM.markLoaded(gone, false)
end
local handler = createDynamicHandler
function createDynamicHandler(name, ...)
  local r = handler(name, ...)
  local d = env[name]
  local add, load, later = d.addreq, d.load, d.delayrelease
  function d.addreq(list, ...) for k, v in pairs(type(list) == "table" and list or {}) do groupsOf[k] = v end return add(list, ...) end
  function d.load(names, ...) local r = load(names, ...); mark(names, true); return r end
  function d.delayrelease(names, ...) mark(names, false); return later(names, ...) end
  return r
end
local function borrow(list)
  local names, new = {}, {}
  for i, id in ipairs(list) do
    names[i] = "cbm_" .. id
    if not groupsOf[names[i]] then new[names[i]] = { id } end
  end
  if g.next(new) then dynamic.addreq(new) end
  return names
end
function GAME.loadPictures(list) if dynamic then dynamic.load(borrow(list)) end end
function GAME.releasePictures(list) if dynamic then dynamic.delayrelease(borrow(list)) end end

function GAME.addSheet(s) g.res.createSpriteSheet(imagePath .. "/1024x768_pc/" .. s) end
function GAME.addSound(id, a)
  g.res.createAudio(audioPath .. "/" .. a.path, id, false)
  audioData.sounds[id] = { name = id, channel = a.channel or 3, volume = a.volume or 1, loop = a.loop or false }
end

---------------------------------------------------------------- things mods add
-- A private set of damage values, so an add-on never changes the bird it is based on.
function GAME.damage(b, id, times)
  if not times or times == 1 then return end
  local src = blockTable.damageFactors[b.damageFactors or "DefaultDamageFactors"]
  if not src then return end
  local f = CBM.copy(src)
  for k, v in pairs(f.damageMultiplier or {}) do f.damageMultiplier[k] = v * times end
  blockTable.damageFactors[id] = f
  b.damageFactors = id
end
local ABILITY = { "^specialty", "^explosion", "^boomerang", "^spriteSpecial", "^specialSound", "^projectile", "^on%u", "^puff", "^automaticPuff", "^directionChange", "^flyVertical", "^rotateWhile", "^deathTime", "^spriteAction" }
local function abilityFields(b)
  local l = {}
  for k, v in pairs(b) do for _, p in ipairs(ABILITY) do if type(k) == "string" and string.find(k, p) then l[k] = v; break end end end
  return l
end
local SOUND = { launch = "launchSound", select = "selectionSound", collision = "collisionSound", special = "specialSound", destroyed = "removeSound" }
-- from is the bird whose ability this one gets, power says that it gets one of the ready-made powers.
function GAME.dressBird(b, c, power, from)
  b.tutorialInfo, b.hasExtraTutorial, b.hideInMenu = nil, nil, nil
  local icon = b.spriteAction
  if power or from or c.ability == "none" then
    for k in pairs(abilityFields(b)) do b[k] = nil end
    b.spriteAction = icon
  end
  if power then b.specialty = "CBM_POWER"
  elseif from then for k, v in pairs(abilityFields(from)) do b[k] = CBM.copy(v) end end
  local s = c.sprites
  if s then
    local flying = s.flying or s.normal
    b.sprite, b.spriteFlying, b.spriteYell, b.spriteBlink, b.spriteCollision = s.normal, flying, flying, s.blink or s.normal, s.damaged or s.normal
    for k in pairs(b) do if string.find(k, "^spriteSpecial") then b[k] = s.action or flying end end
    if s.action then b.spriteSpecial = s.action end
    b.damageSprites = nil
  end
  if c.icon then b.spriteAction = c.icon end
  for k, v in pairs(c.sounds or {}) do if SOUND[k] then b[SOUND[k]] = v end end
  if c.particles then b.particles = c.particles end
end
function GAME.dressEnemy(b, s)
  local hurt = s.damaged or s.normal
  b.sprite = s.normal
  b.damageSprites = {
    damage1 = { sprite = s.normal, blinkSprite = s.blink or s.normal, smileSprite = s.action or s.normal, max = 100, min = 50 },
    damage2 = { sprite = hurt, blinkSprite = s.damaged or s.blink or s.normal, smileSprite = s.damaged or s.action or s.normal, max = 50, min = -1000 },
  }
end
function GAME.dressBlock(b) for _, d in pairs(type(b.damageSprites) == "table" and b.damageSprites or {}) do if type(d) == "table" then d.frozenSprite = nil end end end
local themeCount = 1000
function GAME.dressTheme(n, t, base)
  themeCount = themeCount + 1
  -- The main menu shows the scenery of the last level. For one of a mod that is the scenery it was made from.
  n.index, n.menuTheme, n.cbmMade = themeCount, n.menuTheme or base, true
  if t.sky then n.color = { r = t.sky[1], g = t.sky[2], b = t.sky[3] } end
  if t.music then n.music = t.music end
  if t.layers then
    n.bgLayers = {}
    for _, l in ipairs(t.layers) do
      -- zDistance: 1 is the horizon, 0 is right behind the level. The game counts the other way round.
      local again = not l.flags or l.flags[1] == "H_REPEAT" or l.flags[2] == "H_REPEAT"
      n.bgLayers[#n.bgLayers + 1] = { "", l.sprite, 1 - math.max(0.02, math.min(1, l.zDistance or 0.8)), l.scale or 1, again, l.offsetX or 0, v = l.velX }
    end
  end
  if t.keepFront == false then n.fgLayers = {} end
  local groups = {}
  for _, id in ipairs(groupsOf[base] or {}) do groups[#groups + 1] = id end
  if dynamic then dynamic.addreq({ [t.id] = groups }) end
end

---------------------------------------------------------------- levels
GameScene = { onEntry = function(fn) return fn and fn() end, onExit = nothing }
local inside = false
local function leave()
  if not inside then return end
  inside = false
  GameScene.onExit()
  held = {}
  currentFolder, currentLevel = nil, nil
end
local loadIt = loadLevelInternal
function loadLevelInternal(file, ...)
  leave()
  currentFolder, currentLevel = string.match(file or "", "([^/\\]+)[/\\][^/\\]*$"), nil
  if currentFolder == "cbm" then for i, l in ipairs(CBM.levels) do if l.id == levelName then currentLevel = i end end end
  inside, g_gameCompletedState, g_gameFailedState = true, nil, nil
  return GameScene.onEntry(function()
    local r = { pcall(loadIt, file) }
    if not r[1] then CBM.error("level " .. tostring(file), r[2]) end
    -- The game always makes a floor. A level without one gets it far down, where nothing is.
    local l = currentFolder == "cbm" and CBM.levels[currentLevel]
    if l and l.floor == false and objects.world.ground then place("ground", objects.world.ground.x, objects.world.ground.y + 400) end
    return r[2]
  end)
end
-- The engine only opens the level files it knows by name. For a level of a mod it gets one of its own, so that it
-- still clears the world, and the level of the mod takes its place.
local openLevel = loadLevel
function loadLevel(file, ...)
  if not string.find(file or "", "^/levels/cbm/") then return openLevel(file, ...) end
  local page = g_episodes[1].pages[1]
  openLevel(page.folder_name .. "/" .. page.levels[1].name, ...)
  env.CBM_LEVEL = nil
  loadLuaFileToObject(file .. ".lua", env, "CBM_LEVEL")
  loadedObjects = {}
  for k, v in g.pairs(CBM_LEVEL or {}) do if g.type(k) == "string" and k ~= "_G" and k ~= "this" and k ~= "gamelua" then loadedObjects[k] = v end end
  env.CBM_LEVEL = nil
end
-- The game asks for this one right after a level file is read and before any object of it is made.
local special = gameSpecificLoadLevel
function gameSpecificLoadLevel(...) if special then special(...) end return filterLoadedLevel(...) end
local scenery = loadAndSetTheme
function checkAndLoadTheme(theme, ...)
  local r = scenery(theme, ...)
  local l = currentFolder == "cbm" and CBM.levels[currentLevel]
  if l and l.music and audioData.sounds[l.music] then currentMusic = l.music end
  return r
end
function loadAndSetTheme(...) return checkAndLoadTheme(...) end

-- The shared parts look at these two to see how a level ended.
function gotoLevelEnding()
  if isLevelEnding() then return end
  if levelCompleted then return initLevelComplete() end
  levelFailedTimer = 10
  initLevelFailed(0)
end
local ended = levelEnded
function levelEnded(e, ...)
  if e and e.levelComplete then g_gameCompletedState = true else g_gameFailedState = true end
  return ended(e, ...)
end

-- Plain ground for buildings and levels made of text, in the sizes of Star Wars II, and the thing that joints hang on
-- which are pinned to the background. A ground piece is only a shape, the game fills it with the ground of the scenery.
local SIZES = { ["2X2"] = 6, ["2X4"] = 1, ["2X8"] = 2, ["2X16"] = 2, ["2X32"] = 3, ["4X4"] = 4, ["8X8"] = 5, ["12X12"] = 5, ["16X16"] = 5, ["24X24"] = 5 }
local function addGround()
  local all = blockTable.blocks
  local function piece(name, i)
    local b = CBM.copy(all["StaticBlockTheme01_0" .. i])
    b.definition, b.theme = name, nil
    all[name] = b
    return b
  end
  for i = 1, 6 do piece("CBM_GROUND_" .. i, i) end
  for size, i in pairs(SIZES) do
    local b, long = piece("BLOCK_STATIC_" .. size, i), g.tonumber(string.match(size, "X(%d+)"))
    b.width, b.height = long - 0.15, g.tonumber(string.match(size, "^%d+")) - 0.15 -- the long ones lie, and the engine keeps things that far apart
    b.sprite = "CBM_GROUND_" .. size -- a shape as large as the piece, because the engine never scales the ground it fills in
  end
  local pin = CBM.copy(all.InvisibleCollision1)
  pin.definition, pin.width, pin.height, pin.cbmGhost = "CBM_PIN", 0.2, 0.2, true
  all.CBM_PIN = pin
end

-- A save can still name the scenery of a mod that is switched off by now.
local function guardMenu()
  local wrapper = settingsWrapper
  if type(wrapper) ~= "table" or wrapper.cbmGuarded then return end
  wrapper.cbmGuarded = true
  local saved = wrapper.getCurrentMainMenuTheme
  function wrapper.getCurrentMainMenuTheme(...)
    local id = saved(...)
    local t = blockTable.themes[id]
    if t and not t.cbmMade then return id end
    return t and t.menuTheme or GAME.theme
  end
end

local assets = createAssets
function createAssets(...)
  addGround()
  guardMenu()
  loadBlockData()
  GAME.blockTable = blockTable
  return assets(...)
end
-- The engine reads all blocks and particles again for every level. The game itself never changes them, so the ones
-- that already hold everything from the mods simply stay.
local readParticles = loadParticles
function loadParticles(...)
  if GAME.blockTable then blockTable = GAME.blockTable end
  if GAME.particleTable then particleTable = GAME.particleTable; return end
  return readParticles(...)
end

function GAME.registerLevels()
  if #CBM.levels == 0 or type(g_episodes) ~= "table" or g_episodes.cbm then return end
  local page = CBM.copy(g_episodes[1].pages[1])
  page.episode, page.index, page.world_number, page.folder_name, page.levels = "cbm", 1, 99, "/levels/cbm", {}
  for i, l in ipairs(CBM.levels) do page.levels[i] = { name = l.id, episode = "cbm", page = 1, index = i, index_in_episode = i, display_number = i } end
  g_episodes.cbm = { name = "Mods", season = "cbm", extra = true, disable_episode_completion_screens = true, icon = g_episodes[1].icon, button = g_episodes[1].button,
    background_image = g_episodes[1].background_image, level_list = page.levels, pages = { page } }
  for _, l in ipairs(CBM.levels) do
    local s = l.stars or { 30000, 60000 }
    g.rawset(starTable, l.id, { silverScore = s[1], goldScore = s[2], eagleScore = s[2] })
  end
end
function GAME.playLevel(l, i)
  GAME.registerLevels()
  prepareLevel({ episode = "cbm", page = 1, level = i, levelName = l.id }, "cbm")
end
local following = nextLevel
function setNextLevel(...) return following(...) end
function gotoNextLevel(...) return following(...) end
function nextLevel(...) if currentFolder == "cbm" then return setNextLevel() end return following(...) end
function setLevelLoadingAfterRestartFromGame() return restartLevelIngame(nil, "cbm") end
local function go(target)
  eventManager:notify({ id = events.EID_LEAVE_GAME, reason = "PAUSE_MENU_BUTTON" })
  eventManager:queueEvent({ id = events.EID_CHANGE_SCENE, from = "INGAME", target = target })
end
function returnToLevelSelection() go("LEVEL_SELECTION_" .. tostring(currentThemeNumber)) end
function gotoMenuLevel() go("MAIN_MENU") end

---------------------------------------------------------------- once the game has made its managers
local function attach()
  if eventManager and not GAME.listening then
    GAME.listening = true
    eventManager:addEventListener(events.EID_LEAVE_GAME, { name = "crazybirdmod", eventTriggered = function()
      if currentFolder == "cbm" then CBM.showLevels = true end
      leave()
    end })
  end
  local s = settingsWrapper
  if s and not s.cbm then
    s.cbm = true
    -- The pictures that explain a bird or a block stop the level until they are clicked away.
    local tutorials = s.getTutorialsForItem
    function s.getTutorialsForItem(self, id, ...)
      if CBM.enabled("skip_tutorials") then return { showHelp = false } end
      return tutorials(self, id, ...)
    end
    -- What was played last is kept in the save, and the level of a mod may be gone the next time.
    local page, level = s.setCurrentLevelSelectionPage, s.setLastPlayedLevel
    function s.setCurrentLevelSelectionPage(self, episode, ...) if episode ~= "cbm" then return page(self, episode, ...) end end
    function s.setLastPlayedLevel(self, name, ...) if currentThemeNumber ~= "cbm" then return level(self, name, ...) end end
  end
  particleAmount()
end
local start = createStartUpAssets
function createStartUpAssets(...)
  local r = start(...)
  attach()
  return r
end

-- Called when everything else is loaded: goes around the update function that the other parts have made.
function GAME.finish()
  GAME.registerLevels()
  local inner = update
  local function frame(dt, time, ...)
    if not GAME.listening then attach() end
    local root = menuManager and menuManager:getRoot()
    g_inMainMenu = root and root.name == "mainMenu" or false
    if g_inMainMenu and g_episodes.cbm and not menuManager:getLink("LEVEL_SELECTION_cbm") then menuManager:addLink("LEVEL_SELECTION_cbm", menuManager:getLink("MAIN_MENU")) end
    if objects and objects.world then holdThem(); checkPortals() end
    local open = CBM.menu and CBM.menu.open
    if open then skipInput = true end
    pace()
    local r = inner(dt * mult, time, ...)
    pace()
    draw()
    if open or CBM.menu and CBM.menu.open then updateCursor() end
    return r
  end
  -- The engine stops calling an update function that fails, without a word.
  function update(...)
    local r = { pcall(frame, ...) }
    if not r[1] then CBM.error("update", r[2]); return end
    return r[2]
  end
end
