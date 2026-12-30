// The parts of the page that don't need WebGL: the bar at the top, the copy button and the three keys.
const bar = () => document.body.classList.toggle('bar', scrollY > innerHeight * .55);
addEventListener('scroll', bar, { passive: true }); bar();

const copy = document.getElementById('copy');
copy.onclick = async () => {
  const code = document.getElementById('cmd');
  try { await navigator.clipboard.writeText(code.textContent); copy.textContent = 'Copied'; }
  catch (e) { getSelection().selectAllChildren(code); copy.textContent = 'Press Ctrl+C'; }
  setTimeout(() => copy.textContent = 'Copy command', 1800);
};

// It installs on a PC, so a phone gets a way to send the page there.
const send = document.getElementById('send');
if (navigator.share && matchMedia('(pointer: coarse)').matches) { send.hidden = false; send.onclick = () => navigator.share({ title: document.title, url: location.href.split('#')[0] }).catch(() => {}); }

// The drawn keys go down with the real ones, and once by themselves when they come into view.
const keys = [...document.querySelectorAll('kbd')], names = ['control', 'alt', 'd'];
for (const [type, down] of [['keydown', true], ['keyup', false]]) addEventListener(type, e => { const i = names.indexOf(e.key.toLowerCase()); if (i >= 0) keys[i].classList.toggle('down', down); });
addEventListener('blur', () => keys.forEach(k => k.classList.remove('down')));
if (!matchMedia('(prefers-reduced-motion: reduce)').matches) new IntersectionObserver(([e], o) => {
  if (!e.isIntersecting) return; o.disconnect();
  keys.forEach((k, i) => setTimeout(() => k.classList.add('down'), 350 + i * 170)); setTimeout(() => keys.forEach(k => k.classList.remove('down')), 1150);
}, { threshold: .8 }).observe(document.querySelector('.keys'));
