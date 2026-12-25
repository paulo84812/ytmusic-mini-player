// Runs in the YouTube Music page after player.js. Adds a "Floating player"
// button that opens an always-on-top window (Document Picture-in-Picture).
// Chrome only allows that window to open from a click inside the page.

(() => {
  const VERSION = '1.4.0'; // keep equal to manifest.json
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
  };

  // While music plays only the cover, song and a thin progress line show.
  // Controls replace the artist line on hover, keyboard focus or pause.
  const CSS = `
    * { box-sizing: border-box; }
    html { color-scheme: dark; }
    body {
      display: flex; height: 100vh; margin: 0; overflow: hidden;
      background: #17120f; color: #f6efe9; font: 13px/1.35 system-ui, sans-serif;
      user-select: none;
    }
    .art { flex: none; width: min(100vh, 40vw); height: 100vh; object-fit: cover; background: #2a221d; }
    .art:not([src]) { visibility: hidden; width: 0; }
    .info { flex: 1; min-width: 0; display: flex; flex-direction: column; justify-content: center; padding: 0 14px 4px; }
    .title, .artist { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .title { font-size: 14px; font-weight: 600; }
    .swap { display: grid; align-items: center; height: 34px; }
    .swap > * { grid-area: 1 / 1; min-width: 0; transition: opacity .15s; }
    .artist { align-self: start; color: #b3a59b; pointer-events: none; }
    .controls { display: flex; align-items: center; gap: 2px; margin-left: -6px; opacity: 0; }
    body:is(:hover, .paused, :has(:focus-visible)) .controls { opacity: 1; }
    body:is(:hover, .paused, :has(:focus-visible)) .artist { opacity: 0; }
    body.empty .artist { opacity: 1; padding-left: 104px; align-self: center; }
    body.empty :is(.volume, .time, .seek) { display: none; }
    .time { margin-left: auto; color: #b3a59b; font-size: 11px; white-space: nowrap; font-variant-numeric: tabular-nums; }
    button { flex: none; padding: 5px; border: 0; border-radius: 50%; background: none; color: inherit; cursor: pointer; }
    button:hover { background: #40352e; }
    :focus-visible { outline: 2px solid #ff6b4a; outline-offset: -2px; }
    svg { display: block; width: 20px; height: 20px; fill: currentColor; }
    input { appearance: none; margin: 0; background: none; cursor: pointer; }
    input::-webkit-slider-runnable-track {
      height: var(--h, 3px); border-radius: var(--r, 2px);
      background: linear-gradient(to right, var(--fill, #f6efe9) var(--p, 0%), #40352e var(--p, 0%));
    }
    input::-webkit-slider-thumb { appearance: none; width: 10px; height: var(--h, 3px); background: none; }
    .volume { flex: 0 1 56px; min-width: 0; height: 20px; margin-left: 6px; }
    .seek { --fill: #ff6b4a; --r: 0; position: fixed; inset: auto 0 0; width: 100%; height: 12px; display: flex; align-items: flex-end; }
    body:hover .seek { --h: 6px; }
    @media (max-width: 300px) { .time { display: none; } }
    @media (prefers-reduced-motion: reduce) { .swap > * { transition: none; } }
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
      className: 'seek', type: 'range', min: 0, max: 0, value: 0, ariaLabel: 'Seek',
      oninput: () => { seeking = true; fill(seek); },
      onchange: () => { seeking = false; act('seek', Number(seek.value)); },
    });
    const volume = make(doc, 'input', {
      className: 'volume', type: 'range', min: 0, max: 100, ariaLabel: 'Volume',
      oninput: () => { ytmPageControl('volume', Number(volume.value)); fill(volume); },
    });

    doc.body.append(
      art,
      make(doc, 'div', { className: 'info' },
        title,
        make(doc, 'div', { className: 'swap' },
          artist,
          make(doc, 'div', { className: 'controls' },
            iconButton(doc, 'previous', 'Previous', () => act('previous')),
            toggle,
            iconButton(doc, 'next', 'Next', () => act('next')),
            volume,
            time))),
      seek,
    );

    const fill = (input) =>
      input.style.setProperty('--p', `${(input.value / (input.max || 1)) * 100}%`);

    function render(state) {
      title.textContent = title.title = state?.title ?? 'Nothing is playing';
      artist.textContent = state ? state.artist : emptyHint();
      doc.body.classList.toggle('empty', !state);
      doc.body.classList.toggle('paused', !state || state.paused);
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
        fill(seek);
      }
      time.textContent = `${clock(state.time)} / ${clock(state.duration)}`;
      if (!volume.matches(':active')) {
        volume.value = state.volume;
        fill(volume);
      }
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

  const confirmLeave = (event) => event.preventDefault();

  async function open() {
    if (documentPictureInPicture.window) return;
    const pip = await documentPictureInPicture.requestWindow({
      width: 340,
      height: 80,
      disallowReturnToOpener: true, // no "Back to tab" button to hit by accident
    });
    build(pip);
    launcher.hidden = true;
    // Closing or refreshing this page closes the player, so ask first.
    window.addEventListener('beforeunload', confirmLeave);
    pip.addEventListener('pagehide', () => {
      launcher.hidden = false;
      window.removeEventListener('beforeunload', confirmLeave);
    });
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
