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
