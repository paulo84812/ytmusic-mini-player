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
    const wanted = /^(next|previous|turn|shuffle|repeat|like|unlike|remove like|play|pause)\b/i;
    const deep = (node) =>
      [...node.querySelectorAll('*')].flatMap((el) => [
        ...(el.matches('button, [role="button"], [aria-pressed]') ? [el] : []),
        ...(el.shadowRoot ? deep(el.shadowRoot) : []),
      ]);
    const path = (el) => {
      const names = [];
      for (let e = el; e && names.length < 7; e = e.parentNode ?? e.host) {
        if (e.localName) names.push(e.localName + (e.id ? `#${e.id}` : ''));
        else if (e.host) names.push('SHADOW');
      }
      return names.join('<');
    };
    // Visible ones first, from the bottom up: that is where the player sits.
    const order = (el) =>
      (el.checkVisibility({ visibilityProperty: true }) ? 1e6 : 0) + el.getBoundingClientRect().y;
    const all = deep(document).sort((a, b) => order(b) - order(a));
    const buttons = all.flatMap((el) => {
      const label = (el.getAttribute('aria-label') || el.title || el.textContent).trim();
      // Leave out "Play <song>" and the like: only the player's own controls.
      if (!wanted.test(label) || /^(play|pause) ./i.test(label)) return [];
      const { x, y } = el.getBoundingClientRect();
      const shown = el.checkVisibility({ visibilityProperty: true }) ? 'visible' : 'hidden';
      return [`${shown} "${label.slice(0, 40)}" pressed=${el.getAttribute('aria-pressed')} ` +
        `at ${Math.round(x)},${Math.round(y)} ${path(el)}`];
    });
    return {
      page: document.visibilityState,
      bar: Boolean(document.querySelector('ytmusic-player-bar')),
      title: navigator.mediaSession?.metadata?.title,
      buttons: buttons.slice(0, 40),
    };
  };  const look = async () => {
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
