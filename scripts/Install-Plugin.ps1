<#
.SYNOPSIS
  Installs or updates the FanControl.GigabyteWaterforceX2 plugin from a GitHub release.
.DESCRIPTION
  Downloads the release zip (latest unless -Version is given), verifies its SHA256, closes FanControl
  gracefully if it is running, backs up the files it replaces, copies the plugin into FanControl's Plugins
  folder and starts FanControl again if it had been running. An existing plugin .json settings file is kept.
  Run from an elevated PowerShell when FanControl is under Program Files.
.PARAMETER FanControlDirectory
  FanControl install folder. Detected from the registry, then Program Files, when omitted.
.PARAMETER Version
  Release to install, for example 1.2.0. Default: latest.
.PARAMETER Token
  GitHub token, needed only while the repository is private. Defaults to $env:GITHUB_TOKEN.
.PARAMETER SourceZip
  Install from a local release zip instead of downloading (offline use and testing).
.PARAMETER NoRestart
  Do not start FanControl afterwards.
#>
[CmdletBinding()]
param(
    [string]$FanControlDirectory,
    [string]$Version,
    [string]$Token = $env:GITHUB_TOKEN,
    [string]$SourceZip,
    [switch]$NoRestart
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$repo = 'leonidpeskov1337/FanControl.GigabyteWaterforceX2'

function Find-FanControl {
    if ($FanControlDirectory) { return $FanControlDirectory }
    foreach ($key in 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall') {
        $hit = Get-ChildItem $key -ErrorAction SilentlyContinue | Get-ItemProperty -ErrorAction SilentlyContinue |
            Where-Object { $_.DisplayName -like 'FanControl*' -and $_.InstallLocation } | Select-Object -First 1
        if ($hit) { return $hit.InstallLocation }
    }
    foreach ($candidate in "${env:ProgramFiles(x86)}\FanControl", "$env:ProgramFiles\FanControl") {
        if (Test-Path (Join-Path $candidate 'FanControl.exe')) { return $candidate }
    }
    throw 'FanControl was not found. Pass -FanControlDirectory.'
}

function Invoke-GitHub([string]$Uri, [string]$Accept = 'application/vnd.github+json', [string]$OutFile) {
    $headers = @{ Accept = $Accept; 'User-Agent' = 'FanControl-GigabyteWaterforceX2-installer' }
    if ($Token) { $headers.Authorization = "Bearer $Token" }
    if ($OutFile) { Invoke-WebRequest -Uri $Uri -Headers $headers -OutFile $OutFile -UseBasicParsing }
    else { Invoke-RestMethod -Uri $Uri -Headers $headers }
}

$fcDirectory = (Find-FanControl).TrimEnd('\')
$fcExe = Join-Path $fcDirectory 'FanControl.exe'
$plugins = Join-Path $fcDirectory 'Plugins'
if (-not (Test-Path $fcExe)) { throw "FanControl.exe not found in $fcDirectory." }
if (-not (Test-Path $plugins)) { throw "Plugins folder not found in $fcDirectory." }

function Get-HostProcess { @(Get-Process FanControl -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $fcExe }) }

$work = Join-Path ([IO.Path]::GetTempPath()) ('wfx2-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    if ($SourceZip) {
        $zip = (Resolve-Path $SourceZip).Path
        $tag = 'local file'
    }
    else {
        $uri = if ($Version) { "https://api.github.com/repos/$repo/releases/tags/v$($Version.TrimStart('v'))" } else { "https://api.github.com/repos/$repo/releases/latest" }
        $release = Invoke-GitHub $uri
        $tag = $release.tag_name
        $zipAsset = $release.assets | Where-Object { $_.name -like 'FanControl.GigabyteWaterforceX2-v*.zip' } | Select-Object -First 1
        $hashAsset = $release.assets | Where-Object { $_.name -eq "$($zipAsset.name).sha256" } | Select-Object -First 1
        if (-not $zipAsset -or -not $hashAsset) { throw "Release $tag has no plugin zip and checksum." }
        $zip = Join-Path $work $zipAsset.name
        Write-Host "Downloading $($zipAsset.name)"
        Invoke-GitHub $zipAsset.url 'application/octet-stream' $zip
        Invoke-GitHub $hashAsset.url 'application/octet-stream' (Join-Path $work 'hash.txt')
        $expected = (Get-Content (Join-Path $work 'hash.txt') -Raw).Split(' ')[0].Trim()
        if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $expected.ToUpperInvariant()) { throw 'Checksum mismatch; nothing was installed.' }
    }

    $extract = Join-Path $work 'files'
    Expand-Archive -Path $zip -DestinationPath $extract
    foreach ($required in 'FanControl.GigabyteWaterforce.dll', 'HidSharp.dll', 'GigabyteWaterforce.Setup') {
        if (-not (Test-Path (Join-Path $extract $required))) { throw "The archive is missing $required." }
    }

    $wasRunning = [bool](Get-HostProcess).Count
    if ($wasRunning) {
        Write-Host 'Closing FanControl so the cooler settings are restored first...'
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-HostProcess).Count -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
        if ((Get-HostProcess).Count) { throw 'FanControl did not exit; close it manually and run the script again.' }
    }

    $backup = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) ('FanControl.GigabyteWaterforce\backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    foreach ($name in 'FanControl.GigabyteWaterforce.dll', 'HidSharp.dll', 'FanControl.GigabyteWaterforce.json', 'GigabyteWaterforce.Setup') {
        $existing = Join-Path $plugins $name
        if (Test-Path $existing) { Copy-Item $existing $backup -Recurse -Force }
    }

    Copy-Item (Join-Path $extract 'FanControl.GigabyteWaterforce.dll') $plugins -Force
    Copy-Item (Join-Path $extract 'HidSharp.dll') $plugins -Force
    $setupTarget = Join-Path $plugins 'GigabyteWaterforce.Setup'
    if (Test-Path $setupTarget) { Remove-Item $setupTarget -Recurse -Force }
    Copy-Item (Join-Path $extract 'GigabyteWaterforce.Setup') $setupTarget -Recurse
    $settings = Join-Path $plugins 'FanControl.GigabyteWaterforce.json'
    if (Test-Path $settings) { Write-Host 'Kept your existing FanControl.GigabyteWaterforce.json.' }
    else { Copy-Item (Join-Path $extract 'FanControl.GigabyteWaterforce.json') $settings }

    Write-Host "Installed $tag into $plugins. Previous files: $backup"
    if ($wasRunning -and -not $NoRestart) { Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory | Out-Null; Write-Host 'FanControl restarted.' }
    elseif (-not $wasRunning) { Write-Host 'Start FanControl to finish setup; it restarts once while creating the presets.' }
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
