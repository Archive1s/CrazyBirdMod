-- CrazyBirdMod runtime, part 3: drawing helpers, on-screen display and the in-game menu.
--
-- Mods add their own pages to the menu:
--   local p = CBM.page("My tab")                                        the same name gives the same tab again
--   p:head("Flight")                                                    a small heading
--   p:toggle("ghost", "Ghost birds", "What it does", { frame = fn(dt), hit = fn(bird, other, force), ... })
--   p:slider("speed", "Speed", "What it does", 0, 5, 0.1, 1, fn(value))
--   p:choice("mode", "Mode", "What it does", { { "a", "First" }, { "b", "Second" } }, fn(value))
--   p:action("boom", "Boom", "What it does", fn)
--   local more = p:sub("More of it", "What is in there")                a page behind a row
-- A toggle may do something at these moments: on, off, start (a level begins), frame, launch, ability, hit, create,
-- gone (an enemy is defeated), broken (a block breaks) and draw. CBM.enabled(id) and CBM.num(id) read the values.
local g = _G
local pairs, ipairs, type, pcall, tostring = g.pairs, g.ipairs, g.type, g.pcall, g.tostring
local math, string, table = g.math, g.string, g.table
local CBM = CBM
local C, num, on, guard, alive = CBM.config, CBM.num, CBM.enabled, CBM.guard, CBM.alive
local F = CBM.features
local GAME, U = CBM_GAME or {}, CBM.U
local FONT, LETTER = GAME.font or "FONT_SPACE_BASIC", GAME.fontScale or 1
local ACCENT = { 1, 0.478, 0.102 }

---------------------------------------------------------------- drawing helpers
-- Text and rect use screen pixels. line, ring, disc and label use level coordinates.
local function text(s, x, y, size, align)
  local k = size * screenHeight / 1000 * LETTER
  setFont(FONT)
  setRenderState(0, 0, k, k, 0)
  g.res.drawString("", string.upper(tostring(s)), x / k, y / k, "TOP", align or "LEFT")
  setRenderState(0, 0, 1, 1, 0)
end
local function dim(s, x, y, size, align, a)
  native_setAlpha(a or 0.55)
  text(s, x, y, size, align)
  native_setAlpha(1)
end
local widths = {}
local function width(s, size)
  s = string.upper(tostring(s))
  if not widths[s] then setFont(FONT); widths[s] = g.res.getStringWidth(s) end
  return widths[s] * size * screenHeight / 1000 * LETTER
end
-- Text that gets smaller when it would be too long.
local function fit(s, x, y, size, room, align) local w = width(s, size); text(s, x, w > room and y + (1 - room / w) * size * screenHeight * 0.018 or y, w > room and size * room / w or size, align) end
local function rect(r, gr, b, a, x, y, w, h)
  setRenderState(0, 0, 1, 1, 0)
  drawRect(r, gr, b, a, x, y, x + w, y + h, false)
end
CBM.text, CBM.rect, CBM.textWidth, CBM.dimText = text, rect, width, dim
local function line(x1, y1, x2, y2, w, r, gr, b, a)
  local ax, ay = physicsToScreenTransform(x1, y1)
  local bx, by = physicsToScreenTransform(x2, y2)
  drawLine2D(ax, ay, bx, by, math.max(1, w * screenHeight / 1080), r, gr, b, a or 255)
end
CBM.line = line
function CBM.ring(x, y, radius, w, r, gr, b, a)
  local n = radius > U and 32 or 18
  local px, py = x + radius, y
  for i = 1, n do
    local t = i / n * 2 * math.pi
    local nx, ny = x + math.cos(t) * radius, y + math.sin(t) * radius
    line(px, py, nx, ny, w, r, gr, b, a)
    px, py = nx, ny
  end
end
function CBM.disc(x, y, radius, r, gr, b, a)
  local sx, sy = physicsToScreenTransform(x, y)
  local ex = physicsToScreenTransform(x + radius, y)
  local rad = math.floor(ex - sx + 0.5)
  local step = math.max(1, math.floor(rad / 8))
  sy = math.floor(sy)
  for oy = -rad, rad - step, step do
    local half = math.sqrt(math.max(0, rad * rad - (oy + step / 2) ^ 2))
    drawRect(r / 255, gr / 255, b / 255, (a or 255) / 255, sx - half, sy + oy, sx + half, sy + oy + step, false)
  end
end
function CBM.label(s, x, y, size)
  local sx, sy = physicsToScreenTransform(x, y)
  text(s, sx, sy, size or 0.4, "HCENTER")
end
-- The outline of any object, as level coordinates.
local BOX = { { 0, 0 }, { 1, 0 }, { 1, 1 }, { 0, 1 } }
function CBM.outline(o, w, r, gr, b, a)
  if not o.x or not o.definition then return end
  if CBM.radius(o) then
    CBM.ring(o.x, o.y, o.radius, w, r, gr, b, a)
    line(o.x, o.y, o.x + math.cos(o.angle or 0) * o.radius, o.y + math.sin(o.angle or 0) * o.radius, w, r, gr, b, a)
    return
  end
  local hw, hh = CBM.halves(o)
  if hw <= 0 or hh <= 0 then return end
  local d = blockTable.blocks[o.definition]
  local corners = d.type == "polygon" and type(d.vertices) == "table" and #d.vertices > 2 and d.vertices or BOX
  local c, s = math.cos(o.angle or 0), math.sin(o.angle or 0)
  local function at(v) local x, y = ((v.x or v[1]) * 2 - 1) * hw, ((v.y or v[2]) * 2 - 1) * hh; return o.x + x * c - y * s, o.y + x * s + y * c end
  local px, py = at(corners[#corners])
  for _, v in ipairs(corners) do local x, y = at(v); line(px, py, x, y, w, r, gr, b, a); px, py = x, y end
end
local toasts = {}
function CBM.toast(s, seconds)
  for _, t in ipairs(toasts) do if t.s == s then t.t = seconds or 2; return end end
  if #toasts > 5 then table.remove(toasts, 1) end
  table.insert(toasts, { s = s, t = seconds or 2 })
end

---------------------------------------------------------------- on-screen display
local function healthBar(o)
  local full = CBM.guard("health", function() return blockTable.blocks[o.definition].strength end)
  if type(o.strength) ~= "number" or type(full) ~= "number" or full <= 0 then return end
  local f = math.max(0, math.min(1, o.strength / full))
  local x, y = physicsToScreenTransform(o.x, o.y - (CBM.radius(o) or 0.25 * U) - 0.14 * U)
  local w, h = screenHeight * 0.055, screenHeight * 0.008
  rect(0, 0, 0, 0.65, x - w / 2 - 1, y - 1, w + 2, h + 2)
  if f > 0 then rect(math.min(1, 2 - 2 * f), math.min(0.85, 2 * f), 0.15, 1, x - w / 2, y, w * f, h) end
end
local function bossBar()
  local b = CBM.state.boss
  if not b or not alive(b.o) then return end
  local f = math.max(0, math.min(1, (g.tonumber(b.o.strength) or 0) / b.m.full))
  local w, h = screenWidth * 0.44, screenHeight * 0.022
  local x, y = (screenWidth - w) / 2, screenHeight * 0.085
  text((string.gsub(b.c.title or "BOSS", "_", " ")), screenWidth / 2, y - screenHeight * 0.042, 0.5, "HCENTER")
  rect(0, 0, 0, 0.7, x - 3, y - 3, w + 6, h + 6)
  if f > 0 then rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, x, y, w * f, h) end
end
-- One more line of text in the middle of the screen, for this frame only.
local infoY = 0
function CBM.info(s) text(s, screenWidth * 0.5, infoY, 0.42, "HCENTER"); infoY = infoY + screenHeight * 0.042 end
local hueT = 0
local menu = { open = false, tab = 1, sel = 0, top = 1, spots = {}, path = {}, query = "", keys = {}, openers = {} }
CBM.menu = menu
local run
local function display()
  local play = CBM.inLevel()
  local W, H = screenWidth, screenHeight
  infoY = H * 0.15
  if play then
    local s = CBM.state
    setRenderState(0, 0, 1, 1, 0)
    if #s.paint > 0 then
      local keep, list = {}, s.paint
      s.paint = {}
      for _, p in ipairs(list) do
        p.t = p.t + (CBM.drawDt or 0.016)
        if p.t < p.seconds then guard("paint", p.fn, p.t / p.seconds); keep[#keep + 1] = p end
      end
      for _, p in ipairs(s.paint) do keep[#keep + 1] = p end
      s.paint = keep
    end
    guard("behaviour drawing", CBM.drawBehaviours)
    if on("health_bars") then for _, o in ipairs(CBM.enemiesAlive()) do healthBar(o) end end
    if on("hitboxes") then for _, o in pairs(objects.world) do if CBM.radius(o) then CBM.outline(o, 2, 255, 90, 50, 255) else CBM.outline(o, 2, 90, 220, 255, 220) end end end
    local a = num("tint_strength", 0)
    if a > 0 then rect(num("tint_red", 0), num("tint_green", 0), num("tint_blue", 0), a, 0, 0, W, H) end
    if on("disco") then
      hueT = hueT + CBM.realDt * 2.2
      rect(0.5 + 0.5 * math.sin(hueT), 0.5 + 0.5 * math.sin(hueT + 2.1), 0.5 + 0.5 * math.sin(hueT + 4.2), 0.22, 0, 0, W, H)
    end
    run("draw")
    if on("cinema_bars") then rect(0, 0, 0, 1, 0, 0, W, H * 0.11); rect(0, 0, 0, 1, 0, H * 0.89, W, H * 0.11) end
    bossBar()
  end
  if on("show_fps") then CBM.info(string.format("%d FPS", CBM.fps + 0.5)) end
  if play and on("show_counters") then CBM.info(string.format("ENEMIES %d   SHOTS %d   TIME %.1f", #CBM.enemiesAlive(), CBM.state.launches, CBM.state.t)) end
  if play and on("show_speed") and alive(flyingBird) then
    local vx, vy = CBM.velocity(flyingBird)
    CBM.info(string.format("SPEED %.1f", math.sqrt(vx * vx + vy * vy)))
  end
  local keep = {}
  for _, t in ipairs(toasts) do
    t.t = t.t - (CBM.realDt or 0.016)
    if t.t > 0 then CBM.info(t.s); keep[#keep + 1] = t end
  end
  toasts = keep
  if g_inMainMenu and not menu.open then
    text("CRAZYBIRDMOD   " .. #(C.mods or {}) .. (#(C.mods or {}) == 1 and " MOD" or " MODS") .. "   PRESS " .. menu.keyName(), H * 0.03, H * 0.03, 0.4)
  end
end

---------------------------------------------------------------- pages and rows
local rowById = {}
CBM.rows = rowById
local tabs, hidden = {}, {}
local Page = {}
Page.__index = Page
local function newPage(name, about) return g.setmetatable({ name = name, about = about, rows = {}, mod = CBM.currentMod }, Page) end
function CBM.page(name, first)
  for _, p in ipairs(tabs) do if string.upper(p.name) == string.upper(name) then return p end end
  local p = newPage(name)
  if first then table.insert(tabs, 1, p) else tabs[#tabs + 1] = p end
  return p
end
-- A mod that shows the loader's own tools in its pages can take away the tabs they are on.
function CBM.hideTab(name) hidden[string.upper(name)] = true end
-- One more key that opens the menu, next to the one chosen in the loader.
function CBM.openMenuWith(key) menu.openers[#menu.openers + 1] = string.upper(key) end
function menu.keyName() return menu.openers[1] or C.menuKey or "F1" end

function Page:put(r)
  if r.id and rowById[r.id] and rowById[r.id].kind then CBM.error("menu", "there is already something called " .. r.id); return rowById[r.id] end
  r.mod = r.mod or CBM.currentMod
  r.page = self
  self.rows[#self.rows + 1] = r
  if r.id then rowById[r.id] = r end
  return r
end
function Page:head(name) self.rows[#self.rows + 1] = { header = name } end
-- What the switched-on toggles do at each moment.
local MOMENTS = { "start", "frame", "launch", "ability", "hit", "create", "gone", "broken", "draw" }
local doing = {}
for _, m in ipairs(MOMENTS) do doing[m] = {} end
function run(what, ...)
  for _, r in ipairs(doing[what]) do
    if F[r.id] == true then
      local before = CBM.currentMod
      CBM.currentMod = r.mod
      guard(r.id, r.does[what], ...)
      CBM.currentMod = before
    end
  end
end
function Page:toggle(id, name, about, does)
  local r = self:put({ kind = "toggle", id = id, name = name, about = about, default = false })
  if type(does) == "function" then r.apply = does
  elseif type(does) == "table" then
    r.does = does
    for _, m in ipairs(MOMENTS) do if does[m] then table.insert(doing[m], r) end end
    if does.on or does.off then r.apply = function(v) if v and does.on then does.on() elseif not v and does.off then does.off() end end end
  end
  return r
end
function Page:slider(id, name, about, min, max, step, normal, apply)
  return self:put({ kind = "slider", id = id, name = name, about = about, min = min, max = max, step = step, default = normal, apply = apply })
end
-- choices: { { "id", "Name" }, ... } or just ids. The first one is the normal one.
function Page:choice(id, name, about, choices, apply)
  local list, labels = {}, {}
  for _, c in ipairs(choices) do
    if type(c) == "table" then list[#list + 1] = c[1]; labels[c[1]] = c[2] else list[#list + 1] = c end
  end
  return self:put({ kind = "choice", id = id, name = name, about = about, choices = list, labels = labels, default = list[1], apply = apply })
end
-- anywhere: also works outside of a level.
function Page:action(id, name, about, fn, anywhere, word) return self:put({ kind = "action", id = id, name = name, about = about, run = fn, anywhere = anywhere, word = word }) end
function Page:sub(name, about)
  local p = newPage(name, about)
  self:put({ kind = "link", name = name, about = about, to = p })
  return p
end
function Page:link(name, about, to) self:put({ kind = "link", name = name, about = about, to = to }) end
-- A line that shows what fn returns, such as a live number.
function Page:info(name, fn, about) self:put({ kind = "info", name = name, about = about, show = fn }) end
-- Rows that are made fresh every time the page is looked at.
function Page:live(fn) self.build = fn end

---------------------------------------------------------------- the loader's own tools as rows
local byGroup = {}
for _, r in ipairs(C.catalog or {}) do
  r.tune = true
  -- What is set in the loader is normal for this game.
  if type(F[r.id]) == type(r.default) then r.default = F[r.id] end
  rowById[r.id] = r
  byGroup[r.group] = byGroup[r.group] or {}
  table.insert(byGroup[r.group], r)
end
for _, r in ipairs(C.actionList or {}) do rowById[r.id] = r end
-- Shows a group of the loader's tools on this page. "actions" are the quick ones.
function Page:tools(group, skip)
  for _, r in ipairs(group == "actions" and C.actionList or byGroup[group] or {}) do
    if not (skip and skip[r.id]) then self.rows[#self.rows + 1] = r; r.page = r.page or self end
  end
end
local function grouped(list)
  local rows, last = {}, nil
  for _, r in ipairs(list or {}) do
    if r.group and r.group ~= last then last = r.group; rows[#rows + 1] = { header = r.group } end
    rows[#rows + 1] = r
  end
  return rows
end
do
  CBM.page("Tools").rows = grouped(C.catalog)
  CBM.page("Actions").rows = grouped(C.actionList)
  CBM.page("Mod levels"):live(function()
    local rows, last = {}, nil
    for _, l in ipairs(CBM.levels) do
      if l.mod ~= last then last = l.mod; rows[#rows + 1] = { header = l.mod or "Levels" } end
      rows[#rows + 1] = { name = l.name, kind = "level", level = l.id }
    end
    if #rows == 0 then rows[1] = { header = "No mod levels are switched on" } end
    return rows
  end)
  CBM.page("Spawn"):live(function()
    local rows = {}
    local function add(title, set, prefix)
      local l = {}
      for id, x in pairs(set) do l[#l + 1] = { name = x.name or id, kind = "spawn", spawn = prefix .. id } end
      table.sort(l, function(a, b) return a.name < b.name end)
      if #l > 0 then rows[#rows + 1] = { header = title }; for _, r in ipairs(l) do rows[#rows + 1] = r end end
    end
    add("Mod birds", CBM.characters, "bird:"); add("Mod enemies", CBM.enemies, "enemy:"); add("Mod blocks", CBM.blocks, "block:")
    local last
    for _, r in ipairs(C.spawnList or {}) do
      if r.group ~= last then last = r.group; rows[#rows + 1] = { header = r.group } end
      rows[#rows + 1] = { name = r.name, kind = "spawn", spawn = r.id }
    end
    return rows
  end)
end

---------------------------------------------------------------- values
local function value(r)
  if r.read then return r.read() end
  local v = F[r.id]
  if v == nil then return r.default end
  return v
end
CBM.valueOf = value
local function changed(r) return (r.kind == "toggle" or r.kind == "slider" or r.kind == "choice") and value(r) ~= r.default end
CBM.isChanged = changed
local function shown(r)
  local v = value(r)
  if r.kind == "toggle" then return v and "on" or "off" end
  if r.kind == "slider" then return r.step >= 1 and string.format("%d", v) or string.format("%.2f", v) end
  return r.labels and r.labels[v] or tostring(v or "")
end
local function setValue(r, v)
  if r.kind == "slider" then v = math.max(r.min, math.min(r.max, math.floor((v - r.min) / r.step + 0.5) * r.step + r.min)); if math.abs(v - r.default) < r.step * 0.01 then v = r.default end end
  if v == value(r) then return end
  local before = CBM.currentMod
  CBM.currentMod = r.mod
  if r.write then F[r.id] = v ~= r.default and v or nil; guard(r.id, r.write, v) else CBM.set(r.id, v) end
  CBM.currentMod = before
  menu.dirty, menu.touched = true, 0
end
CBM.setRow = setValue
local function step(r, dir)
  if r.kind == "toggle" then setValue(r, not value(r))
  elseif r.kind == "slider" then setValue(r, value(r) + dir * r.step)
  elseif r.kind == "choice" then
    local at = 1
    for i, c in ipairs(r.choices) do if c == value(r) then at = i end end
    setValue(r, r.choices[(at - 1 + dir) % #r.choices + 1])
  end
end
local function doAction(r)
  if not (r.anywhere or CBM.inLevel()) then CBM.toast("Start a level first"); return end
  CBM.later(function()
    local before = CBM.currentMod
    CBM.currentMod = r.mod
    guard(r.id or r.name, r.run or CBM.actions[r.id])
    CBM.currentMod = before
  end)
  r.flash = 0.25
end
function CBM.trigger(id)
  local r = rowById[id]
  if r and (r.kind == "toggle" or r.kind == "choice" or r.kind == "slider") then step(r, 1); CBM.toast(r.name .. ": " .. shown(r))
  elseif r and r.kind == "action" then doAction(r); CBM.toast(r.name, 1)
  elseif CBM.actions[id] then guard("action", CBM.actions[id]) end
end
-- Everything back to normal.
function CBM.resetAll()
  local n = 0
  for _, r in pairs(rowById) do if changed(r) and not r.stays then setValue(r, r.default); n = n + 1 end end
  CBM.toast(n == 1 and "1 cheat switched off" or n .. " cheats switched off")
end

---------------------------------------------------------------- what the menu remembers: favourites, keys and, if wanted, the cheats
local saved
local function memory() saved = saved or CBM.store("menu"); saved.fav = saved.fav or {}; saved.keys = saved.keys or {}; return saved end
menu.memory = memory
local function isFav(r) for i, id in ipairs(memory().fav) do if id == r.id then return i end end end
local function toggleFav(r)
  if not r.id then return end
  local i = isFav(r)
  if i then table.remove(saved.fav, i) else table.insert(saved.fav, r.id) end
  CBM.saveStore()
  CBM.toast(r.name .. (i and " is no favourite any more" or " is a favourite now"))
end
local function keyOf(id)
  for k, x in pairs(C.hotkeys or {}) do if x == id then return k end end
  for _, k in ipairs(memory().keys) do if k.id == id then return k.key end end
end
menu.keyOf = keyOf
function menu.bind(id, key)
  local m = memory()
  for i = #m.keys, 1, -1 do if m.keys[i].id == id or m.keys[i].key == key then table.remove(m.keys, i) end end
  if key then table.insert(m.keys, { id = id, key = key }) end
  CBM.saveStore()
end
local function remember()
  local m = memory()
  m.values = {}
  if on("remember_cheats") then
    for id, r in pairs(rowById) do if changed(r) then m.values[#m.values + 1] = { id = id, v = value(r) } end end
  end
  CBM.saveStore()
end
CBM.on("ready", function() for _, x in ipairs(memory().values or {}) do local r = rowById[x.id]; if r then setValue(r, x.v) end end end)
local function touched() menu.dirty, menu.touched = true, 0 end
CBM.on("feature", touched)

---------------------------------------------------------------- moving around
local ROWS = 13
local function visibleTabs() local l = {}; for _, p in ipairs(tabs) do if not hidden[string.upper(p.name)] then l[#l + 1] = p end end return l end
local function rowsOf(p)
  if not p.build then return p.rows end
  local made = p.build(p) or {}
  if #p.rows == 0 then return made end
  local all = {}
  for _, r in ipairs(p.rows) do all[#all + 1] = r end
  for _, r in ipairs(made) do all[#all + 1] = r end
  return all
end
-- The order of the tabs. Those that are not in the list come last.
function CBM.orderTabs(names)
  local at = {}
  for i, n in ipairs(names) do at[string.upper(n)] = i end
  for i, p in ipairs(tabs) do p.order = at[string.upper(p.name)] or 100 + i end
  table.sort(tabs, function(a, b) return a.order < b.order end)
end
local function eachRow(fn)
  local seen = {}
  local function walk(p, path)
    if seen[p] then return end
    seen[p] = true
    for _, r in ipairs(rowsOf(p)) do if r.kind == "link" then walk(r.to, path .. " " .. r.name) elseif r.kind then fn(r, path, p) end end
  end
  for _, p in ipairs(visibleTabs()) do walk(p, p.name) end
end
-- Rows of a page of their own keep their page's name, for lists that mix them.
local function nameRows() eachRow(function(r, path, p) if p.named and r.id then r.label = p.name .. ": " .. r.name end end) end
local count
function CBM.countCheats()
  local n, seen = 0, {}
  eachRow(function(r) if r.kind ~= "info" and r.kind ~= "level" and r.kind ~= "spawn" and not seen[r.id or r] then seen[r.id or r] = true; n = n + 1 end end)
  return n
end
local function thousands(n) local s = tostring(n); return #s > 3 and string.sub(s, 1, -4) .. "," .. string.sub(s, -3) or s end
local results, resultsFor
local function found(q)
  if resultsFor == q then return results end
  -- Best first: the name begins with it, has it in the middle, is one of many of its kind (each bird has a gravity), or
  -- only the explanation has it.
  local lists, words = { {}, {}, {}, {} }, {}
  for w in string.gmatch(string.lower(q), "%S+") do words[#words + 1] = w end
  local seen = {}
  eachRow(function(r, path, p)
    if seen[r.id or r] then return end
    local name, all = string.lower(r.name or ""), string.lower((r.name or "") .. " " .. path .. " " .. (r.about or ""))
    local inName, inAll = true, true
    for _, w in ipairs(words) do inName = inName and string.find(name, w, 1, true); inAll = inAll and string.find(all, w, 1, true) end
    if inName or inAll then seen[r.id or r] = true; local l = lists[not inName and 4 or p.named and 3 or string.sub(name, 1, #words[1]) == words[1] and 1 or 2]; if #l < 300 then l[#l + 1] = r; r.label = p.named and p.name .. ": " .. r.name or nil end end
  end)
  local all = lists[1]
  for i = 2, 4 do for _, r in ipairs(lists[i]) do all[#all + 1] = r end end
  results, resultsFor = all, q
  return all
end
local function current() return menu.path[#menu.path] or visibleTabs()[menu.tab] end
local function rowsNow() if menu.query ~= "" then return found(menu.query) end local p = current(); return p and rowsOf(p) or {} end
local function top() menu.sel, menu.top = 0, 1 end
local function open(p) menu.path[#menu.path + 1] = p; p.back = { menu.sel, menu.top }; top() end
local function back()
  local p = table.remove(menu.path)
  if p and p.back then menu.sel, menu.top = p.back[1], p.back[2] else top() end
end
function menu.close()
  menu.open, menu.binding = false, nil
  CBM.setTimeScale("menu", nil)
  if menu.dirty then menu.dirty = nil; guard("remember", remember) end
end
function menu.show(name)
  menu.open = true
  if name then
    menu.path, menu.query = {}, ""
    for i, p in ipairs(visibleTabs()) do if string.upper(p.name) == string.upper(name) then menu.tab = i; top() end end
  end
  if not count then count = CBM.countCheats(); nameRows() end
  menu.pause()
end
function menu.pause() CBM.setTimeScale("menu", menu.open and CBM.inLevel() and not on("menu_live") and 0.0001 or nil) end
local function activate(r)
  if r.kind == "toggle" then step(r, 1)
  elseif r.kind == "choice" then
    if #r.choices <= 6 then step(r, 1) return end
    local p = newPage(r.name, r.about)
    for _, c in ipairs(r.choices) do p.rows[#p.rows + 1] = { kind = "pick", name = r.labels and r.labels[c] or tostring(c), of = r, v = c } end
    open(p)
  elseif r.kind == "pick" then setValue(r.of, r.v); back()
  elseif r.kind == "slider" then setValue(r, r.default)
  elseif r.kind == "action" then doAction(r)
  elseif r.kind == "link" then menu.query = ""; open(r.to)
  elseif r.kind == "level" then menu.close(); guard("play", CBM.playLevel, r.level)
  elseif r.kind == "spawn" and r.run then guard("spawn", r.run)
  elseif r.kind == "spawn" then
    if not CBM.inLevel() then CBM.toast("Start a level first"); return end
    menu.close()
    local x, y = screenToPhysicsTransform(screenWidth * 0.62, screenHeight * 0.3)
    CBM.later(CBM.spawn, r.spawn, x, y)
  end
end
local function selectable(r) return r and not r.header and r.kind ~= "info" end
local function move(rows, by)
  if #rows == 0 then return end
  local i, left = menu.sel, math.abs(by)
  for _ = 1, #rows do
    i = (i - 1 + (by > 0 and 1 or -1)) % #rows + 1
    if selectable(rows[i]) then left = left - 1; menu.sel = i; if left == 0 then break end end
  end
  if menu.sel < menu.top then menu.top = menu.sel elseif menu.sel > menu.top + ROWS - 1 then menu.top = menu.sel - ROWS + 1 end
  if menu.top == 2 then menu.top = 1 end
end
local LETTERS = {}
for i = 65, 90 do LETTERS[#LETTERS + 1] = string.char(i) end
for i = 48, 57 do LETTERS[#LETTERS + 1] = string.char(i) end
local NOKEY = { LBUTTON = true, RBUTTON = true, MBUTTON = true, ESCAPE = true }
local function opener() for _, k in ipairs(menu.openers) do if keyPressed[k] then return true end end return keyPressed[C.menuKey or "F1"] end
local hold = 0
local function again(key, dt) -- a held key repeats
  if keyPressed[key] then hold = -0.35; return true end
  if keyHold[key] then hold = hold + dt; if hold > 0.05 then hold = 0; return true end end
end
function CBM.menuUpdate()
  local dt = CBM.realDt or 0.016
  if not menu.open then
    -- Cheats switched by a key count too. A second later, so that ten in a row are saved once.
    if menu.dirty then
      menu.touched = (menu.touched or 0) + dt
      if menu.touched > 1 then menu.dirty = nil; if on("remember_cheats") or #(memory().values or {}) > 0 then guard("remember", remember) end end
    end
    for key, id in pairs(C.hotkeys or {}) do if keyPressed[key] then CBM.trigger(id) end end
    for _, k in ipairs(memory().keys) do if keyPressed[k.key] then CBM.trigger(k.id) end end
    if CBM.showLevels and g_inMainMenu then CBM.showLevels = nil; menu.show("Mod levels") end
    if opener() then menu.show() end
    return
  end
  if menu.binding then
    for k, v in pairs(keyPressed) do
      if v and k == "ESCAPE" then menu.binding = nil; return end
      if v and not NOKEY[k] then
        local r = menu.binding
        menu.binding = nil
        local taken = k == C.menuKey
        for _, o in ipairs(menu.openers) do taken = taken or o == k end
        if taken then menu.bind(r.id, nil); CBM.toast(r.name .. " has no key now") else menu.bind(r.id, k); CBM.toast(k .. ": " .. r.name) end
        return
      end
    end
    return
  end
  if opener() then menu.close(); return end
  if keyPressed.ESCAPE then if menu.query ~= "" then menu.query = ""; top() elseif #menu.path > 0 then back() else menu.close() end return end
  -- typing searches
  for _, k in ipairs(LETTERS) do if keyPressed[k] then menu.query = string.sub(menu.query .. string.lower(k), 1, 24); top() end end
  if keyPressed.SPACE and menu.query ~= "" then menu.query = menu.query .. " " end
  if again("BACKSPACE", dt) then if menu.query ~= "" then menu.query = string.sub(menu.query, 1, -2); top() elseif #menu.path > 0 then back(); return end end
  local list = visibleTabs()
  if keyPressed.TAB then menu.tab = (menu.tab - 1 + (keyHold.SHIFT and -1 or 1)) % #list + 1; menu.path, menu.query = {}, ""; top(); return end
  local rows = rowsNow()
  if again("DOWN", dt) then move(rows, 1) end
  if again("UP", dt) then move(rows, -1) end
  if keyPressed.PAGEDOWN then move(rows, 10) end
  if keyPressed.PAGEUP then move(rows, -10) end
  local r = rows[menu.sel]
  if selectable(r) then
    if again("RIGHT", dt) then step(r, 1) elseif again("LEFT", dt) then step(r, -1) elseif keyPressed.RETURN then activate(r); return end
  end
  if not cursor then return end
  -- wheel keeps its last value, wheelTriggered is true for the one moment it turns.
  if cursor.wheelTriggered and (cursor.wheel or 0) ~= 0 then menu.top = math.max(1, math.min(math.max(1, #rows - ROWS + 1), menu.top - (cursor.wheel > 0 and 3 or -3))) end
  local moved = menu.cx ~= cursor.x or menu.cy ~= cursor.y
  menu.cx, menu.cy = cursor.x, cursor.y
  if not keyHold.LBUTTON then menu.drag = nil end
  if menu.drag then
    local d = menu.drag
    setValue(d.row, d.row.min + (d.row.max - d.row.min) * math.max(0, math.min(1, (cursor.x - d.x) / d.w)))
    return
  end
  for _, s in ipairs(menu.spots) do
    if cursor.x >= s.x and cursor.x <= s.x + s.w and cursor.y >= s.y and cursor.y <= s.y + s.h then
      if s.index and moved then menu.sel = s.index end
      if keyPressed.LBUTTON then
        if s.tab then menu.tab = s.tab; menu.path, menu.query = {}, ""; top()
        elseif s.close then menu.close()
        elseif s.back then back()
        elseif s.slider then menu.drag = { row = s.slider, x = s.x, w = s.w }
        elseif s.row and s.row.kind ~= "slider" then activate(s.row) end
      elseif s.row and s.row.id and keyPressed.RBUTTON then toggleFav(s.row)
      elseif s.row and s.row.id and keyPressed.MBUTTON then menu.binding = s.row end
      return
    end
  end
end

---------------------------------------------------------------- drawing the menu
local COLUMNS = 6

local function arrow(x, y, way)
  local s = screenHeight * 0.0085
  for _, k in ipairs({ -1, 1 }) do drawLine2D(x - s * way * 0.5, y + s * k, x + s * way * 0.5, y, math.max(2, screenHeight * 0.0035), 255, 255, 255, 255) end
end
local function draw()
  local H, W = screenHeight, screenWidth
  local rows, list, p = rowsNow(), visibleTabs(), current()
  local x, y, w, rh = H * 0.04, H * 0.06, H * 0.86, H * 0.0505
  menu.spots = {}
  local spots = menu.spots
  if not on("menu_live") then rect(0, 0, 0, 0.35, 0, 0, W, H) end
  rect(0.075, 0.08, 0.095, 0.97, x, y, w, H * 0.88)
  rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, x, y, w, H * 0.006)
  local px, right = x + H * 0.028, x + w - H * 0.028
  text("CRAZYBIRDMOD", px, y + H * 0.03, 0.62)
  text("X", right, y + H * 0.032, 0.55, "RIGHT")
  spots[1] = { x = x + w - H * 0.07, y = y, w = H * 0.07, h = H * 0.07, close = true }
  if menu.query ~= "" then text("SEARCH: " .. menu.query, right - H * 0.066, y + H * 0.036, 0.42, "RIGHT"); rect(1, 1, 1, 0.8, right - H * 0.06, y + H * 0.036, H * 0.003, H * 0.026)
  else dim("Type to search " .. thousands(count or 0) .. " cheats", right - H * 0.06, y + H * 0.039, 0.34, "RIGHT") end

  -- One row of tabs, or a grid of them when mods add more.
  local columns = #list <= COLUMNS and math.max(4, #list) or COLUMNS
  local ty, tw = y + H * 0.092, (w - H * 0.056) / columns
  for i, p in ipairs(list) do
    local tx, tyy = px + ((i - 1) % columns) * tw, ty + math.floor((i - 1) / columns) * H * 0.047
    fit(p.name, tx, tyy, columns > 4 and 0.4 or 0.44, tw - H * 0.018)
    if i == menu.tab and menu.query == "" then rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, tx, tyy + H * 0.036, tw - H * 0.02, H * 0.004) end
    spots[#spots + 1] = { x = tx, y = tyy - H * 0.008, w = tw, h = H * 0.047, tab = i }
  end
  local lines = math.ceil(#list / columns)
  local yy = ty + H * 0.062 + (lines - 1) * H * 0.047
  local room = ROWS - math.ceil((lines - 1) * 0.047 / 0.0505)
  if #menu.path > 0 and menu.query == "" then
    arrow(px + H * 0.004, yy + rh / 2, -1)
    text(menu.path[#menu.path].name, px + H * 0.028, yy + H * 0.011, 0.42)
    spots[#spots + 1] = { x = x, y = yy, w = w, h = rh, back = true }
    yy, room = yy + rh, room - 1
  end
  menu.top = math.max(1, math.min(menu.top, math.max(1, #rows - room + 1)))
  if menu.sel > menu.top + room - 1 and menu.sel <= #rows and menu.cx == (cursor and cursor.x) then menu.top = menu.sel - room + 1 end
  local listY = yy
  for i = menu.top, math.min(#rows, menu.top + room - 1) do
    local r = rows[i]
    if r.header then text(r.header, px, yy + H * 0.014, 0.34); rect(1, 1, 1, 0.12, px, yy + rh - H * 0.006, right - px, H * 0.0015)
    else
      if i == menu.sel then rect(1, 1, 1, 0.09, x, yy, w, rh); rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, x, yy, H * 0.005, rh) end
      if r.flash then r.flash = r.flash - (CBM.realDt or 0.016); if r.flash > 0 then rect(ACCENT[1], ACCENT[2], ACCENT[3], r.flash, x, yy, w, rh) else r.flash = nil end end
      local room = right - px - H * (r.kind == "slider" and 0.35 or r.kind == "choice" and 0.3 or r.kind == "info" and 0.4 or 0.1)
      local name = (menu.query ~= "" or p.labels) and r.label or r.name
      fit(name, px, yy + H * 0.011, 0.42, room)
      local after = px + math.min(room, width(name, 0.42)) + H * 0.014
      if r.id and isFav(r) then rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, after, yy + rh / 2 - H * 0.004, H * 0.008, H * 0.008); after = after + H * 0.018 end
      local key = r.id and keyOf(r.id)
      if key then dim(key, after, yy + H * 0.014, 0.32) end
      if r.kind == "toggle" then
        local v = value(r)
        local bw, bh = H * 0.052, H * 0.024
        local bx, by = right - bw, yy + (rh - bh) / 2
        if v then rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, bx, by, bw, bh) else rect(1, 1, 1, 0.18, bx, by, bw, bh) end
        rect(1, 1, 1, 1, v and bx + bw - bh + 2 or bx + 2, by + 2, bh - 4, bh - 4)
      elseif r.kind == "slider" then
        local v = value(r)
        local bw = H * 0.2
        local bx, by = right - bw - H * 0.09, yy + rh / 2 - H * 0.003
        local f = math.max(0, math.min(1, (v - r.min) / (r.max - r.min)))
        rect(1, 1, 1, 0.18, bx, by, bw, H * 0.006)
        rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, bx, by, bw * f, H * 0.006)
        rect(1, 1, 1, 1, bx + bw * f - H * 0.006, by - H * 0.007, H * 0.012, H * 0.02)
        text(shown(r), right, yy + H * 0.011, 0.42, "RIGHT")
        spots[#spots + 1] = { x = bx, y = yy, w = bw, h = rh, slider = r, index = i }
      elseif r.kind == "choice" then fit(shown(r), right, yy + H * 0.011, 0.38, H * 0.28, "RIGHT")
      elseif r.kind == "pick" then if value(r.of) == r.v then rect(ACCENT[1], ACCENT[2], ACCENT[3], 1, right - H * 0.014, yy + rh / 2 - H * 0.007, H * 0.014, H * 0.014) end
      elseif r.kind == "info" then text(guard("info", r.show) or "", right, yy + H * 0.011, 0.38, "RIGHT")
      elseif r.kind == "link" then arrow(right - H * 0.012, yy + rh / 2, 1)
      else text(r.word or (r.kind == "level" and "PLAY" or r.kind == "spawn" and "ADD" or "GO"), right, yy + H * 0.011, 0.42, "RIGHT") end
      if r.kind ~= "info" then spots[#spots + 1] = { x = x, y = yy, w = w, h = rh, row = r, index = i } end
    end
    yy = yy + rh
  end
  if #rows == 0 then text(menu.query ~= "" and "Nothing found" or "Nothing here yet", px, yy + H * 0.02, 0.42) end
  if #rows > room then
    local th = rh * room
    rect(1, 1, 1, 0.25, x + w - H * 0.008, listY + th * (menu.top - 1) / #rows, H * 0.004, th * room / #rows)
  end
  local r = rows[menu.sel]
  local hint = "Mouse or arrows to change    Tab next page    " .. menu.keyName() .. " close"
  if menu.binding then hint = "Press a key for " .. menu.binding.name .. "    " .. menu.keyName() .. " takes the key away"
  elseif r and r.about and r.about ~= "" then hint = r.about
  elseif #list > 4 then hint = hint .. "    Right click favourite    Middle click set a key" end
  fit(hint, px, y + H * 0.842, 0.32, right - px)
  if cursor and g_currentCursorName and not GAME.id then setRenderState(0, 0, 1, 1, 0); pcall(g.res.drawSprite, g_currentCursorName, cursor.x, cursor.y) end
end

---------------------------------------------------------------- the moments of the toggles
CBM.on("levelStart", function(name) CBM.after(0.3, function() run("start", name) end) end)
CBM.on("update", function(dt) if CBM.inLevel() then run("frame", dt) end end)
CBM.on("launch", function(...) run("launch", ...) end)
CBM.on("ability", function(...) run("ability", ...) end)
CBM.on("birdHit", function(...) run("hit", ...) end)
CBM.on("create", function(...) run("create", ...) end)
CBM.on("enemyDestroyed", function(...) run("gone", ...) end)
CBM.on("broken", function(...) run("broken", ...) end)

local clock = g.os and g.os.clock
local last = clock and clock() or 0
CBM.hook("draw", function(orig, ...)
  orig(...)
  if clock then local c = clock(); CBM.drawDt = math.min(0.1, c - last) * math.min(1, CBM.timeScale and CBM.timeScale() or 1); last = c end
  native_setAlpha(1)
  guard("display", display)
  CBM.emit("draw")
  if menu.open then guard("menu drawing", draw) end
  native_setAlpha(1)
end)
