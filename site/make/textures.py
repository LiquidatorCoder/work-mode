# Draws the pictures that room.py puts on things. Usage: python textures.py <folder with the oak pictures>
# The oak is "Oak Veneer 01" from Poly Haven (CC0): oak_veneer_01_diff_2k.jpg and _nor_gl_2k.jpg, saved as diff.jpg and nor_gl.jpg.
import sys, os, math, random
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter
from fontTools.ttLib import TTFont
from keys import ROWS
here = os.path.dirname(os.path.abspath(__file__)); out = os.path.join(here, 'tex'); os.makedirs(out, exist_ok=True)
sans = os.path.join(out, 'font.ttf') # Schibsted Grotesk
f = TTFont(os.path.join(here, '..', 'vendor', 'schibsted-grotesk.woff2')); f.flavor = None; f.save(sans)
def font(size, w=600):
    f = ImageFont.truetype(sans, size)
    try: f.set_variation_by_axes([w])
    except Exception: pass
    return f
rng = np.random.default_rng(4)
def noise(w, h, s, tile=True): # smooth noise that repeats, from -1 to 1
    f = np.fft.rfft2(rng.standard_normal((h, w))); y = np.fft.fftfreq(h)[:, None]; x = np.fft.rfftfreq(w)[None]
    a = np.fft.irfft2(f * np.exp(-(x * x + y * y) * (s * math.pi) ** 2 * 2), (h, w)); return a / np.abs(a).max()
def save(im, n, **k): im.save(os.path.join(out, n), **k)
def grain(im, amount, s=.6):
    a = np.asarray(im.convert('RGB')).astype(float); a *= 1 + amount * noise(im.width, im.height, s)[..., None] * 2; return Image.fromarray(a.clip(0, 255).astype('uint8'))

# keycaps, seen from above
u = 128; im = Image.new('RGB', (16 * u, 5 * u)); d = ImageDraw.Draw(im)
for r, row in enumerate(ROWS):
    x = 0
    for label, w, c in row:
        d.rectangle([x * u, r * u, (x + w) * u, (r + 1) * u], fill=c)
        ink = '#3a1518' if c == '#fbf3e6' else '#fff4e6'; big = len(label) == 1
        f = font(44 if big else 25, 620)
        if label == 'win':
            for i in range(4): X, Y = x * u + 36 + i % 2 * 13, r * u + 34 + i // 2 * 13; d.rectangle([X, Y, X + 10, Y + 10], fill=ink)
        elif label in '\u2190\u2191\u2192\u2193' and label:
            a = {'\u2190': 180, '\u2191': 270, '\u2192': 0, '\u2193': 90}[label]; X, Y = x * u + 64, r * u + 58
            d.regular_polygon((X, Y, 15), 3, rotation=-a - 90 + 0, fill=ink)
        else: d.text((x * u + 34, r * u + 30), label, font=f, fill=ink)
        x += w
save(im, 'keys.png')

# a leaf: the stem is at the bottom, the middle rib goes up
w, h = 512, 1024; y, x = np.mgrid[0:h, 0:w]; s = np.abs(x / w - .5) * 2; t = 1 - y / h
base = np.stack([20 + 22 * t, 76 + 34 * t, 44 + 8 * t], -1).astype(float)
vein = np.zeros((h, w)); ph = (t * 15 - s * 3.2) % 1; vein = np.exp(-((ph - .5) / .06) ** 2) * (1 - s) ** .6 * .42
base *= (1 + .16 * noise(w, h, 60) + .05 * noise(w, h, 3))[..., None] * (1 - .16 * s ** 3)[..., None]
base += vein[..., None] * np.array([34, 48, 24]); rib = np.exp(-(s / (.022 + .03 * (1 - t))) ** 2)
base = base * (1 - rib[..., None]) + rib[..., None] * np.array([148, 178, 104]); edge = np.clip((s - .93) / .07, 0, 1)[..., None]; base = base * (1 - edge * .5) + edge * .5 * np.array([150, 170, 90])
save(Image.fromarray(base.clip(0, 255).astype('uint8')).resize((256, 512), 1), 'leaf.png')

# prints on the wall
S = 2; w, h = 760 * S, 1060 * S; im = Image.new('RGB', (w, h), '#1c6a5e'); d = ImageDraw.Draw(im)
d.ellipse([w * .30, h * .12, w * .80, h * .12 + w * .5], fill='#f6c445')
for i, c in enumerate(['#e8542c', '#f0764b', '#f59d74', '#fbc9a4']): r = w * (.46 - i * .105); d.pieslice([w / 2 - r, h * .94 - r, w / 2 + r, h * .94 + r], 180, 360, fill=c)
d.rectangle([0, h * .94, w, h], fill='#154f47'); im = im.resize((760, 1060), 1); save(grain(im, .05), 'art1.png')
w, h = 1140 * S, 760 * S; im = Image.new('RGB', (w, h), '#f6c445'); d = ImageDraw.Draw(im)
for i, (v, c) in enumerate([(.26, '#e8542c'), (.42, '#1c6a5e'), (.60, '#2a0f12')]): x = w * (.2 + i * .215); d.rounded_rectangle([x, h * .86 - h * v, x + w * .17, h * .86], radius=0, fill=c); d.pieslice([x, h * .86 - h * v - w * .085, x + w * .17, h * .86 - h * v + w * .085], 180, 360, fill=c)
d.rectangle([w * .12, h * .86, w * .88, h * .872], fill='#2a0f12'); im = im.resize((1140, 760), 1); save(grain(im, .05), 'art2.png')

# the backs of three books, from the bottom one up
im = Image.new('RGB', (1536, 768)); d = ImageDraw.Draw(im)
for i, (bg, fg, a) in enumerate([('#f2b52c', '#2a0f12', 'The Long Build'), ('#1f4fc4', '#fff4e6', 'Small Tools'), ('#fbf1e2', '#d8481f', 'Quiet Software')]):
    y = i * 256; d.rectangle([0, y, 1536, y + 256], fill=bg); d.text((170, y + 128), a, font=font(136, 800), fill=fg, anchor='lm')
    for x in (84, 104, 1430, 1450): d.rectangle([x, y, x + 7, y + 256], fill=fg)
save(grain(im, .05), 'spines.png')
a = np.full((256, 64, 3), (246., 236., 216.)); a *= (1 + .16 * np.repeat(rng.standard_normal((256, 1)), 64, 1) * .5)[..., None].clip(.74, 1.04); save(Image.fromarray(a.clip(0, 255).astype('uint8')), 'pages.png')

# speckled glaze, plaster and felt repeat
im = Image.new('RGB', (1024, 1024), '#f4eadb'); d = ImageDraw.Draw(im); random.seed(5)
for i in range(1500):
    r = random.random() ** 4 * 5 + .8; x, y = random.random() * 1024, random.random() * 1024; d.ellipse([x - r, y - r * .8, x + r, y + r * .8], fill=random.choice(['#8a5a3c', '#5a3a2c', '#b98a62']))
save(im.filter(ImageFilter.GaussianBlur(.7)).resize((512, 512), 1), 'glaze.png')
def relief(n, s1, s2, k, size=1024):
    a = noise(size, size, s1) * .7 + noise(size, size, s2) * .5; g = (a - np.roll(a, 1, 1)) * .7 + (a - np.roll(a, 1, 0)); g = g / g.std(); g = 236 + g * k; save(Image.fromarray(g.clip(0, 255).astype('uint8')), n)
relief('plaster.png', 11, 4, 2.3); relief('felt.png', 1.1, .7, 11, 512)

oak = sys.argv[1]
im = Image.open(os.path.join(oak, 'diff.jpg')).convert('RGB'); a = np.asarray(im).astype(float) / 255; m = a.mean((0, 1)); a = (a - m) * 1.25 + m; a = a / m * np.array([.80, .575, .365]); save(Image.fromarray((a.clip(0, 1) * 255).astype('uint8')), 'oak.png')
Image.open(os.path.join(oak, 'nor_gl.jpg')).convert('RGB').resize((1024, 1024), 1).save(os.path.join(out, 'oak-bumps.png'))
