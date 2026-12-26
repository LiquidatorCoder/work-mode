# Work mode website

A static page with no build step. To see it, serve this folder and open it in a browser:

```powershell
python -m http.server 4173 --directory site
```

- `index.html`, `style.css`: the page
- `scene.js`: the 3D room. `stops` holds one camera position for each section of the tour.
- `page.js`: the parts that don't need WebGL
- `img/`: the real app, with sample data
- `vendor/`: the used part of three.js 0.187.0 (MIT) and the font Schibsted Grotesk (OFL)
