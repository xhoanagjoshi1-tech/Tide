# Tide

Tide is a local-first activity archive for Windows and macOS. It captures visible text from apps the user explicitly allows, indexes it on the same computer, and provides local search, entity browsing, period summaries, activity reports, and MCP tools.

## Source layout

- `frontend/` contains the dashboard: one page (`index.html`, `style.css`) and plain browser modules.
  `app.js` starts it, `sea.js` draws the sky, sea and sun, `touch.js` answers every touch, and
  `day.js`, `memories.js`, `settings.js` and `auth.js` hold the parts a person uses. The font and
  the icon are served by Tide, so the dashboard works without an internet connection.
- `prototip/` is a standalone preview of the design with sample data.
- `backend/` contains the .NET 10 API, authentication, SQLite store, platform capture helpers and Windows packaging.
  `backend/Search/` holds the search: words, passages, the language model and how the results are ordered.

The build embeds the frontend in the executable. Rebuild after changing either folder.
There is no separate web server or Node.js dependency.

## The dashboard

The dashboard is one vertical world. Today is the surface of the sea, older memories lie deeper, and the settings are up in the sky.

- **Surface**: the height of the wave is how much you worked in each hour of the day. Click it to see the time in each program. Tasks are paper boats; click one to finish it.
- **Memories**: one bubble for each page, document or conversation of a day, bigger when it was captured more often. Open one to read and copy its text, move through its versions during the day, or delete it. A deleted memory can be brought back for five seconds and is then erased from the disk.
- **Topics**: names you describe yourself. Choosing one leaves only the memories that mention it.
- **Search**: press Ctrl+K or ⌘K. Accents do not matter, and a word also finds its other forms: `Himarës` finds `Himarë`. With the model from the settings, Tide also finds memories that say the same thing in other words.
- **Settings**: programs, how often Tide reads, excluded sites, how long captures are kept, deleting a period, search by meaning, the account, sounds and animations.

Entities found automatically, weekly summaries and reports for any range of dates are available through the command line and MCP.

## Dashboard access

Open the local URL printed by Tide. On first use enter the local code from
`setup-code.txt` in the data directory. On macOS use Finder → Go → Go to Folder
and enter `~/Library/Application Support/Tide`. On Windows enter
`%LOCALAPPDATA%\Tide` in Explorer. The code stays unchanged across logins and
restarts. Linking an account disables code login without removing the file. Keep this file private.

Under **Cilësimet**, **Llogaria** choose one provider for this device.

- [Google Cloud](https://console.cloud.google.com/auth/clients) — select a project,
  configure the OAuth audience and add yourself as a test user if applicable.
  Create an OAuth client of type **Desktop app**. Download its JSON and select
  it in Tide. Never commit the JSON.
- [Microsoft Entra](https://entra.microsoft.com/) — register a public mobile and
  desktop app supporting organizational and personal Microsoft accounts. Set
  the public client redirect to the exact loopback address displayed in Tide,
  usually `http://127.0.0.1:3333/auth/return/microsoft`. For HTTP with an IP
  literal use the [application manifest](https://learn.microsoft.com/en-us/entra/identity-platform/reply-url#prefer-127001-over-localhost).
  Register any other ports you use. Enter the Application (client) ID in Tide.

After successful authorization the provider and account identifier are bound
to this archive. The local setup code stops working. OAuth uses code flow
with PKCE. The local account file includes desktop client configuration.
Provider access tokens are used in memory for UserInfo. Tide sends no archive
content to the identity provider. Each tab's session expires after eight hours
or a server restart. Signing out ends dashboard access and leaves capture
settings unchanged. Authentication protects the dashboard. Local CLI, MCP,
database files and the native API token still rely on OS account permissions.

## Install on Windows

1. Run `TideDesktop-win-Setup.exe`. It installs Tide for the current user, without administrator access, and opens the dashboard. Tide is not signed yet, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**.
2. Sign in, press **Zgjidh programet** and switch on the programs Tide may read, then press **Nis regjistrimin**.
3. The Tide icon near the Windows clock starts and stops recording, opens the dashboard and stops Tide.

Tide starts together with Windows and updates itself. Both can be switched off under **Cilësimet**, **Programi**. It asks GitHub for a new version a minute after it starts and then every six hours, and downloads it. The new version takes over the next time Tide starts, or at once with **Rinis dhe kalo në…**. GitHub sees the address of the computer and the version that asks, and nothing from the archive. An update also ends the copy of Tide that Claude uses, so restart Claude afterwards.

The program is in `%LOCALAPPDATA%\TideDesktop`. The archive stays apart, in `%LOCALAPPDATA%\Tide`. Remove the program in Windows **Settings**, **Apps**. That leaves the archive in place; delete its folder yourself if you no longer want it. Errors are written to `errors.log` in the archive folder and are never sent anywhere.

To let Claude search Tide, use `%LOCALAPPDATA%\TideDesktop\current\Tide.exe` with the argument `mcp`.

Version 0.2 came as a ZIP file and does not update itself. Before installing this one, run `uninstall.ps1` from that ZIP file. The archive is kept and is upgraded on the first start. After that the earlier version can no longer use it.

## Privacy

- Passwords, API keys, tokens, private keys, payment cards, IBANs and US social security numbers that Tide recognises are replaced with a marker before text is stored. Recognition is pattern based, so it cannot catch every secret. Names, email addresses and phone numbers are kept.
- In browsers Tide archives a page only when it can read the page's address. Private windows are skipped. Banks, password managers and sign-in pages are excluded by default; edit the list under **Cilësimet**, **Privatësia** or in `excluded-sites.txt`. The check uses the address of the page itself, so an excluded site shown in a frame inside another page is still read.
- Addresses are stored without fragments and without query values, except harmless ones such as a search term.
- Captures are kept until you delete them, or for the period chosen under **Privatësia**. Tide says how many captures a shorter period erases before it is saved. You can also delete any range of days there, or a single memory. Tide never captures its own dashboard. Deleted text is overwritten in the database file.
- An archive from an earlier version is upgraded on first start. Secrets found in old captures are masked then too.

## Search by meaning

Search by words always works. To also search by meaning, open **Cilësimet**, **Kërkimi sipas kuptimit** and download the model (124 MB, once). Tide fetches [paraphrase-multilingual-MiniLM-L12-v2](https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2) (Apache 2.0) from Hugging Face, always the same version, and keeps it only if its checksum is right. The request carries nothing about you or your archive.

The model then runs on this computer with ONNX Runtime. Captured text and questions never leave it. Tide reads the archive in the background, newest captures first, and works a quarter of the time so the computer stays free. It uses about 180 MB of memory while it reads or answers and frees most of it a minute or two later. New captures are found by words at once and by meaning within about five minutes.

What the model has read is kept in `tide.db` as numbers, once for each different passage, and is deleted together with the text. **Hiqe modelin** removes the model and these numbers.

On Windows the model needs the [Microsoft Visual C++ Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe), which most computers already have. On macOS it needs an Apple silicon processor.

## Local summaries

Tide can use an Ollama model on the same computer. Set `TIDE_OLLAMA_MODEL` to an installed model name before starting Tide. `TIDE_OLLAMA_URL` is optional and must point to loopback. Without a responding local model, Tide creates a structured summary from captured facts.

## Development

Tide needs the .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`.

```powershell
dotnet build Tide.sln
dotnet test Tide.sln
backend/packaging/release.ps1
```

`release.ps1` builds the installer and the update files in `artifacts/release` with [Velopack](https://docs.velopack.io) and publishes nothing. The version is in `backend/Tide.csproj`. To publish, raise the version, run the script and add every file from `artifacts/release` to a GitHub release named after it. Installed copies find it on their own. Keep the earlier files in the folder, so the script can also build the small update that contains only the changes.

To try an update before publishing it, set `TIDE_UPDATES` to a folder or a web address with these files before starting an installed Tide.

See [the project plan](plan.md) for commands, configuration, API routes, and current limitations.

## Run on macOS

Install the .NET 10 SDK and Xcode Command Line Tools. Double-click
`Run-Tide.command` or run `./Run-Tide.command` from the repository root.
The desktop launcher opens a dedicated Chrome or Edge window. Without either browser it opens the local URL in the default browser.
Keep Terminal open and press Ctrl+C to stop. There is no macOS tray icon.

Under **Cilësimet**, switch on TextEdit and click **Nis regjistrimin**. Click the same button, now **Po regjistron**, to pause without losing your selection. Grant Accessibility to the
launching app or helper identified by macOS under System Settings → Privacy
& Security → Accessibility. Restart if prompted. Type a unique, non-sensitive
phrase in a named TextEdit document, keep it active for ten seconds, then
search for that phrase. Switch every program off to disable capture.

On macOS the default mode listens for app, window, focus and value changes
in selected apps with a 160 ms debounce and a one-second fallback. Some apps
do not emit every notification. Under **Sa shpesh lexon**, choose **Shumë shpesh** (500 ms) or
**Kursim** (5 s) instead to disable event monitoring. These are target
intervals; slow Accessibility requests can take longer. Accessibility support varies by app. Static text can
include offscreen content and private window detection depends on titles.
Only select apps whose contents you are comfortable archiving.
Data lives in `~/Library/Application Support/Tide` by default.
Set `TIDE_DATA_DIR` to a separate directory for isolated tests on either platform.


To start the developer build on either platform run
`dotnet run --project backend/Tide.csproj -- desktop` from the repository root.
For the isolated authentication smoke test on macOS build Debug and run
`python3 backend/tests/auth_smoke.py` with dotnet on PATH.

Run `dotnet run --project backend/Tide.csproj -- panel` to reopen the window while Tide is running. Closing the window leaves the daemon running. Press ⌘K or Ctrl+K to search, ↑ or ↓ to navigate results and Esc to close them.
