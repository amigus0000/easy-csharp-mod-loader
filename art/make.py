"""Draws the logo in all its forms: python3 make.py   (needs rsvg-convert and Pillow)"""
import math, os, subprocess
from PIL import Image

os.chdir(os.path.dirname(os.path.abspath(__file__)))
LEFT, RIGHT = "#FBBD57", "#CE374B"          # the gradient of the frame
WORD = ("#DE654F", "#CE374B")               # and of the word "mod"

def gear(cx, cy, outer=118, root=91, hole=37, teeth=8, top=.42, foot=.60):
    """A gear as one path; top and foot are the shares of a tooth's width in its part of the circle."""
    part = 2 * math.pi / teeth
    at = lambda r, a: f"{cx + r * math.cos(a):.2f} {cy + r * math.sin(a):.2f}"
    d = []
    for i in range(teeth):
        a = i * part - math.pi / 2
        d.append(f"{'M' if i == 0 else 'A%s %s 0 0 1 ' % (root, root)}{at(root, a - foot * part / 2)}")
        d.append(f"L{at(outer, a - top * part / 2)}A{outer} {outer} 0 0 1 {at(outer, a + top * part / 2)}L{at(root, a + foot * part / 2)}")
    d.append(f"A{root} {root} 0 0 1 {at(root, -math.pi / 2 - foot * part / 2)}Z")
    d.append(f"M{cx - hole} {cy}a{hole} {hole} 0 1 0 {2 * hole} 0a{hole} {hole} 0 1 0 {-2 * hole} 0Z")
    return "".join(d)

def mark(ink):
    """The gear in front of the frame. Takes the place from 431 to 738 across and 384 to 691 down."""
    return f'''<defs><linearGradient id="frame" gradientUnits="userSpaceOnUse" x1="431" y1="0" x2="691" y2="0"><stop offset="0" stop-color="{LEFT}"/><stop offset="1" stop-color="{RIGHT}"/></linearGradient></defs>
<path d="M506 443H447a4 4 0 0 0-4 4V675a4 4 0 0 0 4 4H675a4 4 0 0 0 4-4V616" fill="none" stroke="url(#frame)" stroke-width="24"/>
<path d="{gear(620, 502)}" fill="{ink}" fill-rule="evenodd" stroke="{ink}" stroke-width="5" stroke-linejoin="round"/>'''

def letters(ink):
    """The pixel letters as rectangles, one for every run of pixels."""
    step, first, second = 40 / 7, *open("letters.txt").read().split("-\n")[:2]
    out = {"#": [], "o": []}
    for text, x0, y0 in ((first, 163, 810), (second, 368, 990)):
        rows = text.rstrip("\n").split("\n")
        done = set()
        for r, row in enumerate(rows):
            c = 0
            while c < len(row):
                if row[c] == "." or (r, c) in done: c += 1; continue
                end = c
                while end < len(row) and row[end] == row[c] and (r, end) not in done: end += 1
                down = r + 1 # as far down as the same run repeats
                while down < len(rows) and rows[down][c:end] == row[c:end] and (c == 0 or rows[down][c - 1:c] != row[c]) and rows[down][end:end + 1] != row[c]: down += 1
                done |= {(y, x) for y in range(r, down) for x in range(c, end)}
                out[row[c]].append(f"M{x0 + c * step:.1f} {y0 + r * step:.1f}h{(end - c) * step:.1f}v{(down - r) * step:.1f}h{-(end - c) * step:.1f}z")
                c = end
    return f'''<defs><linearGradient id="word" gradientUnits="userSpaceOnUse" x1="760" y1="0" x2="1018" y2="0"><stop offset="0" stop-color="{WORD[0]}"/><stop offset="1" stop-color="{WORD[1]}"/></linearGradient></defs>
<path d="{"".join(out["#"])}" fill="{ink}"/><path d="{"".join(out["o"])}" fill="url(#word)"/>'''

def svg(name, box, body, back=None, round=0):
    x, y, w, h = box
    ground = f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{round}" fill="{back}"/>' if back else ""
    open(name, "w").write(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{x} {y} {w} {h}">{ground}\n{body}\n</svg>\n')

def png(name, out, width):
    subprocess.run(["rsvg-convert", "-w", str(width), name, "-o", out], check=True)

svg("logo.svg", (0, 180, 1181, 1120), mark("#000") + letters("#000"), "#fff")
svg("logo-light.svg", (120, 370, 941, 745), mark("#000") + letters("#000"))   # for light pages, without a ground
svg("logo-dark.svg", (120, 370, 941, 745), mark("#fff") + letters("#fff"))    # for dark pages
svg("icon.svg", (384.5, 337.5, 400, 400), mark("#000"), "#fff", 72)
png("icon.svg", "icon.png", 256)
png("logo.svg", "logo.png", 1024)
png("logo-light.svg", "setup.png", 560)
sizes = [16, 24, 32, 48, 64, 128, 256]
for s in sizes: png("icon.svg", f"/tmp/icon-{s}.png", s)
images = [Image.open(f"/tmp/icon-{s}.png").convert("RGBA") for s in sizes]
images[-1].save("icon.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])
for s in sizes: os.remove(f"/tmp/icon-{s}.png")

# the gear of the example mod
def coloured(box, width, out):
    x, y, w, h = box
    open("/tmp/gear.svg", "w").write(f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="{x} {y} {w} {h}"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="{LEFT}"/><stop offset="1" stop-color="{RIGHT}"/></linearGradient></defs>
<path d="{gear(620, 502)}" fill="url(#g)" fill-rule="evenodd"/></svg>''')
    png("/tmp/gear.svg", out, width)
    os.remove("/tmp/gear.svg")
coloured((502, 384, 236, 236), 48, "../examples/HelloGear/gear.png")
coloured((490, 372, 260, 260), 128, "../examples/HelloGear/thumb.png")
