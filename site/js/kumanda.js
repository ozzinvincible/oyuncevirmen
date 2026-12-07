// Oyun Çevirmen — arka plandaki etkileşimli kumanda.
// Katmanlı SVG + CSS 3B: kütüphane yok, dışarıya istek yok. Sayfa boyunca kaydırmayla dolaşır,
// fareye göre eğilir, sol çubuk imleci izler, sağ çubuk kaydırma hızını; tıklayınca bir tuş basılır.
(() => {
  const host = document.getElementById('kumanda');
  if (!host) return;
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const NS = 'http://www.w3.org/2000/svg';
  const VB = '0 0 600 420';

  const BODY = 'M300 92C360 92 400 88 440 96C500 108 528 150 548 222C566 288 580 344 548 362C520 378 488 358 466 330' +
    'C446 304 424 286 396 284L204 284C176 286 154 304 134 330C112 358 80 378 52 362C20 344 34 288 52 222' +
    'C72 150 100 108 160 96C200 88 240 92 300 92Z';

  // Bir katman: aynı görüş kutusunda, verilen derinlikte duran SVG. "fly" parçalara ayrılırken gideceği yön
  // (x, y: görüş kutusu biriminde, z: piksel, r: dönüş derecesi).
  const parts = [];
  const layer = (z, html, cls = '', fly = { x: 0, y: 0, z: 0, r: 0 }) => {
    const s = document.createElementNS(NS, 'svg');
    s.setAttribute('viewBox', VB);
    s.setAttribute('class', 'k-layer ' + cls);
    s.style.transform = `translateZ(${z}px)`;
    s.innerHTML = html;
    host.appendChild(s);
    parts.push({ el: s, z, fly });
    return s;
  };

  const defs = `<defs>
    <linearGradient id="kBody" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#1d2531"/><stop offset=".55" stop-color="#131922"/><stop offset="1" stop-color="#0b0f14"/></linearGradient>
    <linearGradient id="kRim" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#63f5d2" stop-opacity=".9"/><stop offset=".5" stop-color="#7aa2ff" stop-opacity=".35"/><stop offset="1" stop-color="#8b5cf6" stop-opacity=".9"/></linearGradient>
    <linearGradient id="kBar" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#2fd3a8"/><stop offset="1" stop-color="#8b5cf6"/></linearGradient>
    <radialGradient id="kCap" cx=".4" cy=".35" r=".75"><stop offset="0" stop-color="#3a4656"/><stop offset=".7" stop-color="#1a212b"/><stop offset="1" stop-color="#0d1117"/></radialGradient>
    <radialGradient id="kShine" cx=".3" cy="0" r="1"><stop offset="0" stop-color="#fff" stop-opacity=".16"/><stop offset=".6" stop-color="#fff" stop-opacity="0"/></radialGradient>
  </defs>`;

  // Kalınlık: gövdenin koyu kopyaları arkaya doğru dizilir.
  for (let i = 7; i >= 1; i--) layer(-i * 2.2, `<path d="${BODY}" fill="#06080b" stroke="#0e141b" stroke-width="2"/>`, '',
    { x: 0, y: i * 6, z: -i * 26, r: 0 });
  // Omuz tuşları (gövdenin arkasında, biraz yukarıda).
  layer(-6, `${defs}<path d="M120 112C140 84 196 76 232 84L236 100C200 94 150 100 128 120Z" fill="#1a212b" stroke="#2a3542" stroke-width="2"/>
    <path d="M480 112C460 84 404 76 368 84L364 100C400 94 450 100 472 120Z" fill="#1a212b" stroke="#2a3542" stroke-width="2"/>`, '',
    { x: 0, y: -70, z: -120, r: 0 });
  // Gövde yüzü.
  layer(0, `${defs}<path d="${BODY}" fill="url(#kBody)"/><path d="${BODY}" fill="url(#kShine)"/>
    <path d="${BODY}" fill="none" stroke="url(#kRim)" stroke-width="2.4" class="k-rim"/>
    <circle cx="215" cy="228" r="44" fill="#0a0d12" stroke="#222b36" stroke-width="2"/>
    <circle cx="385" cy="228" r="44" fill="#0a0d12" stroke="#222b36" stroke-width="2"/>
    <circle cx="150" cy="166" r="50" fill="#0e1218" opacity=".9"/>
    <circle cx="450" cy="166" r="50" fill="#0e1218" opacity=".9"/>`, '', { x: 0, y: 0, z: 0, r: 0 });
  // Orta ışık çubuğu ve küçük tuşlar.
  layer(8, `${defs}<rect x="246" y="118" width="108" height="40" rx="14" fill="#0b0f14" stroke="#273140" stroke-width="2"/>
    <rect x="252" y="124" width="96" height="28" rx="10" fill="url(#kBar)" class="k-bar"/>
    <text x="300" y="144" text-anchor="middle" font-family="Segoe UI, system-ui, sans-serif" font-weight="800" font-size="17" fill="#04140f" letter-spacing="1">TR</text>
    <rect x="252" y="184" width="26" height="11" rx="5.5" fill="#2a3542"/><rect x="322" y="184" width="26" height="11" rx="5.5" fill="#2a3542"/>`, '',
    { x: 0, y: -60, z: 140, r: 0 });
  // Yön tuşları.
  layer(12, `<g fill="#202935" stroke="#344152" stroke-width="2">
      <path d="M139 128h22v26h26v22h-26v26h-22v-26h-26v-22h26z" rx="4"/></g>
    <g fill="#5d6b7d"><path d="M150 134l-6 8h12z"/><path d="M150 198l-6-8h12z"/><path d="M118 165l8-6v12z"/><path d="M182 165l-8-6v12z"/></g>`, 'k-dpad',
    { x: -90, y: -40, z: 170, r: -25 });
  // Yüz tuşları: kendi renkli ışıkları; hiçbir markanın simgesi yok.
  const face = [
    { x: 450, y: 134, c: '#2fd3a8' }, { x: 482, y: 166, c: '#f472b6' },
    { x: 450, y: 198, c: '#3b82f6' }, { x: 418, y: 166, c: '#f5b83d' },
  ];
  const faceLayer = layer(14, face.map((b, i) =>
    `<g class="k-btn" data-i="${i}" style="--c:${b.c};transform-origin:${b.x}px ${b.y}px">
       <circle cx="${b.x}" cy="${b.y}" r="16" fill="#151b23" stroke="${b.c}" stroke-width="2.5"/>
       <circle cx="${b.x}" cy="${b.y}" r="6" fill="${b.c}" class="k-led"/>
     </g>`).join(''), '', { x: 90, y: -40, z: 180, r: 25 });
  const buttons = [...faceLayer.querySelectorAll('.k-btn')];
  // Çubuk tabanları ve başlıkları (en önde, imleçle hareket eder).
  layer(16, `${defs}<circle cx="215" cy="228" r="34" fill="#141a22" stroke="#2b3644" stroke-width="2"/>
    <circle cx="385" cy="228" r="34" fill="#141a22" stroke="#2b3644" stroke-width="2"/>`, '',
    { x: 0, y: 40, z: 110, r: 0 });
  const capL = layer(28, `${defs}<g class="k-cap"><circle cx="215" cy="228" r="27" fill="url(#kCap)" stroke="#3d4a5c" stroke-width="2"/>
    <circle cx="215" cy="228" r="18" fill="none" stroke="#2fd3a8" stroke-opacity=".55" stroke-width="2"/></g>`, '',
    { x: -60, y: 70, z: 260, r: -40 }).querySelector('.k-cap');
  const capR = layer(28, `${defs}<g class="k-cap"><circle cx="385" cy="228" r="27" fill="url(#kCap)" stroke="#3d4a5c" stroke-width="2"/>
    <circle cx="385" cy="228" r="18" fill="none" stroke="#8b5cf6" stroke-opacity=".6" stroke-width="2"/></g>`, '',
    { x: 60, y: 70, z: 260, r: 40 }).querySelector('.k-cap');

  // ---- Hareket ----
  let mx = .5, my = .4, lastY = scrollY, vel = 0, hover = false;
  const cur = { rx: 0, ry: 0, rz: 0, x: 0, y: 0, s: 1, lx: 0, ly: 0, rx2: 0, ry2: 0 };
  addEventListener('pointermove', e => { mx = e.clientX / innerWidth; my = e.clientY / innerHeight; }, { passive: true });
  document.addEventListener('pointerover', e => { hover = !!e.target.closest?.('.btn, .tabs button, summary'); });

  const press = i => {
    const b = buttons[i];
    b.classList.remove('press'); void b.getBBox(); b.classList.add('press');
    setTimeout(() => b.classList.remove('press'), 380);
  };
  addEventListener('pointerdown', () => press(Math.floor(Math.random() * buttons.length)), { passive: true });

  const lerp = (a, b, k) => a + (b - a) * k;
  const docH = () => Math.max(1, document.documentElement.scrollHeight - innerHeight);
  let beat = 0;

  const frame = t => {
    const p = Math.min(1, scrollY / docH());
    vel = lerp(vel, scrollY - lastY, .2); lastY = scrollY;
    const narrow = innerWidth < 760;
    // Sayfa boyunca bir sağa bir sola süzülür; en altta (indir) ortaya gelir.
    const end = Math.max(0, (p - .86) / .14);
    const sway = Math.sin(p * Math.PI * 3.2 + .6);
    const tx = lerp(sway * (narrow ? 18 : 30), 0, end);            // vw
    const ty = lerp(Math.cos(p * Math.PI * 2) * 6, -4, end);        // vh
    const spin = p * 360 * 1.15;
    const trg = {
      rx: lerp(22 - (my - .5) * 26 + Math.sin(p * 9) * 8, 14 - (my - .5) * 16, end),
      ry: lerp(spin * .32 - 20 + (mx - .5) * 40, (mx - .5) * 30, end),
      rz: lerp(sway * 10 + vel * .05, 0, end),
      x: tx, y: ty, s: lerp(narrow ? .78 : 1, narrow ? .9 : 1.12, end),
    };
    // Parçalara ayrılma: girişte birleşik, sayfanın ortasında dağınık, en altta yeniden birleşik.
    const ex = Math.max(0, Math.min(1, (p - .06) / .22)) * (1 - end);
    cur.e = lerp(cur.e ?? 0, ex, reduce ? 1 : .08);
    const e = cur.e * cur.e * (3 - 2 * cur.e);
    for (const q of parts) {
      const drift = Math.sin(t / 1400 + q.z * .07) * 6 * e;
      q.el.style.transform = `translate3d(${(q.fly.x * e / 6).toFixed(2)}%, ${((q.fly.y * e + drift) / 4.2).toFixed(2)}%, ${(q.z + q.fly.z * e).toFixed(1)}px)` +
        ` rotateZ(${(q.fly.r * e).toFixed(2)}deg)`;
    }
    host.classList.toggle('apart', e > .35);
    const k = reduce ? 1 : .075;
    for (const key of ['rx', 'ry', 'rz', 'x', 'y', 's']) cur[key] = lerp(cur[key], trg[key], k);
    host.style.transform = `translate(-50%, -50%) translate3d(${cur.x}vw, ${cur.y}vh, 0) scale(${cur.s})` +
      ` rotateX(${cur.rx}deg) rotateY(${cur.ry}deg) rotateZ(${cur.rz}deg)`;
    // Sol çubuk imlece, sağ çubuk kaydırma hızına doğru eğilir.
    cur.lx = lerp(cur.lx, (mx - .5) * 22, .15); cur.ly = lerp(cur.ly, (my - .5) * 22, .15);
    cur.rx2 = lerp(cur.rx2, Math.sin(t / 900) * 4, .1); cur.ry2 = lerp(cur.ry2, Math.max(-11, Math.min(11, vel * .5)), .15);
    capL.setAttribute('transform', `translate(${cur.lx} ${cur.ly})`);
    capR.setAttribute('transform', `translate(${cur.rx2} ${cur.ry2})`);
    // Düğmenin üstündeyken ya da en alttayken tuşlar sırayla yanar.
    if ((hover || end > .6) && t - beat > 260) { beat = t; press(Math.floor(t / 260) % buttons.length); }
    host.style.setProperty('--glow', (.35 + end * .45 + (hover ? .2 : 0)).toFixed(2));
    if (!reduce) requestAnimationFrame(frame);
  };
  requestAnimationFrame(frame);
  if (reduce) addEventListener('scroll', () => requestAnimationFrame(frame), { passive: true });
})();
