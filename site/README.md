# Work mode website

A static page with no build step. It is live at https://liquidatorcoder.github.io/work-mode/, and every change of this folder on `main` is published by itself. To see it, serve this folder and open it in a browser:

```powershell
python -m http.server 4173 --directory site
```

- `index.html`, `style.css`: the page
- `scene.js`: the 3D room. `stops` holds one camera position for each section of the tour.
- `page.js`: the parts that don't need WebGL
- `img/`: the real app, with sample data
- `img/room/`: the models, pictures and light of the room. Do not edit them, `make/` writes them.
- `vendor/`: the used part of three.js 0.187.0 (MIT) and the font Schibsted Grotesk (OFL)

## Changing the room

The room is built and lit in Blender 3.6 by the scripts in `make/`. There is one for wide screens and one for phones. A graphics card needs about five minutes for each.

```powershell
pip install numpy pillow fonttools brotli
python make/textures.py <folder with diff.jpg and nor_gl.jpg>     # draws the pictures
blender -b -P make/room.py -- <temp>/wide wide                    # builds the models and calculates the light
python make/light.py <temp>/wide wide                             # mixes the light into a day and an evening
npx @gltf-transform/cli@4 meshopt <temp>/wide/room.glb <temp>/wide.glb --quantize-texcoord 14 --quantize-position 15
python -c "import gzip,sys; open(sys.argv[2],'wb').write(gzip.compress(open(sys.argv[1],'rb').read(), 9))" <temp>/wide.glb img/room/wide.glb.gz
```

Then the same commands from `room.py` on with `phone` instead of `wide`. For a quick look at the models, add `look` to the Blender command. Always write the model and its light from the same run: their maps change each time.

`python make/phone.py` draws the always-on display of the phone. It needs no new model or light.

The oak is [Oak Veneer 01](https://polyhaven.com/a/oak_veneer_01) from Poly Haven (CC0).

## Keeping it fast

- `index.html` preloads three.js, the model and the first picture. The media rules there and `small` in `scene.js` must stay the same.
- The evening light and the search picture load after the room is visible, and the other themes when someone picks them.
- The room is drawn only while something moves. Call `wake()` after a change that must be seen.
- Save pictures of the app as lossless WebP. `paper-3840.webp` is the first picture on wide screens, `paper.webp` on phones.
