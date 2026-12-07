"""Round 6 chart: every candidate on train - failures where Classic passes vs terrain torque felt on field."""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import matplotlib; matplotlib.use("Agg")
import matplotlib.pyplot as plt
import advanced_ffb_sim as A
D = os.path.join(os.path.dirname(__file__), "..", "..", "docs", "assets", "data")
res = json.load(open(os.path.join(D, "r6-train.json")))["results"] + json.load(open(os.path.join(D, "r6ext-train.json")))["results"]
N = 400
TXT, TXT2, GRID = "#1f1f1f", "#6b6b6b", "#e6e6e6"
fig, ax = plt.subplots(figsize=(9, 5.2), dpi=150)
for enh, col, mk, name in ((False, "#257de0", "o", "Classic texture"), (True, "#f47230", "^", "Enhanced texture (dynamic)")):
    xs = [100 * r["tally"]["R6_any_wc"] / N for r in res if r["P"]["enh"] == enh]
    ys = [r["goals"]["G1_csl_field_terrain_rms_Nm"] for r in res if r["P"]["enh"] == enh]
    ax.scatter(xs, ys, s=34, c=col, marker=mk, edgecolors="white", linewidths=1.2, label=name, zorder=3)
sel = [r for r in res if r["P"] == dict(gain=0.3, cap=0.3, hp=5.0, max_lam=1.0, enh=False)][0]
x0, y0 = 100 * sel["tally"]["R6_any_wc"] / N, sel["goals"]["G1_csl_field_terrain_rms_Nm"]
ax.scatter([x0], [y0], s=160, facecolors="none", edgecolors=TXT, linewidths=2, zorder=4)
ax.annotate("Advanced Conservative (shipped)\ngain 0.30, detail > 5 Hz, <= 1 m", (x0, y0), xytext=(2.6, 0.55), bbox=dict(boxstyle="round,pad=0.3", fc="white", ec="none"),
            color=TXT, fontsize=9, arrowprops=dict(arrowstyle="-", color=TXT2, lw=1))
ax.axvline(2.0, color=TXT2, lw=1, ls="--", zorder=1)
ax.text(2.2, 0.675, "eligibility limit: 2 %", color=TXT2, fontsize=9)
ax.axhline(0.072, color=TXT2, lw=1, ls=":", zorder=1)
ax.text(19, 0.085, "round 5 shipped: 0.07 Nm", color=TXT2, fontsize=9, ha="right")
ax.set_xlabel("failures where Classic passes, train set (% of 400 scenarios)", color=TXT, fontsize=10)
ax.set_ylabel("terrain torque felt on field, CSL DD (Nm RMS)", color=TXT, fontsize=10)
ax.set_title("Round 6: 186 Advanced candidates - more terrain feel costs stability", color=TXT, fontsize=12, loc="left")
ax.grid(True, color=GRID, lw=0.8); ax.set_axisbelow(True)
for sp in ("top", "right"): ax.spines[sp].set_visible(False)
for sp in ("left", "bottom"): ax.spines[sp].set_color(GRID)
ax.tick_params(colors=TXT2, labelsize=9)
ax.set_xlim(0, 30); ax.set_ylim(0, 0.7)
ax.legend(frameon=False, fontsize=9, loc="lower right", labelcolor=TXT)
fig.tight_layout()
fig.savefig(os.path.join(D, "..", "png", "advanced-ffb-r6.png"))
print("ok", x0, y0, max(100 * r["tally"]["R6_any_wc"] / N for r in res))
