// Adds the "Floating player" button to the YouTube Music page. The player is a
// separate window (see companion/), opened by the background service worker.

(() => {
  // Replaces the button left by an earlier version of the extension.
  document.querySelector('#ytm-mini-launcher')?.remove();

  const button = document.createElement('button');
  button.id = 'ytm-mini-launcher';
  button.textContent = 'Floating player';
  button.style.cssText = `
    position: fixed; right: 24px; bottom: 88px; z-index: 9999;
    padding: 10px 16px; border: 0; border-radius: 20px;
    background: #ff6b4a; color: #17120f; cursor: pointer;
    font: 600 13px system-ui, sans-serif;
  `;
  button.addEventListener('click', async () => {
    const { error } = await chrome.runtime.sendMessage({ type: 'open-player' });
    button.textContent = error ?? 'Floating player';
  });
  document.body.append(button);
})();
