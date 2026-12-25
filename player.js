// Shared by the popup and the background service worker.

const YTM_URL = 'https://music.youtube.com/';

/**
 * Runs inside the YouTube Music page (MAIN world), so it must be fully
 * self-contained. Performs an optional action and returns the player state,
 * or null if nothing is loaded in the player.
 *
 * The page differs between accounts, so every source here is optional and has
 * a fallback: the player API, the <video>, the player bar and the media session.
 */
function ytmPageControl(action, value) {
  const all = (selector) => [...document.querySelectorAll(selector)];
  const isPlaying = (v) => !v.paused && !v.ended;

  const apis = all('#movie_player').filter((p) => typeof p.getPlayerState === 'function');
  const api = apis.find((p) => p.closest('ytmusic-player')) ?? apis[0];
  const call = (method, ...args) => {
    try {
      return api?.[method]?.(...args);
    } catch {
      return undefined;
    }
  };

  const videos = all('video');
  const video =
    document.querySelector('ytmusic-player video') ??
    videos.find((v) => isPlaying(v) && !v.muted) ??
    videos[0];
  const bar = document.querySelector('ytmusic-player-bar');
  const meta = navigator.mediaSession?.metadata;

  // The page can hold several copies of a button (old and new layouts, a
  // collapsed menu), where only the visible one works. Labels are the surest
  // sign; class names cover pages in other languages.
  const BUTTONS = {
    next: ['.next-button', /^next/i],
    previous: ['.previous-button', /^previous/i],
    shuffle: ['.shuffle', /shuffle/i],
    repeat: ['.repeat', /repeat/i],
    like: ['#button-shape-like, .like, like-button-view-model', /^like/i],
  };
  const findButton = (name) => {
    const [selector, label] = BUTTONS[name];
    const inner = (el) =>
      el.matches('button') ? el : el.querySelector('button, [role="button"]') ?? el;
    const byClass = [...(bar?.querySelectorAll(selector) ?? [])].map(inner);
    const byLabel = [...(bar?.querySelectorAll('button, [role="button"]') ?? [])]
      .filter((el) => label.test(el.getAttribute('aria-label') || el.title || ''));
    const found = [...byLabel, ...byClass];
    return (
      found.find((el) => el.checkVisibility({ visibilityProperty: true })) ??
      byClass.find((el) => byLabel.includes(el)) ?? // all hidden in a narrow window
      found[0]
    );
  };
  /** true or false from the button itself, or undefined if it doesn't say. */
  const isPressed = (name) => {
    const pressed = findButton(name)?.getAttribute('aria-pressed');
    return pressed ? pressed === 'true' : undefined;
  };
  const getRepeat = () => {
    const label = findButton('repeat')?.getAttribute('aria-label') ?? '';
    const mode = label.match(/\b(off|all|one)\b/i)?.[1].toLowerCase();
    if (mode) return { off: 'NONE', all: 'ALL', one: 'ONE' }[mode];
    return bar?.getAttribute('repeat-mode') || (isPressed('repeat') ? 'ALL' : 'NONE');
  };
  const isPaused = () =>
    video
      ? video.paused
      : navigator.mediaSession?.playbackState !== 'playing' &&
        ![1, 3].includes(call('getPlayerState'));
  const getTitle = () =>
    meta?.title ||
    bar?.querySelector('.title')?.textContent?.trim() ||
    (isPaused() ? '' : document.title.replace(/ \| YouTube Music$/, '')) ||
    '';

  switch (action) {
    case 'toggle':
      if (!getTitle()) {
        // Nothing loaded yet: start the first song or mix on the page.
        document.querySelector('ytmusic-play-button-renderer')?.click();
      } else if (isPaused()) {
        if (api) call('playVideo');
        else video?.play();
      } else {
        call('pauseVideo');
        video?.pause(); // the API can ignore a pause while an ad is loading
      }
      break;
    case 'next':
    case 'previous':
    case 'shuffle':
    case 'repeat':
    case 'like':
      findButton(action)?.click();
      break;
    case 'seek':
      if (api) call('seekTo', value, true);
      else if (video) video.currentTime = value;
      break;
    case 'volume': {
      if (api) {
        if (value > 0) call('unMute');
        call('setVolume', value);
      } else if (video) video.volume = value / 100;
      const slider = bar?.querySelector('#volume-slider');
      if (slider) slider.value = value; // keep the page's own slider in step
      break;
    }
  }

  const title = getTitle();
  if (!title) return null;

  const videoVolume = video ? Math.round(video.volume * 100) : 100;
  const isMuted = call('isMuted') ?? video?.muted;
  return {
    title,
    artist:
      meta?.artist ||
      bar?.querySelector('.byline')?.textContent?.split('•')[0].trim() ||
      '',
    artwork:
      meta?.artwork?.at(-1)?.src || bar?.querySelector('img.image')?.src || '',
    paused: isPaused(),
    time: call('getCurrentTime') || video?.currentTime || 0,
    duration: call('getDuration') || video?.duration || 0,
    volume: isMuted ? 0 : call('getVolume') ?? videoVolume,
    liked:
      isPressed('like') ??
      bar
        ?.querySelector('ytmusic-like-button-renderer')
        ?.getAttribute('like-status') === 'LIKE',
    shuffled: isPressed('shuffle') ?? false,
    repeat: getRepeat(), // NONE | ALL | ONE
  };
}

let currentTabId = null;
let silentChecks = 0;

/**
 * The YouTube Music tab or app window to control: one that is making sound,
 * otherwise the one used last. With several open it stays on the same one
 * through the short silence between songs.
 */
async function findYtmTab() {
  const tabs = await chrome.tabs.query({ url: `${YTM_URL}*` });
  const current = tabs.find((t) => t.id === currentTabId);
  const audible = tabs.find((t) => t.audible);
  silentChecks = current?.audible ? 0 : silentChecks + 1;
  if (current && (current.audible || !audible || silentChecks < 5)) return current;

  tabs.sort((a, b) => (b.lastAccessed ?? 0) - (a.lastAccessed ?? 0));
  const tab = audible ?? tabs[0] ?? null;
  currentTabId = tab?.id ?? null;
  silentChecks = 0;
  return tab;
}

/** Runs an action in the tab and resolves to the player state (or null). */
async function controlTab(tabId, action = 'state', value = null) {
  const [injection] = await chrome.scripting.executeScript({
    target: { tabId },
    world: 'MAIN',
    func: ytmPageControl,
    args: [action, value],
  });
  return injection?.result ?? null;
}
