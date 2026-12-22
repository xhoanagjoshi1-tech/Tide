# Tide

Tide is a local-first activity archive for Windows. It captures visible text from apps the user explicitly allows, indexes it on the same computer, and provides local search, entity browsing, period summaries, activity reports, and MCP tools.

## Install the Windows prototype

1. Download and extract `Tide-win-x64.zip` from a release.
2. Double-click `Setup.cmd`. It installs Tide per-user without administrator access, starts it, and opens the local dashboard.
3. In the **Kapja** tab, choose the apps Tide may archive and save. Tide then captures only those apps.
4. Use the Tide icon near the Windows clock to pause/resume capture, open the dashboard, or stop Tide.

The dashboard shows common apps with friendly names and detects supported apps that are running. You can also enter another process name. The selection can be changed later in `%LOCALAPPDATA%\Tide\apps.txt`.

The archive stays in `%LOCALAPPDATA%\Tide\tide.db`. To remove the app while keeping the archive, run `packaging/uninstall.ps1`. To remove the archive itself, use `tide wipe` deliberately.

## Local summaries

Tide can use an Ollama model on the same computer. Set `TIDE_OLLAMA_MODEL` to an installed model name before starting Tide. `TIDE_OLLAMA_URL` is optional and must point to loopback. Without a responding local model, Tide creates a structured summary from captured facts.

## Development

```powershell
dotnet build Tide.sln
dotnet publish src/Tide/Tide.csproj -p:PublishProfile=win-x64
```

See [the project plan](docs/plan.md) for commands, configuration, API routes, and current limitations.
