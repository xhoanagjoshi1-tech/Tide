# Tide

Tide is a local-first activity archive for Windows. It captures visible text from apps the user explicitly allows, indexes it on the same computer, and provides local search, entity browsing, period summaries, activity reports, and MCP tools.

## Install the Windows prototype

1. Download and extract `Tide-win-x64.zip` from a release.
2. Run `packaging/install.ps1` in PowerShell. Installation is per-user and does not need administrator access.
3. Open **Nis Tide** from the Start Menu. The local dashboard opens in the browser.
4. Add process names to `%LOCALAPPDATA%\Tide\apps.txt`, one per line, such as `msedge`, `chrome`, `code`, or `slack`.
5. Use **Ndalo Tide** from the Start Menu when you want to stop capture.

The archive stays in `%LOCALAPPDATA%\Tide\tide.db`. To remove the app while keeping the archive, run `packaging/uninstall.ps1`. To remove the archive itself, use `tide wipe` deliberately.

## Local summaries

Tide can use an Ollama model on the same computer. Set `TIDE_OLLAMA_MODEL` to an installed model name before starting Tide. `TIDE_OLLAMA_URL` is optional and must point to loopback. Without a responding local model, Tide creates a structured summary from captured facts.

## Development

```powershell
dotnet build Tide.sln
dotnet publish src/Tide/Tide.csproj -p:PublishProfile=win-x64
```

See [the project plan](docs/plan.md) for commands, configuration, API routes, and current limitations.
