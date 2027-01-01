-- FS25 RealFFB 0.19.1 - vehicle look (brand, shop colour, size) sent to the app. Game objects are stubbed: the
-- names follow FS22 and FS25 mods; every access in the mod is guarded, so missing pieces must give less, not errors.
local passes, fails = 0, 0
local function ok(name, cond)
    if cond then passes = passes + 1; print("ok   " .. name) else fails = fails + 1; print("FAIL " .. name) end
end
local look = RealFFBTelemetry.lookInfo

local item = { brandIndex = 3, configurations = { baseColor = { [1] = { color = { 0.0284, 0.2101, 0.0061 } }, [2] = { color = "JD_GREEN" } } } }
g_storeManager = { getItemByXMLFilename = function(self, f) if f == "jd.xml" then return item end return nil end }
g_brandManager = { getBrandByIndex = function(self, i) if i == 3 then return { name = "JOHNDEERE" } end return nil end }
g_brandColorManager = { getBrandColorByName = function(self, n) if n == "JD_GREEN" then return { r = 0.03, g = 0.2, b = 0.01 } end return nil end }
ConfigurationUtil = nil

local v = { configFileName = "jd.xml", configurations = { baseColor = 1 }, size = { width = 2.6, length = 5.4 } }
local s = look(v)
ok("look: brand from the shop item", string.find(s, "brand=JOHNDEERE", 1, true) ~= nil)
ok("look: shop colour from the store item (linear, as the game stores it)", string.find(s, "col=0.0284,0.2101,0.0061,item", 1, true) ~= nil)
ok("look: vehicle size", string.find(s, "vsize=2.6000,5.4000", 1, true) ~= nil)

v.configurations.baseColor = 2
s = look(v)
ok("look: colour given by name is resolved through the brand colours", string.find(s, "col=0.0300,0.2000,0.0100,item", 1, true) ~= nil)

ConfigurationUtil = { getColorByConfigId = function(veh, name, id) return 0.5, 0.25, 0.125 end }
s = look(v)
ok("look: the game's own colour lookup is preferred when it exists", string.find(s, "col=0.5000,0.2500,0.1250,cfg", 1, true) ~= nil)
ConfigurationUtil = { getColorByConfigId = function() error("changed in FS25") end }
s = look(v)
ok("look: a failing game function falls back to the store item", string.find(s, ",item", 1, true) ~= nil)
ConfigurationUtil = nil

s = look({ configFileName = "mod.xml" })
ok("look: unknown vehicle gives nothing (the app uses its type colour)", s == "")
g_storeManager = nil; g_brandManager = nil; g_brandColorManager = nil
s = look({ configurations = { baseColor = 1 } })
ok("look: no game managers -> no error, nothing sent", s == "")
ok("look: brand names cannot break the line", string.find((function()
    g_storeManager = { getItemByXMLFilename = function() return { brandIndex = 1 } end }
    g_brandManager = { getBrandByIndex = function() return { name = "A|B=C" } end }
    local r = look({ configFileName = "x" }); g_storeManager = nil; g_brandManager = nil; return r end)(), "brand=A B C", 1, true) ~= nil)

-- 0.19.2: name of the vehicle with an AI worker
local name = RealFFBTelemetry.vehicleName
Vehicle = { getFullName = function(self) return self.base end }
local function veh(base, worker) return { base = base, worker = worker,
    getFullName = function(self) return self.worker and (self.base .. " (" .. self.worker .. ")") or self.base end,
    getIsAIActive = function(self) return self.worker ~= nil end } end
local a = veh("Fendt 942 Vario")
ok("name: without a worker it is the game's full name", name(a) == "Fendt 942 Vario")
a.worker = "Anna"
ok("name: the worker's name is not part of the vehicle", name(a) == "Fendt 942 Vario")
a.worker = nil
ok("name: same name after the worker", name(a) == "Fendt 942 Vario")
local b = veh("Case IH Axial (Pack 2)")
ok("name: parentheses of the real name stay, without a worker", name(b) == "Case IH Axial (Pack 2)")
b.worker = "Bob (2)"
ok("name: parentheses of the real name stay, with a worker", name(b) == "Case IH Axial (Pack 2)")
Vehicle = nil
local c = veh("Deutz TTV (Mod)"); name(c); c.worker = "Carl"
ok("name: without the class function, the name seen before the worker is used", name(c) == "Deutz TTV (Mod)")
local d = veh("Valtra Q305"); d.worker = "Dora"
ok("name: never cut blindly when the real name is not known", name(d) == "Valtra Q305 (Dora)")
ok("name: a failing game function gives no error", name({ getFullName = function() error("x") end }) == nil)

-- 0.19.2: the app's file is read at once on entering a vehicle
local due = RealFFBTelemetry.readNow
due(0, false)
ok("input file: read at once when entering a vehicle", due(1, true) == true)

-- tyre forces: wheel speeds
do
    local server = true
    local oldM, oldG, oldS = g_currentMission, getWheelShapeAxleSpeed, getWheelShapeSlip
    g_currentMission = { getIsServer = function() return server end }
    local v = { spec_wheels = { wheels = { { physics = { node = 1, wheelShape = 7, radius = 0.8 } }, { physics = {} } } } }
    getWheelShapeAxleSpeed = nil
    ok("wheel speed: nothing sent when the game has no such function", RealFFBTelemetry.wheelSpin(v) == nil)
    getWheelShapeAxleSpeed = function(n, s) return 5 end
    getWheelShapeSlip = function() error("x") end
    local t = RealFFBTelemetry.wheelSpin(v)
    ok("wheel speed: speed and radius per wheel, errors contained (" .. tostring(t) .. ")", type(t) == "string" and t:match("^5[%.0]*,0%.8[0]*,") ~= nil and select(2, t:gsub(";", "")) == 1)
    server = false
    ok("wheel speed: nothing on a multiplayer client", RealFFBTelemetry.wheelSpin(v) == nil)
    g_currentMission, getWheelShapeAxleSpeed, getWheelShapeSlip = oldM, oldG, oldS
end

print(string.format("%d lua tests (vehicle look), %d failures", passes + fails, fails))
return fails
