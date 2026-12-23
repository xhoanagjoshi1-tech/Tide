$target = Join-Path $env:LOCALAPPDATA 'Programs\Tide'
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Tide'
$startupShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup\Tide.lnk'
Get-CimInstance Win32_Process -Filter "Name = 'Tide.exe'" |
    Where-Object { $_.ExecutablePath -eq (Join-Path $target 'Tide.exe') -and $_.CommandLine -match '\b(daemon|tray)\b' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
if (Test-Path -LiteralPath $startMenu) { Remove-Item -LiteralPath $startMenu -Recurse -Force }
if (Test-Path -LiteralPath $startupShortcut) { Remove-Item -LiteralPath $startupShortcut -Force }
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
Write-Host 'Tide u çinstalua. Arkivi lokal te %LOCALAPPDATA%\Tide nuk u prek.'
