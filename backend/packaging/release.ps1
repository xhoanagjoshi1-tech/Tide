# Builds the Windows installer and the update files in artifacts/release. It publishes nothing.
param(
    [string]$Version,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Output) { $Output = Join-Path $repo 'artifacts\release' }
$publish = Join-Path $repo 'artifacts\publish'

Push-Location $repo
try {
    if (-not $Version) { $Version = (dotnet msbuild backend/Tide.csproj -getProperty:Version).Trim() }
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Mjetet nuk u shkarkuan.' }
    if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
    dotnet publish backend/Tide.csproj -p:PublishProfile=win-x64 -p:Version=$Version -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Publikimi dështoi.' }

    # The program is installed in %LOCALAPPDATA%\<packId>, and that whole folder is deleted when it is removed.
    # The archive lives in %LOCALAPPDATA%\Tide, so the name must never be "Tide".
    dotnet vpk pack --packId TideDesktop --packVersion $Version --runtime win-x64 --packDir $publish --mainExe Tide.exe `
        --packTitle Tide --packAuthors Tide --icon backend/Windows/tide.ico --noPortable --outputDir $Output
    if ($LASTEXITCODE -ne 0) { throw 'Instaluesi nuk u krijua.' }
}
finally { Pop-Location }
Write-Host "Instaluesi $Version është te $Output"
