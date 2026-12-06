"""FS25 RealFFB - generates the SVG charts and diagrams in docs/assets from the real formulas and data.
Run: python tools/charts/make_visuals.py   (no packages needed)
- centering-curves.svg  : requested centering force vs wheel angle, 0.17.1 (default) vs 0.18 beta (formulas of
                          DiConditionAdapter.cs / FfbEngine.cs / Drivable.lua). Requested force, NOT measured motor torque.
- wheelprobe-returns.svg: bench results of Measure my wheel (docs/assets/data/wheelprobe-csldd-2026-12-01.json)
- road-bumps.svg        : constant-force channel in two real truck drives before/after the 0.18 bump fix
                          (docs/assets/data/road-bumps-trace-2026-12-01.json)
- input-old-vs-new.svg, input-contexts.svg, learn-steps.svg, ffb-sources.svg: diagrams
"""
import json, math, os

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "docs", "assets")
DATA = os.path.join(OUT, "data")

BG, CARD, LINE, TEXT, SOFT, MUTED = "#111214", "#1c1f23", "#2b2f35", "#e8e9eb", "#b7bbc1", "#8b9097"
YEL, BLUE, ORANGE, GREEN, RED, VIOLET = "#ffcc00", "#4ea8ff", "#ff9f43", "#4ade80", "#e5484d", "#b08cff"
FONT = "font-family=\"Segoe UI, Inter, -apple-system, Helvetica, Arial, sans-serif\""


def esc(s):
    return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


class Svg:
    def __init__(self, w, h, title, desc):
        self.w, self.h, self.p = w, h, []
        self.p.append('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d" width="%d" height="%d" role="img" aria-labelledby="t d">' % (w, h, w, h))
        self.p.append('<title id="t">%s</title><desc id="d">%s</desc>' % (esc(title), esc(desc)))
        self.p.append('<rect width="%d" height="%d" rx="14" fill="%s"/>' % (w, h, BG))

    def text(self, x, y, s, size=14, color=TEXT, anchor="start", weight="400", italic=False):
        self.p.append('<text x="%.1f" y="%.1f" %s font-size="%s" fill="%s" text-anchor="%s" font-weight="%s"%s>%s</text>'
                      % (x, y, FONT, size, color, anchor, weight, ' font-style="italic"' if italic else "", esc(s)))

    def rect(self, x, y, w, h, fill=CARD, stroke=None, rx=10, sw=1.5, dash=None):
        self.p.append('<rect x="%.1f" y="%.1f" width="%.1f" height="%.1f" rx="%d" fill="%s"%s%s/>'
                      % (x, y, w, h, rx, fill, (' stroke="%s" stroke-width="%s"' % (stroke, sw)) if stroke else "",
                         (' stroke-dasharray="%s"' % dash) if dash else ""))

    def line(self, x1, y1, x2, y2, color=LINE, w=1.5, dash=None, arrow=False):
        self.p.append('<line x1="%.1f" y1="%.1f" x2="%.1f" y2="%.1f" stroke="%s" stroke-width="%s"%s%s/>'
                      % (x1, y1, x2, y2, color, w, (' stroke-dasharray="%s"' % dash) if dash else "",
                         ' marker-end="url(#a%s)"' % color.strip("#") if arrow else ""))

    def arrowdefs(self, colors):
        d = "<defs>"
        for c in colors:
            d += ('<marker id="a%s" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">'
                  '<path d="M0,0 L10,5 L0,10 z" fill="%s"/></marker>' % (c.strip("#"), c))
        self.p.append(d + "</defs>")

    def path(self, pts, color, w=2.5, dash=None):
        d = "M" + " L".join("%.1f,%.1f" % p for p in pts)
        self.p.append('<path d="%s" fill="none" stroke="%s" stroke-width="%s" stroke-linejoin="round"%s/>'
                      % (d, color, w, (' stroke-dasharray="%s"' % dash) if dash else ""))

    def box(self, x, y, w, h, title, sub=None, accent=YEL, fill=CARD):
        self.rect(x, y, w, h, fill=fill, stroke=accent, rx=10)
        self.text(x + w / 2, y + (h / 2 if not sub else h / 2 - 4), title, 14, TEXT, "middle", "600")
        if sub: self.text(x + w / 2, y + h / 2 + 15, sub, 11.5, SOFT, "middle")

    def save(self, name):
        self.p.append("</svg>")
        with open(os.path.join(OUT, name), "w", encoding="utf-8") as f: f.write("\n".join(self.p))
        print("wrote", name)


# ---------------------------------------------------------------- centering curves (real formulas)
PEAK, MAXNM, REQ = 8.0, 3.0, 1.0   # Fanatec CSL DD 8 Nm, Maximum force 3 Nm, 1 Nm requested by the physics

def f0171(deg):      # DiConditionAdapter 0.17.1: spring coef 10000, offset makes force = sat * tanh(|x| / 150 units)
    return REQ * math.tanh(deg / 540.0 * 10000 / 150.0)

def f018(deg, game=False, kmh=40):   # 0.18 beta: fixed centre, coef = min(10000, sat*12) (slope limit), helper 0.16 tanh(deg/3)
    sat = REQ
    if game:   # FS25's own formula (Drivable.lua), force 1 = Maximum force
        s = deg / 540.0; sf = max(min((kmh - 2) / 15.0, 1), 0); tgt = abs(s) - 0.2 * sf
        sat = max(sat, min(MAXNM, max(abs(tgt) * 0.4, 0.25) * sf * abs(s) * 2 * MAXNM))
    mag = sat / PEAK * 10000
    coef = min(10000.0, mag * 10000.0 / (45.0 * 10000.0 / 540.0))
    spring = min(sat, coef / 10000.0 * deg / 540.0 * PEAK)
    return spring + 0.16 * math.tanh(deg / 3.0)

def chart_centering():
    W, H = 900, 470; s = Svg(W, H, "Requested centering force vs wheel angle: 0.17.1 and 0.18 beta",
        "Mathematical curves of the centering force the app requests from a Fanatec CSL DD 8 Nm for a 1 Nm physics request at 40 km/h. 0.17.1 reaches 84 percent of its maximum at 10 degrees; the 0.18 beta grows progressively and, far from the centre, follows FS25's own force-feedback formula. Not measured motor torque.")
    x0, y0, pw, ph = 80, 70, 760, 300
    xmax, ymax = 540.0, 2.0
    X = lambda d: x0 + d / xmax * pw
    Y = lambda n: y0 + ph - n / ymax * ph
    s.text(x0, 36, "Requested centering force vs wheel angle", 19, TEXT, weight="600")
    s.text(x0, 56, "CSL DD 8 Nm · 1 Nm physics request · 40 km/h · 1080° wheel  —  mathematical curves of the REQUESTED force, not measured motor torque", 11.5, MUTED)
    for n in [0, 0.5, 1.0, 1.5, 2.0]:
        s.line(x0, Y(n), x0 + pw, Y(n), LINE, 1); s.text(x0 - 10, Y(n) + 4, "%.1f Nm" % n, 11, MUTED, "end")
    for d in [0, 45, 90, 180, 270, 360, 450, 540]:
        s.line(X(d), y0, X(d), y0 + ph, LINE, 1); s.text(X(d), y0 + ph + 18, "%d°" % d, 11, MUTED, "middle")
    s.rect(X(0), y0, X(12) - X(0), ph, fill=YEL + "14", rx=0)
    s.text(X(14), y0 + 16, "near the centre", 11, YEL)
    pts = lambda fn: [(X(d), Y(fn(d))) for d in [i * 0.5 for i in range(0, int(xmax * 2) + 1)]]
    s.path(pts(f0171), RED, 2.6)
    s.path(pts(lambda d: f018(d)), BLUE, 2.6)
    s.path(pts(lambda d: f018(d, True)), YEL, 2.6, "7 5")
    ly = y0 + ph + 48
    for i, (c, t, dash) in enumerate([(RED, "0.17.1 (standard, default): 0.84 Nm already at 10° — the \"hard centre\"", None),
                                      (BLUE, "0.18 beta: progressive (0.31 Nm at 10°), fixed centre + small friction helper", None),
                                      (YEL, "0.18 beta + FS25's own formula far from the centre (Drivable.lua)", "7 5")]):
        yy = ly + i * 18 if i < 2 else ly + 36
        s.line(x0, yy - 4, x0 + 30, yy - 4, c, 3, dash); s.text(x0 + 40, yy, t, 12, SOFT)
    s.save("centering-curves.svg")


# ---------------------------------------------------------------- bench: Measure my wheel
def chart_probe():
    d = json.load(open(os.path.join(DATA, "wheelprobe-csldd-2026-12-01.json"), encoding="utf-8"))
    W, H = 900, 330; s = Svg(W, H, "Bench test: time to return within 5 degrees of the centre",
        "Measure my wheel on a Fanatec CSL DD, hands off, no game: released from 296 degrees with a 1 Nm fixed-centre spring. Damper 1000: 2.64 s; damper 3000: 4.33 s; damper 6000: not within 5 degrees after 5 s. Bench test only, not driving.")
    s.text(40, 38, "Bench test: more damping = slower return", 19, TEXT, weight="600")
    s.text(40, 58, "Measure my wheel · Fanatec CSL DD · released from 296° · 1 Nm spring · hands off, no game  —  a bench test, not driving, not proof of perfect centering", 11.5, MUTED)
    x0, bw, maxs = 210, 600, 5.0
    for i, t in enumerate(d["trials"]):
        y = 90 + i * 70
        s.text(x0 - 14, y + 26, "damper %d" % t["damper"], 14, TEXT, "end", "600")
        s.rect(x0, y, bw, 40, fill=CARD, rx=8)
        if t["reached"]:
            w = t["settle_s"] / maxs * bw
            s.rect(x0, y, w, 40, fill=[GREEN, ORANGE][i], rx=8)
            s.text(x0 + 14, y + 26, "%.2f s   (overshoot %d°, stops at %.1f°)" % (t["settle_s"], t["overshoot_deg"], t["end_deg"]), 13, "#111214", weight="600")
        else:
            s.rect(x0, y, bw, 40, fill=RED + "55", stroke=RED, rx=8, dash="6 4")
            s.text(x0 + 14, y + 26, "not within 5° after %.0f s (still %.1f° off)" % (t["trial_s"], t["end_deg"]), 13, TEXT)
    for sec in range(0, 6):
        xx = x0 + sec / maxs * bw; s.line(xx, 300, xx, 306, MUTED, 1); s.text(xx, 322, "%d s" % sec, 11, MUTED, "middle")
    s.save("wheelprobe-returns.svg")


# ---------------------------------------------------------------- road bumps, real traces
def chart_bumps():
    d = json.load(open(os.path.join(DATA, "road-bumps-trace-2026-12-01.json"), encoding="utf-8"))
    W, H = 900, 380; s = Svg(W, H, "Constant-force channel in two real truck drives, before and after the 0.18 bump fix",
        "Real traces from a Fanatec CSL DD in a 15 t truck above 15 km/h. Before: median 0.43 Nm, 90th percentile 0.92 Nm, almost as large as the centering request of about 0.9 to 1 Nm. After: median 0.26 Nm, 90th percentile 0.53 Nm. Two different drives; the channel also contains the small centering helper and collisions.")
    s.text(40, 38, "Road bumps no longer fight the centering", 19, TEXT, weight="600")
    s.text(40, 58, "Real traces · CSL DD · 15 t truck · above 15 km/h · |constant-force channel| (bumps + collisions + 0.16 Nm helper)  —  two different drives, same truck", 11.5, MUTED)
    x0, y0, pw, ph = 80, 90, 760, 200
    bins = 16
    X = lambda i: x0 + i / bins * pw
    mx = max(max(d["before"]["hist"]), max(d["after"]["hist"]))
    for i in range(bins):
        for k, (key, c) in enumerate((("before", RED), ("after", BLUE))):
            v = d[key]["hist"][i]; h = v / mx * ph
            bx = X(i) + 4 + k * (pw / bins / 2 - 4)
            s.rect(bx, y0 + ph - h, pw / bins / 2 - 6, h, fill=c, rx=2)
    for i in range(0, bins + 1, 2):
        s.text(X(i), y0 + ph + 18, "%.1f" % (i / 10.0), 11, MUTED, "middle")
    s.text(x0 + pw, y0 + ph + 34, "force (Nm)", 11, MUTED, "end")
    spring = d["after"]["spring_median"]
    sx = X(spring * 10)
    s.line(sx, y0 - 6, sx, y0 + ph, YEL, 2, "6 4"); s.text(sx + 6, y0 + 6, "centering request ≈ %.1f Nm" % spring, 11.5, YEL)
    b, a = d["before"], d["after"]
    s.line(x0, 330, x0 + 26, 330, RED, 8); s.text(x0 + 36, 334, "before (0.18 candidate): median %.2f Nm · 90%% %.2f Nm · %d s" % (b["median"], b["p90"], b["seconds"]), 12.5, SOFT)
    s.line(x0, 354, x0 + 26, 354, BLUE, 8); s.text(x0 + 36, 358, "after (bumps high-passed, sign fixed, road bumps capped at 0.5 Nm × Bumps): median %.2f Nm · 90%% %.2f Nm · %d s" % (a["median"], a["p90"], a["seconds"]), 12.5, SOFT)
    s.save("road-bumps.svg")


# ---------------------------------------------------------------- diagrams
def diag_input():
    W, H = 900, 400; s = Svg(W, H, "Wheel buttons: old keyboard path vs new native game input",
        "Old: wheel to RealFFB to simulated keyboard keys to Farming Simulator; keys could reach other windows and one button could trigger two actions. New in 0.18: wheel to RealFFB to the Lua mod to Farming Simulator's own action system, using the bindings you already have, per game context. Keyboard keys remain as a fallback.")
    s.arrowdefs([MUTED, YEL])
    s.text(40, 40, "How wheel buttons reach the game", 19, TEXT, weight="600")
    s.text(40, 82, "BEFORE (0.17 and older; now only the fallback)", 13, MUTED, weight="600")
    xs = [40, 245, 450, 680]
    for i, (t, sub) in enumerate([("Wheel", "hidden by HidHide"), ("RealFFB app", "reads the buttons"), ("Keyboard keys", "SendInput"), ("Farming Simulator", "a key per action")]):
        s.box(xs[i], 100, 180 if i < 3 else 180, 62, t, sub, MUTED)
        if i < 3: s.line(xs[i] + 180, 131, xs[i + 1] - 6, 131, MUTED, 2, arrow=True)
    s.text(40, 190, "✕ needs a key for every action   ✕ one button could do two things   ✕ keys could reach another window", 12, SOFT)
    s.text(40, 238, "NOW (0.18)", 13, YEL, weight="600")
    for i, (t, sub) in enumerate([("Wheel", "hidden by HidHide"), ("RealFFB app", "button → FS25 name"), ("RealFFB mod (Lua)", "inside the game"), ("FS25 action system", "your own bindings")]):
        s.box(xs[i], 256, 180, 62, t, sub, YEL)
        if i < 3: s.line(xs[i] + 180, 287, xs[i + 1] - 6, 287, YEL, 2, arrow=True)
    s.text(40, 346, "✓ the bindings you already have   ✓ only actions of the current context   ✓ no extra drivers   ✓ inputBinding.xml untouched", 12, SOFT)
    s.text(40, 370, "If the mod does not answer (main menu, older mod), the app falls back to keys automatically — never both at once.", 12, MUTED)
    s.save("input-old-vs-new.svg")


def diag_contexts():
    W, H = 900, 330; s = Svg(W, H, "One button, two contexts",
        "Example: the same wheel button is bound to Exit vehicle while driving and to Jump while on foot. The old key path pressed one key that could exit and then immediately jump. The new path only runs the action of the current context, and a button still held after the context changes is ignored until it is released.")
    s.arrowdefs([YEL, RED, GREEN])
    s.text(40, 40, "One button, two contexts: exit the vehicle, or jump", 19, TEXT, weight="600")
    s.box(40, 90, 150, 70, "Button 5", "one press", YEL)
    s.text(250, 82, "OLD: a keyboard key", 13, RED, weight="600")
    s.box(250, 92, 280, 30, "Exit vehicle  →  you are on foot", None, RED)
    s.box(250, 130, 280, 30, "key still down → Jump", None, RED)
    s.text(550, 130, "✕ two actions from one press", 12.5, SOFT)
    s.line(190, 125, 244, 107, RED, 2, arrow=True)
    s.text(250, 200, "NOW: FS25's own action system", 13, GREEN, weight="600")
    s.box(250, 210, 280, 30, "Driving context → Exit vehicle", None, GREEN)
    s.box(250, 248, 280, 30, "Held across the change → ignored", None, GREEN)
    s.text(550, 230, "✓ only the action of the current context", 12.5, SOFT)
    s.text(550, 268, "✓ a new press on foot → Jump", 12.5, SOFT)
    s.line(190, 140, 244, 225, GREEN, 2, arrow=True)
    s.text(40, 312, "The game decides what a button does in each situation, exactly as when it reads the wheel itself.", 12, MUTED)
    s.save("input-contexts.svg")


def diag_learn():
    W, H = 900, 270; s = Svg(W, H, "Learn Buttons & Pedals: optional, only when an input does not work",
        "Five steps: a button does not work; open Learn Buttons and Pedals; press it twice; the app learns which FS25 input it is; it works, without changing your FS25 bindings. If every button already works, you never need this.")
    s.arrowdefs([YEL])
    s.text(40, 38, "Learn Buttons & Pedals — only if a button or pedal does not work", 19, TEXT, weight="600")
    s.text(40, 58, "Optional. If everything already works, there is nothing to do.", 12, MUTED)
    steps = [("1", "A button", "does nothing"), ("2", "Open", "Learn Buttons & Pedals"), ("3", "Press it", "twice"), ("4", "The app learns", "button 26 → BUTTON_31"), ("5", "It works", "FS25 bindings unchanged")]
    w, gap = 152, 20
    for i, (n, a, b) in enumerate(steps):
        x = 40 + i * (w + gap)
        s.rect(x, 90, w, 120, fill=CARD, stroke=GREEN if i == 4 else YEL)
        s.text(x + w / 2, 124, n, 22, YEL, "middle", "700")
        s.text(x + w / 2, 156, a, 14, TEXT, "middle", "600")
        s.text(x + w / 2, 178, b, 11.5, SOFT, "middle")
        if i < 4: s.line(x + w + 2, 150, x + w + gap - 4, 150, YEL, 2, arrow=True)
    s.text(40, 246, "While it is open the wheel is visible to FS25 and force feedback is off; Finish hides it again and keeps what was learned, Cancel keeps nothing new.", 12, MUTED)
    s.save("learn-steps.svg")


def diag_ffb():
    W, H = 900, 450; s = Svg(W, H, "Where the forces come from",
        "FS25 telemetry (speed, mass, steering type, wheel angles, suspension, surface, engine, collisions) is read by the mod and sent to the app, which computes self-centering, hydraulic resistance, damping, terrain bumps, suspension, engine vibration, surface texture and impacts, and sends them to the wheel as DirectInput spring, damper, friction, constant and periodic effects.")
    s.arrowdefs([MUTED, YEL])
    s.text(40, 38, "Where the forces come from", 19, TEXT, weight="600")
    s.box(40, 80, 200, 330, "", None, MUTED)
    s.text(140, 106, "FS25 + RealFFB mod", 14, TEXT, "middle", "600")
    for i, t in enumerate(["speed, mass", "steering type", "wheel angles", "suspension", "surface", "engine RPM, load", "collisions"]):
        s.text(60, 140 + i * 36, "• " + t, 12.5, SOFT)
    fx = [("Self-centering", BLUE), ("Hydraulic resistance", BLUE), ("Damping", BLUE), ("Terrain bumps", ORANGE), ("Suspension", ORANGE), ("Engine vibration", RED), ("Surface texture", GREEN), ("Impacts", ORANGE)]
    s.text(450, 72, "RealFFB app (60 Hz)", 13, MUTED, "middle", "600")
    for i, (t, c) in enumerate(fx):
        y = 82 + i * 41
        s.rect(320, y, 260, 32, fill=CARD, stroke=c, rx=8); s.text(450, y + 21, t, 13, TEXT, "middle", "600")
    s.line(240, 245, 314, 245, MUTED, 2, arrow=True)
    eff = [("Spring", "centering"), ("Damper", "damping, hydraulics"), ("Friction", "hydraulics"), ("Constant", "bumps, impacts"), ("Periodic", "engine, texture")]
    s.text(760, 72, "DirectInput effects → wheel", 13, MUTED, "middle", "600")
    for i, (t, sub) in enumerate(eff):
        y = 82 + i * 66
        s.rect(660, y, 200, 52, fill=CARD, stroke=YEL, rx=8); s.text(760, y + 22, t, 13.5, TEXT, "middle", "600"); s.text(760, y + 40, sub, 11, SOFT, "middle")
    s.line(580, 245, 654, 245, YEL, 2, arrow=True)
    s.text(40, 436, "All forces are capped by Maximum force; STOP / Esc and a 150 ms watchdog cut them instantly.", 12, MUTED)
    s.save("ffb-sources.svg")


# ---------------------------------------------------------------- 0.19: conditions vs computed torque (simulation)
def chart_torque_vs_conditions():
    d = json.load(open(os.path.join(DATA, "torque-vs-conditions.json"), encoding="utf-8"))
    W, H = 900, 420; s = Svg(W, H, "Simulation: condition effects vs computed torque",
        "Simulated return from 296 degrees and mean force during small corrections, for the current condition-effects mode and a computed-torque candidate, on four bases. Only the Fanatec CSL DD model is fitted to real bench measurements; the other three are estimates.")
    s.text(40, 36, "Simulation: condition effects (current) vs computed torque (candidate)", 18, TEXT, weight="600")
    s.text(40, 56, "Only the CSL DD model is fitted to real bench data; the others are labelled estimates. Requested force, not measured torque.", 11.5, MUTED)
    keys = [("conditions 0.17.1 (60 Hz app, base evaluates)", BLUE, "conditions (current)"), ("torque 500 Hz, 4 ms, W=20deg, B=0.004", ORANGE, "computed torque")]
    y = 90
    for base, r in d.items():
        s.text(40, y + 14, base, 12.5, TEXT, weight="600")
        for i, (k, c, lab) in enumerate(keys):
            m = r[k]; t5 = m["from_296"]["t5"]; yy = y + 24 + i * 22
            w = (t5 or 6) / 6.0 * 300
            s.rect(250, yy, w, 16, fill=c, rx=3)
            s.text(250 + w + 8, yy + 13, "%s s to 5° · overshoot %.0f° · stops %.1f° off" % (t5 if t5 else ">6", m["from_296"]["overshoot"], m["from_296"]["end"]), 11, SOFT)
            s.text(240, yy + 13, lab, 11, MUTED, "end")
            s.text(860, yy + 13, "%.2f Nm" % m["small_correction_mean_Nm"], 11, SOFT, "end")
        y += 76
    s.text(860, 82, "small corrections", 11, MUTED, "end")
    s.save("torque-vs-conditions.svg")


def diag_pedals():
    W, H = 900, 470; s = Svg(W, H, "How FS25 RealFFB 0.19 reads your pedals",
        "The wheel's standard axes are read exactly as in 0.18. New in 0.19: a second, read-only connection reads every axis Windows reports, for wheels whose pedals were invisible before (Logitech MOMO Racing). Detect prefers the standard axes and never picks the steering axis or an axis another pedal uses. A missing or unreadable axis gives 0 percent. If the wheel stops answering, the pedals sent to the game drop to 0 at once.")
    s.arrowdefs([MUTED, YEL, GREEN])
    s.text(40, 40, "How 0.19 reads your pedals", 19, TEXT, weight="600")
    s.text(40, 62, "Same pedals as 0.18 when they already worked; pedals that were invisible now appear. Force feedback is not touched.", 12, MUTED)
    s.box(40, 110, 170, 70, "Wheel", "pedals, steering", MUTED)
    s.box(270, 88, 270, 54, "Standard axes (as in 0.18)", "X Y Z Rx Ry Rz, 2 sliders", MUTED)
    s.box(270, 152, 270, 54, "Every axis Windows reports", "NEW: read-only, no effects", YEL)
    s.line(210, 135, 264, 115, MUTED, 2, arrow=True)
    s.line(210, 155, 264, 179, YEL, 2, arrow=True)
    s.box(600, 110, 260, 70, "Detect", "standard axes first", GREEN)
    s.line(540, 115, 594, 135, MUTED, 2, arrow=True)
    s.line(540, 179, 594, 157, YEL, 2, arrow=True)
    s.text(600, 200, "✓ never the steering axis", 12, SOFT)
    s.text(600, 218, "✓ never an axis another pedal uses", 12, SOFT)
    s.text(600, 236, "✓ cancelled if the wheel changes", 12, SOFT)
    s.text(40, 280, "EACH PEDAL", 13, YEL, weight="600")
    s.box(40, 296, 250, 62, "Calibration", "released / fully pressed", MUTED)
    s.box(325, 296, 250, 62, "Invert · Brake response", "NEW options, Linear = as before", YEL)
    s.box(610, 296, 250, 62, "Value sent to FS25", "0 … 100 %", GREEN)
    s.line(290, 327, 319, 327, MUTED, 2, arrow=True)
    s.line(575, 327, 604, 327, YEL, 2, arrow=True)
    s.text(40, 392, "SAFETY", 13, GREEN, weight="600")
    s.text(40, 414, "✓ An axis that does not exist or cannot be read gives 0 %, never \"half pressed\" (the MOMO showed a phantom 48 % before).", 12, SOFT)
    s.text(40, 434, "✓ Wheel unplugged, switched off or not answering: throttle, brake and clutch drop to 0 at once.", 12, SOFT)
    s.text(40, 454, "✓ If the app itself stops updating, the bridge to the game releases the pedals on its own after 0.3 s.", 12, SOFT)
    s.save("pedals-0.19.svg")


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    chart_centering(); chart_probe(); chart_bumps(); diag_input(); diag_contexts(); diag_learn(); diag_ffb(); chart_torque_vs_conditions(); diag_pedals()
