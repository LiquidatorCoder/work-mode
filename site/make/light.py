# Mixes the light that room.py calculated into a day and an evening, and writes all the pictures for the site.
# python light.py <folder of room.py> <wide|phone>
import sys, os
import numpy as np
from PIL import Image
src, layout = sys.argv[1:3]; here = os.path.dirname(os.path.abspath(__file__)); out = os.path.join(here, '..', 'img', 'room'); os.makedirs(out, exist_ok=True)
TOP = 3.0 # the brightest value in a picture, also in scene.js
MIX = dict( # colour times strength of each layer
    day=dict(sun=np.array([1, .87, .69]) * 1.08, sky=np.array([1, .955, .91]) * .92, lamp=np.zeros(3), glow=np.array([.8, .9, 1]) * .04),
    eve=dict(sun=np.zeros(3), sky=np.array([.80, .60, .50]) * .30, lamp=np.array([1, .62, .30]) * 3.0, glow=np.array([.74, .86, 1]) * 1.0))
for g in ('wall', 'desk', 'things'):
    a = {n: np.load(os.path.join(src, f'{g}-{n}.npy')).astype(np.float32) for n in ('sun', 'sky', 'lamp', 'glow')}
    if 'v' in sys.argv: print(g, {n: [round(float(x), 3) for x in np.percentile(v.mean(-1), (5, 50, 90, 99, 99.9))] for n, v in a.items()})
    for when, m in MIX.items():
        v = sum(a[n] * m[n].astype(np.float32) for n in a); k = TOP * .8; v = np.where(v > k, k + (TOP - k) * (1 - np.exp(-(v - k) / (TOP - k))), v) / TOP; v = np.clip(v, 0, 1)
        s = np.where(v <= .0031308, v * 12.92, 1.055 * np.maximum(v, 1e-9) ** (1 / 2.4) - .055) * 255; s += np.random.default_rng(1).random(s.shape) - .5
        im = Image.fromarray(s.round().clip(0, 255).astype('uint8')); im.save(os.path.join(out, f'{layout}-{g}-{when}.webp'), quality=88, method=6)
if layout == 'wide':
    for n, q, size in [('keys', 90, None), ('leaf', 86, None), ('art1', 86, (570, 795)), ('art2', 86, (760, 507)), ('spines', 88, (1024, 512)), ('pages', 90, None), ('glaze', 84, None), ('plaster', 80, (512, 512)), ('felt', 80, (256, 256)), ('oak', 80, (1152, 1152)), ('oak-bumps', 80, (768, 768))]:
        im = Image.open(os.path.join(here, 'tex', n + '.png')).convert('RGB'); (im.resize(size, 1) if size else im).save(os.path.join(out, n + '.webp'), quality=q, method=6)
