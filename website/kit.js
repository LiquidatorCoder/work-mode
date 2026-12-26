// Small helpers that all ten pages share: scroll chapters, the render loop, the copy button.
(() => {
  const W = window.WM = { shots: {} };
  W.reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  W.clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
  W.mix = (a, b, t) => a + (b - a) * t;
  W.ease = t => { t = W.clamp(t); return t * t * (3 - 2 * t); };
  W.damp = (a, b, k, dt) => W.reduced ? b : a + (b - a) * (1 - Math.exp(-k * dt));

  // Where the middle of the window is among the given sections: 1.5 is halfway between the second and the third.
  // With rest 0 it follows the scrolling exactly. Else it rests at whole numbers, so a camera that follows it stops at each section.
  W.chapter = (els, rest = .22) => {
    const m = innerHeight / 2, c = els.map(e => { const r = e.getBoundingClientRect(); return r.top + r.height / 2; });
    if (m <= c[0]) return 0;
    for (let i = 0; i < c.length - 1; i++) if (m < c[i + 1]) { const f = (m - c[i]) / (c[i + 1] - c[i]); return i + (rest ? W.ease((f - rest) / (1 - 2 * rest)) : f); }
    return c.length - 1;
  };

  // Text that stays in one place on the window and fades in when its section is the current one. The first section is left alone.
  W.pin = secs => {
    const cards = secs.slice(1).map(s => s.firstElementChild); document.body.classList.add('pin');
    return ch => cards.forEach((c, i) => {
      const last = i == cards.length - 1, o = W.clamp(2.2 - Math.abs(ch - i - 1) * 6); c.style.opacity = o; c.style.visibility = o < .02 ? 'hidden' : 'visible';
      if (last) c.style.marginTop = Math.min(0, secs[i + 1].getBoundingClientRect().bottom - innerHeight) * (innerWidth < 760 ? 0 : 1) + 'px', c.style.marginBottom = Math.max(0, innerHeight - secs[i + 1].getBoundingClientRect().bottom) + 'px';
    });
  };

  // The pointer from -1 to 1, y up.
  const p = W.pointer = { x: 0, y: 0, cx: 0, cy: 0, down: false, seen: false };
  const move = e => { p.cx = e.clientX; p.cy = e.clientY; p.x = e.clientX / innerWidth * 2 - 1; p.y = 1 - e.clientY / innerHeight * 2; p.seen = true; };
  addEventListener('pointermove', move, { passive: true });
  addEventListener('pointerdown', e => { move(e); p.down = true; }, { passive: true });
  for (const n of ['pointerup', 'pointercancel']) addEventListener(n, () => p.down = false, { passive: true });

  // Without WebGL the page still works as text.
  W.renderer = (THREE, canvas, opt = {}) => {
    try { return new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance', ...opt }); }
    catch (e) { document.documentElement.classList.add('nogl'); throw e; }
  };

  // Calls frame(dt, t) while the canvas is on screen. size(w, h) runs first and after each resize.
  W.run = (renderer, frame, size, maxRatio = 2) => {
    const c = renderer.domElement; let w = 0, h = 0, seen = true, last = 0, t = W.reduced ? 3 : 0;
    new IntersectionObserver(e => seen = e[e.length - 1].isIntersecting).observe(c);
    const tick = now => {
      requestAnimationFrame(tick); if (!seen) { last = now; return; }
      if (c.clientWidth !== w || c.clientHeight !== h) { w = c.clientWidth; h = c.clientHeight; if (!w || !h) return; renderer.setPixelRatio(Math.min(devicePixelRatio, w * h > 2.6e6 ? 1.25 : maxRatio)); renderer.setSize(w, h, false); size(w, h); }
      const dt = Math.min(.05, (now - last) / 1000 || .016); last = now; if (!W.reduced) t += dt; frame(dt, t);
    };
    requestAnimationFrame(tick);
  };

  addEventListener('DOMContentLoaded', () => {
    for (const b of document.querySelectorAll('[data-copy]')) {
      const name = b.textContent;
      b.addEventListener('click', async () => {
        const code = document.querySelector(b.dataset.copy);
        try { await navigator.clipboard.writeText(code.textContent); b.textContent = 'Copied'; }
        catch (e) { getSelection().selectAllChildren(code); b.textContent = 'Press Ctrl+C'; }
        setTimeout(() => b.textContent = name, 1800);
      });
    }
  });
})();
