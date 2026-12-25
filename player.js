// Shared by the popup, the background service worker and the page itself.

// var, because this file can be injected into the same page more than once.
var YTM_URL = 'https://music.youtube.com/';

/**
 * Runs inside the YouTube Music page (MAIN world), so it must be fully
 * self-contained. Performs an optional action and returns the player state,
 * or null if nothing is loaded in the player.
 */
function ytmPageControl(action, value) {
  const api = document.querySelector('#movie_player');
  const bar = document.querySelector('ytmusic-player-bar');
  const video = document.querySelector('video');
  if (!api?.getPlayerState || !bar || !video) return null;

  const click = (selector) => {
    const el = bar.querySelector(selector);
    (el?.querySelector('button') ?? el)?.click();
  };

  const getTitle = () =>
    navigator.mediaSession?.metadata?.title ||
    bar.querySelector('.title')?.textContent?.trim() ||
    '';

  switch (action) {
    case 'toggle':
      if (!getTitle()) {
        // Nothing loaded yet: start the first song or mix on the page.
        const first = document.querySelector('ytmusic-play-button-renderer');
        first?.click();
      } else if (video.paused) api.playVideo();
      else api.pauseVideo();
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
      api.seekTo(value, true);
      break;
    case 'volume': {
      if (value > 0) api.unMute();
      api.setVolume(value);
      const slider = bar.querySelector('#volume-slider');
      if (slider) slider.value = value; // keep the page's own slider in step
      break;
    }
  }

  const meta = navigator.mediaSession?.metadata;
  const title = getTitle();
  if (!title) return null;

  return {
    title,
    artist: meta?.artist || '',
    artwork: meta?.artwork?.at(-1)?.src || '',
    paused: video.paused,
    time: api.getCurrentTime() || 0,
    duration: api.getDuration() || 0,
    volume: api.isMuted() ? 0 : api.getVolume(),
    liked:
      bar
        .querySelector('ytmusic-like-button-renderer')
        ?.getAttribute('like-status') === 'LIKE',
    repeat: bar.getAttribute('repeat-mode') || 'NONE', // NONE | ALL | ONE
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
