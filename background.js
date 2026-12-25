importScripts('player.js');

// Already-open tabs don't get content scripts until they are refreshed.
chrome.runtime.onInstalled.addListener(async () => {
  const tabs = await chrome.tabs.query({ url: `${YTM_URL}*` });
  await Promise.allSettled(tabs.map((tab) => injectMiniPlayer(tab.id)));
});

// Keyboard shortcuts: command names match the actions in player.js.
chrome.commands.onCommand.addListener(async (command) => {
  const tab = await findYtmTab();
  if (!tab) return;
  try {
    await controlTab(tab.id, command);
  } catch (err) {
    console.warn('Could not control YouTube Music:', err);
  }
});
