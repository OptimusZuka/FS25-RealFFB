# FS25 RealFFB - runs the Lua tests of the mod with an embedded Lua (pip install lupa). Exit code = failures.
import os, sys
try:
    import lupa.lua51 as L
except ImportError:
    import lupa as L
here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(os.path.dirname(here))
lua = L.LuaRuntime(unpack_returned_tuples=True)
print("Lua:", lua.eval("_VERSION"))
def run(path):
    with open(path, encoding="utf-8") as f:
        return lua.execute(f.read())
lua.globals().FIXTURES = os.path.join(here, "fixtures")
run(os.path.join(root, "mod", "FS25_RealFFBTelemetry", "RealFFBInputRouter.lua"))
fails = run(os.path.join(here, "router_test.lua"))
# 0.18: the telemetry script must at least compile (it needs the game to run)
with open(os.path.join(root, "mod", "FS25_RealFFBTelemetry", "RealFFBTelemetry.lua"), encoding="utf-8") as f:
    src = f.read()
lua.globals().SRC = src
err = lua.eval('(function() local f, e = (loadstring or load)(SRC) if f then return "" end return tostring(e) end)()')
if err:
    print("FAIL RealFFBTelemetry.lua does not compile:", err); fails = int(fails or 0) + 1
else:
    print("ok   RealFFBTelemetry.lua compiles")
    # 0.19.1: run the telemetry script with the game stubbed just enough to load it, then test the vehicle look
    lua.execute("addModEventListener = function() end")
    run(os.path.join(root, "mod", "FS25_RealFFBTelemetry", "RealFFBTelemetry.lua"))
    fails = int(fails or 0) + int(run(os.path.join(here, "look_test.lua")) or 0)
sys.exit(int(fails or 0))
