// Shared by the popup, the background service worker and the page itself.

// var, because this file can be injected into the same page more than once.
var YTM_URL = 'https://music.youtube.com/';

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

  const click = (selector) => {
    const el = bar?.querySelector(selector);
    (el?.querySelector('button') ?? el)?.click();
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
      click('.next-button');
      break;
    case 'previous':
      click('.previous-button');
      break;
    case 'shuffle':
      click('.shuffle');
      break;
    case 'repeat':
      click('.repeat');
      break;
    case 'like':
      click('#button-shape-like');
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
      bar
        ?.querySelector('ytmusic-like-button-renderer')
        ?.getAttribute('like-status') === 'LIKE',
    repeat: bar?.getAttribute('repeat-mode') || 'NONE', // NONE | ALL | ONE
  };
}

/**
 * The YouTube Music tab or app window to control: one that is making sound,
 * otherwise the one used last.
 */
async function findYtmTab() {
  const tabs = await chrome.tabs.query({ url: `${YTM_URL}*` });
  tabs.sort((a, b) => (b.lastAccessed ?? 0) - (a.lastAccessed ?? 0));
  return tabs.find((t) => t.audible) ?? tabs[0] ?? null;
}

/** Adds the floating player to a tab that was open before the extension was. */
function injectMiniPlayer(tabId) {
  return chrome.scripting.executeScript({
    target: { tabId },
    world: 'MAIN',
    files: ['player.js', 'miniplayer.js'],
  });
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
