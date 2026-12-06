"""FS25 RealFFB 0.19 - condition effects (current default) vs computed torque (constant force), simulated.
Only the CSL DD model comes from real measurements (tools/sim/fit_bench.py, 6 bench measurements, 1 Dec 2026).
The other bases are LABELLED ESTIMATES (no hardware data): they show trends, not predictions.
Units: deg, s, Nm. Run: python tools/sim/torque_vs_conditions.py  (writes docs/assets/data/torque-vs-conditions.json)
"""
import json, math, os, random

PEAK_CSL = 8.0
BASES = {   # J (Nm per deg/s^2), Coulomb c (Nm), viscous b (Nm per deg/s), DI damper Nm/(deg/s) per 10000, peak Nm, source
    "Fanatec CSL DD 8 Nm (MEASURED fit)": dict(J=0.002, c=0.14, b=0.005, d=0.02, peak=8.0, measured=True),
    "DD, low built-in damping (estimate)": dict(J=0.002, c=0.08, b=0.001, d=0.02, peak=8.0, measured=False),
    "Belt/hybrid 2.2 Nm, e.g. T128 class (estimate)": dict(J=0.004, c=0.25, b=0.004, d=0.02, peak=2.2, measured=False),
    "Gear 2.3 Nm, G29 class (estimate)": dict(J=0.003, c=0.30, b=0.006, d=0.02, peak=2.3, measured=False),
}

def clamp(v, lo, hi): return lo if v < lo else hi if v > hi else v


def run(base, ctrl, x0, T=6.0, hands=None, seed=1):
    """1 kHz plant. ctrl(t, x_meas, v_est) -> callable(x, v) evaluated by the 'base' every ms (condition effects)
    or a constant torque (computed torque). hands(t, x, v) -> extra driver torque."""
    rnd = random.Random(seed)
    x, v, t, dt = x0, 0.0, 0.0, 1e-3
    J, c, b = base["J"], base["c"], base["b"]
    out = []
    cmd = lambda X, V: 0.0
    nxt = 0.0
    for _ in range(int(T / dt)):
        if t >= nxt:
            cmd, period = ctrl(t, x, v, rnd)
            nxt = t + period
        tq = cmd(x, v) + (hands(t, x, v) if hands else 0.0)
        if v == 0 and abs(tq) <= c * 1.15: a = 0.0
        else: a = (tq - math.copysign(c, v if v != 0 else tq) - b * v) / J
        nv = v + a * dt
        if v != 0 and nv * v < 0: nv = 0.0
        v = nv; x += v * dt; t += dt
        out.append((t, x, v, cmd(x, v)))
    return out


# ---- controllers --------------------------------------------------------------------------------------------
def conditions_0171(base, req_nm=1.0, app_hz=60.0):
    """DiConditionAdapter 0.17.1 (default): native spring coef 10000, offset recomputed at 60 Hz so that the force
    is sat*tanh(|x|/150 units); damper CenterDampCoef 3000 fading to 0 at 30 deg; both evaluated by the base."""
    peak, d = base["peak"], base["d"]
    sat = min(req_nm, peak)
    def ctrl(t, x, v, rnd):
        ax = abs(x) / 540 * 10000
        want = sat * math.tanh(ax / 150.0)
        off = 0.0 if ax < 1 else x - math.copysign(want / peak * 540, x)   # offset in deg: coef 10000 = peak / 540 deg
        dcoef = 3000 * (1 - ax / 556.0) if ax < 556 else 0
        def f(X, V):
            spring = clamp((off - X) / 540 * peak, -sat, sat)
            return spring - clamp(d * dcoef / 10000 * V, -sat, sat)
        return f, (1 / app_hz) * (1 + 0.15 * (rnd.random() - 0.5))
    return ctrl


def computed_torque(base, req_nm=1.0, W_deg=20.0, B=0.004, upd_hz=500.0, lat_ms=4.0, sample_hz=500.0):
    """Constant force computed by the app: T = -A tanh(theta/W) - clamp(B*omega) (brief section 4).
    upd_hz: constant-force updates per second; sample_hz: NEW wheel positions per second; lat_ms: driver delay."""
    A = min(req_nm, base["peak"])
    state = {"xs": None, "ts": 0.0, "vel": 0.0, "q": []}
    def ctrl(t, x, v, rnd):
        if state["xs"] is None or t - state["ts"] >= 1 / sample_hz:
            if state["xs"] is not None:
                span = t - state["ts"]; vn = (x - state["xs"]) / span
                state["vel"] += (vn - state["vel"]) * min(1, span / 0.006)
            state["xs"], state["ts"] = x, t
        th, om = state["xs"], state["vel"]
        tq = -A * math.tanh(th / W_deg) - clamp(B * om, -A, A)
        state["q"].append((t + lat_ms / 1000.0, tq))
        while state["q"] and state["q"][0][0] <= t: state["cur"] = state["q"].pop(0)[1]
        val = state.get("cur", 0.0)
        return (lambda X, V, val=val: val), 1 / upd_hz
    return ctrl


# ---- metrics --------------------------------------------------------------------------------------------------
def metrics(out, x0):
    s0 = 1 if x0 > 0 else -1
    t5 = next((t for t, x, v, q in out if abs(x) < 5), None)
    over = max([-s0 * x for t, x, v, q in out] + [0.0])
    crossings = sum(1 for i in range(1, len(out)) if (out[i][1] > 2) != (out[i - 1][1] > 2) and abs(out[i][1]) > 2)
    # stop-and-go: wheel stops (|v|<2 deg/s for 60 ms) > 3 deg away, then moves on toward the centre
    stops, still, was = 0, 0.0, False
    for t, x, v, q in out:
        if abs(x) > 3 and abs(v) < 2: still += 1e-3
        else:
            if still > 0.06 and abs(v) > 10 and math.copysign(1, -v) == math.copysign(1, x): stops += 1
            still = 0.0
    energy = sum(max(0.0, q * v * math.pi / 180) * 1e-3 for t, x, v, q in out)   # J put INTO the motion by the motor
    return dict(t5=None if t5 is None else round(t5, 2), end=round(abs(out[-1][1]), 1), overshoot=round(over, 1),
                crossings=crossings, stop_and_go=stops, energy_J=round(energy, 3))


def small_correction_force(base, ctrl_factory):
    """Driver holds +-3 deg sine at 0.5 Hz: mean |torque felt| (requested force at the wheel)."""
    ctrl = ctrl_factory()
    out = run(base, ctrl, 0.0, T=4.0, hands=lambda t, x, v: 3.0 * (3 * math.sin(2 * math.pi * 0.5 * t) - x) * base["peak"] / 20)
    return round(sum(abs(q) for t, x, v, q in out[1000:]) / len(out[1000:]), 3)


def main():
    res = {}
    for name, base in BASES.items():
        r = {}
        cands = {
            "conditions 0.17.1 (60 Hz app, base evaluates)": lambda: conditions_0171(base),
            "torque 500 Hz, 4 ms, W=20deg, B=0.004": lambda: computed_torque(base),
            "torque 250 Hz real input, 8 ms": lambda: computed_torque(base, upd_hz=500, sample_hz=250, lat_ms=8),
            "torque 125 Hz real input, 12 ms": lambda: computed_torque(base, upd_hz=500, sample_hz=125, lat_ms=12),
            "torque 60 Hz (app rate)": lambda: computed_torque(base, upd_hz=60, sample_hz=60, lat_ms=16),
            "torque, no damping B=0": lambda: computed_torque(base, B=0.0),
        }
        for cname, fac in cands.items():
            m = {}
            for x0 in (296, 90, 30):
                m["from_%d" % x0] = metrics(run(base, fac(), x0), x0)
            m["small_correction_mean_Nm"] = small_correction_force(base, fac)
            r[cname] = m
        res[name] = r
    here = os.path.dirname(os.path.abspath(__file__))
    outp = os.path.join(here, "..", "..", "docs", "assets", "data", "torque-vs-conditions.json")
    with open(outp, "w", encoding="utf-8") as f: json.dump(res, f, indent=1)
    for name, r in res.items():
        print("==", name)
        for cname, m in r.items():
            a, b, c = m["from_296"], m["from_90"], m["from_30"]
            print("  %-46s 296: t5 %-5s end %4.1f os %5.1f x%d sg%d | 90: t5 %-5s end %4.1f os %4.1f sg%d | 30: end %4.1f | corr %.3f Nm | E %.3f J"
                  % (cname, a["t5"], a["end"], a["overshoot"], a["crossings"], a["stop_and_go"], b["t5"], b["end"], b["overshoot"], b["stop_and_go"], c["end"], m["small_correction_mean_Nm"], a["energy_J"]))


if __name__ == "__main__":
    main()
