param([switch]$ApproveMapping, [string]$ExpectedOriginalProfileSha256, [string]$ReviewedPreparedProfileSha256)
$ErrorActionPreference='Stop'
if (-not $ApproveMapping) { 'PLAN ONLY: backed-up, hash-checked V1 sensor mappings; both Waterforce cards off; unchanged DLL/curves; start normal monitoring.'; return }
$root=Split-Path $PSScriptRoot -Parent
$fcDirectory='C:\Program Files (x86)\FanControl'
$profilePath=Join-Path $fcDirectory 'Configurations\userConfig.json'
$prepared=Join-Path $root '.research\captures\automatic-sensor-mapping-v1.json'
$dll=Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
$cli=Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$statePath=Join-Path $root '.research\captures\automatic-sensor-mapping-state.json'
$principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Administrator rights are required for the protected FanControl configuration.' }
if (Get-Process FanControl -ErrorAction SilentlyContinue) { throw 'FanControl is running; do not overwrite its in-memory settings.' }
foreach ($hash in @($ExpectedOriginalProfileSha256,$ReviewedPreparedProfileSha256)) { if ($hash -notmatch '^[A-Fa-f0-9]{64}$') { throw 'Both exact profile hashes required.' } }
if ((Get-FileHash -LiteralPath $profilePath -Algorithm SHA256).Hash -ine $ExpectedOriginalProfileSha256 -or (Get-FileHash -LiteralPath $prepared -Algorithm SHA256).Hash -ine $ReviewedPreparedProfileSha256) { throw 'Profile changed since preparation; no write.' }
if ((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne '61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499') { throw 'Installed V1 plugin changed; no deployment.' }
$profile=Get-Content -LiteralPath $prepared -Raw | ConvertFrom-Json
if ($profile.__VERSION__ -ne '287') { throw 'Unreviewed profile schema.' }
foreach ($id in @('GigabyteWaterforce/GigabyteWaterforce/X2FanTarget','GigabyteWaterforce/GigabyteWaterforce/X2PumpPreset')) {
    $controls=@($profile.FanControl.Controls | Where-Object Identifier -ceq $id)
    if ($controls.Count -ne 1 -or $controls[0].Enable -or $controls[0].ManualControl) { throw 'Prepared Waterforce controls are not both off.' }
}
$run=[DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup=Join-Path $root ('.research\deployment-backups\automatic-mapping-'+$run)
$state=[ordered]@{ phase='preflight'; backup=$backup; profile=$profilePath; originalSha256=$ExpectedOriginalProfileSha256; preparedSha256=$ReviewedPreparedProfileSha256; error=$null }
function Save-State { $state | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $statePath }
try {
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile-before.json')
    Save-State
    if ((Get-FileHash -LiteralPath $profilePath -Algorithm SHA256).Hash -ine $ExpectedOriginalProfileSha256 -or (Get-Process FanControl -ErrorAction SilentlyContinue)) { throw 'Profile/app changed during backup; no replacement.' }
    $temporary=$profilePath+'.mapping-'+$run+'.tmp'
    Copy-Item -LiteralPath $prepared -Destination $temporary
    if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ine $ReviewedPreparedProfileSha256) { throw 'Prepared copy mismatch.' }
    [IO.File]::Replace($temporary,$profilePath,(Join-Path $backup 'profile-before-atomic-replace.json'))
    if ((Get-FileHash -LiteralPath $profilePath -Algorithm SHA256).Hash -ine $ReviewedPreparedProfileSha256) { throw 'Applied profile verification failed.' }
    $state.phase='mapping-applied'; Save-State
    $old=[Environment]::GetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN','Process')
    try {
        [Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$null,'Process')
        $process=Start-Process -FilePath (Join-Path $fcDirectory 'FanControl.exe') -WorkingDirectory $fcDirectory -WindowStyle Hidden -PassThru
    } finally { [Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$old,'Process') }
    $cpuLog=Join-Path $PSScriptRoot ('automatic-mapping-'+$run+'-cpu.jsonl')
    $rpmLog=Join-Path $PSScriptRoot ('automatic-mapping-'+$run+'-ipc.jsonl')
    & 'C:\Program Files\dotnet\dotnet.exe' $cli cpu-check --wait-ready-ms 30000 --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $cpuLog
    if ($LASTEXITCODE -ne 0) { throw 'Mapping applied, but CPU monitoring startup unconfirmed.' }
    & 'C:\Program Files\dotnet\dotnet.exe' $cli ipc-sensors --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $rpmLog
    if ($LASTEXITCODE -ne 0) { throw 'Mapping applied, but plugin readings unconfirmed.' }
    foreach ($sample in (Get-Content -LiteralPath $rpmLog | ForEach-Object { $_ | ConvertFrom-Json })) {
        $fan=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/FanRpm' | Select-Object -First 1).Value
        $pump=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/PumpRpm' | Select-Object -First 1).Value
        if ($null -eq $fan -or $null -eq $pump -or $fan -lt 750 -or $fan -gt 1600 -or $pump -lt 2500 -or $pump -gt 3300) { throw 'Mapping applied, but monitored RPM outside expected idle range.' }
    }
    $state.phase='mapping-applied-monitoring-verified'; $state.ipcLog=$rpmLog; Save-State
} catch { $state.error=$_.Exception.Message; $state.phase='failed'; Save-State; throw }
