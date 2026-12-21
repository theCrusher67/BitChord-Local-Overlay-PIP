# BitChord Local Overlay

An unofficial, compact, title-bar-free mini player for **BitChord Web** on Windows. Open it directly from the web player, keep it above other windows, and drag it wherever you like.

This is an independent community project, not an official BitChord release. It does not include or redistribute BitChord's application, music, or album artwork.

## v3.2.6 - Live spectrum by default

New installations use the real-time Windows audio spectrum by default. Previously saved spectrum preferences are respected; if you previously disabled it, enable it in the right-click menu. The visualizer processes the default playback device locally and falls back to progress bars if capture is unavailable.

## v3.2.5 - Larger, sharper lyrics

Expanded mode uses bold 18-pixel lyrics rendered directly at the monitor's native DPI, adapting to 16 or 14 pixels for longer lines. The lyrics area is slightly taller to allow wrapping without covering the playback controls or progress strip.

## v3.2.4 - Background synchronized lyrics

Lyrics are sourced only from BitChord. When the web player's lyrics component exposes timestamps, the Windows overlay continues advancing the lines from its own playback clock even if BitChord is minimized or its visual animation stops. The old manual lyrics-file importer has been removed. The v3.2.2 text-rendering improvements and local port selection remain unchanged.

## v3.2.1 - Automatic local port selection

This patch keeps the v3.2.0 features and removes its fixed-port dependency. The helper asks Windows for a free local TCP port, remembers it, and selects a new one if the previous port becomes unavailable. The browser configuration is generated automatically. If the port changes after installation, reload the unpacked browser extension and refresh BitChord. The installer now prints safe diagnostic messages instead of a generic startup error.

## Three display modes

| Compact | Minimal | Expanded |
| --- | --- | --- |
| ![Compact](docs/preview-compact.png) | ![Minimal](docs/preview-minimal.png) | ![Expanded](docs/preview-expanded.png) |
| Artwork, track, artist, times and progress | Tiny text-only card | Controls, artwork, spectrum/progress and optional lyrics |

Previews use fictional sample metadata and illustrative artwork.

- Adaptive album-art accent colors, plus Classic, Midnight, Amber and Ice themes
- Adjustable opacity and five size presets; position, size and other preferences persist
- Smooth local progress animation, independently of the browser update interval
- Optional click-through mode and automatic hiding when playback is paused
- Global visibility and mouse-input shortcuts; tray recovery if shortcuts conflict
- Play/pause, previous/next, and seek by clicking the bottom progress strip
- Live audio spectrum enabled by default for new installs, with optional progress bars
- Synchronized lyrics from BitChord's own lyrics panel, with local timing for minimized playback when timestamps are available
- A **Mini player** button on the BitChord site and an Alt+Shift+P shortcut
- Runs locally without native-messaging registry entries or administrator privileges

## Install or update

**Requirements:** Windows 10/11, Brave or another compatible Chromium browser, and the BitChord Web player at https://bitchord-8bw.pages.dev/.

1. Download **BitChord-Local-Overlay-Windows.zip** from [Releases](../../releases/latest).
2. If updating from an older version, exit the old BitChord helper via its Windows notification tray menu. Then extract the new archive to a permanent, writable folder.
3. Double-click **Install Helper.cmd**. It creates a private connection key on your computer and starts the helper. Wait for the local connection to be verified. Choose Y to start it automatically at sign-in, or N to run it manually.
4. In Brave, open `brave://extensions` (Chrome: `chrome://extensions`).
5. Enable Developer mode. Remove any older version of this overlay extension, click **Load unpacked**, and select the new extracted **extension** subfolder.
6. Reload BitChord, start a track, and click **Mini player**.

Do not move the extracted folder after installation, because Brave's unpacked extension and any optional startup shortcut reference that location. Run the installer again if moving to a new folder.

**Updating an existing installation in place:** close the mini player and exit the tray helper, then extract the new archive contents into the same installed folder (replace the packaged files). The archive does not include your generated `extension/config.js`, `native/key.txt` or `native/port.txt`; keep them. Run **Start Helper.cmd**, reload the existing extension in `brave://extensions`, and refresh BitChord. You do not need to remove or re-add the extension.

## Controls and settings

Right-click the overlay for Display mode, Theme, Size, Opacity, Click-through, Hide when paused, Live audio spectrum, and Lyrics. Drag the card to move it. Hover over Compact or Minimal to reveal the controls. Expanded has visible controls.

| Shortcut | Action |
| --- | --- |
| Alt+Shift+P | Open/close the overlay while BitChord has focus |
| Ctrl+Alt+O | Globally hide/show an open overlay |
| Ctrl+Alt+I | Globally toggle the mouse input (click-through) |
| Right-click | Settings (only while mouse input is enabled) |

If you enable click-through or hide the card, use Ctrl+Alt+I / Ctrl+Alt+O or right-click the helper in the Windows notification area (possibly under the hidden icons arrow) and select **Show mini player and restore mouse input**. If a shortcut is already in use by another application, the tray menu is the reliable fallback.

Settings are stored per Windows user at `%LOCALAPPDATA%\BitChordLocalOverlay\settings.json`.

### Live spectrum

For new installations, the bars respond to actual audio by default (existing saved preferences are preserved). Right-click and disable **Live audio spectrum (system output)** at any time to switch to progress bars. This analyzes the default Windows playback device using WASAPI loopback. It can respond to other applications or games too; it does not isolate only BitChord. Audio is processed in small in-memory buffers and is never written to disk or sent anywhere. The analyzer stops while paused, hidden, minimal mode, or closed. If the playback device cannot be captured, the overlay falls back to progress bars; the menu indicates the unavailable state.

### Synchronized lyrics

Choose **Expanded** mode and enable **Show BitChord lyrics (Expanded)**. The extension attempts to open BitChord's own lyrics panel once per track when needed. If this does not happen automatically, open the panel yourself. The overlay reads current lines or timed data from the player's [am-lyrics component](https://github.com/binimum/am-lyrics). If timestamps are exposed, they are sent to the local overlay once per update of the lyric data and retained in memory for that song. Windows can continue synchronizing through minimized playback or while the panel is closed, and seeks and pauses are corrected by playback updates. If only the live line is exposed, keep the app's lyrics panel open; updates can be slower in the background. Lyrics for a new song still require the web player to load them. No separate lyrics service, lyric download feature, file import or disk lyrics cache is included. No song lyrics are distributed with the release. Lyrics and provider attribution remain with BitChord and its lyrics component.

## Build from source

The release is built from the C# and JavaScript in this repository. No package manager is needed. On Windows:

1. Clone or download this repository.
2. Double-click **Build.cmd** to compile the helper and card using the .NET Framework 4.x compiler included with Windows.
3. Follow the installation instructions starting at step 3.

To create a distributable archive, run `Package.cmd` from the repository root. The resulting archive is in `dist/`. An optional GitHub Actions release workflow is included as `release-workflow.example.yml`; maintainers can copy it to `.github/workflows/release.yml` to enable tagged builds.

## Privacy and security

The extension communicates with the local helper only at `127.0.0.1` on an automatically selected port. It does not proxy or download music. Song metadata, playback progress, current-song lyrics and timestamps if exposed, and permitted artwork are exchanged locally to display the mini player. Lyrics are held only in memory, never saved by the overlay. The browser can fetch artwork from a limited set of HTTPS image CDN domains. The live audio analyzer is enabled by default for new installs, analyzes the default Windows playback output (which may include other apps), and does not send or record raw audio. It can be disabled in the overlay menu.

The installation generates a unique random 256-bit key for each installation. Do not post `native/key.txt` or `extension/config.js`: both are generated locally, ignored by Git, and excluded from the release. The helper rejects requests without the key and restricts browser origins. It listens only on loopback, not the LAN.

The extension is unpacked rather than distributed through a browser store; the Windows executables are not code-signed. Review or build the included source if you prefer. Do not disable security software or browser protections to install it. If a browser version explicitly asks to grant local network access, review the request before granting it.

## Troubleshooting

- **Cannot connect to the local helper:** run Start Helper.cmd, then reload BitChord. Ensure the helper is running in the tray.
- **Port already in use:** the helper automatically selects another port. If the port changes, reload the extension in your browser and refresh BitChord. Exit any previous copy of the helper from its tray menu.
- **Can't interact with the window:** use Ctrl+Alt+I or the tray's restore mouse input item.
- **Overlay disappeared:** use Ctrl+Alt+O or the tray's restore item. Automatic hide may be enabled.
- **No overlay metadata:** try starting or changing a track and reloading the page. This integration depends on BitChord's web player and its media-session data.
- **Live spectrum unavailable:** check that the default Windows output is your active device. Toggle spectrum off and on to reconnect if the output changed.
- **Lyrics unavailable:** open BitChord's lyrics panel and choose Expanded mode. If BitChord has no synced lyrics for a song, the overlay cannot provide them independently.
- **Fullscreen games:** the topmost card is intended for standard and borderless windows; exclusive fullscreen may cover it.

## Uninstall

Run **Remove Helper.cmd**, exit the tray helper, remove the unpacked extension from your browser, and delete the extracted folder. The script only removes its own matching optional startup shortcut. To reset retained settings, delete `%LOCALAPPDATA%\BitChordLocalOverlay\settings.json` after the overlay closes.

## Status

Compilation, the internal helper-to-window lifecycle (including state, lyric, visibility and closure messages), settings serialization, synthetic FFT frequency analysis, and all three visual previews have been tested. In v3.2.1, an end-to-end local test deliberately occupied the saved port, verified automatic fallback to a free port, verified the new browser configuration, and successfully opened, updated, and closed the overlay over authenticated HTTP. In v3.2.4, synthetic lyric fixtures cover timed component data, seeking, stale-track handling and native lyric advancement without browser updates. Live BitChord minimized playback and automatic panel detection still need real-world verification, along with WASAPI output, browser integration, global-hotkey conflicts and exclusive fullscreen compatibility. If you report a bug, include your Windows and browser versions and the error message, but never include your private local key.

## License

MIT. See [LICENSE](LICENSE).



