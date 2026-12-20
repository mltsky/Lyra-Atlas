# YouTube Music plugin for Lyra

Adds a **YouTube Music** button beside the desktop mode's settings. It opens YouTube Music's own web player as a tab (sign in once, then browse and play). What plays is shown by the whole app and sent to Last.fm, Discord and the control API; the app's own play, pause, next, previous, seek, volume and mute work the page.

- Install: double-click the `.lyraplugin` (or drag it onto Lyra). Remove it in *Settings › Add-ons › Plugins*.
- Needs Lyra 2.61.0 or newer and the WebView2 runtime.
- `plugin.json` names the site (`stream.home`); `bridge.js` is the only code, and runs only on that site's pages. It reads what the page plays and presses the page's buttons.
- The button shows `icon.png` (white, transparent); replace the file to change it.
- Pack it: `powershell -ExecutionPolicy Bypass -File plugins\ytmusic\pack.ps1`.
