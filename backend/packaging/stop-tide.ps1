$installDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $installDir 'Tide.exe'
Get-CimInstance Win32_Process -Filter "Name = 'Tide.exe'" |
    Where-Object { $_.ExecutablePath -eq $exePath -and $_.CommandLine -match '\b(daemon|tray)\b' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
