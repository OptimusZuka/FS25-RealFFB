-- FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
-- FS25 RealFFB 0.18 (EXPERIMENTAL, off by default) - Input Router.
--
-- The wheel is hidden from FS25 by HidHide (otherwise the game takes over the force feedback), so the game cannot
-- read its buttons. Until 0.17 the app turned each button into the keyboard key of its action (SendInput). That
-- breaks when one button has different actions in different situations (exit vehicle in the cab, jump on foot):
-- both keys were pressed. This router instead feeds the wheel's buttons into the game's OWN input objects:
--
--   * the bindings are the player's own: the Binding objects FS25 loaded from inputBinding.xml for the hidden wheel
--     (g_inputBinding.actions[*].bindings with that wheel's deviceId). Nothing is written to inputBinding.xml.
--   * each frame a private copy of each such binding gets the button state through Binding:updateInput (the game's
--     own down/up/pressed logic);
--   * the copy is handed to the action events of the CURRENT input context only (g_inputBinding.actionEvents), through
--     InputEvent:notifyInput - the same call the game uses, so triggerUp/triggerDown/triggerAlways, hasFrameTriggered
--     and the callback arguments are the game's. An inactive event is never activated or called.
--   * a press that started in one context never fires anything in another one (exit vehicle -> no jump).
--
-- Evidence (see docs/INPUT-ROUTER.md): the field and method names come from the FS22 script sources (published by the
-- community from GIANTS' own documentation) and from FS25 mods that read the same fields. FS25's input code is packed
-- and cannot be read, so EVERY access is guarded and the router switches itself off (status < 0) when a piece is
-- missing; the app then keeps using the keyboard path. Nothing here is validated inside FS25 yet.

RealFFBInputRouter = RealFFBInputRouter or {}
local R = RealFFBInputRouter
local unpack = unpack or table.unpack

-- Driving controls go through the existing bridge (setSteeringInput etc.): never twice.
R.EXCLUDED = {
    AXIS_ACCELERATE_VEHICLE = true, AXIS_BRAKE_VEHICLE = true, AXIS_MOVE_SIDE_VEHICLE = true, AXIS_CLUTCH_VEHICLE = true,
}
R.STALE_MS = 500          -- app silent for longer -> everything released
R.SCAN_PER_FRAME = 24    -- actions checked per frame once the buttons are routed
R.REBUILD_MS = 2000       -- bindings re-read (player changed controls, mods loaded)
R.MAX_LOG = 300           -- diagnostic lines per session
R.DEBUG = false           -- 0.19.1: diagnostics (Tab watch) only with modSettings/FS25_RealFFB_debug.txt
R.READ_ACTIVE_MS = 30     -- 0.19.1: buttons file read at most ~30 Hz while driving (every 2nd frame at 60 fps)...
R.READ_IDLE_MS = 150      -- ...and ~7 Hz otherwise (it was read from disk every frame). Must stay well under
                          -- STALE_MS minus the app's 200 ms heartbeat, or presses on foot would be dropped as "stale"

-- status for the app (telemetry field irt): >0 number of wheel bindings routed, 0 none found,
-- -1 off, -2 wheel visible to FS25 (the game reads it itself), -3 game API missing, -4 no data from the app
R.status = -1

local S = {
    enabled = false, vid = nil, pid = nil, diag = 0, inspectSeq = -1,
    seq = -1, lastChange = -100000, tseq = -1, final = {}, queue = {}, eff = {},
    vbs = {}, sig = nil, nextRebuild = 0, logs = 0, ctx = nil,
    calls = 0, rejected = 0, aborted = 0, captures = 0,
}
R.S = S

local function log(fmt, ...)
    if S.logs >= R.MAX_LOG then return end
    S.logs = S.logs + 1
    local ok, s = pcall(string.format, fmt, ...)
    print("[RealFFB] router: " .. (ok and s or tostring(fmt)))
end
R.log = log

-- ------------------------------------------------------------------ pure helpers (tested outside the game)

-- "BUTTON_3 HALF_AXIS_2" -> set
function R.parseNames(s)
    local set = {}
    if type(s) ~= "string" then return set end
    for n in string.gmatch(s, "[%w_]+") do set[n] = true end
    return set
end

-- "12+BUTTON_3,13-BUTTON_3" -> { {seq=12,name="BUTTON_3",down=true}, ... } in order
function R.parseTransitions(s)
    local list = {}
    if type(s) ~= "string" then return list end
    for q, sign, n in string.gmatch(s, "(%d+)([%+%-])([%w_]+)") do
        list[#list + 1] = { seq = tonumber(q), name = n, down = sign == "+" }
    end
    return list
end

-- "BUTTON_3+" -> "BUTTON_3"
function R.baseName(n)
    if type(n) ~= "string" then return nil end
    local last = string.sub(n, -1)
    if last == "+" or last == "-" then return string.sub(n, 1, -2) end
    return n
end

-- only buttons and half axes (pedals/paddles used as buttons); full axes are analog (steering...) and stay out
function R.isButtonInput(names)
    if type(names) ~= "table" or #names == 0 then return false end
    for _, n in ipairs(names) do
        local b = R.baseName(n)
        if b == nil or not (string.find(b, "^BUTTON_%d+$") or string.find(b, "^HALF_AXIS_%d+$")) then return false end
    end
    return true
end

-- FS25 device id "0_044F-B696-..." (any leading number) belongs to VID/PID?
function R.deviceMatches(deviceId, vid, pid)
    if type(deviceId) ~= "string" or type(vid) ~= "string" or type(pid) ~= "string" then return false end
    local v, p = string.match(string.upper(deviceId), "^%d+_(%x%x%x%x)%-(%x%x%x%x)")
    return v == string.upper(vid) and p == string.upper(pid)
end

-- New data from the app. f = { q, e, v, p, n, t, d, i } (strings/numbers as read from the XML).
function R.ingest(f, nowMs)
    if f == nil or f.q == nil then return end
    if f.q ~= S.seq then S.seq = f.q; S.lastChange = nowMs end
    S.enabled = f.e == 1
    S.vid, S.pid = f.v, f.p
    S.diag = f.d or 0
    if f.i ~= nil and f.i ~= S.inspectSeq then
        local first = S.inspectSeq == -1
        S.inspectSeq = f.i
        if not first then S.wantInspect = true end
    end
    S.final = R.parseNames(f.n)
    local tr = R.parseTransitions(f.t)
    if S.tseq == -1 then
        -- first contact (or after a reconnect): old transitions are history, never replayed
        for _, x in ipairs(tr) do if x.seq > S.tseq then S.tseq = x.seq end end
        if S.tseq == -1 then S.tseq = 0 end
        return
    end
    for _, x in ipairs(tr) do
        if x.seq > S.tseq then            -- duplicates and stale ones are ignored
            S.queue[#S.queue + 1] = x
            S.tseq = x.seq
        end
    end
end

function R.isFresh(nowMs) return (nowMs - S.lastChange) <= R.STALE_MS end

-- Button set for THIS frame: queued transitions first (a quick tap between two reads still gives one down and one
-- up frame), at most one transition per button per frame; with the queue empty, the app's full state wins.
function R.frameInputs(nowMs)
    if not S.enabled or not R.isFresh(nowMs) then
        S.queue = {}
        S.eff = {}
        if S.enabled and S.seq ~= -1 then S.tseq = -1 end     -- lost: on reconnect, start clean
        return S.eff
    end
    if #S.queue > 0 then
        local used, rest = {}, {}
        for _, x in ipairs(S.queue) do
            if used[x.name] then rest[#rest + 1] = x
            else
                used[x.name] = true
                if x.down then S.eff[x.name] = true else S.eff[x.name] = nil end
            end
        end
        S.queue = rest
    else
        S.eff = {}
        for n in pairs(S.final) do S.eff[n] = true end
    end
    return S.eff
end

-- ------------------------------------------------------------------ virtual bindings

-- Minimal binding with the same input logic as the game's Binding:updateInput (used only if Binding:clone is missing).
local Fake = {}
Fake.__index = Fake
function R.newFakeBinding(src)
    local self = setmetatable({}, Fake)
    self.axisNames = {}
    for i, n in ipairs(src.axisNames or {}) do self.axisNames[i] = n end
    self.axisDirection = (src.axisDirection ~= nil and src.axisDirection < 0) and -1 or 1
    self.deviceId = src.deviceId; self.deviceCategory = src.deviceCategory; self.internalDeviceId = src.internalDeviceId
    self.isAnalog = false; self.isMouse = false; self.isKeyboard = false; self.isGamepad = true
    self.inputValue = 0; self.isInputActive = false; self.isDown = false; self.isUp = false
    self.wasUp = true; self.wasDown = false; self.isPressed = false; self.isShadowed = false
    self.isActive = true; self.hasFrameTriggered = false; self.comboMask = src.comboMask or 0
    return self
end
function Fake:updateInput(inputValue, allInputActive)
    local th = (Binding ~= nil and Binding.PRESSED_MAGNITUDE_THRESHOLD) or 0.1
    local isPressed
    if self.axisDirection >= 0 then self.inputValue = math.max(inputValue, 0); isPressed = inputValue >= th
    else self.inputValue = math.min(inputValue, 0); isPressed = inputValue <= -th end
    self.isShadowed = false
    self.hasFrameTriggered = false
    local downFlank = isPressed and not self.isPressed and self.wasUp
    local upFlank = not isPressed and self.isPressed
    self.isDown = downFlank; self.isUp = upFlank; self.isPressed = isPressed
    self.wasDown = (self.wasDown or downFlank) and not upFlank
    self.wasUp = (self.wasUp or upFlank) and not downFlank
    self.isInputActive = allInputActive or upFlank
end
function Fake:setFrameTriggered(v) self.hasFrameTriggered = v end
function Fake:getFrameTriggered() return self.hasFrameTriggered end

local function copyBinding(src)
    if type(src.clone) == "function" then
        local ok, c = pcall(src.clone, src)
        if ok and type(c) == "table" and type(c.updateInput) == "function" then
            c.isActive = true
            return c, "clone"
        end
    end
    return R.newFakeBinding(src), "fake"
end

-- the hidden wheel's bindings, from the game's own action list
function R.collect(ib, vid, pid)
    local vbs, n = {}, 0
    if type(ib) ~= "table" or type(ib.actions) ~= "table" then return nil end
    for _, action in pairs(ib.actions) do
        if type(action) == "table" and type(action.bindings) == "table" and not R.EXCLUDED[action.name or ""] then
            for _, b in pairs(action.bindings) do
                if type(b) == "table" and R.deviceMatches(b.deviceId, vid, pid) and R.isButtonInput(b.axisNames) then
                    local c, how = copyBinding(b)
                    local names, set = {}, {}
                    for i, a in ipairs(b.axisNames) do local x = R.baseName(a); names[i] = x; set[x] = true end
                    n = n + 1
                    vbs[n] = { action = action, actionName = action.name, src = b, b = c, how = how, names = names, set = set,
                               dir = (c.axisDirection ~= nil and c.axisDirection < 0) and -1 or 1, pressCtx = nil, captured = false }
                end
            end
        end
    end
    return vbs
end

-- signature of the wheel's bindings: changes when the player edits the controls
-- 0.19.2: a few actions per frame instead of all of them in one frame (R.SCAN_PER_FRAME; nil = all at once)
local function scanStart(ib, vid, pid)
    local list = {}
    for _, action in pairs(ib.actions or {}) do list[#list + 1] = action end
    return { list = list, i = 0, parts = {}, vid = vid, pid = pid }
end

-- returns the signature when the last action was read, nil while there is more
local function scanStep(sc, count)
    local last = math.min(#sc.list, sc.i + (count or #sc.list))
    while sc.i < last do
        sc.i = sc.i + 1
        local action = sc.list[sc.i]
        if type(action) == "table" and type(action.bindings) == "table" then
            for _, b in pairs(action.bindings) do
                if type(b) == "table" and R.deviceMatches(b.deviceId, sc.vid, sc.pid) then
                    sc.parts[#sc.parts + 1] = tostring(action.name) .. ":" .. table.concat(b.axisNames or {}, "+")
                end
            end
        end
    end
    if sc.i < #sc.list then return nil end
    table.sort(sc.parts)
    return tostring(sc.vid) .. tostring(sc.pid) .. "|" .. table.concat(sc.parts, ",")
end

-- is the wheel visible to FS25 (setup mode)? then the game reads it itself and the router stays out
-- A wheel can be several devices for FS25 (the CSL DD is two HID collections, Col01 and Col02, same VID/PID): all of
-- them are returned, so the buttons are read from whichever collection has them.
function R.wheelVisible(ib, vid, pid)
    local map = type(ib) == "table" and ib.deviceIdToInternal or nil
    if type(map) ~= "table" then return false, nil end
    local list = {}
    for id, internal in pairs(map) do
        if R.deviceMatches(id, vid, pid) then list[#list + 1] = internal end
    end
    if #list == 0 then return false, nil end
    return true, list
end

local function targetAlive(event)
    local t = event.targetObject
    if type(t) == "table" and (t.isDeleted == true or t.isDeleting == true) then return false end
    return true
end

local function eventStillThere(ib, action, event)
    local list = type(ib.actionEvents) == "table" and ib.actionEvents[action] or nil
    if type(list) ~= "table" then return false end
    for _, e in ipairs(list) do if e == event then return true end end
    return false
end

-- the game's notifyInput when present, otherwise the same rules (FS22 InputEvent:notifyInput)
local function notify(event, b)
    if type(event.notifyInput) == "function" then return pcall(event.notifyInput, event, b) end
    return pcall(function()
        local up = event.triggerUp and b.isUp
        local down = event.triggerDown and b.isDown and not event.triggerAlways
        local pressed = event.triggerDown and event.triggerAlways and b.isPressed
        local cont = not event.triggerDown and event.triggerAlways
        if not event.hasFrameTriggered and (up or down or pressed or cont) then
            event.hasFrameTriggered = true
            b:setFrameTriggered(not cont)
            event.callback(event.targetObject, event.actionName, b.inputValue, event.callbackState, b.isAnalog, b.isMouse, b.deviceCategory, b)
        end
    end)
end

-- ------------------------------------------------------------------ Input Inspector (diagnostics, read-only)
-- Off at d=0. d>=1: one line per press and per context change, a detailed snapshot of the first PLAN_B_DETAIL
-- plan-B cases (event flags, binding fields before/after notifyInput), per-action path counts every 60 s.
-- d>=2 also writes "rec:" lines (context + pressed set on every change) that tests/lua/replay.py can replay.
-- Nothing here changes game state: it only reads fields and prints.
R.PLAN_B_DETAIL = 6
R.WATCH = { ENTER = true, SWITCH_VEHICLE = true, SWITCH_VEHICLE_BACK = true, JUMP = true }

local function scalars(t)
    local out = {}
    if type(t) ~= "table" then return tostring(t) end
    for k, v in pairs(t) do
        local tv = type(v)
        if tv == "boolean" or tv == "number" or tv == "string" then out[#out + 1] = tostring(k) .. "=" .. tostring(v)
        elseif tv ~= "function" then out[#out + 1] = tostring(k) .. ":" .. tv end
    end
    table.sort(out)
    return table.concat(out, " ")
end
R.scalars = scalars

local function eventFlags(e)
    return string.format("up=%s down=%s always=%s active=%s order=%s frameTriggered=%s state=%s",
        tostring(e.triggerUp), tostring(e.triggerDown), tostring(e.triggerAlways), tostring(e.isActive),
        tostring(e.orderValue), tostring(e.hasFrameTriggered), type(e.callbackState))
end

-- per action: how its presses were delivered
local function count(actionName, path)
    if actionName == "SWITCH_VEHICLE" or actionName == "SWITCH_VEHICLE_BACK" then pcall(R.tabNote, "%s ran via %s", tostring(actionName), tostring(path)) end
    S.paths = S.paths or {}
    local c = S.paths[actionName] or { native = 0, planB = 0, none = 0, busy = 0 }
    c[path] = c[path] + 1
    S.paths[actionName] = c
    S.pathsDirty = true
end

function R.pathSummary()
    local parts = {}
    for a, c in pairs(S.paths or {}) do
        parts[#parts + 1] = string.format("%s native=%d planB=%d noEvent=%d busy=%d", a, c.native, c.planB, c.none, c.busy)
    end
    table.sort(parts)
    return table.concat(parts, " | ")
end

-- watched actions: how many active events they have in the context just entered (Tab case)
local function watchContext(ib, ctx)
    if S.diag < 1 then return end
    local parts = {}
    for _, action in pairs(ib.actions or {}) do
        if type(action) == "table" and R.WATCH[action.name or ""] then
            local list = type(ib.actionEvents) == "table" and ib.actionEvents[action] or nil
            local n, act = 0, 0
            if type(list) == "table" then for _, e in ipairs(list) do n = n + 1; if e.isActive == true then act = act + 1 end end end
            parts[#parts + 1] = string.format("%s %d/%d", action.name, act, n)
        end
    end
    table.sort(parts)
    log("context %s: watched actions active/registered: %s", tostring(ctx), table.concat(parts, ", "))
end

-- Press/release edges computed here (first in-game test, 30 Nov 2026: FS25's Binding:updateInput on a copy never gave a
-- press edge, so every press looked "held across a context change"). The fields are the ones InputEvent:notifyInput
-- reads; the rest of the copied binding (device, category...) stays the game's.
function R.setState(vb, pressed)
    local b = vb.b
    local was = vb.held == true
    b.isDown = pressed and not was
    b.isUp = was and not pressed
    b.isPressed = pressed
    b.inputValue = pressed and vb.dir or 0
    b.isInputActive = true
    b.isShadowed = false
    b.hasFrameTriggered = false
    b.wasDown = pressed; b.wasUp = not pressed
    -- FS25 names (second in-game test: the copied binding has isDownFlank/isUpFlank, not isDown/isUp, plus its own
    -- per-context guard). A press made here always starts in the current context; a held one never moves (step 1).
    b.isDownFlank = b.isDown
    b.isUpFlank = b.isUp
    if b.isDown then b.recievedDownFlankInCurrentContext = true end
    if not pressed and not b.isUp then b.recievedDownFlankInCurrentContext = false end
    b.enteredNewContextThisFrame = false
    vb.held = pressed
end

-- the vehicle the player controls (nil on foot / unknown); FS25: g_localPlayer:getCurrentVehicle() (used by the mod too)
function R.currentVehicle()
    if g_localPlayer ~= nil and type(g_localPlayer.getCurrentVehicle) == "function" then
        local ok, v = pcall(g_localPlayer.getCurrentVehicle, g_localPlayer)
        if ok then return v end
    end
    return nil
end

-- One frame. eff = button set from frameInputs.
function R.dispatch(ib, eff)
    local ctx = ib.currentContextName
    local ctxChanged = S.ctx ~= nil and ctx ~= S.ctx
    if ctxChanged and S.diag >= 1 then log("context %s -> %s", tostring(S.ctx), tostring(ctx)) end
    if (ctxChanged or S.ctx == nil) and S.diag >= 1 then watchContext(ib, ctx) end
    S.ctx = ctx
    if S.diag >= 2 then
        local p = {}
        for n in pairs(eff) do p[#p + 1] = n end
        table.sort(p)
        local line = tostring(ctx) .. " " .. table.concat(p, ",")
        if line ~= S.lastRec then S.lastRec = line; print(string.format("[RealFFB] rec: %d %s", S.frame or 0, line)) end
    end
    S.frame = (S.frame or 0) + 1

    -- 1. state of every binding, whatever the context (like the game: a held button has no new down flank later)
    for _, vb in ipairs(S.vbs) do
        local all = true
        for _, n in ipairs(vb.names) do if not eff[n] then all = false; break end end
        R.setState(vb, all)
        if vb.b.isDown then vb.pressCtx = ctx; vb.captured = false end
        if (vb.b.isDown or vb.b.isUp) and (vb.actionName == "SWITCH_VEHICLE" or vb.actionName == "SWITCH_VEHICLE_BACK") then
            if vb.b.isDown then pcall(R.tabAttempt, "wheel " .. table.concat(vb.names, "+") .. " -> " .. tostring(vb.actionName), R.nowMs)
            else pcall(R.tabNote, "%s %s released (ctx %s)", table.concat(vb.names, "+"), tostring(vb.actionName), tostring(ctx)) end
        end
        if vb.b.isPressed and vb.pressCtx ~= ctx and not vb.captured then
            vb.captured = true; S.captures = S.captures + 1
            if S.diag >= 1 then log("%s held across a context change: ignored until released", vb.actionName) end
        end
    end
    -- 2. a combination shadows its single buttons (BUTTON_7+BUTTON_1 pressed -> BUTTON_1 alone does nothing)
    for _, vb in ipairs(S.vbs) do
        if vb.b.isPressed or vb.b.isUp then
            for _, other in ipairs(S.vbs) do
                if other ~= vb and other.b.isPressed and #other.names > #vb.names then
                    local subset = true
                    for n in pairs(vb.set) do if not other.set[n] then subset = false; break end end
                    if subset then vb.b.isShadowed = true end
                end
            end
        end
    end
    -- 3. eligible events, resolved BEFORE any callback runs (a callback may change the context)
    local cand = {}
    local events = ib.actionEvents
    if type(events) ~= "table" then return end
    for _, vb in ipairs(S.vbs) do
        local b = vb.b
        if (b.isDown or b.isPressed or b.isUp) and not b.isShadowed then
            if vb.captured then
                if b.isUp then vb.captured = false end      -- released: the capture ends, nothing is sent
            else
                local list = events[vb.action]
                local found = 0
                if type(list) == "table" then
                    for _, e in ipairs(list) do
                        if type(e) == "table" and e.isActive == true and targetAlive(e) then
                            cand[#cand + 1] = { e = e, vb = vb }
                            found = found + 1
                        end
                    end
                end
                if b.isDown and S.diag >= 1 then
                    log("%s %s: %d active event(s) in context %s", table.concat(vb.names, "+"), tostring(vb.actionName), found, tostring(ctx))
                end
                if found == 0 and b.isDown then S.rejected = S.rejected + 1; count(vb.actionName, "none") end
            end
        end
    end
    table.sort(cand, function(a, b)
        local x, y = tonumber(a.e.orderValue) or 0, tonumber(b.e.orderValue) or 0
        return x < y
    end)
    -- 4. run them; stop as soon as the context (or the event list) changes, like the game's needUpdateAbort
    -- Like the game, stop as soon as a callback changed the situation: the context, the controlled vehicle (switching
    -- vehicles keeps the context name "VEHICLE" but replaces its events), or the game's own "events changed" flag
    -- (needUpdateAbort, read only; only a change made during this loop counts).
    local veh0 = R.currentVehicle()
    local abort0 = ib.needUpdateAbort == true
    for _, c in ipairs(cand) do
        local why = nil
        if ib.currentContextName ~= ctx then why = "context changed"
        elseif R.currentVehicle() ~= veh0 then why = "vehicle changed"
        elseif not abort0 and ib.needUpdateAbort == true then why = "the game's events changed" end
        if why ~= nil then
            S.aborted = S.aborted + 1
            pcall(R.tabNote, "frame dropped: %s", tostring(why))
            for _, vb in ipairs(S.vbs) do if vb.b.isPressed then vb.captured = true end end
            if S.diag >= 1 then log("%s during a callback: the rest of this frame is dropped", why) end
            break
        end
        if c.e.isActive == true and eventStillThere(ib, c.vb.action, c.e) then
            local e, b = c.e, c.vb.b
            local before = e.hasFrameTriggered == true
            local detail = S.diag >= 1 and (S.planBDetail or 0) < R.PLAN_B_DETAIL
            local bBefore = detail and scalars(b) or nil
            local ok, err = notify(e, b)
            S.calls = S.calls + 1
            local edge = b.isDown or b.isUp
            if before then
                if edge then count(c.vb.actionName, "busy") end   -- the game (another input) already ran this event this frame
                if S.diag >= 1 and edge then log("%s: event already triggered this frame by another input; not repeated", tostring(c.vb.actionName)) end
            elseif not ok then log("callback of %s failed: %s", tostring(c.vb.actionName), tostring(err))
            elseif e.hasFrameTriggered == true then
                if edge then count(c.vb.actionName, "native") end
            elseif not before and e.hasFrameTriggered ~= true then
                if detail and edge then
                    S.planBDetail = (S.planBDetail or 0) + 1
                    log("planB %s: event %s", tostring(c.vb.actionName), eventFlags(e))
                    log("planB %s: binding before notifyInput: %s", tostring(c.vb.actionName), bBefore)
                    log("planB %s: binding after  notifyInput: %s", tostring(c.vb.actionName), scalars(b))
                end
                -- the game's notifyInput ran but did not accept the input. Same rules, called directly (once per edge).
                local want = (e.triggerUp and b.isUp) or (e.triggerDown and b.isDown and not e.triggerAlways)
                    or (e.triggerDown and e.triggerAlways and b.isPressed)
                if want and type(e.callback) == "function" then
                    if not S.directWarned then S.directWarned = true; log("notifyInput did not take the input; calling the event callback directly (same arguments)") end
                    e.hasFrameTriggered = true
                    local ok2, err2 = pcall(e.callback, e.targetObject, e.actionName, b.inputValue, e.callbackState, b.isAnalog == true, false, b.deviceCategory, b)
                    if not ok2 then log("callback of %s failed: %s", tostring(c.vb.actionName), tostring(err2)) end
                    if edge then count(c.vb.actionName, "planB") end
                end
            end
            if S.diag >= 1 and b.isDown then log("%s -> %s: %s", table.concat(c.vb.names, "+"), tostring(c.vb.actionName), e.hasFrameTriggered == true and "run" or "not run") end
        end
    end
end

-- Read-only look at the game's structures (no action is run). Printed once per session and on request.
function R.inspect(ib, vid, pid)
    log("inspect: context=%s contexts=%s actionEvents=%s actions=%s deviceIdToInternal=%s",
        tostring(ib.currentContextName), type(ib.contexts), type(ib.actionEvents), type(ib.actions), type(ib.deviceIdToInternal))
    log("inspect: Binding=%s Binding.clone=%s InputEvent.notifyInput=%s threshold=%s",
        type(Binding), type(Binding ~= nil and Binding.clone or nil), type(InputEvent ~= nil and InputEvent.notifyInput or nil),
        tostring(Binding ~= nil and Binding.PRESSED_MAGNITUDE_THRESHOLD or nil))
    local vis = R.wheelVisible(ib, vid, pid)
    log("inspect: wheel %s:%s visible to FS25=%s", tostring(vid), tostring(pid), tostring(vis))
    local devs = {}
    for _, action in pairs(ib.actions or {}) do
        if type(action) == "table" and type(action.bindings) == "table" then
            for _, b in pairs(action.bindings) do
                if type(b) == "table" and type(b.deviceId) == "string" and b.deviceId ~= "KB_MOUSE_DEFAULT" then
                    local k = string.match(string.upper(b.deviceId), "^%d+_(%x%x%x%x%-%x%x%x%x)") or "?"
                    devs[k] = (devs[k] or 0) + 1
                    if R.deviceMatches(b.deviceId, vid, pid) then
                        log("inspect: wheel binding %s = %s (active=%s, button input=%s)", tostring(action.name),
                            table.concat(b.axisNames or {}, " "), tostring(b.isActive), tostring(R.isButtonInput(b.axisNames)))
                    end
                end
            end
        end
    end
    -- one copied binding, field by field (to check the names notifyInput reads)
    for _, vb in ipairs(S.vbs) do
        local keys = {}
        for k, v in pairs(vb.b) do keys[#keys + 1] = tostring(k) .. ":" .. type(v) end
        table.sort(keys)
        log("inspect: copied binding of %s: %s", tostring(vb.actionName), table.concat(keys, " "))
        break
    end
    local dl = {}
    for k, n in pairs(devs) do dl[#dl + 1] = k .. "=" .. n end
    table.sort(dl)
    log("inspect: controller bindings in the game: %s", table.concat(dl, " "))
    local shown = 0
    for action, list in pairs(ib.actionEvents or {}) do
        if shown >= 3 then break end
        if type(list) == "table" and type(list[1]) == "table" then
            local e, keys = list[1], {}
            for k, v in pairs(e) do keys[#keys + 1] = tostring(k) .. ":" .. type(v) end
            table.sort(keys)
            log("inspect: event of %s: %s", tostring(type(action) == "table" and action.name or action), table.concat(keys, " "))
            shown = shown + 1
        end
    end
end

-- FS25 names of the wheel's buttons pressed right now, while the game itself can see it (setup mode). The app
-- compares them with the physical buttons to learn the numbering of any wheel. Read-only.
function R.visiblePressed(ib, vid, pid)
    local vis, internals = R.wheelVisible(ib, vid, pid)
    if not vis then return nil end
    local api = type(getInputButton) == "function" and Input ~= nil and type(Input.buttonIdNameToId) == "table"
    if not S.visLogged then
        S.visLogged = true
        log("setup mode: wheel visible to FS25 as %d device(s); getInputButton=%s Input.buttonIdNameToId=%s",
            #internals, type(getInputButton), type(Input ~= nil and Input.buttonIdNameToId or nil))
    end
    if not api then return nil end
    local out, seen = {}, {}
    for _, internal in ipairs(internals) do
        for i = 1, 128 do
            local name = "BUTTON_" .. i
            local id = Input.buttonIdNameToId[name]
            if id ~= nil and not seen[name] then
                local ok, v = pcall(getInputButton, id, internal)
                if ok and ((type(v) == "number" and v > 0.5) or v == true) then out[#out + 1] = name; seen[name] = true end
            end
        end
    end
    -- pedals bound as buttons: HALF_AXIS_1..4 (FS22 source: HALF_AXIS_n = AXIS_(10+n), value = (1 - raw) / 2,
    -- 0 released, 1 pressed). Same read-only engine call the game uses.
    if type(getInputAxis) == "function" and type(Input.axisIdNameToId) == "table" then
        for _, internal in ipairs(internals) do
            for k = 1, 4 do
                local name = "HALF_AXIS_" .. k
                local id = Input.axisIdNameToId[name]
                if id ~= nil and not seen[name] then
                    local ok, raw = pcall(getInputAxis, id, internal)
                    if ok and type(raw) == "number" and (1 - raw) * 0.5 > 0.5 then out[#out + 1] = name; seen[name] = true end
                end
            end
        end
    end
    local s = table.concat(out, ",")
    if s ~= S.lastVis then
        S.lastVis = s
        if s ~= "" then log("setup mode: FS25 sees %s pressed on the wheel", s) end
    end
    return s
end

-- ------------------------------------------------------------------ game side

local function readFile(path)
    if path == nil or loadXMLFile == nil then return nil end
    if fileExists ~= nil and not fileExists(path) then return nil end
    local id = loadXMLFile("RealFFBButtons", path)
    if id == nil or id == 0 then return nil end
    local f = {
        q = getXMLInt(id, "b#q"), e = getXMLInt(id, "b#e"), v = getXMLString(id, "b#v"), p = getXMLString(id, "b#p"),
        n = getXMLString(id, "b#n"), t = getXMLString(id, "b#t"), d = getXMLInt(id, "b#d"), i = getXMLInt(id, "b#i"),
    }
    delete(id)
    return f
end

-- ------------------------------------------------------------------ 0.19: Tab watch (diagnostics, read-only)
-- Report: Tab (keyboard) or the wheel switches vehicle once, then a second press does nothing.
-- For the first TABWATCH_MAX attempts per session (keyboard Tab, or a routed wheel button bound to SWITCH_VEHICLE /
-- SWITCH_VEHICLE_BACK) it writes what the game has for SWITCH_VEHICLE at the press frame, on the next frame, after
-- ~100 ms and after ~600 ms: vehicle, context, every binding's flags, every event's flags, the router's copies, how
-- the router ran it (native / planB / busy / none / aborted) and every context or vehicle change in the 2 s after.
-- Nothing is changed. Limitation: the mod runs after the game's own input update, so the "press" snapshot is taken
-- in the same frame but after the game already handled a keyboard Tab.
R.TABWATCH_MAX = 8
R.TABWATCH_QUEUE = 24
local TW = { was = false, n = 0, pending = {}, frame = 0, watchUntil = -1, lastCtx = nil, lastVeh = nil, errLogged = false }
R.TW = TW

local function str(x)
    if x == nil then return "nil" end
    local ok, s = pcall(tostring, x)
    return ok and s or "?"
end

local function join(t, sep)
    if type(t) ~= "table" then return str(t) end
    local out = {}
    for _, v in pairs(t) do out[#out + 1] = str(v) end
    return table.concat(out, sep or "+")
end

-- first argument that is not nil (keeps false: "x ~= nil and x or y" would turn false into y)
local function firstDefined(a, b)
    if a ~= nil then return a end
    return b
end
R.firstDefined = firstDefined

local function vehName(v)
    if v == nil then return "on-foot" end
    if type(v) ~= "table" then return str(v) end
    return str(v.configFileName or v.id or v)
end

local function findAction(ib, name)
    if type(ib.actions) ~= "table" then return nil end
    for _, a in pairs(ib.actions) do if type(a) == "table" and a.name == name then return a end end
    return nil
end

local function actionSnapshot(ib, name, parts)
    local a = findAction(ib, name)
    if a == nil then parts[#parts + 1] = name .. "=missing"; return end
    local nb = 0
    if type(a.bindings) == "table" then
        for i, b in pairs(a.bindings) do
            if type(b) == "table" then
                nb = nb + 1
                parts[#parts + 1] = string.format("%s.bind%s[%s %s] pressed=%s down=%s up=%s wasUp=%s active=%s shadowed=%s ft=%s ctxDown=%s",
                    name, str(i), str(b.deviceId), join(b.axisNames), str(b.isPressed), str(firstDefined(b.isDownFlank, b.isDown)),
                    str(firstDefined(b.isUpFlank, b.isUp)), str(b.wasUp), str(b.isActive), str(b.isShadowed), str(b.hasFrameTriggered),
                    str(b.recievedDownFlankInCurrentContext))
            end
        end
    end
    if nb == 0 then parts[#parts + 1] = name .. ".bindings=none" end
    local list = type(ib.actionEvents) == "table" and ib.actionEvents[a] or nil
    if type(list) ~= "table" then parts[#parts + 1] = name .. ".events=none"; return end
    local ne = 0
    for i, e in pairs(list) do   -- pairs, not ipairs: a hole in the list would hide the events after it
        if type(e) == "table" then
            ne = ne + 1
            parts[#parts + 1] = string.format("%s.event%s[%s] active=%s down=%s up=%s always=%s ft=%s order=%s target=%s", name, str(i), str(e),
                str(e.isActive), str(e.triggerDown), str(e.triggerUp), str(e.triggerAlways), str(e.hasFrameTriggered), str(e.orderValue), str(e.targetObject))
        end
    end
    if ne == 0 then parts[#parts + 1] = name .. ".events=empty" end
end

local function tabSnapshot(ib)
    local parts = {}
    parts[#parts + 1] = "vehicle=" .. vehName(R.currentVehicle())
    parts[#parts + 1] = "ctx=" .. str(ib.currentContextName)
    parts[#parts + 1] = "needUpdateAbort=" .. str(ib.needUpdateAbort)
    actionSnapshot(ib, "SWITCH_VEHICLE", parts)
    actionSnapshot(ib, "SWITCH_VEHICLE_BACK", parts)
    for _, vb in ipairs(S.vbs or {}) do
        if vb.actionName == "SWITCH_VEHICLE" or vb.actionName == "SWITCH_VEHICLE_BACK" then
            parts[#parts + 1] = string.format("router %s %s held=%s captured=%s pressCtx=%s", str(vb.actionName), join(vb.names), str(vb.held), str(vb.captured), str(vb.pressCtx))
        end
    end
    parts[#parts + 1] = "router-aborts=" .. str(S.aborted) .. " router-frame=" .. str(S.frame)
    return table.concat(parts, " | ")
end

local function twPrint(s) if R.DEBUG then print("[RealFFB] tabwatch " .. s) end end

-- a vehicle-switch attempt (keyboard Tab or a routed wheel button)
function R.tabAttempt(source, nowMs)
    local ib = g_inputBinding
    if type(ib) ~= "table" or TW.n >= R.TABWATCH_MAX then return end
    TW.n = TW.n + 1
    local n = TW.n
    twPrint(string.format("#%d press (%s) t=%d frame=%d: %s", n, str(source), math.floor(nowMs or 0), TW.frame, tabSnapshot(ib)))
    local veh = R.currentVehicle()
    local q = TW.pending
    q[#q + 1] = { n = n, veh = veh, label = "next frame", frame = TW.frame + 1 }
    q[#q + 1] = { n = n, veh = veh, label = "100 ms", at = (nowMs or 0) + 100 }
    q[#q + 1] = { n = n, veh = veh, label = "600 ms", at = (nowMs or 0) + 600 }
    while #q > R.TABWATCH_QUEUE do table.remove(q, 1) end   -- bounded: the oldest go first
    TW.watchUntil = (nowMs or 0) + 2000
end

-- router hooks (only while a watched attempt is recent)
function R.tabNote(fmt, ...)
    if TW.n == 0 or (R.nowMs or 0) > TW.watchUntil then return end   -- only in the 2 s after a watched attempt
    local ok, s = pcall(string.format, fmt, ...)
    twPrint("router: " .. (ok and s or str(fmt)))
end

function R.tabWatch(nowMs)
    local ib = g_inputBinding
    if type(ib) ~= "table" then return end
    TW.frame = TW.frame + 1
    -- pending captures (a second press never replaces the first: each has its own entries)
    local keep = {}
    for _, p in ipairs(TW.pending) do
        local due = (p.frame ~= nil and TW.frame >= p.frame) or (p.at ~= nil and nowMs >= p.at)
        if due then
            local v = R.currentVehicle()
            twPrint(string.format("#%d %s: switched=%s | %s", p.n, p.label, str(v ~= p.veh), tabSnapshot(ib)))
        else keep[#keep + 1] = p end
    end
    TW.pending = keep
    -- context / vehicle changes in the 2 s after an attempt
    local ctx, veh = ib.currentContextName, R.currentVehicle()
    if nowMs <= TW.watchUntil then
        if TW.lastCtx ~= nil and ctx ~= TW.lastCtx then twPrint("context " .. str(TW.lastCtx) .. " -> " .. str(ctx) .. " frame=" .. TW.frame) end
        if veh ~= TW.lastVeh then twPrint("vehicle " .. vehName(TW.lastVeh) .. " -> " .. vehName(veh) .. " frame=" .. TW.frame) end
    end
    TW.lastCtx = ctx; TW.lastVeh = veh
    -- keyboard Tab
    if Input == nil or type(Input.isKeyPressed) ~= "function" or Input.KEY_tab == nil then return end
    local down = Input.isKeyPressed(Input.KEY_tab) == true
    if down and not TW.was then R.tabAttempt("keyboard Tab", nowMs) end
    TW.was = down
end

function R.tabReset()
    TW.was = false; TW.n = 0; TW.pending = {}; TW.frame = 0; TW.watchUntil = -1; TW.lastCtx = nil; TW.lastVeh = nil; TW.errLogged = false
end

local function tabWatchSafe(nowMs)
    local ok, err = pcall(R.tabWatch, nowMs)
    if not ok and not TW.errLogged then TW.errLogged = true; twPrint("failed (diagnostics only, the game is not affected): " .. str(err)) end
end

-- called by RealFFBTelemetry:update every frame (never on a dedicated server)
function R.update(nowMs, path, driving)
    R.nowMs = nowMs
    if R.DEBUG then tabWatchSafe(nowMs) end
    if driving ~= false and S.wasDriving == false then S.nextRead = 0 end   -- 0.19.2: at once when getting into a vehicle
    S.wasDriving = driving ~= false
    if path ~= nil and nowMs >= (S.nextRead or 0) then
        S.nextRead = nowMs + ((driving ~= false) and R.READ_ACTIVE_MS or R.READ_IDLE_MS)
        local f = readFile(path)
        if f ~= nil then R.ingest(f, nowMs) end
    end
    local ib = g_inputBinding
    if not S.enabled then R.status = -1; return end
    if not R.isFresh(nowMs) then
        R.status = -4
        local eff = R.frameInputs(nowMs)              -- releases everything (up flanks reach their events)
        if type(ib) == "table" and #S.vbs > 0 then pcall(R.dispatch, ib, eff) end
        return
    end
    if type(ib) ~= "table" or type(ib.actions) ~= "table" or type(ib.actionEvents) ~= "table" then
        if R.status ~= -3 then log("game input structures not found: router off, the app keeps the keyboard path") end
        R.status = -3; return
    end
    if R.wheelVisible(ib, S.vid, S.pid) then R.status = -2; S.vbs = {}; S.sig = nil; S.scan = nil; return end
    if S.scan == nil and nowMs >= S.nextRebuild then
        S.nextRebuild = nowMs + R.REBUILD_MS
        S.scan = scanStart(ib, S.vid, S.pid)
    end
    if S.scan ~= nil and (S.scan.vid ~= S.vid or S.scan.pid ~= S.pid) then S.scan = scanStart(ib, S.vid, S.pid) end
    if S.scan ~= nil then
        -- the first time (nothing routed yet) everything is read at once: the buttons must work immediately
        local sig = scanStep(S.scan, S.sig ~= nil and R.SCAN_PER_FRAME or nil)
        if sig ~= nil then S.scan = nil end
        if sig ~= nil and sig ~= S.sig then
            local vbs = R.collect(ib, S.vid, S.pid)
            if vbs == nil then R.status = -3; return end
            S.vbs = vbs; S.sig = sig
            local how = vbs[1] ~= nil and vbs[1].how or "-"
            log("%d binding(s) of the hidden wheel %s:%s routed (copy: %s)", #vbs, tostring(S.vid), tostring(S.pid), how)
        end
    end
    R.status = #S.vbs
    if S.inspected ~= true or S.wantInspect then S.inspected = true; S.wantInspect = false; pcall(R.inspect, ib, S.vid, S.pid) end
    local eff = R.frameInputs(nowMs)
    local ok, err = pcall(R.dispatch, ib, eff)
    if not ok then log("dispatch failed: %s", tostring(err)) end
    if S.diag >= 1 and S.pathsDirty and nowMs >= (S.nextSummary or 0) then
        S.nextSummary = nowMs + 60000; S.pathsDirty = false
        print("[RealFFB] router: paths " .. R.pathSummary())   -- not counted in MAX_LOG
    end
end

-- telemetry fields for the app
function R.telemetry()
    local s = "irt=" .. tostring(R.status) .. "|irq=" .. tostring(S.tseq) .. "|irc=" .. tostring(S.calls) .. "|irx=" .. tostring(S.rejected)
    if S.enabled and type(g_inputBinding) == "table" then
        local ok, v = pcall(R.visiblePressed, g_inputBinding, S.vid, S.pid)
        if ok and v ~= nil then s = s .. "|wbt=" .. (v == "" and "-" or v) end
    end
    return s
end

function R.reset()
    S.vbs = {}; S.sig = nil; S.scan = nil; S.nextRebuild = 0; S.ctx = nil; S.queue = {}; S.eff = {}; S.tseq = -1; S.seq = -1
end
