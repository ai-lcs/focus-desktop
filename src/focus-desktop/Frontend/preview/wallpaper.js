(() => {
  const bridge = window.chrome?.webview;
  if (!bridge || location.search === '?settings') return;

  const sky = document.getElementById('sky');
  const photo = document.getElementById('photo');
  let timer,
    request = 0,
    sent;

  async function render(version) {
    const { width, height, x, y } = sky.getBoundingClientRect();
    if (!width || !height) return;
    const css = getComputedStyle(sky);
    const scene = document.body.classList.contains('hasPhoto') ? 'choose' : document.body.dataset.scene;
    const frost = parseFloat(css.getPropertyValue('--frost')) || 28;
    const shade = css.getPropertyValue('--shade').trim() || '48%';
    const tint = css.getPropertyValue('--bar').trim();
    const position = getComputedStyle(sky, '::before').backgroundPosition;
    const key = [scene, photo.src, width, height, x, y, frost, shade, tint, position].join('|');
    if (sent === key) return;

    // Bound even an incompressible RGBA PNG after base64 encoding.
    const scale = Math.min(1, 640 / width, 640 / height, Math.sqrt(176000 / (width * height)));
    const w = Math.max(1, Math.round(width * scale));
    const h = Math.max(1, Math.round(height * scale));
    const layer = document.createElement('canvas');
    layer.width = w;
    layer.height = h;
    const ctx = layer.getContext('2d');
    function fill(paint) {
      ctx.fillStyle = paint;
      ctx.fillRect(0, 0, w, h);
    }
    function glow(cx, cy, rx, ry, color) {
      ctx.save();
      ctx.translate(cx * w, cy * h);
      ctx.scale(rx * w, ry * h);
      const gradient = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
      gradient.addColorStop(0, color);
      gradient.addColorStop(1, color.slice(0, 7) + '00');
      ctx.fillStyle = gradient;
      ctx.fillRect(-1, -1, 2, 2);
      ctx.restore();
    }
    function wash(from, to, angle = 180) {
      const dx = Math.sin((angle * Math.PI) / 180),
        dy = -Math.cos((angle * Math.PI) / 180);
      const r = (w * dx + h * dy) / 2;
      const gradient = ctx.createLinearGradient(
        w / 2 - dx * r,
        h / 2 - dy * r,
        w / 2 + dx * r,
        h / 2 + dy * r,
      );
      gradient.addColorStop(0, from);
      gradient.addColorStop(1, to);
      fill(gradient);
    }

    fill('#071320');
    // CSS radial-gradient defaults to an ellipse reaching the farthest corner.
    glow(0.08, 0.35, 0.92 * Math.SQRT2 * 0.55, 0.65 * Math.SQRT2 * 0.55, '#133d67');
    glow(0.8, 0.1, 0.8 * Math.SQRT2 * 0.54, 0.9 * Math.SQRT2 * 0.54, '#13575a');
    if (scene === 'stars' || scene === 'dunes' || scene === 'choose') {
      const image = scene === 'choose' ? photo : new Image();
      if (image !== photo) image.src = './assets/wallpapers/' + scene + '.webp';
      await image.decode();
      if (version !== request) return;
      const cover = Math.max(w / image.naturalWidth, h / image.naturalHeight);
      const iw = image.naturalWidth * cover,
        ih = image.naturalHeight * cover;
      const [px, py] = image === photo ? [0.5, 0.5] : position.split(' ').map((v) => parseFloat(v) / 100);
      ctx.drawImage(image, (w - iw) * px, (h - ih) * py, iw, ih);
      if (scene === 'choose') {
        fill('rgb(3 14 30 / ' + shade + ')');
        wash('#00142950', '#00112c35', 110);
      } else if (scene === 'stars') {
        wash('#080d260a', '#080d2644');
        glow(0.31, 0.62, 0.41, 0.61, '#10102b77');
      } else {
        wash('#21142308', '#230e2133');
        glow(0.29, 0.48, 0.42, 0.72, '#26182e99');
      }
    } else {
      const waves = document.getElementById('waves').cloneNode(true);
      waves.setAttribute('width', w);
      waves.setAttribute('height', h);
      const image = new Image();
      image.src = 'data:image/svg+xml,' + encodeURIComponent(new XMLSerializer().serializeToString(waves));
      await image.decode();
      if (version !== request) return;
      ctx.drawImage(image, 0, 0, w, h);
    }

    // Extend the nearest edge so the blur never samples transparent pixels at the bars.
    const blur = frost * scale;
    const pad = Math.ceil(3 * blur);
    const padded = document.createElement('canvas');
    padded.width = w + 2 * pad;
    padded.height = h + 2 * pad;
    const edge = padded.getContext('2d');
    const parts = (size) => [
      [0, 1, 0, pad],
      [0, size, pad, size],
      [size - 1, 1, pad + size, pad],
    ];
    for (const [sx, sw, dx, dw] of parts(w))
      for (const [sy, sh, dy, dh] of parts(h)) edge.drawImage(layer, sx, sy, sw, sh, dx, dy, dw, dh);
    ctx.filter = 'blur(' + blur + 'px) saturate(130%)';
    ctx.drawImage(padded, -pad, -pad);
    ctx.filter = 'none';
    fill(tint);
    const image = layer.toDataURL('image/png');
    if (image.length <= 1024 * 1024) {
      bridge.postMessage({ type: 'wallpaper', image, token: location.hash.slice(1) });
      sent = key;
    }
  }

  function schedule() {
    clearTimeout(timer);
    const version = ++request;
    timer = setTimeout(
      () =>
        render(version).catch((error) => {
          if (version === request) console.warn('Wallpaper preview failed', error);
        }),
      sent || !document.body.dataset.scene ? 140 : 0,
    );
  }
  const changes = new MutationObserver(schedule);
  changes.observe(document.body, { attributeFilter: ['class', 'data-scene', 'style'] });
  changes.observe(photo, { attributeFilter: ['src'] });
  changes.observe(sky, { attributeFilter: ['class', 'style'] });
  new ResizeObserver(schedule).observe(sky);
  window.addEventListener('resize', schedule);
  schedule();
})();
