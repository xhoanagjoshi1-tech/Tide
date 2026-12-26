# Tide

Tide is a local-first activity archive for Windows and macOS. It captures visible text from apps the user explicitly allows, indexes it on the same computer, and provides local search, entity browsing, period summaries, activity reports, and MCP tools.

## Source layout

- `frontend/` contains the dashboard markup, styling and browser scripts.
- `backend/` contains the .NET 8 API, authentication, SQLite store, platform capture helpers and Windows packaging.

The build embeds the frontend in the executable. Rebuild after changing either folder.
There is no separate web server or Node.js dependency.

## Dashboard access

Open the local URL printed by Tide. On first use enter the local code from
`setup-code.txt` in the data directory. On macOS use Finder → Go → Go to Folder
and enter `~/Library/Application Support/Tide`. On Windows enter
`%LOCALAPPDATA%\Tide` in Explorer. The code stays unchanged across logins and
restarts. Linking an account disables code login without removing the file. Keep this file private.

In the account panel choose one provider for this device.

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

## Install the Windows prototype

1. Download and extract `Tide-win-x64.zip` from a release.
2. Double-click `Setup.cmd`. It installs Tide per-user without administrator access, starts it, and opens the local dashboard.
3. Sign in, choose apps in **Kapja**, save, then press **Nis regjistrimin**.
4. Use the Tide icon near the Windows clock to pause/resume capture, open the dashboard, or stop Tide.

The dashboard shows common apps with friendly names and detects supported apps that are running. You can also enter another process name. The selection can be changed later in `%LOCALAPPDATA%\Tide\apps.txt`.

The archive stays in `%LOCALAPPDATA%\Tide\tide.db`. To remove the app while keeping the archive, run `backend/packaging/uninstall.ps1`. To remove the archive itself, use `tide wipe` deliberately.

## Privacy

- Passwords, API keys, tokens, private keys, payment cards, IBANs and US social security numbers that Tide recognises are replaced with a marker before text is stored. Recognition is pattern based, so it cannot catch every secret. Names, email addresses and phone numbers are kept.
- In browsers Tide archives a page only when it can read the page's address. Private windows are skipped. Banks, password managers and sign-in pages are excluded by default; edit the list under **Privatësia** or in `excluded-sites.txt`. The check uses the address of the page itself, so an excluded site shown in a frame inside another page is still read.
- Addresses are stored without fragments and without query values, except harmless ones such as a search term.
- Captures are kept until you delete them, or for the period chosen under **Privatësia**. You can also delete any range of days there. Deleted text is overwritten in the database file.
- An archive from an earlier version is upgraded on first start. Secrets found in old captures are masked then too.

## Local summaries

Tide can use an Ollama model on the same computer. Set `TIDE_OLLAMA_MODEL` to an installed model name before starting Tide. `TIDE_OLLAMA_URL` is optional and must point to loopback. Without a responding local model, Tide creates a structured summary from captured facts.

## Development

```powershell
dotnet build Tide.sln
dotnet test Tide.sln
dotnet publish backend/Tide.csproj -p:PublishProfile=win-x64
```

See [the project plan](plan.md) for commands, configuration, API routes, and current limitations.

## Run on macOS

Install the .NET 8 SDK and Xcode Command Line Tools. Double-click
`Run-Tide.command` or run `./Run-Tide.command` from the repository root.
The desktop launcher opens a dedicated Chrome or Edge window. Without either browser it opens the local URL in the default browser.
Keep Terminal open and press Ctrl+C to stop. There is no macOS tray icon.

In **Kapja**, select TextEdit, save and click **Nis regjistrimin**. Use **Ndalo regjistrimin** to pause without losing your selection. Grant Accessibility to the
launching app or helper identified by macOS under System Settings → Privacy
& Security → Accessibility. Restart if prompted. Type a unique, non-sensitive
phrase in a named TextEdit document, keep it active for ten seconds, then
search for that phrase. Clear the selection and save to disable capture.

On macOS the default mode listens for app, window, focus and value changes
in selected apps with a 160 ms debounce and a one-second fallback. Some apps
do not emit every notification. Under **Kapja**, choose a fixed 500 ms or
5 s interval instead and save to disable event monitoring. These are target
intervals; slow Accessibility requests can take longer. Accessibility support varies by app. Static text can
include offscreen content and private window detection depends on titles.
Only select apps whose contents you are comfortable archiving.
Data lives in `~/Library/Application Support/Tide` by default.
Set `TIDE_DATA_DIR` to a separate directory for isolated tests on either platform.


To start the developer build on either platform run
`dotnet run --project backend/Tide.csproj -- desktop` from the repository root.
For the isolated authentication smoke test on macOS build Debug and run
`python3 backend/tests/auth_smoke.py` with dotnet on PATH.

Run `dotnet run --project backend/Tide.csproj -- panel` to reopen the window while Tide is running. Closing the window leaves the daemon running. Press ⌘K or Ctrl+K to search, ↑ or ↓ to navigate results and Esc to clear them.
