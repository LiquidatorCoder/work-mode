// The room behind the first part of the page. The camera goes to one place for each section of <main>.
import * as THREE from './vendor/three.js';
const { RoundedBoxGeometry, RoomEnvironment } = THREE;
const $ = id => document.getElementById(id), V = (x, y, z) => new THREE.Vector3(x, y, z);
const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x)), mix = (a, b, t) => a + (b - a) * t, ease = t => (t = clamp(t), t * t * (3 - 2 * t));
const damp = (a, b, k, dt) => reduced ? b : a + (b - a) * (1 - Math.exp(-k * dt));

const canvas = $('gl'); let renderer;
try { renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' }); }
catch (e) { document.body.classList.add('flat'); throw e; } // without WebGL the page shows a still picture
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.12;
const scene = new THREE.Scene(), cam = new THREE.PerspectiveCamera(30, 1, .05, 80);
scene.environment = new THREE.PMREMGenerator(renderer).fromScene(new RoomEnvironment(), .04).texture;

/* helpers to build things */
const mats = {}, M = (c, r = .6, m = 0) => mats[c + r + m] ??= new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
const add = (g, geo, m, x = 0, y = 0, z = 0, rx = 0, ry = 0, rz = 0) => { const o = new THREE.Mesh(geo, typeof m == 'string' ? M(m) : m); o.position.set(x, y, z); o.rotation.set(rx, ry, rz); o.castShadow = o.receiveShadow = true; g.add(o); return o; };
const box = (w, h, d, r = .02) => new RoundedBoxGeometry(w, h, d, 4, Math.min(r, w / 2.01, h / 2.01, d / 2.01)), cyl = (a, b, h, n = 48) => new THREE.CylinderGeometry(a, b, h, n);
const group = (x, y, z, ry = 0) => { const g = new THREE.Group(); g.position.set(x, y, z); g.rotation.y = ry; scene.add(g); return g; };
const steel = M('#c9ccd1', .3, .9), white = '#fffaf4', ink = '#2a0f12';

/* oak for the desk, drawn once */
const wood = document.createElement('canvas'); wood.width = 2048; wood.height = 1024;
{
  const q = wood.getContext('2d'); q.fillStyle = '#c98f55'; q.fillRect(0, 0, 2048, 1024);
  let s = 9; const r = () => (s = s * 16807 % 2147483647) / 2147483647;
  for (let i = 0; i < 900; i++) {
    const y = r() * 1024, a = 2 + r() * 9, f = .001 + r() * .002, p = r() * 6;
    q.strokeStyle = `rgba(${r() < .6 ? '112,64,28' : '236,186,126'},${.04 + r() * .13})`; q.lineWidth = .6 + r() * 2.6; q.beginPath();
    for (let x = -20; x < 2080; x += 40) q.lineTo(x, y + Math.sin(x * f + p) * a + Math.sin(x * f * 3.1) * 2); q.stroke();
  }
}
const oak = new THREE.CanvasTexture(wood); oak.colorSpace = THREE.SRGBColorSpace; oak.anisotropy = 8;

/* room */
const wall = add(scene, new THREE.PlaneGeometry(40, 20), new THREE.MeshStandardMaterial({ color: '#f0704b', roughness: .95 }), 0, 4, -1.5); wall.castShadow = false;
const desk = add(scene, box(9.8, .16, 3.1, .03), new THREE.MeshStandardMaterial({ map: oak, roughness: .5 }), 0, -.08, .15);
for (const x of [-4.5, 4.5]) add(scene, box(.16, 4, 2.4, .03), '#fff1e2', x, -2.16, .1);

/* monitor: the picture is 16 to 9 */
const SW = 3.84, SH = 2.16, CY = 1.62, mon = group(0, 0, -.55), shell = M('#17181b', .45, .3);
add(mon, box(SW + .1, SH + .1, .09, .035), shell, 0, CY, -.05); add(mon, box(1.7, 1.1, .16, .08), M('#1f2125', .5, .3), 0, CY, -.15);
add(mon, box(.34, 1.5, .1, .04), steel, 0, .75, -.2); add(mon, box(1.35, .035, .85, .016), steel, 0, .018, -.05);
const themes = { // name: background, accent, wall
  dark: ['#0d0f12', '#00cc6a', '#f0704b'], black: ['#000000', '#2dc8be', '#2f9c94'], midnight: ['#0d1324', '#5ca0ff', '#4a7fe0'],
  plum: ['#19101f', '#b48cff', '#a36fe0'], light: ['#f6f7f9', '#008446', '#ff8fa3'], paper: ['#f3ede2', '#0d7670', '#e3a63c']
};
const loader = new THREE.TextureLoader(), pictures = {};
const picture = (name, done) => pictures[name] ? done?.() : (pictures[name] = loader.load(`img/${name}.png`, t => { t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 16; renderer.initTexture(t); t.done = true; done?.(); }, undefined, () => pictures[name] = null));
picture('dark', () => { document.body.classList.add('ready'); });
// Shows picture a, or b up to k of the width. What is outside of the focus gets darker.
const face = new THREE.ShaderMaterial({
  uniforms: { a: { value: pictures.dark }, b: { value: pictures.dark }, k: { value: 0 }, dim: { value: 0 }, head: { value: 0 }, foc: { value: new THREE.Vector4(0, 0, 1, 1) } },
  vertexShader: 'varying vec2 u;void main(){u=uv;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}',
  fragmentShader: `uniform sampler2D a,b;uniform float k,dim,head;uniform vec4 foc;varying vec2 u;
  void main(){vec3 c=(k>0.&&u.x<k)?texture2D(b,u).rgb:texture2D(a,u).rgb;
  float o=max(max(foc.x-u.x,u.x-foc.z),max(foc.y-(1.-u.y),(1.-u.y)-foc.w));if(head>.5&&u.x<.6&&u.y>.82&&u.y<.905)o=0.;c=mix(c,c*.3,dim*smoothstep(0.,.012,o));
  gl_FragColor=vec4(c,1.);
  #include <colorspace_fragment>
  }`
});
const screen = new THREE.Mesh(new THREE.PlaneGeometry(SW, SH), face); screen.position.set(0, CY, .002); mon.add(screen);

/* keyboard, mouse, mat */
add(scene, box(4.1, .02, 1.25, .01), M('#2f4a43', .95), .25, .012, .98);
const kb = group(-.25, .03, 1, .02); add(kb, box(2.1, .08, .78, .035), M('#f4efe9', .5), 0, .04, 0);
{
  const list = []; for (let r = 0; r < 5; r++) for (let c = 0; c < 15; c++) if (!(r == 4 && c > 3 && c < 10)) list.push([c, r]);
  const k = new THREE.InstancedMesh(box(.118, .07, .118, .022), new THREE.MeshStandardMaterial({ roughness: .55 }), list.length), m = new THREE.Matrix4(), col = new THREE.Color();
  list.forEach(([c, r], i) => { m.setPosition(-.945 + c * .135, .105, -.27 + r * .135); k.setMatrixAt(i, m); k.setColorAt(i, col.set(r == 0 && c == 0 ? '#00cc6a' : c == 0 || c > 12 || r == 4 ? '#e8623f' : white)); });
  k.castShadow = k.receiveShadow = true; kb.add(k); add(kb, box(.8, .07, .118, .022), white, 0, .105, .27);
}
{ const g = new THREE.SphereGeometry(.17, 40, 24, 0, 6.3, 0, 1.571); g.scale(.78, .72, 1.25); add(scene, g, M(white, .4), 1.42, .025, 1.02, 0, -.1).add(new THREE.Mesh(cyl(.02, .02, .05, 16).rotateZ(Math.PI / 2), M(ink))); scene.children.at(-1).children[0].position.set(0, .113, -.1); }

/* phone on a stand, with the app that the emulator shows */
{
  const g = group(2.66, 0, .25, -.36); add(g, box(.5, .04, .5, .02), steel, 0, .02, 0); add(g, box(.16, .7, .05, .02), steel, 0, .33, -.16, -.24);
  const p = new THREE.Group(); p.position.set(0, .7, 0); p.rotation.x = -.24; g.add(p); add(p, box(.64, 1.33, .07, .035), M('#17181b', .35, .4));
  const t = loader.load('img/app.jpg'); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8;
  const s = new THREE.Shape(), w = .29, h = .63, r = .05; s.moveTo(-w + r, -h); s.lineTo(w - r, -h); s.absarc(w - r, -h + r, r, -Math.PI / 2, 0); s.lineTo(w, h - r); s.absarc(w - r, h - r, r, 0, Math.PI / 2); s.lineTo(-w + r, h); s.absarc(-w + r, h - r, r, Math.PI / 2, Math.PI); s.lineTo(-w, -h + r); s.absarc(-w + r, -h + r, r, Math.PI, Math.PI * 1.5);
  const geo = new THREE.ShapeGeometry(s, 12), uv = geo.attributes.uv; for (let i = 0; i < uv.count; i++) uv.setXY(i, uv.getX(i) / w / 2 + .5, uv.getY(i) / h / 2 + .5);
  const m = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: t, toneMapped: false })); m.position.z = .037; p.add(m);
}

/* mug, books, plant */
{ const g = group(-1.98, 0, 1.05, .7), o = M('#1f6f63', .35), pts = [[0, 0], [.2, 0], [.225, .03], [.23, .44], [.205, .445], [.2, .06], [0, .05]].map(p => new THREE.Vector2(...p)); add(g, new THREE.LatheGeometry(pts, 48), o); add(g, cyl(.2, .2, .01), M('#3a1a10', .15), 0, .39); add(g, new THREE.TorusGeometry(.12, .03, 14, 32, 3.4), o, .22, .23, 0, 0, 0, -1.7); }
{
  const g = group(-3.1, 0, .12, .12);
  [['#f7c948', 1.15, .17, .8], ['#2458c6', 1.05, .13, .76], ['#fff6ea', .96, .19, .7]].forEach(([c, w, h, d], i) => { const y = [.085, .235, .395][i]; add(g, box(w, h, d, .015), c, i * .03, y, 0, 0, i * .09); add(g, box(w - .04, h - .04, d, .01), '#fff', i * .03 + .012, y, .012, 0, i * .09); });
  const pot = group(-3.1, .49, .1); add(pot, cyl(.27, .2, .4), white, 0, .2); add(pot, cyl(.24, .24, .02), '#3a2417', 0, .39);
  const leaf = new THREE.SphereGeometry(.5, 20, 12), p = leaf.attributes.position;
  for (let i = 0; i < p.count; i++) { const y = p.getY(i) + .5, w = Math.sin(clamp(y) * Math.PI) ** .8; p.setXYZ(i, p.getX(i) * .55 * (.35 + w * .65), y * 1.1, p.getZ(i) * .07 + y * y * .32); } leaf.computeVertexNormals();
  const green = [M('#2f8f4f', .55), M('#1f7242', .55), M('#4bab5c', .55)];
  for (let i = 0; i < 15; i++) { const h = new THREE.Group(); h.position.y = .4; h.rotation.y = i * 2.4; add(h, leaf, green[i % 3], 0, 0, .02, .12 + (i / 15) * .75).scale.setScalar(1.05 - i * .025); pot.add(h); }
}

/* lamp */
const lamp = group(3.5, 0, -.35), yellow = M('#f7c948', .35, .1);
add(lamp, cyl(.32, .34, .06), yellow, 0, .03); add(lamp, cyl(.025, .025, 1.55, 16), yellow, .1, .78, 0, 0, 0, -.13); add(lamp, cyl(.025, .025, 1.25, 16), yellow, -.28, 1.95, .12, .2, 0, 1.0); add(lamp, new THREE.SphereGeometry(.05), yellow, .2, 1.55);
add(lamp, new THREE.CylinderGeometry(.09, .34, .42, 48, 1, true), new THREE.MeshStandardMaterial({ color: '#f7c948', roughness: .35, side: THREE.DoubleSide }), -.86, 2.18, .28, 0, 0, -.35);
const bulb = new THREE.MeshStandardMaterial({ color: '#fff', emissive: '#ffca7a', emissiveIntensity: 0 }); add(lamp, new THREE.SphereGeometry(.12, 24, 16), bulb, -.88, 2.05, .28).castShadow = false;
const lampLight = new THREE.SpotLight('#ffbe73', 0, 9, 1.0, .7, 1.4); lampLight.position.set(2.6, 2.15, 0); lampLight.target.position.set(2.25, 0, .5); scene.add(lampLight, lampLight.target);
const lampGlow = new THREE.PointLight('#ffae5c', 0, 7, 1.6); lampGlow.position.set(2.5, 2.3, -.5); scene.add(lampGlow);

/* pictures on the wall */
{
  const frame = (x, y, w, h, c, draw) => { add(scene, box(w, h, .06, .01), M(white, .5), x, y, -1.45); const g = group(x, y, -1.415); add(g, new THREE.PlaneGeometry(w - .16, h - .16), c); draw(g); };
  frame(-3.2, 2.45, 1.15, 1.5, '#1f6f63', g => { add(g, new THREE.CircleGeometry(.24, 40), '#f7c948', .1, .28, .004); add(g, new THREE.CircleGeometry(.495, 40, 0, Math.PI), '#e8623f', 0, -.66, .006); });
  frame(3.35, 3.05, 1.3, .95, '#f7c948', g => { for (let i = 0; i < 3; i++) { const h = .22 + i * .15; add(g, new THREE.PlaneGeometry(.2, h), ink, -.28 + i * .28, -.24 + h / 2, .004); } });
}

/* sunshine through a window that is just out of sight */
const sun = new THREE.DirectionalLight('#ffe2b8', 5.5); sun.position.set(-5.2, 5.6, 5.4); sun.target.position.set(.2, 1.1, -.8); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); sun.shadow.normalBias = .02; sun.shadow.radius = 3; Object.assign(sun.shadow.camera, { left: -6, right: 6, top: 5, bottom: -5, near: .5, far: 16 }); scene.add(sun, sun.target);
{
  const w = group(0, 0, 0); w.position.copy(sun.position).lerp(sun.target.position, .3); w.lookAt(sun.target.position);
  const m = new THREE.MeshBasicMaterial({ colorWrite: false, depthWrite: false }), bar = (a, c, x, y) => add(w, new THREE.BoxGeometry(a, c, .05), m, x, y).receiveShadow = false;
  bar(14, 4, 0, 4.05); bar(14, 4, 0, -4.35); bar(4, 14, -5.1, 0); bar(4, 14, 5.1, 0); bar(.13, 6, -1.03, 0); bar(.13, 6, 1.03, 0); bar(8, .11, 0, .1);
}
const fill = new THREE.HemisphereLight('#ffe8d6', '#a04a30', 1.1); scene.add(fill);
const glow = new THREE.PointLight('#9fb8ff', 0, 6, 1.6); glow.position.set(0, 1.5, .5); scene.add(glow); // from the monitor at night

/* where the camera goes. at: a place on the screen in pixels of a 1920 by 1080 picture */
const at = (x, y) => V((x / 1920 - .5) * SW, CY + (.5 - y / 1080) * SH, -.55);
// p: looks at, d: distance, x and y: from the side and from above, s: moved in the window, e: evening, f: part of the screen that stays bright (head: the headline too), show: another picture on the monitor
const stops = [
  { p: V(0, 1.06, 0), d: 9.7, x: 0, y: .7, s: 0, e: 0 },
  { p: at(560, 545), d: 4.35, x: -.6, y: .1, s: -.15, e: 0, head: 1, f: [44, 416, 1012, 972] },
  { p: at(769, 330), d: 5.1, x: .6, y: .12, s: .165, e: 0, f: [44, 192, 1494, 418] },
  { p: at(1252, 670), d: 3.2, x: .55, y: .1, s: .17, e: 0, f: [1010, 416, 1494, 972] },
  { p: at(960, 420), d: 4.3, x: -.5, y: .1, s: -.15, e: 0, f: [578, 22, 1344, 618], show: 'find' },
  { p: at(1692, 520), d: 3.7, x: .5, y: .1, s: .17, e: 0, f: [1500, 100, 1890, 968] },
  { p: at(1668, 985), d: 2.7, x: 1.1, y: .5, s: .16, e: 1, f: [1460, 976, 1884, 1062] },
  { p: V(0, 1.35, 0), d: 10.4, x: 1.4, y: .8, s: -.165, e: 0 }
];
// A phone shows all of the bright part, above the card, from the front.
const tan = Math.tan(cam.fov * Math.PI / 360), onPhone = (q, asp) => q.f ? Math.max((q.f[2] - q.f[0]) / 1920 * SW * 1.1 / asp, (q.f[3] - q.f[1]) / 1080 * SH * 1.1 / .55) / 2 / tan : q.d * 1.72 * Math.max(1, .46 / asp) * (asp > .6 ? .75 : 1);
const spot = lamp.position.clone();
function furnish() { // the lamp looks over the monitor on a phone, and the desk comes closer
  lamp.position.copy(small ? V(2.05, 0, -.98) : spot); lamp.scale.setScalar(small ? 1.42 : 1); desk.scale.z = small ? 2 : 1; desk.position.z = small ? 1.7 : .15;
  lampLight.position.set(small ? .8 : 2.6, small ? 2.9 : 2.15, small ? -.5 : 0); lampLight.target.position.x = small ? .7 : 2.25; lampGlow.position.set(small ? .8 : 2.5, small ? 3 : 2.3, small ? -.6 : -.5);
}
const all = $('tourAll'), secs = [...all.children], cards = secs.slice(1).map(s => s.firstElementChild);
document.body.classList.add('pin'); // from now on the cards stay in place and fade
// Which section is in the middle of the window. It rests at whole numbers, so that the camera stops at each section.
function chapter() {
  const m = innerHeight / 2, c = secs.map(e => { const r = e.getBoundingClientRect(); return r.top + r.height / 2; });
  if (m <= c[0]) return 0;
  for (let i = 0; i < c.length - 1; i++) if (m < c[i + 1]) return i + ease(((m - c[i]) / (c[i + 1] - c[i]) - .2) / .6);
  return c.length - 1;
}

/* themes: the monitor and the wall change together */
let theme = 'dark', shown = 'dark', wiping = false; const paint = new THREE.Color(themes.dark[2]), pick = $('pick');
pick.innerHTML = Object.entries(themes).map(([n, [b, a]]) => `<button data-n="${n}" aria-pressed="${n == 'dark'}" style="--b:${b};--a:${a}"><i></i>${n[0].toUpperCase() + n.slice(1)}</button>`).join('');
pick.onclick = e => {
  const n = e.target.closest('button')?.dataset.n; if (!n || n == theme) return;
  theme = n; for (const b of pick.children) b.setAttribute('aria-pressed', b.dataset.n == n);
  picture(n);
};

/* the lamp, with its button or by clicking the lamp itself */
let lampOn = false; const lampButton = $('lamp'), ray = new THREE.Raycaster(), pointer = new THREE.Vector2(); let far = new THREE.Vector2(9, 9);
const toggle = () => { lampOn = !lampOn; lampButton.setAttribute('aria-pressed', lampOn); lampButton.textContent = lampOn ? 'Turn off the lamp' : 'Turn on the lamp'; };
lampButton.onclick = toggle;
const onLamp = e => { far.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / canvas.clientHeight * 2); ray.setFromCamera(far, cam); return ray.intersectObject(lamp, true).length > 0; };
secs[0].addEventListener('click', e => { if (e.target == secs[0] && onLamp(e)) toggle(); });
addEventListener('pointermove', e => { pointer.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / innerHeight * 2); if (e.target == secs[0]) secs[0].style.cursor = onLamp(e) ? 'pointer' : ''; }, { passive: true });

let ch = chapter(), W = 0, H = 0, small = false, eve = 0, px = 0, py = 0, last = 0; const look = V(), night = new THREE.Color('#6d7dff'), day = new THREE.Color('#ffe8d6');
function frame(now) {
  requestAnimationFrame(frame); const dt = Math.min(.05, (now - last) / 1000 || .016); last = now;
  const end = all.getBoundingClientRect().bottom; cards.at(-1).style.display = end < 0 ? 'none' : ''; if (end < 0) return; // other sections cover the room
  if (canvas.clientWidth != W || canvas.clientHeight != H) {
    W = canvas.clientWidth; H = canvas.clientHeight; if (!W || !H) return; small = W < 761 || W <= H; furnish();
    renderer.setPixelRatio(Math.min(devicePixelRatio, W * H > 2.6e6 ? 1.25 : 2)); renderer.setSize(W, H, false); cam.aspect = W / H; cam.updateProjectionMatrix();
  }
  ch = damp(ch, chapter(), 6, dt); const i = Math.min(stops.length - 2, Math.floor(ch)), f = ch - i, a = stops[i], b = stops[i + 1], n = k => mix(a[k], b[k], f), at = Math.round(ch);

  cards.forEach((c, k) => { const o = clamp(2.2 - Math.abs(ch - k - 1) * 6); c.style.opacity = o; c.style.visibility = o < .02 ? 'hidden' : 'visible'; });
  { const up = Math.max(0, innerHeight - end), c = cards.at(-1); c.style.transform = up ? `translateY(${-up}px)` : ''; } // the last card leaves with the room

  const u = face.uniforms, s = stops[at].f; u.dim.value = s ? clamp(1.6 - Math.abs(ch - at) * 4) : 0; if (s) u.head.value = stops[at].head ?? 0, u.foc.value.set(s[0] / 1920, s[1] / 1080, s[2] / 1920, s[3] / 1080);
  const next = stops[at].show ?? theme; // the new picture moves over the old one
  if (next != shown && !wiping) { picture(next); if (pictures[next]?.done) { shown = next; u.b.value = pictures[next]; u.k.value = .001; wiping = true; if (next == theme) paint.set(themes[next][2]); } }
  if (wiping) { u.k.value = reduced ? 1 : Math.min(1, u.k.value + dt * 1.7); if (u.k.value >= 1) { u.a.value = u.b.value; u.k.value = 0; wiping = false; } }
  wall.material.color.lerp(paint, reduced ? 1 : 1 - Math.exp(-4 * dt));

  px = damp(px, reduced ? 0 : pointer.x, 3, dt); py = damp(py, reduced ? 0 : pointer.y, 3, dt);
  const asp = W / H, low = H < 760 && ch < 1 ? mix(1.06, 1, ch) : 1, fit = Math.max(1, 1.5 / asp) * low;
  look.lerpVectors(a.p, b.p, f); if (small) look.x = mix(...[a, b].map(q => q.f ? ((q.f[0] + q.f[2]) / 3840 - .5) * SW : q.p.x), f);
  const d = (small ? mix(onPhone(a, asp), onPhone(b, asp), f) : n('d') * fit) + Math.sin(f * Math.PI) * (i && i < 6 ? .7 : 0) * fit, calm = d / 9;
  cam.position.set(look.x + n('x') * (small ? .12 : 1) + px * .5 * calm, look.y + n('y') + (small ? 1.6 * clamp(1 - ch) : 0) + py * .25 * calm, look.z + d); cam.lookAt(look);
  cam.setViewOffset(W, H, small ? 0 : -n('s') * W, (small ? mix(-.22, .16, clamp(ch)) : (H < 760 ? -.235 : -.215) * clamp(1 - ch) - 26 / H * clamp(ch)) * H, W, H);

  eve = damp(eve, Math.max(n('e'), lampOn && ch < .6 ? 1 : 0), 4, dt); document.body.classList.toggle('eve', eve > .45 && ch < .6);
  sun.intensity = mix(5.5, .12, eve); fill.intensity = mix(1.1, .2, eve); fill.color.copy(day).lerp(night, eve); scene.environmentIntensity = mix(.42, .1, eve);
  lampLight.intensity = eve * 34; lampGlow.intensity = eve * 5; bulb.emissiveIntensity = eve * 5; glow.intensity = eve * 3;
  renderer.render(scene, cam);
}
requestAnimationFrame(frame);
