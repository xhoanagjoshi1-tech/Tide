param([switch]$AutoStart)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'publish'
if (-not (Test-Path -LiteralPath (Join-Path $source 'Tide.exe'))) {
    $source = Join-Path $PSScriptRoot '..\src\Tide\bin\Release\net8.0-windows\win-x64\publish'
}
if (-not (Test-Path -LiteralPath (Join-Path $source 'Tide.exe'))) {
    throw 'Publikimi mungon. Së pari ekzekuto: dotnet publish src/Tide/Tide.csproj -p:PublishProfile=win-x64'
}
$target = Join-Path $env:LOCALAPPDATA 'Programs\Tide'
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'start-tide.ps1') -Destination $target -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'stop-tide.ps1') -Destination $target -Force

$dataDir = Join-Path $env:LOCALAPPDATA 'Tide'
$appsFile = Join-Path $dataDir 'apps.txt'
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
if (-not (Test-Path -LiteralPath $appsFile)) {
    Write-Host 'Shkruaj aplikacionet që Tide lejohet të arkivojë, të ndara me presje.'
    Write-Host 'Shembuj procesesh: msedge, chrome, firefox, code, slack'
    $apps = Read-Host 'Aplikacionet'
    $entries = @($apps -split ',' | ForEach-Object { $_.Trim() -replace '\.exe$','' } | Where-Object { $_ })
    if ($entries.Count -gt 0) {
        Set-Content -LiteralPath $appsFile -Value $entries -Encoding utf8
    } else {
        Set-Content -LiteralPath $appsFile -Value '# Add allowed process names here, one per line.' -Encoding utf8
        Write-Host 'Nuk u zgjodh asnjë aplikacion; mund ta plotësosh apps.txt më vonë.'
    }
}

$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Tide'
New-Item -ItemType Directory -Path $startMenu -Force | Out-Null
$shell = New-Object -ComObject WScript.Shell
foreach ($entry in @(@('Nis Tide', 'start-tide.ps1'), @('Ndalo Tide', 'stop-tide.ps1'))) {
    $shortcut = $shell.CreateShortcut((Join-Path $startMenu ($entry[0] + '.lnk')))
    $shortcut.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $shortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$(Join-Path $target $entry[1])`""
    $shortcut.WorkingDirectory = $target
    $shortcut.Save()
}
if ($AutoStart) {
    $startup = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup'
    $shortcut = $shell.CreateShortcut((Join-Path $startup 'Tide.lnk'))
    $shortcut.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $shortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$(Join-Path $target 'start-tide.ps1')`""
    $shortcut.WorkingDirectory = $target
    $shortcut.Save()
}
Write-Host 'Tide u instalua. Po hap panelin lokal…'
$startScript = Join-Path $target 'start-tide.ps1'
$arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$startScript`""
Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -ArgumentList $arguments -WorkingDirectory $target -WindowStyle Hidden
