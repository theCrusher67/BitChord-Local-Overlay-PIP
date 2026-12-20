# BitChord Local Overlay

An unofficial, compact, title-bar-free mini player for **BitChord Web** on Windows. Open it directly from the web player, keep it above other windows, and drag it wherever you like.

This is an independent community project, not an official BitChord release. It does not include or redistribute BitChord's application, music, or album artwork.

## What it does

- A small 292 x 76 px frameless floating card
- Song title, artist, album art, elapsed time and progress
- Hover controls for play/pause, previous/next and seeking
- A **Mini player** button on the BitChord site and an Alt+Shift+P shortcut
- Runs locally without native-messaging registry entries or administrator privileges
- Optional helper startup at Windows sign-in

The bars on the card represent playback progress; they are not a live audio spectrum.

## Install

**Requirements:** Windows 10/11, Brave or another compatible Chromium browser, and the BitChord Web player at https://bitchord-8bw.pages.dev/.

1. Download **BitChord-Local-Overlay-Windows.zip** from [Releases](../../releases/latest).
2. Extract the entire archive to a permanent, writable folder.
3. Double-click **Install Helper.cmd**. It creates a new private connection key on your computer and starts the helper. Wait for the local connection to be verified. Choose Y to start it automatically at sign-in, or N to run it manually.
4. In Brave, open `brave://extensions` (Chrome: `chrome://extensions`).
5. Enable Developer mode. Remove any older version of this overlay extension, click **Load unpacked**, and select the extracted **extension** subfolder.
6. Reload BitChord, start a track, and click **Mini player**.

The helper appears in the Windows notification area (possibly under the hidden icons arrow). If it is not running, double-click **Start Helper.cmd**. Right-click the mini player to close it or reset its location. Click the same web button to close it.

Do not move the extracted folder after installation, because Brave's unpacked extension and any optional startup shortcut reference that location. Run the installer again after moving or updating it.

## Build from source

The release is built from the C# and JavaScript in this repository. No package manager is needed. On Windows:

1. Clone or download this repository.
2. Double-click **Build.cmd** to compile the helper and card using the .NET Framework 4.x compiler included with Windows.
3. Follow the installation instructions starting at step 3.

To create a distributable archive, run `Package.cmd` from the repository root. The resulting archive is in `dist/`. An optional GitHub Actions release workflow is included as `release-workflow.example.yml`; maintainers can copy it to `.github/workflows/release.yml` to enable tagged builds.

## Privacy and security

The extension communicates with the local helper only at `127.0.0.1:46283`. It does not proxy or download music. Song metadata, playback progress, and permitted artwork are exchanged to display the mini player. The browser can fetch artwork from a limited set of HTTPS image CDN domains.

The installation generates a unique random 256-bit key for each installation. Do not post `native/key.txt` or `extension/config.js`: both are generated locally, ignored by Git, and excluded from the release. The helper rejects requests without the key and restricts browser origins. It listens only on loopback, not the LAN.

The extension is unpacked rather than distributed through a browser store; the Windows executables are not code-signed. Review or build the included source if you prefer. Do not disable security software or browser protections to install it. If a browser version explicitly asks to grant local network access, review the request before granting it.

## Troubleshooting

- **Cannot connect to the local helper:** run Start Helper.cmd, then reload BitChord. Ensure the helper is running in the tray.
- **Update from an old version:** remove the old BitChord Frameless Mini Player extension first. Load the new extension only after running Install Helper.cmd.
- **Port already in use:** exit any previous copy of the local helper from the tray. Then start this one.
- **No overlay metadata:** try starting or changing a track and reloading the page. This integration depends on BitChord's web player and its media-session data.
- **Fullscreen games:** the topmost card is intended for standard and borderless windows; exclusive fullscreen may cover it.

## Uninstall

Run **Remove Helper.cmd**, exit the tray helper, remove the unpacked extension from your browser, and delete the extracted folder. The script only removes its own matching optional startup shortcut.

## Status

The local service has been tested for authorized connection, opening the overlay, playback-state updates, polling, closure, and rejection of unauthorized requests. Browser integration and compatibility across Chromium versions still need wider real-world verification. If you report a bug, include your Windows and browser versions and the error message, but never include your private local key.

## License

MIT. See [LICENSE](LICENSE).

