// Runs in the YouTube Music page after player.js. Adds a "Floating player"
// button that opens a borderless always-on-top box.
//
// The box is a picture-in-picture video whose picture is drawn here on a
// canvas. Unlike Document Picture-in-Picture, that window has no title bar;
// Chrome shows its own play/previous/next buttons over it on hover.

(() => {
  const VERSION = '1.5.0'; // keep equal to manifest.json
  if (!document.pictureInPictureEnabled) return;
  if (window.ytmMiniPlayer?.version === VERSION) return;
  // An older copy is still in this page (the extension was just updated).
  document.querySelector('#ytm-mini-launcher')?.remove();
  window.documentPictureInPicture?.window?.close();
  window.ytmMiniPlayer?.close?.();

  // Laid out like Spotify's mini player: big cover, song below, progress last.
  const WIDTH = 600;
  const HEIGHT = 768;
  const PAD = 40;
  const COVER = WIDTH - 2 * PAD;
  const FRAME_MS = 100; // the light drifts slowly, so few frames are enough
  const FONT = 'system-ui, sans-serif';

  const newCanvas = (width, height) =>
    Object.assign(document.createElement('canvas'), { width, height });
  const canvas = newCanvas(WIDTH, HEIGHT);
  const ctx = canvas.getContext('2d', { alpha: false });
  const light = newCanvas(WIDTH / 4, HEIGHT / 4); // blurred cover, made once per song

  let state = null;
  let cover = null;
  let coverUrl = '';
  let timer = 0;

  /** Draws an image cropped to fill a box. */
  function drawFilled(target, image, x, y, w, h) {
    const scale = Math.max(w / image.width, h / image.height);
    const sw = w / scale;
    const sh = h / scale;
    target.drawImage(image, (image.width - sw) / 2, (image.height - sh) / 2, sw, sh, x, y, w, h);
  }

  async function loadCover(url) {
    if (url === coverUrl) return;
    coverUrl = url;
    let image = null;
    if (url) {
      try {
        const response = await fetch(url, { credentials: 'omit' });
        image = await createImageBitmap(await response.blob());
      } catch {
        // No cover: the box keeps its plain background.
      }
    }
    if (url !== coverUrl) return; // the song changed again meanwhile
    cover = image;
    if (cover) {
      const c = light.getContext('2d');
      c.filter = 'blur(14px) saturate(1.8)';
      drawFilled(c, cover, -20, -20, light.width + 40, light.height + 40);
    }
    draw();
  }

  function fitText(text, maxWidth) {
    if (ctx.measureText(text).width <= maxWidth) return text;
    const chars = [...text];
    while (chars.length && ctx.measureText(`${chars.join('')}…`).width > maxWidth) chars.pop();
    return `${chars.join('').trimEnd()}…`;
  }

  function clock(seconds) {
    const s = Math.floor(seconds);
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  }

  function draw() {
    ctx.fillStyle = '#17120f';
    ctx.fillRect(0, 0, WIDTH, HEIGHT);

    if (cover) {
      // Two copies of the blurred cover drift against each other.
      const t = performance.now() / 1000;
      const dx = Math.sin(t / 5) * 90;
      const dy = Math.cos(t / 7) * 40;
      ctx.globalAlpha = 0.9;
      ctx.drawImage(light, -120 + dx, -60 + dy, WIDTH + 240, HEIGHT + 120);
      ctx.save();
      ctx.globalAlpha = 0.45 + Math.sin(t / 3) * 0.1;
      ctx.globalCompositeOperation = 'screen';
      ctx.translate(WIDTH, 0);
      ctx.scale(-1, 1);
      ctx.drawImage(light, -120 + dx, -60 - dy, WIDTH + 240, HEIGHT + 120);
      ctx.restore();
      ctx.globalAlpha = 1;
      // Keep the text readable on bright covers.
      ctx.fillStyle = 'rgba(0, 0, 0, 0.42)';
      ctx.fillRect(0, 0, WIDTH, HEIGHT);

      ctx.save();
      ctx.beginPath();
      ctx.roundRect(PAD, PAD, COVER, COVER, 20);
      ctx.shadowColor = 'rgba(0, 0, 0, 0.55)';
      ctx.shadowBlur = 48;
      ctx.shadowOffsetY = 12;
      ctx.fill();
      ctx.shadowColor = 'transparent';
      ctx.clip();
      drawFilled(ctx, cover, PAD, PAD, COVER, COVER);
      ctx.restore();
    }

    if (!cover) {
      ctx.fillStyle = 'rgba(255, 255, 255, 0.06)';
      ctx.beginPath();
      ctx.roundRect(PAD, PAD, COVER, COVER, 20);
      ctx.fill();
    }

    ctx.textAlign = 'left';
    ctx.fillStyle = '#fff';
    ctx.font = `700 42px ${FONT}`;
    ctx.fillText(fitText(state?.title ?? 'Nothing is playing', COVER), PAD, 620);
    ctx.fillStyle = 'rgba(255, 255, 255, 0.72)';
    ctx.font = `30px ${FONT}`;
    ctx.fillText(fitText(state ? state.artist : 'Press play to start', COVER), PAD, 663);

    if (state?.duration) {
      const bar = (width, color) => {
        ctx.fillStyle = color;
        ctx.beginPath();
        ctx.roundRect(PAD, 690, width, 8, 4);
        ctx.fill();
      };
      bar(COVER, 'rgba(255, 255, 255, 0.28)');
      bar(COVER * Math.min(1, state.time / state.duration), '#fff');
      ctx.fillStyle = 'rgba(255, 255, 255, 0.72)';
      ctx.font = `22px ${FONT}`;
      ctx.fillText(clock(state.time), PAD, 730);
      ctx.textAlign = 'right';
      ctx.fillText(clock(state.duration), PAD + COVER, 730);
    }
  }
  // The canvas as a video. It is never added to the page.
  const video = Object.assign(document.createElement('video'), { muted: true });
  video.srcObject = canvas.captureStream();
  video.play().catch(() => {});
  draw(); // after captureStream, which only records new drawing

  const isOpen = () => document.pictureInPictureElement === video;

  function refresh() {
    state = ytmPageControl('state');
    loadCover(state?.artwork ?? '');
    draw();
    // Chrome's play/pause button follows this video, so mirror the music.
    const paused = !state || state.paused;
    if (paused && !video.paused) video.pause();
    else if (!paused && video.paused) video.play().catch(() => {});
  }

  const events = ['play', 'pause', 'timeupdate', 'loadedmetadata'];
  const confirmLeave = (event) => event.preventDefault();

  function start() {
    launcher.hidden = true;
    refresh();
    let ticks = 0;
    timer = setInterval(() => {
      ticks += 1;
      if (ticks % 10 === 0) refresh();
      else if (state && !state.paused) draw();
    }, FRAME_MS);
    events.forEach((name) => document.addEventListener(name, refresh, true));
    // Closing or refreshing this page closes the player, so ask first.
    window.addEventListener('beforeunload', confirmLeave);
  }

  function stop() {
    launcher.hidden = false;
    clearInterval(timer);
    events.forEach((name) => document.removeEventListener(name, refresh, true));
    window.removeEventListener('beforeunload', confirmLeave);
  }

  video.addEventListener('enterpictureinpicture', start);
  video.addEventListener('leavepictureinpicture', stop);

  async function open() {
    if (isOpen()) return;
    // Chrome only opens a video that already has a picture.
    video.play().catch(() => {});
    draw();
    if (!video.readyState) {
      // A page that was never visible yet draws nothing, so don't wait forever.
      await new Promise((resolve, reject) => {
        video.addEventListener('loadedmetadata', resolve, { once: true });
        setTimeout(reject, 1500, new Error('No picture yet'));
      });
    }
    await video.requestPictureInPicture();
  }

  async function close() {
    if (isOpen()) await document.exitPictureInPicture();
  }

  // The page blocks innerHTML (Trusted Types), so elements are built by hand.
  const SVG = 'http://www.w3.org/2000/svg';
  const icon = document.createElementNS(SVG, 'svg');
  icon.setAttribute('viewBox', '0 0 24 24');
  const path = document.createElementNS(SVG, 'path');
  path.setAttribute('d', 'M19 7h-8v6h8zm2-4H3a2 2 0 0 0-2 2v14c0 1.1.9 2 2 2h18a2 2 0 0 0 2-2V5a2 2 0 0 0-2-2zm0 16H3V5h18z');
  icon.append(path);

  const launcher = document.createElement('button');
  launcher.id = 'ytm-mini-launcher';
  launcher.title = 'Open the always-on-top player';
  launcher.append(icon, 'Floating player');
  launcher.addEventListener('click', open);

  const style = new CSSStyleSheet();
  style.replaceSync(`
    #ytm-mini-launcher {
      position: fixed; right: 24px; bottom: 88px; z-index: 9999;
      display: flex; align-items: center; gap: 8px; padding: 10px 16px;
      border: 0; border-radius: 20px; background: #ff6b4a; color: #17120f;
      font: 600 13px system-ui, sans-serif; cursor: pointer;
    }
    #ytm-mini-launcher[hidden] { display: none; }
    #ytm-mini-launcher svg { width: 18px; height: 18px; fill: currentColor; }
  `);
  document.adoptedStyleSheets = [...document.adoptedStyleSheets, style];
  document.body.append(launcher);

  window.ytmMiniPlayer = { open, close, version: VERSION };
})();
