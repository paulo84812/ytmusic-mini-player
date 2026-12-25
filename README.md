# YT Music Mini Player

A personal Chrome extension that controls YouTube Music from the toolbar or keyboard, without switching tabs.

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

The extension relies on YouTube Music's page structure, which can change. Everything that touches the page is in `ytmPageControl` in `player.js`.

This is an unofficial project, not affiliated with YouTube or Google.
