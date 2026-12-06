param([Parameter(Mandatory)][string]$Version, [string]$Output = 'artifacts')
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
Set-Location $root
dotnet build FanControl.GigabyteWaterforce.csproj -c Release -p:Version=$Version --nologo
if ($LASTEXITCODE) { throw 'Plugin build failed.' }
dotnet build Bootstrap/FanControl.GigabyteWaterforce.Bootstrap.csproj -c Release -p:Version=$Version --nologo
if ($LASTEXITCODE) { throw 'Setup helper build failed.' }

$stage = Join-Path $Output 'stage'
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path (Join-Path $stage 'GigabyteWaterforce.Setup') | Out-Null
Copy-Item bin/Release/net9.0/FanControl.GigabyteWaterforce.dll, bin/Release/net9.0/HidSharp.dll $stage
Copy-Item Bootstrap/bin/Release/net9.0/* (Join-Path $stage 'GigabyteWaterforce.Setup') -Exclude *.pdb
[IO.File]::WriteAllText((Join-Path $stage 'FanControl.GigabyteWaterforce.json'),
    '{"EnableExperimentalX2Controls":true,"ControlContract":"X2TargetRpmV2","CpuSensorId":"auto","SetupSchemaVersion":0}',
    [Text.UTF8Encoding]::new($false))

$zip = Join-Path $Output "FanControl.GigabyteWaterforceX2-v$Version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Value "$hash  $(Split-Path $zip -Leaf)" -Encoding ascii
Copy-Item scripts/Install-Plugin.ps1 $Output
Write-Host "Packaged $zip ($hash)"
