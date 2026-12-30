# Tide

Tide is a local-first activity archive for Windows and macOS. It captures visible text from apps the user explicitly allows, indexes it on the same computer, and provides local search, entity browsing, period summaries, activity reports, and MCP tools.

## Source layout

- `frontend/` contains the dashboard: one page (`index.html`, `style.css`) and plain browser modules.
  `app.js` starts it, `sea.js` draws the sky, sea and sun, `touch.js` answers every touch, and
  `day.js`, `memories.js`, `chat.js`, `settings.js`, `permission.js` and `auth.js` hold the parts a person uses. The font and
  the icon are served by Tide, so the dashboard works without an internet connection.
- `src/Tide.Cloud/` is the website with the accounts, the plans and the founders' dashboard. See [platform.md](platform.md).
- `prototip/` is a standalone preview of the design with sample data.
- `backend/` contains the .NET 10 API, dashboard access, SQLite store, platform capture helpers and Windows packaging.
  `backend/Search/` holds the search: words, passages, the language model and how the results are ordered.
  `backend/Chat/` holds the questions to Claude: what it may look at, the answers and what is kept of them.

The build embeds the frontend in the executable. Rebuild after changing either folder.
The program needs no separate web server and no Node.js.

## The dashboard

The dashboard is one vertical world. Today is the surface of the sea, older memories lie deeper, and the settings are up in the sky.

- **Surface**: the height of the wave is how much you worked in each hour of the day. Click it to see the time in each program. Tasks are paper boats; click one to finish it.
- **Memories**: one bubble for each page, document or conversation of a day, bigger when it was captured more often. Open one to read and copy its text, move through its versions during the day, or delete it. A deleted memory can be brought back for five seconds and is then erased from the disk.
- **Topics**: names you describe yourself. Choosing one leaves only the memories that mention it.
- **Search**: press Ctrl+K or ⌘K. Accents do not matter, and a word also finds its other forms: `Himarës` finds `Himarë`. With the model from the settings, Tide also finds memories that say the same thing in other words.
- **Pyet Tide**: write a question in the search field, search, and press this button. The answer comes in words, and every numbered bubble opens the memory it came from. See [Questions to the archive](#questions-to-the-archive).
- **Settings**: programs, how often Tide reads, excluded sites, how long captures are kept, deleting a period, search by meaning, questions to the archive, the account, sounds and animations.

Entities found automatically, weekly summaries and reports for any range of dates are available through the command line and MCP.

## Accounts and dashboard access

Tide opens the dashboard itself, from the icon near the clock or with `tide panel`. It passes the page a one-time ticket, so an address typed by hand, another web page or another user of the computer gets nothing. The page stays signed in for 30 days, also across an update.

When Tide knows the address of an account portal, it asks the person to create an account or sign in there first, with Google or with an email and password. The portal asks once more before it connects the computer, and the answer returns only to the Tide that started the sign-in (a one-time code with PKCE). After that the dashboard also opens without internet. Recording, the command line and MCP do not depend on the account.

The address is empty for now, so Tide works without accounts. To use one, set `TIDE_PORTAL` before starting Tide, or build with `-p:TidePortal=https://…`. Only `https` is accepted, except for an address on the same computer.

The archive belongs to the first account that signs in. **Dil** keeps that link and **Ndrysho llogarinë** removes it. Both are under **Cilësimet**, **Llogaria**. The link and the key of this computer are in `account.json` in the archive folder.

**What the portal receives.** Once an hour Tide sends, for each day since the person signed in, the minutes of recorded activity and the number of searches, together with the version of Tide. It never sends texts, titles, addresses, search words or names of programs. The switch **Dërgo numrat e përdorimit** stops it, and days that pass while it is off are not sent later.

## Install on Windows

1. Run `TideDesktop-win-Setup.exe`. It installs Tide for the current user, without administrator access, and opens the dashboard. Tide is not signed yet, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**.
2. If Tide asks for an account, create one or sign in. Press **Zgjidh programet** and switch on the programs Tide may read, then press **Nis regjistrimin**.
3. The Tide icon near the Windows clock starts and stops recording, opens the dashboard and stops Tide.

Tide starts together with Windows and updates itself. Both can be switched off under **Cilësimet**, **Programi**. It asks GitHub for a new version a minute after it starts and then every six hours, and downloads it. The new version takes over the next time Tide starts, or at once with **Rinis dhe kalo në…**. GitHub sees the address of the computer and the version that asks, and nothing from the archive. An update also ends the copy of Tide that Claude uses, so restart Claude afterwards.

The program is in `%LOCALAPPDATA%\TideDesktop`. The archive stays apart, in `%LOCALAPPDATA%\Tide`. Remove the program in Windows **Settings**, **Apps**. That leaves the archive in place; delete its folder yourself if you no longer want it. Errors are written to `errors.log` in the archive folder and are never sent anywhere.

To let Claude search Tide, use `%LOCALAPPDATA%\TideDesktop\current\Tide.exe` with the argument `mcp`.

Version 0.2 came as a ZIP file and does not update itself. Before installing this one, run `uninstall.ps1` from that ZIP file. The archive is kept and is upgraded on the first start. After that the earlier version can no longer use it.

## Privacy

- Passwords, API keys, tokens, private keys, payment cards, IBANs, Albanian personal numbers and US social security numbers that Tide recognises are replaced with a marker before text is stored. Recognition is pattern based, so it cannot catch every secret. The personal number of a foreign resident looks like a business number, so it is replaced only right after a label such as `Numri personal` or `NID`. Names, email addresses and phone numbers are kept.
- In browsers Tide archives a page only when it can read the page's address. Private windows are skipped. Banks, password managers, sign-in pages, e-Albania, the tax office, Gmail and WhatsApp are excluded by default; edit the list under **Cilësimet**, **Privatësia** or in `excluded-sites.txt`. The check uses the address of the page itself, so an excluded site shown in a frame inside another page is still read.
- Addresses are stored without fragments and without query values, except harmless ones such as a search term.
- Captures are kept until you delete them, or for the period chosen under **Privatësia**. Tide says how many captures a shorter period erases before it is saved. You can also delete any range of days there, or a single memory. Tide never captures its own dashboard. Deleted text is overwritten in the database file.
- The archive is not encrypted yet. Anyone who can use your account on this computer can open it.
- **Kopjo numrat e provës** under **Programi** copies the minutes and searches of the last 14 days, so that a tester can send them. The button only copies and sends nothing.
- An archive from an earlier version is upgraded on first start. Secrets found in old captures are masked then too.

## Questions to the archive

Claude, a service of Anthropic on the internet, answers questions about the archive. This is off until you allow it, before the first question or under **Cilësimet**, **Biseda me arkivin**. It needs a key from the [Claude Console](https://platform.claude.com/settings/keys) and is paid from the credit there. A Claude subscription does not include it. Tide asks `claude-haiku-5-5`; set `TIDE_CLAUDE_MODEL` before starting Tide to use another model.

Claude does not get the archive. It asks Tide to search, to read one memory, to list a day or to add up the time, and Tide sends back what it found: at most 8 memories for a search, and about 60,000 characters for one question.

- Your question, the last answers of the same conversation, and the parts that were found go to `api.anthropic.com`. **Çfarë iu dërgua Claude** under each answer shows these parts word for word.
- Names, email addresses and phone numbers go as they are. Text is checked once more for the [secrets that Tide recognises](#privacy), also when an earlier version stored it.
- Programs that are switched off under **Programe që mund të dërgohen** are not searched, listed or named. WhatsApp, Signal, Telegram, Viber and Messenger start switched off. This is about programs: the same service open in a browser counts as the browser, so exclude its address as well. Pages of excluded sites are not sent, also when they were captured before you excluded them.
- Claude can only read. A page that was captured with instructions in it cannot make Tide change or send anything beyond these searches.
- Anthropic [normally deletes what it receives within 30 days](https://privacy.claude.com/en/articles/7996866-how-long-do-you-store-my-organization-s-data), and keeps it longer when the law requires it or when it is flagged for breaking the usage rules.
- Conversations stay in `tide.db` on this computer. Deleting a memory, a period or the whole archive also deletes the conversations that were sent any of it, and old ones leave with the period chosen under **Privatësia**.
- The key is in `claude-key` in the archive folder. On Windows only your account on this computer can read it. On macOS it is a file that only you can open.
- At most 50 questions a day are sent. Choose 20 or 100 under **Pyetje në ditë, më së shumti**. This counts questions, not money, so set a spending limit in the Claude Console too.

An answer can still be wrong, so open its sources before you rely on it. The answers have been tested with a stand-in for Claude, not yet with the real model.

## Search by meaning

Search by words always works. To also search by meaning, open **Cilësimet**, **Kërkimi sipas kuptimit** and download the model (124 MB, once). Tide fetches [paraphrase-multilingual-MiniLM-L12-v2](https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2) (Apache 2.0) from Hugging Face, always the same version, and keeps it only if its checksum is right. The request carries nothing about you or your archive.

The model then runs on this computer with ONNX Runtime. This search sends neither captured text nor what you look for anywhere. Tide reads the archive in the background, newest captures first, and works a quarter of the time so the computer stays free. It uses about 180 MB of memory while it reads or answers and frees most of it a minute or two later. New captures are found by words at once and by meaning within about five minutes.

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

`release.ps1` builds the installer and the update files in `artifacts/release` with [Velopack](https://docs.velopack.io) and publishes nothing. The version is in `backend/Tide.csproj`. To publish, raise the version, run the script and add every file from `artifacts/release` to a GitHub release named after it. Installed copies find it on their own, without signing in to GitHub, so this repository must stay public. Before making it private, move the releases to a public one and change `Latest` in `backend/Windows/Updates.cs`; copies that are already installed keep asking the old address. Keep the earlier files in the folder, so the script can also build the small update that contains only the changes.

To try an update before publishing it, set `TIDE_UPDATES` to a folder or a web address with these files before starting an installed Tide.

To try the sign-in, start the portal with `dotnet run --project src/Tide.Cloud --launch-profile http`, or [the way testers would use it](#run-the-portal-on-this-computer). In a second window set `$env:TIDE_PORTAL = "http://localhost:5170"` and, to leave your own archive alone, `$env:TIDE_DATA_DIR = "$env:TEMP\tide-prove"`. Then run `dotnet run --project backend/Tide.csproj -- desktop`. The link that confirms the email appears in the window of the portal. To see the founders' dashboard at `/Admin`, set `$env:Founders__Emails` to your email before you start the portal.

See [the project plan](plan.md) for commands, configuration, API routes, and current limitations.

## Run the portal on this computer

For trials with a few people the portal can run on a Windows laptop. Double-click `Nis-portalin.cmd`. It builds the portal, starts it at `http://localhost:5170` and keeps Windows awake while the window is open. Closing the lid still puts the computer to sleep, and nobody can then create an account or sign in. Ctrl+C stops everything.

Everything the portal needs to keep is in `%LOCALAPPDATA%\TidePortal`, outside the repository:

- `settings.json` holds the founders' emails, the Google keys, the email account and the tunnel key. The first start creates it empty. Restart the portal after a change. Never copy this file into the repository or a chat.
- `portal.db` is the database with the accounts.
- `keys` keeps people signed in across restarts and new versions. On Windows only this user on this computer can read them.
- `backups` gets one checked copy a day for the last 14 days, and one before a new version changes the database. They are on the same disk, so copy them somewhere else now and then. To go back to one, stop the portal, delete `portal.db`, `portal.db-wal` and `portal.db-shm`, and copy the backup in as `portal.db`.

With `"Mode": "console"` under `Mail` nothing is sent and the links appear in the window. To send them from a Gmail account, set `Mode` to `smtp`, `From` and `Username` to its address, and `Password` to an [app password](https://support.google.com/accounts/answer/185833).

To let people elsewhere in, install Cloudflare's tunnel with `winget install Cloudflare.cloudflared` and choose one:

- **For an hour:** `Nis-portalin.cmd -Prove` gets a temporary address that changes at every start. No account or domain is needed, but Google sign-in would need the new address each time.
- **For longer:** put your domain in Cloudflare and create a tunnel there that leads to `http://localhost:5170`. Write the address under `Portal`, `Address` and the key of the tunnel under `Tunnel`, `Token`. Register `https://<domain>/signin-google` in Google Cloud.

Testers set `TIDE_PORTAL` to that address before they start Tide. Anyone who has the address can open the portal, so one internet address gets 10 attempts a minute to sign in or register and 20 emails an hour (`Limits:AttemptsPerMinute`, `Limits:EmailsPerHour`).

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
