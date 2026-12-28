"""Reads the letters of the wordmark from a picture of it, once: python3 trace.py picture.png > letters.txt
Every line of letters.txt is a row of the pixel font; "#" is black, "o" is the coloured word, "." is empty."""
import sys
from PIL import Image
im = Image.open(sys.argv[1]).convert("RGB")
STEP = 40 / 7
def kind(p): return "o" if max(p) - min(p) > 60 else "#" if max(p) < 128 else "."
for x0, y0, rows in ((163, 810, 23), (368, 990, 19)): # the two lines of the wordmark
    for row in range(rows):
        places = [(round(x0 + (c + .5) * STEP), round(y0 + (row + .5) * STEP)) for c in range(150)]
        print("".join(kind(im.getpixel(p)) for p in places if p[0] < im.width).rstrip("."))
    print("-")
