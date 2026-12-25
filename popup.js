(() => {
  const $ = (id) => document.getElementById(id);
  const PLAY = 'M8 5v14l11-7z';
  const PAUSE = 'M6 5h4v14H6zm8 0h4v14h-4z';

  let tab = null;
  let seeking = false;
  let changingVolume = false;

  const formatTime = (seconds) => {
    const s = Math.floor(seconds);
    const h = Math.floor(s / 3600);
    const m = Math.floor((s % 3600) / 60);
    const ss = String(s % 60).padStart(2, '0');
    return h ? `${h}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`;
  };

  function renderEmpty() {
    $('player').hidden = true;
    $('empty').hidden = false;
    $('footer').hidden = !tab;
    $('message').textContent = tab
      ? 'Nothing is playing yet.'
      : 'YouTube Music is not open.';
    $('launch').textContent = tab ? 'Go to YouTube Music' : 'Open YouTube Music';
  }

  function render(state) {
    if (!state) return renderEmpty();
    $('empty').hidden = true;
    $('player').hidden = false;
    $('footer').hidden = false;

    $('title').textContent = state.title;
    $('artist').textContent = state.artist;
    if ($('art').getAttribute('src') !== state.artwork) {
      if (state.artwork) $('art').src = state.artwork;
      else $('art').removeAttribute('src');
    }

    if (!seeking) {
      $('seek').max = Math.floor(state.duration);
      $('seek').value = state.time;
      $('time').textContent = formatTime(state.time);
    }
    $('duration').textContent = formatTime(state.duration);
    if (!changingVolume) $('volume').value = state.volume;

    const label = state.paused ? 'Play' : 'Pause';
    $('toggle-icon').setAttribute('d', state.paused ? PLAY : PAUSE);
    $('toggle').title = label;
    $('toggle').setAttribute('aria-label', label);

    $('like').classList.toggle('active', state.liked);
    $('like').setAttribute('aria-pressed', state.liked);

    const repeat = { NONE: 'off', ALL: 'all', ONE: 'one' }[state.repeat] ?? 'off';
    $('repeat').classList.toggle('active', repeat !== 'off');
    $('repeat').title = `Repeat: ${repeat}`;
    $('repeat').setAttribute('aria-label', `Repeat: ${repeat}`);
    $('repeat-one').hidden = repeat !== 'one';
  }

  async function run(action, value) {
    try {
      tab = await findYtmTab();
      if (!tab) return renderEmpty();
      // A sleeping tab never answers, so don't wait for it forever.
      const timeout = new Promise((_, reject) => setTimeout(reject, 2000));
      render(await Promise.race([controlTab(tab.id, action, value), timeout]));
    } catch {
      renderEmpty(); // tab is closed, still loading, or showing an error page
    }
  }

  async function goToTab() {
    if (tab) {
      await chrome.tabs.update(tab.id, { active: true });
      await chrome.windows.update(tab.windowId, { focused: true });
    } else {
      await chrome.tabs.create({ url: YTM_URL });
    }
    window.close();
  }

  document.querySelectorAll('[data-action]').forEach((button) => {
    button.addEventListener('click', async () => {
      await run(button.dataset.action);
      setTimeout(run, 300); // the page applies most actions asynchronously
    });
  });

  $('float').addEventListener('click', async () => {
    try {
      await injectMiniPlayer(tab.id);
      const [{ result: opened }] = await chrome.scripting.executeScript({
        target: { tabId: tab.id },
        world: 'MAIN',
        func: () => window.ytmMiniPlayer.open().then(() => true, () => false),
      });
      if (opened) return window.close();
    } catch {}
    goToTab(); // Chrome wants a click in the page: show its button instead
  });

  $('open').addEventListener('click', goToTab);
  $('launch').addEventListener('click', goToTab);

  $('seek').addEventListener('input', () => {
    seeking = true;
    $('time').textContent = formatTime($('seek').value);
  });
  $('seek').addEventListener('change', async () => {
    await run('seek', Number($('seek').value));
    seeking = false;
  });

  $('volume').addEventListener('input', () => {
    changingVolume = true;
    run('volume', Number($('volume').value));
  });
  $('volume').addEventListener('change', () => {
    changingVolume = false;
  });

  run();
  setInterval(run, 1000);
})();
