# YT Music Mini Player

A personal Chrome extension that controls YouTube Music from the toolbar or keyboard, without switching tabs.

- Floating player that stays on top of other windows, including most games
- Album art, title and artist of the current song
- Play/pause, previous, next, seek and volume
- Like, shuffle and repeat
- Lyrics that scroll along and light up the line being sung
- Keyboard shortcuts

The audio plays in a normal YouTube Music tab, so one has to stay open. It can be in the background.

## Install

1. Download the zip from the [latest release](https://github.com/paulo84812/ytmusic-mini-player/releases/latest) and extract it to a folder you will keep, or clone this repository.
2. Open `chrome://extensions` and turn on **Developer mode**.
3. Click **Load unpacked** and choose this folder.
4. Pin the extension from the puzzle-piece menu.
5. For the floating player (Windows only), double-click `companion/install.cmd` once. Windows may warn about it because it is not signed.
6. Refresh YouTube Music if it was already open.

## Floating player

Click **Open floating player** in the popup, or the red **Floating player** button on the YouTube Music page. It is a real window, not a picture-in-picture video: no title bar, always on top, lit by slowly moving colors from the cover, and clicking it does not take the keyboard from a game.

- Drag it anywhere, and drag any edge to resize it. It can be as big as you like; only very long or very thin shapes are held back. It remembers its place and size.
- Tall shows the big cover, wide puts the cover beside the controls, square-ish puts the controls below a smaller cover, and small is a strip with the song and small buttons.
- The microphone button shows the lyrics to the right of the cover. Click a line to jump to it, or scroll to look around. A small player grows to 300 x 250 for them, and goes back when you turn them off. Songs without timed lyrics show plain text, and some have none.
- Scroll over it to change the volume.
- The settings button on hover (or a right-click) changes the button color and turns the ambient light on or off.
- It stays open when the YouTube Music tab is refreshed or closed. It closes with its X, with Chrome, or when the extension is reloaded.

Chrome cannot open such a window itself, so `companion/MiniPlayer.cs` provides it. `install.cmd` builds it with the compiler included in Windows and registers it for this extension only. Run `install.cmd` again if you move this folder or change that file; `uninstall.cmd` disconnects it.

To see the player in a game, set the display mode to **Borderless**, **Windowed Fullscreen** or **Windowed**. In exclusive fullscreen the player hides itself, as a window on top would throw the game back to the desktop, and returns when you leave the game.

## Shortcuts

| Keys | Action |
| --- | --- |
| Alt+Shift+K | Play / pause |
| Alt+Shift+L | Next |
| Alt+Shift+J | Previous |
| Alt+Shift+H | Like / unlike |

Change them at `chrome://extensions/shortcuts`. Set a shortcut to **Global** there to use it while Chrome is in the background.

## Permissions

The extension can only access `music.youtube.com` and start the floating player window. The window downloads cover images from YouTube and saves only its own place, size and settings. While lyrics are turned on, it sends the title and artist of each song to [LRCLIB](https://lrclib.net), a free lyrics database, to look them up.

## If something stops working

The extension relies on YouTube Music's page structure, which can change. Everything that touches the page is in `ytmPageControl` in `player.js`; the floating player is in `companion/MiniPlayer.cs`.

This is an unofficial project, not affiliated with YouTube or Google.

## License

[PolyForm Noncommercial 1.0.0](LICENSE.md). You may use, change and share it for noncommercial purposes, but not sell it. Suggestions and pull requests are welcome.
