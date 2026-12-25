# YT Music Mini Player

A personal Chrome extension that controls YouTube Music from the toolbar or keyboard, without switching tabs.

- Floating player that stays on top of other windows, including most games
- Album art, title and artist of the current song
- Play/pause, previous, next, seek and volume
- Like, shuffle and repeat
- Keyboard shortcuts

The audio plays in a normal YouTube Music tab, so one has to stay open. It can be in the background.

## Install

1. Download or clone this repository.
2. Open `chrome://extensions` and turn on **Developer mode**.
3. Click **Load unpacked** and choose this folder.
4. Pin the extension from the puzzle-piece menu.

## Floating player

Click **Open floating player** in the popup, or the orange **Floating player** button on the YouTube Music page. It is a borderless box showing the cover, song and progress, lit by slowly moving colors from the cover. Move the mouse over it for Chrome's play/pause, previous, next and close buttons. Drag it anywhere and resize it from a corner. Volume and seeking are in the toolbar popup.

It lives as long as the YouTube Music tab does, so Chrome asks before you close or refresh that tab while the player is open. Opening another picture-in-picture video also closes it, because Chrome allows only one.

It also works in the installed YouTube Music app, and you can open it before playing anything: its play button starts the first song or mix on the page.

For games, set the display mode to **Borderless** or **Windowed**. Exclusive fullscreen draws over every other window, including this one.

## Shortcuts

| Keys | Action |
| --- | --- |
| Alt+Shift+K | Play / pause |
| Alt+Shift+L | Next |
| Alt+Shift+J | Previous |
| Alt+Shift+H | Like / unlike |

Change them at `chrome://extensions/shortcuts`. Set a shortcut to **Global** there to use it while Chrome is in the background.

## Permissions

The extension can only access `music.youtube.com`. It collects and stores nothing.

## If something stops working

The extension relies on YouTube Music's page structure, which can change. Everything that touches the page is in `ytmPageControl` in `player.js`; the floating player is in `miniplayer.js`.

This is an unofficial project, not affiliated with YouTube or Google.
