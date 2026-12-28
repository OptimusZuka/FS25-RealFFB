-- FS25 RealFFB - tests of RealFFBInputRouter.lua outside the game (run by tests/lua/run.py).
-- The game objects are small stand-ins written for these tests, with the documented behaviour of FS25/FS22
-- (Binding:updateInput, InputEvent:notifyInput, contexts). They prove the router's own logic, NOT that FS25 matches.

local unpack = unpack or table.unpack
local fails, passes = 0, 0
local function ok(name, cond)
    if cond then passes = passes + 1; print("ok     " .. name) else fails = fails + 1; print("FAIL   " .. name) end
end

-- ---------------------------------------------------------------- stand-ins
Binding = { PRESSED_MAGNITUDE_THRESHOLD = 0.1 }
Binding.__index = Binding
function Binding.new(deviceId, axisNames, dir)
    local b = setmetatable({ deviceId = deviceId, axisNames = axisNames, axisDirection = dir or 1, isActive = false,
        inputValue = 0, isDown = false, isUp = false, isPressed = false, wasUp = true, wasDown = false, hasFrameTriggered = false }, Binding)
    return b
end
function Binding:clone()
    local c = Binding.new(self.deviceId, { unpack(self.axisNames) }, self.axisDirection)
    c.isActive = self.isActive
    return c
end
function Binding:updateInput(v, active)
    local p
    if self.axisDirection >= 0 then self.inputValue = math.max(v, 0); p = v >= 0.1 else self.inputValue = math.min(v, 0); p = v <= -0.1 end
    self.isShadowed = false; self.hasFrameTriggered = false
    local d = p and not self.isPressed and self.wasUp
    local u = not p and self.isPressed
    self.isDown = d; self.isUp = u; self.isPressed = p
    self.wasDown = (self.wasDown or d) and not u; self.wasUp = (self.wasUp or u) and not d
end
function Binding:setFrameTriggered(v) self.hasFrameTriggered = v end

InputEvent = {}
InputEvent.__index = InputEvent
function InputEvent.new(actionName, target, cb, up, down, always, active)
    return setmetatable({ actionName = actionName, targetObject = target, callback = cb, triggerUp = up, triggerDown = down,
        triggerAlways = always, isActive = active, hasFrameTriggered = false, orderValue = 1 }, InputEvent)
end
function InputEvent:notifyInput(b)
    local up = self.triggerUp and b.isUp
    local down = self.triggerDown and b.isDown and not self.triggerAlways
    local pressed = self.triggerDown and self.triggerAlways and b.isPressed
    local cont = not self.triggerDown and self.triggerAlways
    if not self.hasFrameTriggered and (up or down or pressed or cont) then
        self.hasFrameTriggered = true
        b:setFrameTriggered(not cont)
        self.callback(self.targetObject, self.actionName, b.inputValue, nil, false, false, 0, b)
    end
end

local WHEEL = "0_044F-B696-0000-0000-0000-504944564944"
local STICK = "0_044F-0417-0000-0000-0000-504944564944"

local function newGame()
    local A = {}
    local function action(name) A[name] = { name = name, bindings = {} }; return A[name] end
    local ib = { contexts = {}, actions = {}, currentContextName = "VEHICLE" }
    for _, n in ipairs({ "ENTER", "JUMP", "TOGGLE_LIGHTS", "HORN", "AXIS_ACCELERATE_VEHICLE", "AXIS_MOVE_SIDE_VEHICLE", "ATTACH", "SWITCH_VEHICLE", "LOWER" }) do
        ib.actions[#ib.actions + 1] = action(n)
    end
    local function bind(a, dev, names) local b = Binding.new(dev, names); table.insert(A[a].bindings, b); return b end
    bind("ENTER", WHEEL, { "BUTTON_1" })
    bind("JUMP", WHEEL, { "BUTTON_1" })
    bind("TOGGLE_LIGHTS", WHEEL, { "BUTTON_5" })
    bind("HORN", WHEEL, { "BUTTON_6" })
    bind("AXIS_ACCELERATE_VEHICLE", WHEEL, { "HALF_AXIS_2" })
    bind("AXIS_MOVE_SIDE_VEHICLE", WHEEL, { "AXIS_1+" })
    bind("ATTACH", WHEEL, { "BUTTON_7", "BUTTON_5" })
    bind("SWITCH_VEHICLE", STICK, { "BUTTON_18" })
    bind("LOWER", WHEEL, { "HALF_AXIS_3" })
    ib.contexts.VEHICLE = { actionEvents = {} }
    ib.contexts.PLAYER = { actionEvents = {} }
    ib.actionEvents = ib.contexts.VEHICLE.actionEvents
    local log = {}
    local function ev(ctx, a, up, down, always, active, cb)
        local list = ib.contexts[ctx].actionEvents[A[a]] or {}
        ib.contexts[ctx].actionEvents[A[a]] = list
        local e = InputEvent.new(a, {}, cb or function(_, name, v) log[#log + 1] = ctx .. ":" .. name end, up, down, always, active)
        list[#list + 1] = e
        return e
    end
    local function setContext(n) ib.currentContextName = n; ib.actionEvents = ib.contexts[n].actionEvents end
    return ib, A, log, ev, setContext
end

local function count(log, s) local n = 0; for _, x in ipairs(log) do if x == s then n = n + 1 end end; return n end

local R = RealFFBInputRouter
local t = 0
local q = 0
local function frame(ib, pressed, trans)
    q = q + 1; t = t + 16
    R.ingest({ q = q, e = 1, v = "044F", p = "B696", n = pressed or "", t = trans or "", d = 0 }, t)
    local saved = g_inputBinding; g_inputBinding = ib
    R.update(t, nil)
    g_inputBinding = saved
    -- the game resets hasFrameTriggered of every active event at the end of each frame (InputBinding:updateInput)
    for _, c in pairs(ib.contexts) do
        for _, list in pairs(c.actionEvents) do for _, e in ipairs(list) do e.hasFrameTriggered = false end end
    end
end
local function start(ib)
    R.reset(); R.S.nextRebuild = 0; R.S.inspected = true
    frame(ib, "")   -- first contact
end

-- 1. which bindings are routed
do
    local ib, A = newGame()
    start(ib)
    local names = {}
    for _, vb in ipairs(R.S.vbs) do names[vb.actionName] = true end
    ok("router: wheel button bindings are found (ENTER, JUMP, LIGHTS, HORN, ATTACH, LOWER)", names.ENTER and names.JUMP and names.TOGGLE_LIGHTS and names.HORN and names.ATTACH and names.LOWER)
    ok("router: driving controls stay on the bridge (accelerator, steering)", not names.AXIS_ACCELERATE_VEHICLE and not names.AXIS_MOVE_SIDE_VEHICLE)
    ok("router: other controllers are never routed (FarmStick)", not names.SWITCH_VEHICLE)
    ok("router: status = number of routed bindings", R.status == 6)
    ok("router: the game's own bindings are not changed", A.ENTER.bindings[1].isActive == false and #A.ENTER.bindings == 1)
end

-- 2. press, hold, release
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    ev("VEHICLE", "HORN", false, true, true, true)          -- held action (called every frame while pressed)
    ev("VEHICLE", "HORN", true, false, false, true, function() log[#log + 1] = "HORN_UP" end)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "BUTTON_5"); frame(ib, "")
    ok("router: a press fires a down event exactly once", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1)
    frame(ib, "BUTTON_6"); frame(ib, "BUTTON_6"); frame(ib, "BUTTON_6"); frame(ib, "")
    ok("router: holding fires a held event every frame", count(log, "VEHICLE:HORN") == 3)
    ok("router: releasing fires the up event", count(log, "HORN_UP") == 1)
end

-- 3. exit the vehicle with BUTTON_1, keep it pressed: no jump
do
    local ib, A, log, ev, setContext = newGame()
    ev("VEHICLE", "ENTER", false, true, false, true, function() log[#log + 1] = "VEHICLE:ENTER"; setContext("PLAYER") end)
    ev("PLAYER", "JUMP", false, true, false, true)
    ev("PLAYER", "JUMP", false, true, true, true, function() log[#log + 1] = "JUMP_HELD" end)
    start(ib)
    frame(ib, "BUTTON_1"); frame(ib, "BUTTON_1"); frame(ib, "BUTTON_1"); frame(ib, "")
    ok("router: exit vehicle runs once", count(log, "VEHICLE:ENTER") == 1)
    ok("router: the same button held after the context change does not jump", count(log, "PLAYER:JUMP") == 0 and count(log, "JUMP_HELD") == 0)
    frame(ib, "BUTTON_1"); frame(ib, "")
    ok("router: a new press in the new context does jump", count(log, "PLAYER:JUMP") == 1)
end

-- 4. inactive events are never run (and never activated)
do
    local ib, A, log, ev = newGame()
    local e = ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, false)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "")
    ok("router: an inactive event is not run", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0 and e.isActive == false)
end

-- 5. an event removed by an earlier callback in the same frame is not run
do
    local ib, A, log, ev = newGame()
    local second
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true, function()
        log[#log + 1] = "first"
        local list = ib.actionEvents[A.TOGGLE_LIGHTS]
        for i = #list, 1, -1 do if list[i] == second then table.remove(list, i) end end
    end)
    second = ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true, function() log[#log + 1] = "second" end)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "")
    ok("router: an event removed during the frame is not run", count(log, "first") == 1 and count(log, "second") == 0)
end

-- 6. quick tap between two reads, duplicates and out-of-order transitions
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "", "1+BUTTON_5,2-BUTTON_5")             -- pressed and released before the mod read the file
    frame(ib, "", "1+BUTTON_5,2-BUTTON_5")             -- same message again
    frame(ib, "", "")
    ok("router: a quick tap is not lost", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1)
    frame(ib, "", "1+BUTTON_5,2-BUTTON_5")             -- old transitions arriving late
    frame(ib, "")
    ok("router: duplicated or old transitions are ignored", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1)
end

-- 7. lost connection: held buttons are released; reconnect does not replay history
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "HORN", true, false, false, true, function() log[#log + 1] = "HORN_UP" end)
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "BUTTON_6", "5+BUTTON_6"); frame(ib, "BUTTON_6")
    t = t + 1000                                         -- the app stops writing
    local saved = g_inputBinding; g_inputBinding = ib; R.update(t, nil); g_inputBinding = saved
    ok("router: lost connection releases a held button", count(log, "HORN_UP") == 1 and R.status == -4)
    frame(ib, "", "5+BUTTON_6,6-BUTTON_6,7+BUTTON_5")    -- back: these are history
    frame(ib, "")
    ok("router: after reconnecting, old presses are not replayed", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0)
end

-- 8. combination shadows the single button; diagonals of the D-pad are two buttons
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "ATTACH", false, true, false, true)
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "BUTTON_7"); frame(ib, "BUTTON_7 BUTTON_5"); frame(ib, "")
    ok("router: a combination runs its action", count(log, "VEHICLE:ATTACH") == 1)
    ok("router: the single button inside the combination does not also run", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0)
end

-- 9. wheel visible to FS25 (setup mode): the game reads it, the router does nothing
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    ib.deviceIdToInternal = { [WHEEL] = 3 }
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "")
    ok("router: wheel visible to the game -> nothing is routed (no double action)", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0 and R.status == -2)
end

-- 10. off by default / app says off
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    R.reset()
    q = q + 1; t = t + 16
    R.ingest({ q = q, e = 0, v = "044F", p = "B696", n = "BUTTON_5", t = "" }, t)
    local saved = g_inputBinding; g_inputBinding = ib; R.update(t, nil); g_inputBinding = saved
    ok("router: disabled -> nothing runs", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0 and R.status == -1)
end

-- 11. no game structures -> router off, app keeps the keyboard
do
    R.reset()
    q = q + 1; t = t + 16
    R.ingest({ q = q, e = 1, v = "044F", p = "B696", n = "", t = "" }, t)
    local saved = g_inputBinding; g_inputBinding = {}; R.update(t, nil); g_inputBinding = saved
    ok("router: missing game structures -> status -3 (app keeps SendInput)", R.status == -3)
end

-- 12. without Binding:clone the router uses its own copy with the same rules
do
    local ib, A, log, ev = newGame()
    local clone = Binding.clone; Binding.clone = nil
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "BUTTON_5"); frame(ib, "")
    Binding.clone = clone
    ok("router: works without Binding:clone", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1 and R.S.vbs[1].how == "fake")
end

-- 13. FS25's own Binding:updateInput gave no press edge on a copy (first in-game test): the router does not depend on it
do
    local ib, A, log, ev = newGame()
    local upd = Binding.updateInput
    Binding.updateInput = function(self, v) self.inputValue = v end
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "BUTTON_5"); frame(ib, "")
    Binding.updateInput = upd
    ok("router: press edges do not depend on the game's Binding:updateInput", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1)
end

-- 14. notifyInput that ignores the input -> the callback is called directly, once
do
    local ib, A, log, ev = newGame()
    local n = InputEvent.notifyInput
    InputEvent.notifyInput = function() end
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "BUTTON_5"); frame(ib, "")
    InputEvent.notifyInput = n
    ok("router: if notifyInput does not take the input, the callback runs once per press", count(log, "VEHICLE:TOGGLE_LIGHTS") == 1)
end

-- 15. the router never changes the game's own bindings, and only hasFrameTriggered on events (reset by the game)
do
    local ib, A, log, ev = newGame()
    local e = ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    local origB = R.scalars(A.TOGGLE_LIGHTS.bindings[1])
    local origE = R.scalars(e)
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "BUTTON_5"); frame(ib, ""); frame(ib, "BUTTON_1"); frame(ib, "")
    ok("router: the game's original bindings are never modified (copies only)", R.scalars(A.TOGGLE_LIGHTS.bindings[1]) == origB)
    ok("router: events keep all their fields (hasFrameTriggered is reset by the game each frame)", R.scalars(e) == origE)
end

-- 16. no wheel input -> the router touches nothing (keyboard and other controllers unaffected)
do
    local ib, A, log, ev = newGame()
    local e = ev("VEHICLE", "SWITCH_VEHICLE", false, true, false, true)
    start(ib)
    local touched = false
    for i = 1, 10 do
        q = q + 1; t = t + 16
        R.ingest({ q = q, e = 1, v = "044F", p = "B696", n = "", t = "" }, t)
        local saved = g_inputBinding; g_inputBinding = ib; R.update(t, nil); g_inputBinding = saved
        if e.hasFrameTriggered then touched = true end
    end
    ok("router: with no wheel input no event is touched (Tab on the keyboard keeps working)", not touched and #log == 0)
end

-- 17. one button, three actions in different contexts: only the active one of the current context runs
do
    local ib, A, log, ev, setContext = newGame()
    table.insert(A.HORN.bindings, Binding.new(WHEEL, { "BUTTON_20" }))      -- HORN: look in the cab (active)
    table.insert(A.JUMP.bindings, Binding.new(WHEEL, { "BUTTON_20" }))      -- JUMP: on foot only
    table.insert(A.ATTACH.bindings, Binding.new(WHEEL, { "BUTTON_20" }))    -- ATTACH: registered in the cab but inactive
    ev("VEHICLE", "HORN", false, true, false, true)
    ev("PLAYER", "JUMP", false, true, false, true)
    ev("VEHICLE", "ATTACH", false, true, false, false)
    start(ib)
    frame(ib, "BUTTON_20"); frame(ib, "")
    ok("router: one button with three actions -> only the active action of this context", count(log, "VEHICLE:HORN") == 1 and #log == 1)
end

-- 18. the game already ran the event this frame (keyboard): the router does not run it again
do
    local ib, A, log, ev = newGame()
    local e = ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib); R.S.paths = {}
    q = q + 1; t = t + 16
    R.ingest({ q = q, e = 1, v = "044F", p = "B696", n = "BUTTON_5", t = "" }, t)
    e.hasFrameTriggered = true                              -- keyboard binding of the same action, same frame
    local saved = g_inputBinding; g_inputBinding = ib; R.update(t, nil); g_inputBinding = saved
    ok("router: no duplicate when the game already ran the event this frame", count(log, "VEHICLE:TOGGLE_LIGHTS") == 0 and R.S.paths.TOGGLE_LIGHTS.busy == 1)
end

-- 19. path counts: native notifyInput vs plan B
do
    local ib, A, log, ev = newGame()
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    start(ib); R.S.paths = {}
    frame(ib, "BUTTON_5"); frame(ib, "")
    local n = InputEvent.notifyInput; InputEvent.notifyInput = function() end
    frame(ib, "BUTTON_5"); frame(ib, "")
    InputEvent.notifyInput = n
    local c = R.S.paths.TOGGLE_LIGHTS
    ok("inspector: presses are counted per path (native / plan B)", c.native == 1 and c.planB == 1)
end

-- 20. incomplete or stale data from the app
do
    R.reset()
    R.ingest(nil, 0); R.ingest({}, 0)
    ok("router: incomplete messages are ignored", R.S.seq == -1)
    R.ingest({ q = 1, v = "044F", p = "B696", n = "BUTTON_5" }, 100)
    ok("router: a message without the on/off flag means off", R.S.enabled == false)
end

-- 21. replay of a recorded sequence (rec: lines): exit with the button held, no jump; new press on foot jumps
do
    local ib, A, log, ev, setContext = newGame()
    ev("VEHICLE", "ENTER", false, true, false, true)
    ev("PLAYER", "JUMP", false, true, false, true)
    start(ib)
    local lastFrame, prev = 0, ""
    for line in io.lines(FIXTURES .. "/csldd-exit-hold.rec") do
        local f, ctx, set = string.match(line, "rec: (%d+) (%S+) ?(%S*)")
        if f then
            f = tonumber(f)
            for i = lastFrame + 1, f - 1 do frame(ib, prev) end          -- previous state held until this record
            setContext(ctx)
            prev = (string.gsub(set or "", ",", " "))
            frame(ib, prev)
            lastFrame = f
        end
    end
    frame(ib, "")
    ok("replay: recorded exit-with-held-button sequence gives one ENTER and one JUMP (the second press)",
        count(log, "VEHICLE:ENTER") == 1 and count(log, "PLAYER:JUMP") == 1)
end

-- 22. switching vehicles keeps the context name: the rest of the frame is still dropped (old vehicle's events)
do
    local ib, A, log, ev = newGame()
    local trucks = { {}, {} }
    g_localPlayer = { veh = trucks[1] }
    function g_localPlayer:getCurrentVehicle() return self.veh end
    table.insert(A.SWITCH_VEHICLE.bindings, Binding.new(WHEEL, { "BUTTON_9" }))
    table.insert(A.HORN.bindings, Binding.new(WHEEL, { "BUTTON_9" }))
    ev("VEHICLE", "SWITCH_VEHICLE", false, true, false, true, function() log[#log + 1] = "switch"; g_localPlayer.veh = trucks[2] end)
    local h = ev("VEHICLE", "HORN", false, true, false, true, function() log[#log + 1] = "old horn" end)
    h.orderValue = 5                                          -- runs after the switch in the same frame
    start(ib)
    frame(ib, "BUTTON_9"); frame(ib, "BUTTON_9"); frame(ib, "")
    g_localPlayer = nil
    ok("router: after a vehicle switch the old vehicle's remaining events are not run", count(log, "switch") == 1 and count(log, "old horn") == 0)
end

-- 23. the game's own "events changed" flag set by a callback stops the frame; a flag already set before does not block
do
    local ib, A, log, ev = newGame()
    table.insert(A.HORN.bindings, Binding.new(WHEEL, { "BUTTON_5" }))
    ev("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true, function() log[#log + 1] = "lights"; ib.needUpdateAbort = true end)
    local h = ev("VEHICLE", "HORN", false, true, false, true, function() log[#log + 1] = "horn" end)
    h.orderValue = 5
    start(ib)
    frame(ib, "BUTTON_5"); frame(ib, "")
    local first = count(log, "lights") == 1 and count(log, "horn") == 0
    frame(ib, "BUTTON_5"); frame(ib, "")                        -- flag still true from before: not a new change
    ok("router: needUpdateAbort raised by a callback stops the frame (and a stale flag does not block)", first and count(log, "lights") == 2)
end

ok("helpers: device id with any prefix", R.deviceMatches("1_044f-b696-x", "044F", "B696") and not R.deviceMatches(STICK, "044F", "B696"))
ok("helpers: button inputs only", R.isButtonInput({ "BUTTON_7", "BUTTON_1" }) and R.isButtonInput({ "HALF_AXIS_3" }) and not R.isButtonInput({ "AXIS_1+" }))

-- 0.19: Tab watch (diagnostics only)
do
    R.DEBUG = true   -- 0.19.1: the Tab watch only runs with diagnostics on
    local lines = {}
    local realPrint = print
    local function capture(f)
        lines = {}
        print = function(x) lines[#lines + 1] = tostring(x) end
        local good, e = pcall(f)
        print = realPrint
        if not good then realPrint("ERROR in test: " .. tostring(e)) end
    end
    local function has(pat) local n = 0; for _, l in ipairs(lines) do if string.find(l, pat, 1, true) then n = n + 1 end end; return n end
    local KEYS = {}
    local function key(on) KEYS[9] = on end

    Input = { KEY_tab = 9, isKeyPressed = function(k) return KEYS[k] == true end }
    local ib, A, _, _, setContext = newGame()
    R.tabReset(); start(ib)
    capture(function()
        key(true); frame(ib, ""); key(false); frame(ib, "")
        for i = 1, 10 do frame(ib, "") end                       -- second press 192 ms after the first
        key(true); frame(ib, ""); key(false)
        for i = 1, 50 do frame(ib, "") end
    end)
    ok("tabwatch: two presses under 600 ms apart are both recorded", has("#1 press (keyboard Tab)") == 1 and has("#2 press (keyboard Tab)") == 1)
    ok("tabwatch: every press gets next frame, 100 ms and 600 ms captures", has("#1 next frame") == 1 and has("#1 100 ms") == 1 and has("#1 600 ms") == 1
        and has("#2 next frame") == 1 and has("#2 100 ms") == 1 and has("#2 600 ms") == 1)
    ok("tabwatch: missing events and actions are reported, not an error", has("SWITCH_VEHICLE.events=none") > 0 and has("SWITCH_VEHICLE_BACK=missing") > 0 and has("failed") == 0)

    capture(function() key(true); frame(ib, ""); key(false); setContext("PLAYER"); frame(ib, ""); for i = 1, 5 do frame(ib, "") end end)
    ok("tabwatch: a context change after an attempt is recorded", has("context VEHICLE -> PLAYER") == 1)
    setContext("VEHICLE")

    R.tabReset()
    capture(function() for i = 1, 10 do key(true); frame(ib, ""); key(false); frame(ib, "") end end)
    ok("tabwatch: at most 8 attempts per session", has(" press (") == 8)

    -- a wheel button (D-pad) bound to SWITCH_VEHICLE
    local ib3, A3, log3, ev3 = newGame()
    table.insert(A3.SWITCH_VEHICLE.bindings, Binding.new(WHEEL, { "BUTTON_9" }))
    ev3("VEHICLE", "SWITCH_VEHICLE", false, true, false, true)
    R.tabReset(); start(ib3)
    capture(function() frame(ib3, "BUTTON_9"); frame(ib3, ""); for i = 1, 40 do frame(ib3, "") end end)
    ok("tabwatch: a wheel button bound to SWITCH_VEHICLE is recorded", has("press (wheel BUTTON_9 -> SWITCH_VEHICLE)") == 1)
    ok("tabwatch: how the router ran it and the release are recorded", has("router: SWITCH_VEHICLE ran via") >= 1 and has("released") >= 1)
    ok("tabwatch: the router still runs the action", count(log3, "VEHICLE:SWITCH_VEHICLE") == 1)

    -- an internal failure never stops the router
    local ib4, A4, log4, ev4 = newGame()
    ev4("VEHICLE", "TOGGLE_LIGHTS", false, true, false, true)
    R.tabReset(); start(ib4)
    Input = { KEY_tab = 9, isKeyPressed = function() error("boom") end }
    capture(function() frame(ib4, "BUTTON_5"); frame(ib4, ""); frame(ib4, "BUTTON_5"); frame(ib4, "") end)
    ok("tabwatch: an internal failure is logged once and the router keeps working", has("tabwatch failed") == 1 and count(log4, "VEHICLE:TOGGLE_LIGHTS") == 2)
    Input = nil
    R.tabReset()
    ok("tabwatch: firstDefined keeps false", R.firstDefined(false, true) == false and R.firstDefined(nil, true) == true and R.firstDefined(nil, nil) == nil)
end


-- 0.19.1: diagnostics off by default; the buttons file is not read every frame
do
    R.DEBUG = false
    local n = 0
    local realLoad = loadXMLFile
    local realExists = fileExists
    fileExists = function() return true end
    loadXMLFile = function() n = n + 1; return 0 end   -- 0 = could not open: counted, nothing ingested
    for i = 0, 59 do R.update(10000 + i * 16, "x.xml", true) end   -- ~1 s of frames at 60 fps
    local busy = n
    n = 0
    for i = 0, 59 do R.update(20000 + i * 16, "x.xml", false) end
    loadXMLFile = realLoad; fileExists = realExists
    ok("perf: buttons file read at most ~30 Hz while driving (" .. busy .. " reads in 1 s)", busy <= 31 and busy >= 25)
    ok("perf: buttons file read at most ~7 Hz when not driving (" .. n .. " reads in 1 s)", n <= 8 and n >= 5)
    ok("perf: idle read interval + app heartbeat (200 ms) stays under the stale limit", R.READ_IDLE_MS + 200 < R.STALE_MS)
end

-- 0.19.1: on foot (not driving) the app's data never looks stale between two throttled reads
do
    local fileQ, beat, tt, reads, staleSeen = 1000, 0, 50000, 0, false
    R.S.nextRead = 0
    for i = 1, 120 do                                  -- 2 s at 60 fps; the app's heartbeat bumps q every 200 ms
        tt = tt + 16; beat = beat + 16
        if beat >= 200 then beat = 0; fileQ = fileQ + 1 end
        if tt >= R.S.nextRead then
            R.S.nextRead = tt + R.READ_IDLE_MS
            R.ingest({ q = fileQ, e = 1, v = "044F", p = "B696", n = "BUTTON_3", t = "", d = 0 }, tt); reads = reads + 1
        end
        if i > 15 and not R.isFresh(tt) then staleSeen = true end
    end
    ok("idle: app data never looks stale between reads on foot (" .. reads .. " reads in 2 s)", not staleSeen)
end

-- 0.19.2: the check for changed bindings is spread over several frames
do
    local ib, A = newGame()
    for i = 1, 400 do ib.actions[#ib.actions + 1] = { name = "FILL" .. i, bindings = {} } end
    start(ib)
    ok("scan: the first contact reads everything at once (" .. #R.S.vbs .. " bindings)", #R.S.vbs == 6)
    local worst, frames, real = 0, 0, R.deviceMatches
    for _, a in ipairs(ib.actions) do if a.name:sub(1, 4) == "FILL" then a.bindings = { Binding.new(STICK, { "BUTTON_9" }) } end end
    table.insert(A["SWITCH_VEHICLE"].bindings, Binding.new(WHEEL, { "BUTTON_9" }))   -- the player binds one more button
    R.S.nextRebuild = 0
    local n
    R.deviceMatches = function(...) n = n + 1; return real(...) end
    for i = 1, 60 do
        n = 0; frame(ib, "")
        if #R.S.vbs == 6 then frames = frames + 1; if n > worst then worst = n end else break end
    end
    R.deviceMatches = real
    ok("scan: a new binding is still found (" .. frames .. " frames later)", #R.S.vbs == 7 and frames >= 10 and frames <= 30)
    ok("scan: only a few actions per frame (at most " .. worst .. " bindings compared)", worst <= R.SCAN_PER_FRAME + 6)
end

print(string.format("%d lua tests, %d failures", passes + fails, fails))
return fails
