// Adds the "Floating player" button to the YouTube Music page. The player is a
// separate window (see companion/), opened by the background service worker.

(() => {
  // Replaces the button left by an earlier version of the extension.
  document.querySelector('#ytm-mini-launcher')?.remove();

  const button = document.createElement('button');
  const spinner = document.createElement('span');
  const label = document.createElement('span');
  button.id = 'ytm-mini-launcher';
  label.textContent = 'Floating player';
  button.append(spinner, label);
  button.style.cssText = `
    position: fixed; right: 24px; bottom: 88px; z-index: 9999;
    display: flex; align-items: center;
    padding: 10px 16px; border: 0; border-radius: 20px;
    background: #e0192d; color: #fff; cursor: pointer;
    font: 600 13px system-ui, sans-serif;
  `;
  spinner.style.cssText = `
    display: none; box-sizing: border-box; width: 14px; height: 14px; margin-right: 8px;
    border: 2px solid rgba(255, 255, 255, .35); border-top-color: #fff; border-radius: 50%;
  `;
  const spin = spinner.animate({ transform: ['rotate(0deg)', 'rotate(360deg)'] },
    { duration: 800, iterations: Infinity });
  spin.pause();

  function setLoading(loading) {
    button.disabled = loading;
    button.setAttribute('aria-busy', loading);
    button.style.cursor = loading ? 'progress' : 'pointer';
    spinner.style.display = loading ? 'block' : 'none';
    if (loading) {
      spin.play();
      spinner.animate({ opacity: [0, 1] }, 200);
    } else {
      spin.pause();
    }
  }

  button.addEventListener('click', async () => {
    label.textContent = 'Opening…';
    setLoading(true);
    let error;
    try {
      // Long enough to see that the click worked, also when it is already open.
      [{ error }] = await Promise.all([
        chrome.runtime.sendMessage({ type: 'open-player' }),
        new Promise((done) => setTimeout(done, 500)),
      ]);
    } catch {
      error = 'Refresh this page first'; // the extension was reloaded meanwhile
    }
    setLoading(false);
    label.textContent = error ?? 'Floating player';
  });
  document.body.append(button);
})();
