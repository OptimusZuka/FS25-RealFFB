"""Writes the README badges as local SVG files, so they never depend on an outside service.

Usage: python tools/badges/make_badges.py [releases.json]
releases.json is the output of GET /repos/OptimusZuka/FS25-RealFFB/releases.
Without it, only the static badges are written.
"""
import json, os, sys

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "docs", "badges")
LABEL_BG, VALUE_BG, VALUE_FG = "#111111", "#FFCC00", "#111111"

# Approximate Verdana 11px advance widths (same font shields.io uses).
NARROW = set("fijlrtI.,:;|!'() ")
WIDE = set("mwMW%@")

def text_w(s):
    w = 0.0
    for c in s:
        w += 4.0 if c in NARROW else 10.0 if c in WIDE else 7.5 if c.isupper() or c.isdigit() else 6.6
    return int(round(w))

# Small coffee cup (own drawing, white), 14x14.
CUP = ('<g fill="#fff" transform="translate(5,3)">'
       '<path d="M1 4h9v4.5A3.5 3.5 0 0 1 6.5 12h-2A3.5 3.5 0 0 1 1 8.5z"/>'
       '<path d="M10 5h1.2a2 2 0 0 1 0 4H10V7.8h1.2a.8.8 0 0 0 0-1.6H10z"/>'
       '<path d="M4.4 6.2c.6-.6 1.6-.2 1.6.6 0 .9-1.6 1.9-1.6 1.9S2.8 7.7 2.8 6.8c0-.8 1-1.2 1.6-.6z" fill="#FFCC00"/>'
       '</g>')

def badge(label, value, title, icon=False):
    pad = 6
    icon_w = 16 if icon else 0
    lw = text_w(label) + 2 * pad + icon_w
    vw = text_w(value) + 2 * pad
    W = lw + vw
    lx = icon_w + (lw - icon_w) / 2.0
    vx = lw + vw / 2.0
    return f'''<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="20" role="img" aria-label="{title}">
<title>{title}</title>
<clipPath id="r"><rect width="{W}" height="20" rx="3"/></clipPath>
<g clip-path="url(#r)"><rect width="{lw}" height="20" fill="{LABEL_BG}"/><rect x="{lw}" width="{vw}" height="20" fill="{VALUE_BG}"/></g>
{CUP if icon else ""}
<g font-family="Verdana,Geneva,DejaVu Sans,sans-serif" font-size="11" text-anchor="middle">
<text x="{lx}" y="14" fill="#fff">{label}</text>
<text x="{vx}" y="14" fill="{VALUE_FG}">{value}</text>
</g>
</svg>
'''

def write(name, svg):
    with open(os.path.join(OUT, name), "w", encoding="utf-8", newline="\n") as f:
        f.write(svg)

def human(n):
    if n >= 10000:
        return f"{n/1000:.0f}k"
    if n >= 1000:
        return f"{n/1000:.1f}k"
    return str(n)

def main():
    os.makedirs(OUT, exist_ok=True)
    write("kofi.svg", badge("support", "Ko-fi", "support on Ko-fi", icon=True))
    if len(sys.argv) > 1:
        with open(sys.argv[1], encoding="utf-8") as f:
            rel = json.load(f)
        rel = [r for r in rel if not r.get("draft")]
        total = sum(a.get("download_count", 0) for r in rel for a in r.get("assets", []))
        latest = max(rel, key=lambda r: r.get("published_at") or "")["tag_name"] if rel else "none"
        write("version.svg", badge("version", latest, "version " + latest))
        write("downloads.svg", badge("downloads", human(total), f"{total} downloads"))
        print("version", latest, "downloads", total)

if __name__ == "__main__":
    main()
