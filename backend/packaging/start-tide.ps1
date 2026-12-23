$ErrorActionPreference = 'Stop'
$installDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $installDir 'Tide.exe'
$localData = Join-Path $env:LOCALAPPDATA 'Tide'
$portFile = Join-Path $localData 'effective-port'

$running = Get-CimInstance Win32_Process -Filter "Name = 'Tide.exe'" | Where-Object { $_.ExecutablePath -eq $exePath -and $_.CommandLine -match '\bdaemon\b' } | Select-Object -First 1
if (-not $running) { Start-Process -FilePath $exePath -ArgumentList 'daemon' -WorkingDirectory $installDir -WindowStyle Hidden }
$tray = Get-CimInstance Win32_Process -Filter "Name = 'Tide.exe'" | Where-Object { $_.ExecutablePath -eq $exePath -and $_.CommandLine -match '\btray\b' } | Select-Object -First 1
if (-not $tray) { Start-Process -FilePath $exePath -ArgumentList 'tray' -WorkingDirectory $installDir -WindowStyle Hidden }

for ($i = 0; $i -lt 30; $i++) {
    if (Test-Path -LiteralPath $portFile) {
        $port = (Get-Content -LiteralPath $portFile -Raw).Trim()
        try {
            $health = Invoke-WebRequest -Uri "http://127.0.0.1:$port/" -UseBasicParsing -TimeoutSec 1
            if ($health.StatusCode -eq 200) { Start-Process -FilePath $exePath -ArgumentList 'panel' -WindowStyle Hidden; exit 0 }
        } catch { }
    }
    Start-Sleep -Milliseconds 500
}
throw 'Tide nuk u nis. Kontrollo instalimin ose provo përsëri.'
