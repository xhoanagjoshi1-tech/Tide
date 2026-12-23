$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$publish = Join-Path $repo 'backend\bin\Release\net8.0-windows\win-x64\publish'
$stage = Join-Path $repo 'artifacts\Tide-win-x64'
$archive = Join-Path $repo 'artifacts\Tide-win-x64.zip'

Push-Location $repo
try { dotnet publish backend/Tide.csproj -p:PublishProfile=win-x64; if ($LASTEXITCODE -ne 0) { throw 'Publikimi dështoi.' } }
finally { Pop-Location }
if (-not (Test-Path -LiteralPath (Join-Path $publish 'Tide.exe'))) { throw 'Tide.exe nuk u krijua.' }
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $stage 'publish') -Force | Out-Null
Copy-Item -Path (Join-Path $publish '*') -Destination (Join-Path $stage 'publish') -Recurse -Force
foreach ($script in @('Setup.cmd','install.ps1','start-tide.ps1','stop-tide.ps1','uninstall.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination $stage -Force
}
Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination (Join-Path $stage 'README.md') -Force
New-Item -ItemType Directory -Path (Split-Path -Parent $archive) -Force | Out-Null
if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive
Write-Host "Paketa u krijua: $archive"
