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
    // The window says when it is on the screen; don't wait for that forever.
    const ready = setTimeout(() => resolve({}), 8000);
    const timer = setInterval(updatePlayer, 1000);
    opened.onMessage.addListener(({ action, value }) => {
      if (action !== 'ready') return handleAction(action, value);
      clearTimeout(ready);
      resolve({});
    });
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
    const state = await controlTab(tab.id, action, value);
    port?.postMessage({ state });
    // The page applies most actions late.
    setTimeout(updatePlayer, 150);
    setTimeout(updatePlayer, 600);
  } catch (err) {
    console.warn('Could not control YouTube Music:', err);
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
