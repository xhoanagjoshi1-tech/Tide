# Starts the account portal on this computer for trials. With an address and a tunnel people elsewhere can use it too.
#   Nis-portalin.cmd          uses settings.json in the portal's folder
#   Nis-portalin.cmd -Prove   asks Cloudflare for a temporary address that changes every time
param(
    [switch]$Prove,
    [int]$Port = 5170,
    [string]$Folder = (Join-Path $env:LOCALAPPDATA 'TidePortal')
)
$ErrorActionPreference = 'Stop'
trap { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$local = "http://localhost:$Port"

function Test-Portal {
    try { return (Invoke-RestMethod "$local/health" -TimeoutSec 2).service -eq 'tide-cloud' } catch { return $false }
}

# The secrets go to the program itself and not to its command line, which other programs can read.
function Start-Child([string]$File, [string]$Arguments, [hashtable]$Variables) {
    $start = New-Object Diagnostics.ProcessStartInfo $File, $Arguments
    $start.UseShellExecute = $false
    $start.WorkingDirectory = Split-Path -Parent $File
    foreach ($name in $Variables.Keys) { $start.EnvironmentVariables[$name] = $Variables[$name] }
    return [Diagnostics.Process]::Start($start)
}

function Find-Cloudflared {
    $found = Get-Command cloudflared -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    $usual = Join-Path ${env:ProgramFiles(x86)} 'cloudflared\cloudflared.exe'
    if (Test-Path -LiteralPath $usual) { return $usual }
    throw 'Mungon cloudflared. Instaloje me: winget install Cloudflare.cloudflared, pastaj hap një dritare të re.'
}

if (Test-Portal) { throw "Portali po punon tashmë te $local. Mbylle atë dritare me Ctrl+C para se ta nisësh sërish." }

$Folder = (New-Item -ItemType Directory -Force -Path $Folder).FullName
$settingsFile = Join-Path $Folder 'settings.json'
if (-not (Test-Path -LiteralPath $settingsFile)) {
    [IO.File]::WriteAllText($settingsFile, @'
{
  "Portal": { "Address": "" },
  "Founders": { "Emails": "" },
  "Google": { "ClientId": "", "ClientSecret": "" },
  "Mail": {
    "Mode": "console",
    "From": "",
    "Smtp": { "Host": "smtp.gmail.com", "Port": 587, "EnableSsl": true, "Username": "", "Password": "" }
  },
  "Tunnel": { "Token": "" }
}
'@)
    Write-Host "U krijua $settingsFile. Plotësoje dhe nise portalin sërish."
}
try { $settings = Get-Content -LiteralPath $settingsFile -Raw -Encoding UTF8 | ConvertFrom-Json }
catch { throw "$settingsFile nuk lexohet. Kontrollo thonjëzat dhe presjet." }

# Both are checked before the build, so a missing piece shows at once.
$token = if ($Prove) { '' } else { "$($settings.Tunnel.Token)".Trim() }
$address = if ($Prove) { '' } else { "$($settings.Portal.Address)".Trim().TrimEnd('/') }
if ($token -and -not $address) { throw "Tuneli kërkon edhe adresën: plotëso Portal, Address te $settingsFile." }
$cloudflared = if ($Prove -or $token) { Find-Cloudflared }
$sdks = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks }
if (-not ($sdks -match '^10\.')) { throw 'Mungon .NET 10 SDK. Instaloje me: winget install Microsoft.DotNet.SDK.10, pastaj hap një dritare të re.' }

# Built next to the old copy, which goes away only when the new one is complete.
Write-Host 'Po ndërtohet portali...'
$program = Join-Path $Folder 'program'
$fresh = Join-Path $Folder 'program-i-ri'
if (Test-Path -LiteralPath $fresh) { Remove-Item -LiteralPath $fresh -Recurse -Force }
$log = dotnet publish (Join-Path $PSScriptRoot 'Tide.Cloud.csproj') -c Release -o $fresh -nodeReuse:false -v quiet --nologo
if ($LASTEXITCODE -ne 0) { $log | Write-Host; throw 'Portali nuk u ndërtua.' }
if (Test-Path -LiteralPath $program) { Remove-Item -LiteralPath $program -Recurse -Force }
Move-Item -LiteralPath $fresh -Destination $program

$portal = $null
$tunnel = $null
try {
    if ($Prove) {
        $tunnelLog = Join-Path $Folder 'tunnel.log'
        if (Test-Path -LiteralPath $tunnelLog) { Remove-Item -LiteralPath $tunnelLog }
        $tunnel = Start-Child $cloudflared "tunnel --no-autoupdate --logfile `"$tunnelLog`" --url $local" @{}
        for ($i = 0; $i -lt 60 -and -not $address -and -not $tunnel.HasExited; $i++) {
            Start-Sleep -Milliseconds 500
            if ((Test-Path -LiteralPath $tunnelLog) -and (Get-Content -LiteralPath $tunnelLog -Raw) -match 'https://(?!api\.)[a-z0-9-]+\.trycloudflare\.com') { $address = $Matches[0] }
        }
        if (-not $address) { throw 'Cloudflare nuk dha adresë. Provo sërish pas pak.' }
    }

    $variables = @{ ASPNETCORE_ENVIRONMENT = 'Production'; ASPNETCORE_URLS = $local; Portal__Folder = $Folder; Portal__Address = $address }
    # The tunnel brings the https, so the portal has no https of its own to warn about.
    $variables['Logging__LogLevel__Microsoft.AspNetCore.HttpsPolicy'] = 'Error'
    if ("$($settings.Mail.Mode)" -eq 'console') { Write-Host 'Emailet nuk dërgohen: lidhjet e tyre dalin në këtë dritare.' }
    $portal = Start-Child (Join-Path $program 'Tide.Cloud.exe') '' $variables
    for ($i = 0; $i -lt 60 -and -not $portal.HasExited -and -not (Test-Portal); $i++) { Start-Sleep -Milliseconds 500 }
    if ($portal.HasExited -or -not (Test-Portal)) { throw 'Portali nuk u nis. Arsyeja është më sipër.' }
    if ($token) { $tunnel = Start-Child $cloudflared 'tunnel --no-autoupdate --loglevel warn run' @{ TUNNEL_TOKEN = $token } }

    # While this window works, Windows does not put the computer to sleep by itself. Closing the lid still does.
    $power = Add-Type -Name Power -Namespace TidePortal -PassThru -MemberDefinition '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);'
    [void]$power::SetThreadExecutionState([uint32]2147483649)

    $public = if ($address) { $address } else { $local }
    Write-Host ''
    Write-Host "Portali:              $public"
    Write-Host "Paneli i themeluesve: $public/Admin"
    Write-Host "Të dhënat dhe kopjet: $Folder"
    Write-Host 'Ctrl+C e ndal.'
    while (-not $portal.HasExited -and -not ($tunnel -and $tunnel.HasExited)) { Start-Sleep -Seconds 1 }
    if ($portal.HasExited) { throw 'Portali u ndal.' }
    throw 'Tuneli u ndal. Kontrollo internetin dhe çelësin e tunelit.'
}
finally {
    foreach ($child in $tunnel, $portal) { if ($child -and -not $child.HasExited) { $child.Kill() } }
}
