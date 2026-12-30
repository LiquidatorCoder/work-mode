// The room behind the first part of the page. The camera goes to one place for each section of <main>.
import * as THREE from './vendor/three.js';
const $ = id => document.getElementById(id), V = (x, y, z) => new THREE.Vector3(x, y, z);
const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x)), mix = (a, b, t) => a + (b - a) * t, ease = t => (t = clamp(t), t * t * (3 - 2 * t));
const damp = (a, b, k, dt) => reduced ? b : a + (b - a) * (1 - Math.exp(-k * dt));

const canvas = $('gl'); let renderer;
try { renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' }); }
catch (e) { document.body.classList.add('flat'); throw e; } // without WebGL the page shows a still picture
let broken = false; // the same if something does not load, or if the graphics card stops
const fail = e => { if (broken) return; broken = true; document.body.classList.remove('pin', 'ready', 'eve'); document.body.classList.add('flat'); for (const c of cards) c.style.cssText = ''; console.error(e); };
canvas.addEventListener('webglcontextlost', fail);
let small = innerWidth < 761 || innerWidth <= innerHeight; // index.html loads the first files with the same rule
renderer.toneMapping = THREE.NeutralToneMapping;
const scene = new THREE.Scene(), cam = new THREE.PerspectiveCamera(30, 1, .05, 80);
const SW = 3.84, SH = 2.16, CY = 1.62; // the screen of the monitor is 16 to 9

const first = 'paper', themes = { // name: background, accent, wall
  paper: ['#f3ede2', '#0d7670', '#f3bd58'],
  dark: ['#0d0f12', '#00cc6a', '#ff8456'], black: ['#000000', '#2dc8be', '#3fb5aa'], midnight: ['#0d1324', '#5ca0ff', '#6b9bf5'],
  plum: ['#19101f', '#b48cff', '#b98af0'], light: ['#f6f7f9', '#008446', '#ff9fb2']
};
// Pictures are decoded outside of the main thread and go to the graphics card one by one, so the page stays smooth.
function texture(url, color = true, sharp = 8) {
  const t = new THREE.Texture(); t.flipY = false; t.anisotropy = sharp; t.wrapS = t.wrapT = THREE.RepeatWrapping; if (color) t.colorSpace = THREE.SRGBColorSpace;
  t.loaded = fetch(url).then(r => { if (!r.ok) throw new Error(url); return r.blob(); }).then(b => createImageBitmap(b, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' }))
    .then(b => { t.image = b; t.needsUpdate = true; t.onUpdate = () => { t.onUpdate = null; b.close(); }; renderer.initTexture(t); t.done = true; wake(); });
  return t;
}
const pictures = {}, picture = n => { if (!pictures[n]) { pictures[n] = texture(`img/${n == first && !small ? n + '-3840' : n}.webp`, true, 16); pictures[n].loaded.catch(() => delete pictures[n]); } return pictures[n]; };
picture(first);
// Shows picture a, or b up to k of the width. What is outside of the focus gets darker.
const face = new THREE.ShaderMaterial({
  uniforms: { a: { value: pictures[first] }, b: { value: pictures[first] }, k: { value: 0 }, dim: { value: 0 }, head: { value: 0 }, foc: { value: new THREE.Vector4(0, 0, 1, 1) } },
  vertexShader: 'varying vec2 u;void main(){u=vec2(uv.x,1.-uv.y);gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}',
  fragmentShader: `uniform sampler2D a,b;uniform float k,dim,head;uniform vec4 foc;varying vec2 u;
  float box(vec4 b){vec2 q=abs(u-(b.xy+b.zw)*.5)-(b.zw-b.xy)*.5;q=q*vec2(1920.,1080.)+16.;return length(max(q,0.))+min(max(q.x,q.y),0.)-16.;} // how far outside, with round corners
  void main(){vec3 c=(k>0.&&u.x<k)?texture2D(b,u).rgb:texture2D(a,u).rgb;
  float o=box(foc);if(head>.5)o=min(o,box(vec4(.023,.107,.56,.17)));c=mix(c,c*.3,dim*smoothstep(0.,4.,o));
  gl_FragColor=vec4(c,1.);
  #include <colorspace_fragment>
  }`
});
const screen = new THREE.Mesh(new THREE.PlaneGeometry(SW, SH), face); screen.position.set(0, CY, -.548); scene.add(screen);

/* The room comes from Blender: make/room.py builds the models and calculates the light for a day and an evening, so nothing here needs shadows. */
const evening = { value: 0 }, bounce = { value: new THREE.Color(1, 1, 1) }, TOP = 3; // TOP is also in light.py
const looks = { // how each material of the model looks
  wall: { map: 'plaster', roughness: .95 }, oak: { map: 'oak', bumps: 'oak-bumps', roughness: .46 }, cream: { color: '#f7ead9', roughness: .5 }, shell: { color: '#26272c', roughness: .38, metalness: .6 }, glass: { color: '#030304', roughness: .12 },
  steel: { color: '#cfd2d8', roughness: .4, metalness: .88 }, keys: { map: 'keys', roughness: .52 }, case: { color: '#f6ecdc', roughness: .36 }, dark: { color: '#141518', roughness: .6 }, felt: { map: 'felt', color: '#285048', roughness: 1 }, white: { color: '#fbf5ec', roughness: .3 },
  leaf: { map: 'leaf', roughness: .3, side: THREE.DoubleSide }, stem: { color: '#5f7038', roughness: .6 }, bud: { color: '#d2552f', roughness: .4 }, glaze: { map: 'glaze', roughness: .24 }, soil: { color: '#33221a', roughness: 1 }, mug: { color: '#14695c', roughness: .14 }, coffee: { color: '#22100a', roughness: .06 },
  book0: { color: '#f2b52c' }, book1: { color: '#1f4fc4' }, book2: { color: '#fbf1e2' }, spine: { map: 'spines', roughness: .55 }, pages: { map: 'pages', roughness: .9 }, cover: { color: '#42171c', roughness: .5 }, cable: { color: '#e4552f', roughness: .6 },
  lamp: { color: '#1f6f63', roughness: .24 }, lampin: { color: '#ffe3b0', emissive: '#ff9d3c', emissiveIntensity: 0, roughness: .5 }, bulb: { color: '#fffaf0', emissive: '#ffd08a', emissiveIntensity: 0, roughness: .2 }, paper: { color: '#f8f0e2', roughness: .9 }, art1: { map: 'art1', roughness: .7 }, art2: { map: 'art2', roughness: .7 }
};
const images = {}, image = (n, color) => images[n] ??= texture(`img/room/${n}.webp`, color), wallColor = new THREE.Color(), bulbs = [];
function material(name, { day, eve }) {
  if (name == 'phone') return new THREE.MeshBasicMaterial({ map: images.phone ??= texture('img/phone.webp'), color: '#ddd', toneMapped: false }); // an always-on display, without reflections, so that it stays quiet
  const { map, bumps, ...k } = looks[name], m = new THREE.MeshStandardMaterial({ roughness: .6, ...k, dithering: true, lightMap: day, lightMapIntensity: Math.PI * TOP });
  if (map) m.map = image(map); if (bumps) { m.normalMap = image(bumps, false); m.normalScale.set(.5, .5); }
  if (name == 'lampin') m.lightMapIntensity *= .3; // it is so close to the bulb that it would be plain white
  if (name == 'wall') { m.color = wallColor; m.envMapIntensity = .3; } if (bumps == null && k.emissive) bulbs.push([m, name == 'bulb' ? 6 : .25]);
  m.onBeforeCompile = s => { // both lights in one, and reflections only where there is light
    Object.assign(s.uniforms, { eveMap: eve, evening, bounce });
    s.fragmentShader = 'uniform sampler2D eveMap;uniform float evening;uniform vec3 bounce;\n' + s.fragmentShader.replace('#include <lights_fragment_maps>', `
      vec3 baked = mix(texture2D(lightMap, vLightMapUv).rgb, texture2D(eveMap, vLightMapUv).rgb, evening) * lightMapIntensity * ${name == 'wall' ? '1.' : 'bounce'};
      float lit = dot(baked, vec3(.3, .55, .15)) / PI; irradiance += baked;
      radiance += getIBLRadiance(geometryViewDir, geometryNormal, material.roughness) * mix(.34, 1., smoothstep(0., .8, lit));`).replace('#include <aomap_fragment>', `
      reflectedLight.directDiffuse = vec3(0.); reflectedLight.directSpecular *= smoothstep(.45, 1., lit);`);
  }; m.customProgramCacheKey = () => name == 'wall' ? 'wall' : 'thing';
  return m;
}
const models = new THREE.GLTFLoader().setMeshoptDecoder(THREE.MeshoptDecoder), rooms = {}; // a phone has a room of its own
async function model(url) { // the file is packed with gzip; a server may already have unpacked it
  const r = await fetch(url); if (!r.ok) throw new Error(url); const b = await r.arrayBuffer(), h = new Uint8Array(b, 0, 2);
  return models.parseAsync(h[0] == 31 && h[1] == 139 ? await new Response(new Blob([b]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer() : b, '');
}
const idle = () => new Promise(r => window.requestIdleCallback ? requestIdleCallback(r, { timeout: 1500 }) : setTimeout(r, 200));
async function room(n) {
  for (const k in rooms) rooms[k].visible = k == n; if (rooms[n]) return;
  const g = rooms[n] = new THREE.Group(), light = {}, mats = {}; scene.add(g);
  for (const p of ['wall', 'desk', 'things']) { const day = texture(`img/room/${n}-${p}-day.webp`); light[p] = { day, eve: { value: day } }; } // the evening comes later
  for (const k of Object.values(looks)) { if (k.map) image(k.map); if (k.bumps) image(k.bumps, false); }
  const { scene: made } = await model(`img/room/${n}.glb.gz`);
  made.traverse(o => { if (!o.isMesh) return; let p = o; while (!light[p.name.split('_')[0]]) p = p.parent; p = p.name.split('_')[0]; const m = o.material.name; o.material = mats[p + m] ??= material(m, light[p]); if (o.material.lightMap) o.material.lightMap.channel = 1; o.matrixAutoUpdate = false; o.updateMatrix(); });
  await Promise.all([...Object.values(light).map(l => l.day), ...Object.values(images), picture(first)].map(t => t.loaded)); await renderer.compileAsync(made, cam, scene);
  g.add(made); g.done = true; wake();
  await idle(); const eves = Object.keys(light).map(p => [light[p].eve, texture(`img/room/${n}-${p}-eve.webp`)]);
  for (const [u, t] of eves) { t.channel = 1; await t.loaded; u.value = t; } g.eve = true; wake();
  await idle(); picture('find');
}

/* only for shine: the light itself is in the pictures */
const sun = new THREE.DirectionalLight('#ffe2b8', 2.4); sun.position.set(-5.4, 4.5, 6.2); scene.add(sun);
// Where the lamp can be clicked: its shade and its arms.
const lamp = new THREE.Group(); for (const [x, y, w, h] of [[-.78, 2.2, .75, .8], [-.05, 1.05, .9, 2.1]]) { const b = new THREE.Mesh(new THREE.PlaneGeometry(w, h)); b.position.set(x, y, .2); b.material.visible = false; lamp.add(b); } lamp.position.set(3.5, 0, -.35); scene.add(lamp);

/* where the camera goes. at: a place on the screen in pixels of a 1920 by 1080 picture */
const at = (x, y) => V((x / 1920 - .5) * SW, CY + (.5 - y / 1080) * SH, -.55);
// p: looks at, d: distance, x and y: from the side and from above, s: moved in the window, e: evening, f: part of the screen that stays bright (head: the headline too), show: another picture on the monitor, dim: how much darker the rest gets
const stops = [
  { p: V(0, 1.06, 0), d: 9.7, x: 0, y: .7, s: 0, e: 0 },
  { p: at(560, 545), d: 4.35, x: -.6, y: .1, s: -.15, e: 0, head: 1, f: [44, 416, 1012, 972] },
  { p: at(769, 330), d: 5.1, x: .6, y: .12, s: .165, e: 0, f: [44, 192, 1494, 418] },
  { p: at(1252, 670), d: 3.2, x: .55, y: .1, s: .17, e: 0, f: [1010, 416, 1494, 972] },
  { p: at(960, 420), d: 4.3, x: -.5, y: .1, s: -.15, e: 0, f: [578, 22, 1344, 618], show: 'find', dim: .35 },
  { p: at(1692, 520), d: 3.7, x: .5, y: .1, s: .17, e: 0, f: [1500, 100, 1890, 968] },
  { p: at(1668, 985), d: 2.7, x: .7, y: .5, s: .16, e: 1, f: [1460, 976, 1884, 1062] },
  { p: V(0, 1.35, 0), d: 10.4, x: 1.4, y: .8, s: -.165, e: 0 }
];
// A phone shows all of the bright part, above the card, from the front.
const tan = Math.tan(cam.fov * Math.PI / 360), onPhone = (q, asp) => q.f ? Math.max((q.f[2] - q.f[0]) / 1920 * SW * 1.1 / asp, (q.f[3] - q.f[1]) / 1080 * SH * 1.1 / .55) / 2 / tan : q.d * 1.72 * Math.max(1, .46 / asp) * (asp > .6 ? .75 : 1);
const furnish = () => { lamp.position.set(...small ? [2.05, 0, -.98] : [3.5, 0, -.35]); lamp.scale.setScalar(small ? 1.42 : 1); room(small ? 'phone' : 'wide').catch(fail); };
const all = $('tourAll'), secs = [...all.children], cards = secs.slice(1).map(s => s.firstElementChild);
document.body.classList.add('pin'); // from now on the cards stay in place and fade
// Which section is in the middle of the window. It rests at whole numbers, so that the camera stops at each section.
let middles = [], bottom = 0; const measure = () => { middles = secs.map(e => { const r = e.getBoundingClientRect(); return r.top + scrollY + r.height / 2; }); bottom = all.getBoundingClientRect().bottom + scrollY; };
function chapter() {
  const m = innerHeight / 2 + scrollY, c = middles;
  if (m <= c[0]) return 0;
  for (let i = 0; i < c.length - 1; i++) if (m < c[i + 1]) return i + ease(((m - c[i]) / (c[i + 1] - c[i]) - .2) / .6);
  return c.length - 1;
}

/* themes: the monitor and the wall change together */
let theme = first, shown = first, wiping = false; const paint = new THREE.Color(themes[first][2]); wallColor.copy(paint); const pick = $('pick');
pick.innerHTML = Object.entries(themes).map(([n, [b, a]]) => `<button data-n="${n}" aria-pressed="${n == first}" style="--b:${b};--a:${a}"><i></i>${n[0].toUpperCase() + n.slice(1)}</button>`).join('');
pick.onclick = e => {
  const n = e.target.closest('button')?.dataset.n; if (!n || n == theme) return;
  theme = n; for (const b of pick.children) b.setAttribute('aria-pressed', b.dataset.n == n);
  picture(n); document.body.dataset.theme = n; wake();
};

/* the lamp, with its button or by clicking the lamp itself */
let lampOn = false; const lampButton = $('lamp'), ray = new THREE.Raycaster(), pointer = new THREE.Vector2(); let far = new THREE.Vector2(9, 9);
const toggle = () => { lampOn = !lampOn; lampButton.setAttribute('aria-pressed', lampOn); lampButton.textContent = lampOn ? 'Turn off lamp' : 'Turn on lamp'; wake(); };
lampButton.onclick = toggle;
const onLamp = e => { far.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / canvas.clientHeight * 2); ray.setFromCamera(far, cam); return ray.intersectObject(lamp, true).length > 0; };
secs[0].addEventListener('click', e => { if (e.target == secs[0] && onLamp(e)) toggle(); });
addEventListener('pointermove', e => { pointer.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / innerHeight * 2); if (e.target == secs[0]) secs[0].style.cursor = onLamp(e) ? 'pointer' : ''; if (!reduced) wake(); }, { passive: true });

const neutral = new THREE.Color(1, 1, 1);
let ch = 0, W = 0, H = 0, eve = 0, px = 0, py = 0, last = 0; const look = V();
// It draws only while something moves. A slow graphics card gets fewer pixels.
let running = false, resized = true, sharp = 1, pace = .016, count = 0;
function wake() { if (running || broken) return; running = true; last = 0; count = 0; requestAnimationFrame(frame); }
function size() {
  resized = false; W = canvas.clientWidth; H = canvas.clientHeight; if (!W || !H) return; const s = W < 761 || W <= H; if (s != small || !Object.keys(rooms).length) { small = s; furnish(); }
  renderer.setPixelRatio(Math.min(devicePixelRatio, W * H > 2.6e6 ? 1.25 : 2) * sharp); renderer.setSize(W, H, false); cam.aspect = W / H; cam.updateProjectionMatrix(); measure();
}
new ResizeObserver(() => { resized = true; if (canvas.clientWidth && (canvas.clientWidth < 761 || canvas.clientWidth <= canvas.clientHeight) != small) size(); wake(); }).observe(canvas);
new ResizeObserver(() => { measure(); wake(); }).observe(all);
addEventListener('scroll', wake, { passive: true });
function frame(now) {
  if (broken) return; const real = last ? (now - last) / 1000 : .016, dt = Math.min(.05, real); last = now; if (resized) size();
  const end = bottom - scrollY; cards.at(-1).style.display = end < 0 ? 'none' : ''; if (end < 0) { running = false; return; } // other sections cover the room
  pace += (real - pace) * .05; if (++count > 40 && pace > .026 && sharp > .6) { sharp *= .8; pace = .016; count = 0; resized = true; }

  const goal = chapter(); ch = document.body.classList.contains('ready') ? damp(ch, goal, 6, dt) : goal; const i = Math.min(stops.length - 2, Math.floor(ch)), f = ch - i, a = stops[i], b = stops[i + 1], n = k => mix(a[k], b[k], f), at = Math.round(ch);

  cards.forEach((c, k) => { const o = clamp(2.2 - Math.abs(ch - k - 1) * 6); c.style.opacity = o; c.style.visibility = o < .02 ? 'hidden' : 'visible'; });
  { const up = Math.max(0, innerHeight - end), c = cards.at(-1); c.style.transform = up ? `translateY(${-up}px)` : ''; } // the last card leaves with the room

  const u = face.uniforms, s = stops[at].f; u.dim.value = s ? clamp(1.6 - Math.abs(ch - at) * 4) * (stops[at].dim ?? 1) : 0; if (s) u.head.value = stops[at].head ?? 0, u.foc.value.set(s[0] / 1920, s[1] / 1080, s[2] / 1920, s[3] / 1080);
  const next = stops[at].show ?? theme; // the new picture moves over the old one
  if (next != shown && !wiping) { if (picture(next).done) { shown = next; u.b.value = pictures[next]; u.k.value = .001; wiping = true; if (next == theme) paint.set(themes[next][2]); } }
  if (wiping) { u.k.value = reduced ? 1 : Math.min(1, u.k.value + dt * 1.7); if (u.k.value >= 1) { u.a.value = u.b.value; u.k.value = 0; wiping = false; } }
  wallColor.lerp(paint, reduced ? 1 : 1 - Math.exp(-4 * dt));

  px = damp(px, reduced ? 0 : pointer.x, 3, dt); py = damp(py, reduced ? 0 : pointer.y, 3, dt);
  const asp = W / H, low = H < 760 && ch < 1 ? mix(1.06, 1, ch) : 1, fit = Math.max(1, 1.5 / asp) * low;
  look.lerpVectors(a.p, b.p, f); if (small) look.x = mix(...[a, b].map(q => q.f ? ((q.f[0] + q.f[2]) / 3840 - .5) * SW : q.p.x), f);
  const d = (small ? mix(onPhone(a, asp), onPhone(b, asp), f) : n('d') * fit) + Math.sin(f * Math.PI) * (i && i < 6 ? .7 : 0) * fit, calm = d / 9;
  cam.position.set(look.x + n('x') * (small ? .12 : 1) + px * .5 * calm, look.y + n('y') + (small ? 1.6 * clamp(1 - ch) : 0) + py * .25 * calm, look.z + d); cam.lookAt(look);
  cam.setViewOffset(W, H, small ? 0 : -n('s') * W, (small ? mix(-.235, .16, clamp(ch)) : (H < 760 ? -.235 : -.215) * clamp(1 - ch) - 26 / H * clamp(ch)) * H, W, H);

  const dusk = rooms[small ? 'phone' : 'wide']?.eve ? Math.max(n('e'), lampOn && ch < .6 ? 1 : 0) : 0; eve = damp(eve, dusk, 4, dt); document.body.classList.toggle('eve', eve > .45 && ch < .6);
  evening.value = eve; sun.intensity = 2.4 * (1 - eve); scene.environmentIntensity = mix(.62, .26, eve); for (const [m, k] of bulbs) m.emissiveIntensity = eve * k;
  bounce.value.copy(wallColor).multiplyScalar(1 / Math.max(.2, wallColor.r * .3 + wallColor.g * .55 + wallColor.b * .15)).lerp(neutral, .92); // a little of the colour of the wall on everything
  if (rooms[small ? 'phone' : 'wide']?.done) { renderer.render(scene, cam); document.body.classList.add('ready'); } // until then only the cards move
  const far = Math.max(Math.abs(ch - goal) * 5, reduced ? 0 : Math.abs(px - pointer.x), reduced ? 0 : Math.abs(py - pointer.y), Math.abs(eve - dusk), Math.abs(wallColor.r - paint.r), Math.abs(wallColor.g - paint.g), Math.abs(wallColor.b - paint.b));
  running = far > .001 || wiping || resized || (next != shown && !!pictures[next]?.done); if (running) requestAnimationFrame(frame);
}
size();
scene.environment = new THREE.PMREMGenerator(renderer).fromScene(new THREE.RoomEnvironment(), .03).texture;
wake();
