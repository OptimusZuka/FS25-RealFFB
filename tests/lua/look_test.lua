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

print(string.format("%d lua tests (vehicle look), %d failures", passes + fails, fails))
return fails
