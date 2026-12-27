-- CrazyBirdMod trial: plays a level by itself and reports what happens. Only hidden test copies of the
-- game contain it. Every report is one line of JSON after the word TRIAL.
local g = _G
local pairs, ipairs, type, tostring = g.pairs, g.ipairs, g.type, g.tostring
local math, string, table = g.math, g.string, g.table
local want = CBM_CONFIG.trial or {}
-- Every bird leaves the slingshot at this speed and this far behind its middle, measured in the running game.
local GAME, U = CBM_GAME or {}, CBM.U
local FULL, BACK = GAME.full or 4.06, GAME.back or 0.45
local id = want.level or "cbm_test"
g.math.randomseed(want.seed or 1); for _ = 1, 5 do math.random() end

local function js(v)
  local t = type(v)
  if t == "number" then if v ~= v or v > 1e9 or v < -1e9 then return "0" end return (string.gsub(string.gsub(string.format("%.4f", v), "0+$", ""), "%.$", "")) end
  if t == "string" then return '"' .. string.gsub(string.gsub(v, "\\", "\\\\"), '"', '\\"') .. '"' end
  if t ~= "table" then return tostring(v) end
  local o = {}
  if #v > 0 or not g.next(v) then for _, x in ipairs(v) do o[#o + 1] = js(x) end return "[" .. table.concat(o, ",") .. "]" end
  for k, x in pairs(v) do o[#o + 1] = js(k) .. ":" .. js(x) end
  return "{" .. table.concat(o, ",") .. "}"
end
local function say(t) CBM.log("TRIAL " .. js(t)) end
-- The picture is taken while the trial waits, so it shows this very moment.
local function photo(name) say({ t = "photo", name = name }); CBM.flush() end

local phase, clock, real, first = "boot", 0, 0, true
local before, try, best, file = {}, nil, nil, nil
local fullOf = {} -- measured speed of each kind of bird
local function go(p) phase, clock, real = p, 0, 0 end
local function physics() return not isPhysicsEnabled or isPhysicsEnabled() end
local function moving(o) return o.x and (o.density or 0) > 0 and not o.controllable end
local function birdsLeft() local n = 0; for _, b in pairs(birds or {}) do if not b.shot then n = n + 1 end end return n end

CBM.on("levelStart", function() if phase ~= "off" then go(first and "settle" or "ready"); before = nil end end)

---------------------------------------------------------------- does it stand still?
-- The level as it is written, before the game creates anything.
CBM.on("levelFile", function(l)
  if not first or not l then return end
  file = {}
  for n, o in pairs(l.world or {}) do
    local d = blockTable.blocks[o.definition]
    if d and (d.density or 0) > 0 and not d.controllable then file[n] = { o.x, o.y, o.angle or 0 } end
  end
end)
local function compare()
  for n, p in pairs(before) do
    local o = objects.world[n]
    if not o then say({ t = "gone", n = n })
    else
      local dx, dy, turn = o.x - p[1], o.y - p[2], ((o.angle or 0) - p[3] + math.pi) % (2 * math.pi) - math.pi
      if dx * dx + dy * dy > 0.0036 * U * U or math.abs(turn) > 0.1 then
        local vx, vy = CBM.velocity(o)
        say({ t = "moved", n = n, x = dx / U, y = dy / U, turn = turn, still = vx * vx + vy * vy < 0.0025 * U * U })
      end
    end
  end
end

---------------------------------------------------------------- shooting
-- Which way to pull so that the bird comes down on x, y. high chooses the steep way.
local function aim(def, x, y, high)
  local v, fall = fullOf[def] or FULL, CBM.fall()
  local a = high and 1 or 0.5
  for _ = 1, 5 do
    local dx, up = x - (levelStartPosition.x - BACK * math.cos(a)), (levelStartPosition.y + BACK * math.sin(a)) - y
    if fall < 0.05 * U or dx < 0.1 * U then a = math.atan2(up, dx)
    else
      local root = v ^ 4 - fall * (fall * dx * dx + 2 * up * v * v)
      if root < 0 then return math.pi / 4, false end
      a = math.atan((v * v + (high and 1 or -1) * math.sqrt(root)) / (fall * dx))
    end
  end
  return a, true
end
local function choose(def, n)
  local old = best and best.shots[n]
  if want.shots and want.shots[n] then return { a = want.shots[n][1], pull = want.shots[n][2] or 1, use = want.shots[n][3] } end
  if old and old.def == def and math.random() < 0.6 then return { a = old.a + CBM.random(-0.025, 0.025), pull = 1, use = old.use and old.use + CBM.random(-0.1, 0.1), aim = old.aim } end
  local all = CBM.enemiesAlive(); if #all == 0 then return { a = 0.5, pull = 1 } end
  local o = CBM.pick(all); local a, reach = aim(def, o.x, o.y, math.random() < 0.3)
  return { a = a + CBM.random(-0.03, 0.03), pull = 1, use = math.random() < 0.75 and CBM.random(0.25, 1.6) or nil, aim = { o.x, o.y }, reach = reach }
end
local function shoot()
  local b = objects.world[currentBirdName]; if not b then return end
  local n = #try.shots + 1; local s = choose(b.definition, n); s.def, s.goals, s.score = b.definition, #CBM.enemiesAlive(), score or 0
  s.dx, s.dy = -math.cos(s.a) * s.pull, math.sin(s.a) * s.pull; try.shots[n] = s
  if GAME.shoot then GAME.shoot(s.a, s.pull)
  else
    g_savedBirdShotData = { x = levelStartPosition.x + s.dx, y = levelStartPosition.y + s.dy }
    GameScene.relaunchBird(menuManager:getRoot())
  end
  try.bird, try.flight, try.wait = flyingBird, 0, 0
end
-- Pretends to click on a point of the level during the next frame.
local click
CBM.hook("update", function(orig, dt, ...)
  if not click then return orig(dt, ...) end
  local c, k = click, keyPressed; click = nil
  local x, y = physicsToScreenTransform(c[1], c[2]); cursor.x, cursor.y = x, y; keyPressed = g.setmetatable({ LBUTTON = true }, { __index = k })
  local ok, e = g.pcall(orig, dt, ...); keyPressed = k; if not ok then CBM.error("click", e) end
end)

local function finish(how)
  local t = { t = "try", n = try.n, won = how == "won", how = how, score = score or 0, birds = #try.shots, spare = birdsLeft(), left = #CBM.enemiesAlive(), shots = {} }
  for i, s in ipairs(try.shots) do
    local nextOne = try.shots[i + 1]
    t.shots[i] = { bird = s.def, angle = math.deg(s.a), dx = s.dx, dy = s.dy, use = s.used, hit = s.goals - (nextOne and nextOne.goals or t.left), points = (nextOne and nextOne.score or score or 0) - s.score }
  end
  say(t)
  local worth = (t.won and 1e7 or 0) + (score or 0) + (want.goals or 0) * 0 - t.left * 20000
  if not best or worth > best.worth then best = { worth = worth, shots = try.shots } end
  first = false
  if try.n >= (want.tries or 0) then say({ t = "done" }); CBM.flush(); go("off") else go("again") end
end

local function step(dt)
  if phase == "settle" then
    -- Without an enemy the game ends the level at once.
    if before and (g_gameCompletedState or g_gameFailedState) then compare(); say({ t = "settled", goals = #CBM.enemiesAlive(), score = score or 0, seconds = clock }); say({ t = "done" }); CBM.flush(); return go("off") end
    if not physics() then return end
    if not before then
      local n, there = 0, false; for name in pairs(file or {}) do n = n + 1; there = there or objects.world[name] ~= nil end
      if not there and clock < 1.5 then return end -- the level isn't there yet
      before = file or {}; clock = 0; say({ t = "start", pieces = n, goals = #CBM.enemiesAlive() }); return end
    if clock < (want.settle or 4) then return end
    compare(); say({ t = "settled", goals = #CBM.enemiesAlive(), score = score or 0, seconds = clock }); if want.photos then photo("settled") end; go("pause")
  elseif phase == "pause" then
    if real > 0.8 then if (want.tries or 0) > 0 then go("ready") else say({ t = "done" }); CBM.flush(); go("off") end end
  elseif phase == "again" then
    if real > 0.3 then go("loading"); CBM.playLevel(id) end
  elseif phase == "ready" then
    if clock < 0.6 then return end
    try = { n = (try and try.n or 0) + 1, shots = {}, wait = 0 }; go("play")
  elseif phase == "play" then
    if g_gameCompletedState then return finish("won") end
    if g_gameFailedState then return finish("lost") end
    try.wait = try.wait + dt
    local b = try.bird
    if b then
      try.flight = try.flight + dt; local s = try.shots[#try.shots]
      if not s.speed and try.flight > 0.05 and CBM.alive(b) then local vx, vy = CBM.velocity(b); s.speed = math.sqrt(vx * vx + (vy - CBM.fall() * try.flight) ^ 2); if s.speed > 2 * U and s.pull == 1 then fullOf[s.def] = math.min(GAME.fastest or 4.79, s.speed) end end
      if want.path and CBM.alive(b) and try.flight >= 0.25 * (s.steps or 1) then s.steps = (s.steps or 1) + 1; say({ t = "path", sx = levelStartPosition.x / U, sy = levelStartPosition.y / U, n = #try.shots, f = try.flight, x = b.x / U, y = b.y / U, hit = b.hasCollided or b.collision or false }) end
      if s.use and not s.used and try.flight > s.use and CBM.alive(b) and birdSpecialtyAvailable then
        local o = CBM.nearestEnemy(b.x, b.y); s.used = try.flight; click = o and { o.x, o.y } or s.aim or { b.x + U, b.y }
      end
      if want.photos and try.n == 1 and not s.photo and try.flight > 2.2 then s.photo = true; photo("shot" .. #try.shots) end
    end
    -- The game would already allow the next shot, but a player waits to see what the last one did.
    local busy = b and CBM.alive(b) and try.flight < 9
    if busy then
      local vx, vy = CBM.velocity(b); try.calm = vx * vx + vy * vy < 0.02 * U * U and (try.calm or 0) + dt or 0
      if try.calm > 0.4 or b.x > 40 * U or b.x < -40 * U or b.y > 3 * U then busy = false end
    end
    if #CBM.enemiesAlive() == 0 and try.wait < 12 then return end -- the game is about to notice
    if currentBirdName and birdReady and not birdSelected and try.wait > 0.4 and not busy then try.calm = 0; return shoot() end
    if try.wait > 25 or birdsLeft() == 0 and #CBM.enemiesAlive() > 0 and try.wait > 12 then return finish("stuck") end
  end
end
CBM.on("update", function(dt)
  if phase == "off" or phase == "boot" or phase == "loading" then real = real + (CBM.realDt or dt); if phase == "loading" and real > 20 then say({ t = "broken", why = "the level doesn't start" }); go("off") end return end
  clock, real = clock + dt, real + (CBM.realDt or dt)
  -- Pages that open by themselves would stop everything.
  local r = menuManager and not GAME.id and menuManager:getRoot(); local h = r and r:getChild("gameHud"); local p = h and h:getChild("pausePage")
  if p and p.visible then p:hidePage() end
  if want.view and gameCamera then g.pcall(function() gameCamera:setViewToCamera(want.view) end) end
  step(dt)
end)
CBM.on("levelStart", function() CBM.setTimeScale("trial", want.speed or 1) end)
-- Nobody watches the logos, so they may pass quickly.
CBM.setTimeScale("trial", 12)
