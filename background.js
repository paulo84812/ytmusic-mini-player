importScripts('player.js');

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
