"""Prints C# literals for FfbTests.AdvancedFfbTest: TerrainNoise and the Advanced step, from the simulator's own
functions (tools/sim/advanced_ffb_sim.py). Run: python tools/sim/make_parity.py"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import advanced_ffb_sim as A

def r(x): return repr(float(x))

out = []
cases = [(0.0, 5.0, 1234567, 20, 35, 1.0), (3.71, 8.3, 7654321, 20, 35, 1.0), (125.234, 2.2, 99, 20, 35, 4.0),
         (987.65, 11.0, 2147483000, 20, 35, 0.5), (0.061, 0.9, 1234574, 20, 35, 0.25), (55.5, 14.0, 42, 20, 35, 2.0)]
out.append("            double[,] slopeCases = {")
for (s, v, seed, lo, hi, ml) in cases:
    val = A.slope(np.array([s]), np.array([v]), np.array([seed], dtype=np.int64), lo, hi, ml)[0]
    out.append(f"                {{ {r(s)}, {r(v)}, {seed}, {lo}, {hi}, {r(ml)}, {r(val)} }},")
out.append("            };")
hc = [(0, 1), (-3, 5), (123456, 2147483647), (77, 3000000000)]
out.append("            double[,] hashCases = {")
for i, sd in hc:
    out.append(f"                {{ {i}, {sd}, {r(A.hash01(np.array([i]), sd)[0])} }},")
out.append("            };")
# step sequence
P = dict(A.ADV_DEFAULT, gain=0.3, cap=0.2, hp=3.0, max_lam=1.0, enh=True)
st = A.adv_state(1)
dist = 0.0; dt = 0.005
rows = []
for k in range(1500):
    v = 0.5 + 10.0 * k / 1500.0
    dist += v * dt
    sL = A.slope(np.array([dist]), np.array([v]), np.array([1234567]), 20, 35, 1.0)
    sR = A.slope(np.array([dist]), np.array([v]), np.array([7654321]), 20, 35, 1.0)
    sS = A.slope(np.array([dist]), np.array([v]), np.array([1234574]), 20, 35, 0.25)
    rough = 0.6 if (k // 300) % 2 == 0 else 0.08
    terr, amp, fq = A.adv_step(st, P, np.array([v]), dt, sL, sR, np.array([rough]), np.array([rough]),
                               np.array([0.6]), np.array([10.0]), np.array([3.0]), np.array([False]), sS)
    if k in (0, 1, 2, 10, 299, 300, 301, 777, 1200, 1499):
        rows.append((k, terr[0], amp[0], fq[0]))
out.append("            double[,] stepCases = {   // step, terrain Nm, amp, freq")
for k, t_, a_, f_ in rows:
    out.append(f"                {{ {k}, {r(t_)}, {r(a_)}, {r(f_)} }},")
out.append("            };")
print("\n".join(out))


# ---------------------------------------------------------------- round 7 (python tools/sim/make_parity.py r7)
def r7_vectors():
    import r7_sim as R7
    P = dict(R7.R7_DEFAULT, bg=0.75, ks=0.5, kd=0.4, duck=0.5, hp_c=6.0)
    A = R7.r7_state(1)
    rows = []
    for k in range(1200):
        t = k * 0.005
        fl = 20 + 5 * math.sin(t * 37) + 3 * math.sin(t * 91) + (8 if 400 <= k < 404 else 0)
        fr = 21 + 4 * math.sin(t * 29 + 1) + 2 * math.sin(t * 120)
        if 700 <= k < 720: fl = float("nan")
        v = 6.0 if k < 1000 else 0.1
        s_, d_, bg_, ov_ = R7.r7_step(A, P, 0.005, np.array([fl]), np.array([fr]), np.array([v]), np.array([False]),
                                     np.array([0.6]), np.array([10.0]))
        if k in (0, 1, 50, 399, 401, 405, 600, 710, 760, 999, 1100):
            rows.append((k, s_[0], d_[0], bg_[0], ov_[0]))
    print("            double[,] r7Cases = {   // step, structural, directional, bg, over")
    for k, a, b, c, d in rows:
        print(f"                {{ {k}, {r(a)}, {r(b)}, {r(c)}, {r(d)} }},")
    print("            };")


if len(sys.argv) > 1 and sys.argv[1] == "r7":
    r7_vectors()
