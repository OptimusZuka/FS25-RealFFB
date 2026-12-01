"""FS25 RealFFB - centering simulator + optimiser (0.18 candidate vs 0.17.1).

Everything here is a MODEL. Measured inputs (CSL DD, WheelProbe 29 Nov 2026, hands off, factory settings):
  constant 0.4 Nm -> 53 deg/s, constant 0.8 Nm -> 131 deg/s   => natural damping b = 0.4/78 = 0.00513 Nm/(deg/s),
                                                                Coulomb c = 0.4 - 53 b = 0.128 Nm
  spring 0.6 Nm (saturated) -> 94 deg/s                         => 0.128 + 94 b = 0.61 Nm (consistent)
  spring 0.6 + damper coef 3500 -> 35 deg/s                     => DI damper at 10000 = 0.0237 Nm/(deg/s) on this base
Not measured (estimates, ranges): inertia, static friction (0.15), other bases (belt/DD variants), driver hands.
Axis: -10000..10000 = full lock; 540 deg per side (1080 deg wheel) as everywhere in the app.
DirectInput condition: force_mag = coef/10000 * (x - offset), clipped to sat (mag 10000 = peak torque).
=> a native spring can never be steeper than peak/540 deg (8 Nm: 0.0148 Nm/deg). This is a hard hardware limit.

Run:  python3 tools/sim/centering2.py            (report + optimisation, ~1-2 min)
"""
import math, random, itertools, sys

DEG = 540.0                     # deg per axis unit side
U_PER_DEG = 10000.0 / DEG

class Base:
    def __init__(s, name, peak, b_nat, coul, stat, J, dmp_per10k, filt_ms=1.0):
        s.name, s.peak, s.b, s.c, s.st, s.J, s.dk, s.filt = name, peak, b_nat, coul, stat, J, dmp_per10k, filt_ms
BASES = [
    Base("CSL DD measured", 8.0, 0.00513, 0.128, 0.15, 0.030, 0.0237),
    Base("DD low friction (est)", 8.0, 0.0030, 0.06, 0.08, 0.025, 0.0237),
    Base("DD high friction (est)", 8.0, 0.0070, 0.20, 0.24, 0.040, 0.0237),
    Base("belt 3 Nm (est)", 3.0, 0.0060, 0.20, 0.25, 0.020, 0.009),
    Base("DD 12 Nm heavy rim (est)", 12.0, 0.0050, 0.13, 0.16, 0.060, 0.0350),
]

def mag(nm, peak): return max(0.0, min(10000.0, nm / peak * 10000.0))

# ---------------------------------------------------------------- controllers (what the APP sends, at app rate)
class V171:
    """0.17.1: stiff spring (coef 10000) whose offset is re-placed each cycle so that force = sat*tanh(|x|/150)."""
    name = "0.17.1 moving offset"
    def __init__(s, tmain, base, **k): s.t, s.base = tmain, base
    def update(s, x):
        sat = mag(s.t, s.base.peak); ax = abs(x)
        want = sat * math.tanh(ax / 150.0)
        off = 0 if ax < 1 else x - math.copysign(want, x)          # coef 10000: 1 mag per unit
        damp = 3000 * (1 - ax / 556.0) if ax < 556 else 0
        return [(10000, sat, off)], (damp, sat), 0.0

class V18:
    """0.18 candidate: two NATIVE fixed-centre springs + constant native damper. Nothing follows the wheel."""
    def __init__(s, tmain, base, main_deg=60.0, aux_nm=0.15, aux_coef=10000, damp=2000, **k):
        s.t, s.base = tmain, base
        sat = mag(tmain, base.peak)
        s.main = (min(10000.0, sat * 10000.0 / (main_deg * U_PER_DEG)), sat, 0)
        s.aux = (aux_coef, mag(aux_nm, base.peak), 0) if aux_nm > 0 else None
        s.damp = damp
        s.name = "0.18 main%.0f aux%.2f c%d d%d" % (main_deg, aux_nm, aux_coef, damp)
    def update(s, x):
        sp = [s.main] + ([s.aux] if s.aux else [])
        return sp, (s.damp, mag(max(0.3, s.t), s.base.peak)), 0.0

class V18C(V18):
    """0.18 candidate, variant C: native main spring + native damper; the static-friction helper is a SMALL constant
    force computed from the absolute wheel position (fixed centre, tanh, capped at aux_nm) instead of a second spring:
    a native spring cannot be steep enough near the centre (DirectInput slope limit). Needs the measured force sign."""
    def __init__(s, tmain, base, main_deg=60.0, aux_nm=0.2, aux_deg=3.0, damp=2000, **k):
        V18.__init__(s, tmain, base, main_deg=main_deg, aux_nm=0.0, damp=damp)
        s.an, s.ad = aux_nm, aux_deg
        s.name = "0.18C main%.0f aux%.2fNm@%.1fdeg d%d" % (main_deg, aux_nm, aux_deg, damp)
    def update(s, x):
        sp, dm, _ = V18.update(s, x)
        deg = x / U_PER_DEG
        return sp, dm, s.an * math.tanh(deg / s.ad)

# ---------------------------------------------------------------- physics of the base (1 kHz) + app loop
def simulate(ctrl, base, x0_deg=90.0, T=5.0, app_hz=60.0, lat_ms=12.0, jitter_ms=4.0, driver=None, seed=1):
    rnd = random.Random(seed)
    dt = 0.001
    th = x0_deg; w = 0.0                       # deg, deg/s
    springs, damper, const = ctrl.update(th * U_PER_DEG)
    pend = []                                   # (apply_time, params)
    next_app = 0.0
    t = 0.0
    log = []
    stuck = False
    while t < T:
        if t >= next_app:                       # app reads position (maybe repeated value) and computes
            xr = th * U_PER_DEG
            pend.append((t + (lat_ms + rnd.uniform(-jitter_ms, jitter_ms)) / 1000.0, ctrl.update(xr)))
            next_app = t + 1.0 / app_hz * rnd.uniform(0.85, 1.15)
        while pend and pend[0][0] <= t:
            springs, damper, const = pend.pop(0)[1]
        x = th * U_PER_DEG
        fm = 0.0
        for coef, sat, off in springs:
            f = coef / 10000.0 * (x - off)
            fm -= max(-sat, min(sat, f))
        dc, ds = damper
        tq = fm / 10000.0 * base.peak
        tq -= max(-ds / 10000.0 * base.peak, min(ds / 10000.0 * base.peak, dc / 10000.0 * base.dk * w))
        tq -= base.b * w + const
        if driver: tq += driver(t, th, w)
        # friction: static / Coulomb
        if abs(w) < 0.5:
            if abs(tq) <= base.st: w = 0.0; tq = 0.0; stuck = True
            else: tq -= math.copysign(base.c, tq); stuck = False
        else:
            tq -= math.copysign(base.c, w)
        acc = tq / base.J * 57.2958
        w += acc * dt; th += w * dt; t += dt
        log.append((t, th, w, tq))
    return log

def metrics_return(log, x0):
    ths = [p[1] for p in log]; ws = [p[2] for p in log]
    end = ths[-1]
    t_in = next((p[0] for p in log if abs(p[1]) <= 3.0), None)
    over = max(0.0, -min(ths)) if x0 > 0 else 0.0
    # stop-and-go: wheel stops (|w|<2) while still > 3 deg away, then moves again toward centre
    sg = 0; was = False
    for th, w in zip(ths, ws):
        moving = abs(w) > 8
        if was and not moving and abs(th) > 3: sg += 1
        was = moving if abs(th) > 3 else False
    # oscillation: zero crossings of angle after first arrival
    zc = sum(1 for a, b in zip(ths, ths[1:]) if a * b < 0)
    return dict(t3=t_in if t_in is not None else 99.0, end=abs(end), over=over, sg=sg, zc=zc)

def static_curve(ctrl, base):
    out = {}
    for d in (1, 2, 5, 10, 30, 60, 90):
        x = d * U_PER_DEG
        sp, _, cst = ctrl.update(x)
        fm = sum(max(-s, min(s, c / 10000.0 * (x - o))) for c, s, o in sp)
        out[d] = fm / 10000.0 * base.peak + cst
    return out

def hands_on(ctrl, base):
    """Driver holds the wheel near centre with small corrections (+-3 deg, 0.4 Hz + noise). Measures the force the
    driver feels while correcting: roughness (force change between consecutive ms) and the near-centre slope ratio."""
    rnd = random.Random(7)
    def drv(t, th, w):
        tgt = 3.0 * math.sin(2 * math.pi * 0.4 * t) + 0.5 * math.sin(2 * math.pi * 1.7 * t)
        return 0.08 * (tgt - th) - 0.004 * w            # hand stiffness 0.08 Nm/deg (estimate)
    log = simulate(ctrl, base, x0_deg=0.0, T=6.0, driver=drv)
    # force from the wheel = total torque minus the driver's: recompute roughly via angle-jerk of the spring force
    jumps = []
    prev = None
    for t, th, w, tq in log[500:]:
        sp, _, _ = ctrl.update(th * U_PER_DEG)
        f = sum(max(-s, min(s, c / 10000.0 * (th * U_PER_DEG - o))) for c, s, o in sp) / 10000.0 * base.peak
        if prev is not None: jumps.append(abs(f - prev))
        prev = f
    rough = sorted(jumps)[int(len(jumps) * 0.99)] if jumps else 0
    c = static_curve(ctrl, base)
    notch = (c[2] / 2.0) / max(1e-6, (c[30] - c[5]) / 25.0)      # near-centre slope vs mid slope
    return dict(rough=rough, notch=notch)

# the app samples x at 60 Hz: for the 0.17.1 controller the spring around the CURRENT offset has slope 1 mag/unit,
# so between two updates the force the hand feels changes with the full coef - recompute that effect explicitly
def felt_step(ctrl, base, deg_step=0.5):
    """Force change felt when the hand moves the wheel by deg_step between two app updates (around 3 deg)."""
    x = 3.0 * U_PER_DEG
    sp, _, _ = ctrl.update(x)
    f0 = sum(max(-s, min(s, c / 10000.0 * (x - o))) for c, s, o in sp)
    x2 = x + deg_step * U_PER_DEG
    f1 = sum(max(-s, min(s, c / 10000.0 * (x2 - o))) for c, s, o in sp)   # same parameters (no update yet)
    return abs(f1 - f0) / 10000.0 * base.peak

def score(cands, tmains=(0.3, 0.6, 1.0)):
    rows = []
    for C in cands:
        tot = 0.0; detail = []
        for base in BASES:
            for tm in tmains:
                ctrl = C(tm, base)
                m = metrics_return(simulate(ctrl, base, 90.0, T=5.0), 90.0)
                m2 = metrics_return(simulate(ctrl, base, 20.0, T=4.0), 20.0)
                h = hands_on(ctrl, base)
                st = felt_step(ctrl, base)
                c = static_curve(ctrl, base)
                frac10 = c[10] / max(1e-6, c[90])
                auxpk = ctrl.an if hasattr(ctrl, "an") else 0.0
                detent = 3.0 * max(0.0, auxpk - 1.2 * base.st)                    # helper bigger than the friction = a felt notch
                n1 = 2.0 * max(0.0, c[2] / max(1e-6, c[30]) - 0.25)              # 2 deg already >25 % of the 30 deg force
                # priorities from the brief: natural/progressive feel first, then stability, then return quality
                s = (8.0 * max(0.0, frac10 - 0.35) + 2.0 * max(0.0, h["notch"] - 1.5) + detent + n1   # progressivity
                     + 3.0 * (m["sg"] + m2["sg"]) + 1.5 * max(0, m["zc"] - 1) + 0.5 * (m["over"] + m2["over"])   # stability
                     + 0.5 * max(0.0, m["end"] - 2.0) + 0.5 * max(0.0, m2["end"] - 2.0)          # residual error
                     + 0.4 * max(0.0, min(m["t3"], 6) - 2.5) + 0.4 * max(0.0, min(m2["t3"], 5) - 1.5)  # return time
                     + 6.0 * st)
                tot += s
                detail.append((base.name, tm, m, m2, h, st))
        rows.append((tot / (len(BASES) * len(tmains)), C, detail))
    rows.sort(key=lambda r: r[0])
    return rows

if __name__ == "__main__":
    grid = []
    for md, an, ac, dp in itertools.product((45.0, 60.0, 90.0), (0.0, 0.10, 0.15, 0.20, 0.25), (5000, 10000), (1000, 2000, 3000, 4500)):
        if an == 0 and ac != 10000: continue
        grid.append(lambda tm, b, md=md, an=an, ac=ac, dp=dp: V18(tm, b, main_deg=md, aux_nm=an, aux_coef=ac, damp=dp))
    for md, an, ad, dp in itertools.product((45.0, 60.0, 90.0), (0.12, 0.16, 0.20, 0.25), (2.0, 3.0, 5.0), (1000, 2000, 3000)):
        grid.append(lambda tm, b, md=md, an=an, ad=ad, dp=dp: V18C(tm, b, main_deg=md, aux_nm=an, aux_deg=ad, damp=dp))
    rows = score([lambda tm, b: V171(tm, b)] + grid)
    ref = [r for r in rows if "0.17.1" in r[1](0.5, BASES[0]).name][0]
    print("candidates:", len(rows))
    print("0.17.1 score %.2f" % ref[0])
    for sc, C, det in rows[:8]:
        print("%.2f  %s" % (sc, C(0.5, BASES[0]).name))
    best = rows[0]
    print("\nBEST:", best[1](0.5, BASES[0]).name)
    for (bn, tm, m, m2, h, st) in best[2]:
        print("  %-26s T=%.1f | 90deg: in3 %.2fs end %.1f over %.1f sg %d zc %d | 20deg: in3 %.2fs end %.1f | notch %.2f step %.3f Nm"
              % (bn, tm, m["t3"], m["end"], m["over"], m["sg"], m["zc"], m2["t3"], m2["end"], h["notch"], st))
    print("\n0.17.1 for comparison:")
    for (bn, tm, m, m2, h, st) in ref[2]:
        print("  %-26s T=%.1f | 90deg: in3 %.2fs end %.1f over %.1f sg %d zc %d | 20deg: in3 %.2fs end %.1f | notch %.2f step %.3f Nm"
              % (bn, tm, m["t3"], m["end"], m["over"], m["sg"], m["zc"], m2["t3"], m2["end"], h["notch"], st))
    print("\nforce curve (CSL DD, T=1.0 Nm):")
    for C, lab in ((lambda tm, b: V171(tm, b), "0.17.1"), (best[1], "best")):
        c = static_curve(C(1.0, BASES[0]), BASES[0])
        print("  %-7s " % lab + "  ".join("%d deg %.2f" % (d, v) for d, v in c.items()))
