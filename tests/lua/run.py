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
sys.exit(int(fails or 0))
