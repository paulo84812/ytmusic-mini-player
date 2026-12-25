// Runs in the YouTube Music page after player.js. Adds a "Floating player"
// button that opens an always-on-top window (Document Picture-in-Picture).
// Chrome only allows that window to open from a click inside the page.

(() => {
  const VERSION = '1.3.0'; // keep equal to manifest.json
  if (!window.documentPictureInPicture) return;
  if (window.ytmMiniPlayer?.version === VERSION) return;
  // An older copy is still in this page (the extension was just updated).
  document.querySelector('#ytm-mini-launcher')?.remove();
  documentPictureInPicture.window?.close();

  const ICONS = {
    float: 'M19 7h-8v6h8zm2-4H3a2 2 0 0 0-2 2v14c0 1.100.9 2 2 2h18a2 2 0 0 0 2-2V5a2 2 0 0 0-2-2zm0 16H3V5h18z',
    previous: 'M6 6h2v12H6zm3.500 6 8.500 6V6z',
    play: 'M8 5v14l11-7z',
    pause: 'M6 5h4v14H6zm8 0h4v14h-4z',
    next: 'm6 18 8.500-6L6 6zM16 6v12h2V6z',
    volume: 'M3 9v6h4l5 5V4L7 9zm13.500 3A4.500 4.500 0 0 0 14 8v8a4.500 4.500 0 0 0 2.500-4z',
  };

  const CSS = `
    * { box-sizing: border-box; }
    html { color-scheme: dark; }
    body {
      display: flex; flex-direction: column; justify-content: center; gap: 6px;
      height: 100vh; margin: 0; padding: 8px 12px; overflow: hidden;
      background: #17120f; color: #f6efe9; font: 13px/1.300 system-ui, sans-serif;
    }
    .row { display: flex; align-items: center; gap: 8px; }
    .art { flex: none; width: 48px; height: 48px; border-radius: 5px; object-fit: cover; background: #40352e; }
    .text { flex: 1; min-width: 0; }
    .text div { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .title { font-weight: 600; }
    .artist, .time { color: #b3a59b; font-size: 12px; }
    .time { flex: none; font-variant-numeric: tabular-nums; }
    button { flex: none; padding: 5px; border: 0; border-radius: 50%; background: none; color: inherit; cursor: pointer; }
    button:hover { background: #40352e; }
    button.main, button.main:hover { background: #ff6b4a; color: #17120f; }
    button:focus-visible, input:focus-visible { outline: 2px solid #ff6b4a; outline-offset: 1px; }
    svg { display: block; flex: none; width: 20px; height: 20px; fill: currentColor; }
    input { flex: 1; min-width: 0; height: 14px; margin: 0; accent-color: #ff6b4a; cursor: pointer; }
    input.volume { flex: 0 1 70px; }
  `;

  // The page blocks innerHTML (Trusted Types), so elements are built by hand.
  const make = (doc, tag, props = {}, ...children) => {
    const el = Object.assign(doc.createElement(tag), props);
    el.append(...children);
    return el;
  };
  const icon = (doc, name) => {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = doc.createElementNS(ns, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    const path = doc.createElementNS(ns, 'path');
    path.setAttribute('d', ICONS[name]);
    svg.append(path);
    return svg;
  };
  const iconButton = (doc, name, label, onclick) => {
    const button = make(doc, 'button', { title: label, onclick }, icon(doc, name));
    button.setAttribute('aria-label', label);
    return button;
  };
  const clock = (seconds) => {
    const s = Math.floor(seconds);
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  };

  function build(pip) {
    const doc = pip.document;
    doc.title = 'YT Music Mini Player';
    const sheet = new pip.CSSStyleSheet();
    sheet.replaceSync(CSS);
    doc.adoptedStyleSheets = [sheet];

    let seeking = false;
    const act = (action, value) => {
      render(ytmPageControl(action, value));
      pip.setTimeout(refresh, 300); // the page applies most actions late
    };

    const art = make(doc, 'img', { className: 'art', alt: '' });
    const title = make(doc, 'div', { className: 'title' });
    const artist = make(doc, 'div', { className: 'artist' });
    const toggle = iconButton(doc, 'play', 'Play', () => act('toggle'));
    toggle.className = 'main';
    const time = make(doc, 'span', { className: 'time' });
    const seek = make(doc, 'input', {
      type: 'range', min: 0, max: 0, value: 0, ariaLabel: 'Seek',
      oninput: () => { seeking = true; },
      onchange: () => { seeking = false; act('seek', Number(seek.value)); },
    });
    const volume = make(doc, 'input', {
      className: 'volume', type: 'range', min: 0, max: 100, ariaLabel: 'Volume',
      oninput: () => ytmPageControl('volume', Number(volume.value)),
    });

    doc.body.append(
      make(doc, 'div', { className: 'row' },
        art,
        make(doc, 'div', { className: 'text' }, title, artist),
        iconButton(doc, 'previous', 'Previous', () => act('previous')),
        toggle,
        iconButton(doc, 'next', 'Next', () => act('next'))),
      make(doc, 'div', { className: 'row' }, time, seek, icon(doc, 'volume'), volume),
    );

    function render(state) {
      title.textContent = title.title = state?.title ?? 'Nothing is playing';
      artist.textContent = state ? state.artist : emptyHint();
      if (!state) return;
      if (state.artwork && art.src !== state.artwork) art.src = state.artwork;
      const label = state.paused ? 'Play' : 'Pause';
      if (toggle.title !== label || !toggle.dataset.ready) {
        toggle.dataset.ready = '1';
        toggle.title = label;
        toggle.setAttribute('aria-label', label);
        toggle.replaceChildren(icon(doc, state.paused ? 'play' : 'pause'));
      }
      if (!seeking) {
        seek.max = Math.floor(state.duration);
        seek.value = state.time;
      }
      time.textContent = `${clock(state.time)} / ${clock(state.duration)}`;
      if (!volume.matches(':active')) volume.value = state.volume;
    }
    function emptyHint() {
      const has = (selector) => document.querySelectorAll(selector).length;
      return has('video') || has('#movie_player')
        ? 'Press play to start'
        : `Player not found (bar: ${has('ytmusic-player-bar')})`;
    }
    function refresh() {
      try {
        render(ytmPageControl('state'));
      } catch (err) {
        artist.textContent = `Error: ${err.message}`;
      }
    }

    refresh();
    pip.setInterval(refresh, 1000);
    // Media events don't bubble but can be captured. They keep the player in
    // step even when Chrome slows down timers for a hidden page.
    const events = ['play', 'pause', 'timeupdate', 'loadedmetadata', 'volumechange'];
    events.forEach((name) => document.addEventListener(name, refresh, true));
    pip.addEventListener('pagehide', () => {
      events.forEach((name) => document.removeEventListener(name, refresh, true));
    });
  }

  async function open() {
    if (documentPictureInPicture.window) return;
    const pip = await documentPictureInPicture.requestWindow({ width: 380, height: 110 });
    build(pip);
    launcher.hidden = true;
    pip.addEventListener('pagehide', () => { launcher.hidden = false; });
  }

  const launcher = make(document, 'button', { title: 'Open the always-on-top player', onclick: open },
    icon(document, 'float'), 'Floating player');
  launcher.id = 'ytm-mini-launcher';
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

  window.ytmMiniPlayer = { open, version: VERSION };
})();
