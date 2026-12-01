"""FS25 RealFFB - offline analysis of a RealFFB_trace.csv (the app's ~60 Hz trace; create the file trace.on in the
app's data folder to record one). Replays the wheel position through the same rules as the app's CenteringMonitor
and prints returns, stop-and-go, residual, overshoot and the requested centering force by speed band.
Forces are what the app REQUESTED, not torque measured at the motor.
Usage: python3 tools/sim/analyze_trace.py RealFFB_trace.csv
"""
import csv, sys, statistics

def load(path):
    rows = []
    with open(path, newline="", encoding="utf-8", errors="replace") as f:
        r = csv.reader(f, delimiter=";")
        head = None
        for row in r:
            if row and row[0] == "ms": head = row; continue
            if head is None or len(row) < len(head) - 5: continue
            d = dict(zip(head, row))
            try:
                rows.append({k: float(d[k]) for k in ("ms", "kmh", "wheelPos", "springSat") if k in d}
                            | {"springNm": float(d.get("springNm", "nan") or "nan"), "auxNm": float(d.get("auxNm", "0") or 0)})
            except ValueError:
                pass
    return rows

def analyse(rows):
    out = dict(returns=[], stops=0, unfinished=[], overshoot=0.0)
    inret = arrived = False; vel = 0.0; last = None; lastmove = 0; still_t = 0; was_still = False
    start = arrive = sgn = cross = 0; prev = 0; over = 0
    for r in rows:
        t = r["ms"] / 1000.0; deg = r["wheelPos"] * 540.0
        centering = (r.get("springNm") or 0) > 0.05 if r.get("springNm") == r.get("springNm") else r["springSat"] > 0
        if last is not None and deg != last[1]:
            dt = max(0.001, t - last[0]); vel += ((deg - last[1]) / dt - vel) * min(1.0, dt / 0.03); last = (t, deg); lastmove = t
        elif last is None:
            last = (t, deg); lastmove = t; continue
        elif t - lastmove > 0.06: vel = 0.0
        toward = -vel * (1 if deg > 0 else -1 if deg < 0 else 0)
        if not inret:
            if centering and abs(deg) > 15 and toward > 10: inret, arrived, start, sgn, still_t, was_still = True, False, t, deg, 0, False
            continue
        if not arrived:
            if toward < -20: inret = False; continue
            still = abs(vel) < 2
            still_t = still_t + 1 / 60 if still else 0
            if still and abs(deg) > 3 and not was_still and still_t >= 0.06: was_still = True
            if was_still and toward > 10: out["stops"] += 1; was_still = False
            if abs(deg) <= 3: arrived, arrive, over, cross, prev = True, t, 0, 0, deg; out["returns"].append(t - start)
            elif was_still and t - start > 1 and still_t > 1: out["unfinished"].append(abs(deg)); inret = False
            continue
        if (deg > 0) != (sgn > 0) and deg != 0: over = max(over, abs(deg))
        if t - arrive > 2: out["overshoot"] = max(out["overshoot"], over); inret = False
    return out

if __name__ == "__main__":
    rows = load(sys.argv[1])
    a = analyse(rows)
    print("samples", len(rows))
    print("returns", len(a["returns"]), "median %.2f s" % statistics.median(a["returns"]) if a["returns"] else "")
    print("stop-and-go", a["stops"], "| unfinished", len(a["unfinished"]), "avg residual %.1f deg" % (sum(a["unfinished"]) / len(a["unfinished"])) if a["unfinished"] else "", "| overshoot max %.1f deg" % a["overshoot"])
    bands = {}
    for r in rows:
        if r.get("springNm") == r.get("springNm"):
            b = int(r["kmh"] // 10) * 10; bands.setdefault(b, []).append(r["springNm"])
    for b in sorted(bands): print("  %3d-%3d km/h: requested centering %.2f Nm (median)" % (b, b + 10, statistics.median(bands[b])))
