importScripts('player.js');

const HOST = 'com.ytmusic.miniplayer';
let port = null; // connection to the floating player window, while it is open
let updating = false;

/** Opens the floating player window. Resolves to {} or { error }. */
function openPlayer() {
  if (port) return Promise.resolve({});
  return new Promise((resolve) => {
    const opened = chrome.runtime.connectNative(HOST);
    port = opened;
    // Chrome reports a missing window program by disconnecting right away.
    const ready = setTimeout(() => resolve({}), 700);
    const timer = setInterval(updatePlayer, 1000);
    opened.onMessage.addListener(({ action, value }) => handleAction(action, value));
    opened.onDisconnect.addListener(() => {
      const reason = chrome.runtime.lastError?.message;
      if (reason) console.warn('Floating player:', reason);
      clearTimeout(ready);
      clearInterval(timer);
      port = null;
      resolve({ error: 'Run companion/install.cmd first' });
    });
    updatePlayer();
  });
}

async function updatePlayer() {
  if (updating) return; // a sleeping tab can take long to answer
  updating = true;
  try {
    const tab = await findYtmTab();
    const state = tab ? await controlTab(tab.id) : null;
    port?.postMessage({ state });
  } catch {
    // The tab is loading; the next update will reach it.
  } finally {
    updating = false;
  }
}

async function handleAction(action, value) {
  const tab = await findYtmTab();
  if (!tab) {
    if (action === 'toggle') await chrome.tabs.create({ url: YTM_URL });
    return;
  }
  try {
    if (PAGE_BUTTONS.includes(action)) logButton(tab.id, action);
    const state = await controlTab(tab.id, action, value);
    port?.postMessage({ state });
    // The page applies most actions late.
    setTimeout(updatePlayer, 150);
    setTimeout(updatePlayer, 600);
  } catch (err) {
    console.warn('Could not control YouTube Music:', err);
  }
}

const PAGE_BUTTONS = ['next', 'previous', 'shuffle', 'repeat', 'like'];

/**
 * Writes what the page's buttons look like before and after a press to
 * companion/bin/log.txt on this computer, to track down layout differences.
 */
async function logButton(tabId, action) {
  const describe = () => {
    const bar = document.querySelector('ytmusic-player-bar');
    const buttons = [...(bar?.querySelectorAll('button, [role="button"]') ?? [])].map((el) => {
      const host = el.closest('yt-icon-button, yt-button-shape, like-button-view-model') ?? el;
      return [
        el.checkVisibility({ visibilityProperty: true }) ? 'visible' : 'hidden',
        el.getAttribute('aria-label') || el.title,
        `pressed=${el.getAttribute('aria-pressed')}`,
        `${host.localName}#${host.id}.${String(host.className).split(' ')[0]}`,
      ].join(' ');
    });
    return {
      page: document.visibilityState,
      bar: Boolean(bar),
      title: navigator.mediaSession?.metadata?.title,
      repeat: bar?.getAttribute('repeat-mode'),
      like: bar?.querySelector('ytmusic-like-button-renderer')?.getAttribute('like-status'),
      buttons,
    };
  };
  const look = async () => {
    const [injection] = await chrome.scripting.executeScript({
      target: { tabId }, world: 'MAIN', func: describe,
    });
    return injection?.result;
  };
  try {
    const before = await look();
    await new Promise((resolve) => setTimeout(resolve, 1500));
    port?.postMessage({ log: JSON.stringify({ action, tabId, before, after: await look() }) });
  } catch (err) {
    port?.postMessage({ log: `${action}: ${err.message}` });
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message.type !== 'open-player') return;
  openPlayer().then(sendResponse);
  return true; // answers later
});

// Already-open tabs don't get content scripts until they are refreshed.
chrome.runtime.onInstalled.addListener(async () => {
  const tabs = await chrome.tabs.query({ url: `${YTM_URL}*` });
  await Promise.allSettled(
    tabs.map((tab) =>
      chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['launcher.js'] })));
});

// Keyboard shortcuts: command names match the actions in player.js.
chrome.commands.onCommand.addListener((command) => handleAction(command));
