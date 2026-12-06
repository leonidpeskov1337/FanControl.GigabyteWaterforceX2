param([switch]$ApproveLiveTest, [string]$ReviewedCliSha256, [string]$CandidateDllSha256, [string]$CandidateSidecarSha256)
$ErrorActionPreference = 'Stop'
if (-not $ApproveLiveTest) {
    'PLAN ONLY: actual staged V2 IPlugin2 harness (plugin-target-interface-test) under a paused installed-FanControl observer.'
    'Phases: fan78/pump78 -> independent pump reset -> fan100/pump100 -> pump0 (=2500, never stop) -> fan0 stop ONLY if CPU<55C -> restart1000 -> pump50 -> independent fan reset -> both reset.'
    'Graceful FanControl restarts only (no forced kill). Saved profile backed up; Waterforce cards left OFF afterward. Nothing is installed or deployed. No E0/B6, no GCC, no automatic retry.'
    'Requires fresh approval, an elevated PowerShell, the exact CLI hash, and the exact staged candidate DLL and sidecar hashes (-ReviewedCliSha256 -CandidateDllSha256 -CandidateSidecarSha256).'
    'Current in-memory FanControl settings must first be saved automatically. Missing saved Waterforce cards abort before any restart or cooling write.'
    return
}
$root = Split-Path $PSScriptRoot -Parent
$fcDirectory = 'C:\Program Files (x86)\FanControl'
$fcExe = Join-Path $fcDirectory 'FanControl.exe'
$cli = Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$dotnetExe = 'C:\Program Files\dotnet\dotnet.exe'
$installed = Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
$installedHid = Join-Path $fcDirectory 'Plugins\HidSharp.dll'
$candidateDirectory = Join-Path $root '.research\plugin-target-candidate-v2'
$candidateDll = Join-Path $candidateDirectory 'FanControl.GigabyteWaterforce.dll'
$candidateHid = Join-Path $candidateDirectory 'HidSharp.dll'
$candidateSidecar = Join-Path $candidateDirectory 'FanControl.GigabyteWaterforce.json'
function Test-Hash([string]$path, [string]$expected, [string]$what) {
    if ($expected -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $expected) { throw "Exact reviewed hash required for $what; no restart or write." }
}
Test-Hash $cli $ReviewedCliSha256 'CLI'
Test-Hash $candidateDll $CandidateDllSha256 'candidate DLL'
Test-Hash $candidateSidecar $CandidateSidecarSha256 'candidate sidecar'
# The installed earlier build is the paused observer only; this runner must never change it.
if ((Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ne '61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499') { throw 'Installed plugin changed; review before testing.' }
if ((Get-FileHash -LiteralPath $candidateHid -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $installedHid -Algorithm SHA256).Hash) { throw 'Candidate HidSharp differs from the installed copy.' }
$sidecar = Get-Content -LiteralPath $candidateSidecar -Raw | ConvertFrom-Json
if ($sidecar.EnableExperimentalX2Controls -ne $true -or $sidecar.ControlContract -cne 'X2TargetRpmV2' -or $sidecar.CpuSensorId -cne '/amdcpu/0/temperature/2' -or $sidecar.SetupSchemaVersion -ne 2) { throw 'Candidate sidecar is not the reviewed V2 configuration.' }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Approved runner requires an elevated PowerShell. No action performed.' }
if (Get-Process GCC,AorusLcdService,RGBFusion,SignalRgb,OpenRGB -ErrorAction SilentlyContinue) { throw 'Competing controller present; no service or application will be stopped by this runner.' }
$fc = @(Get-Process FanControl -ErrorAction SilentlyContinue)
if ($fc.Count -ne 1 -or $fc[0].Path -ine $fcExe) { throw 'Expected exactly the reviewed running FanControl installation.' }
$cache = Get-Content -LiteralPath (Join-Path $fcDirectory 'Configurations\CACHE') -Raw | ConvertFrom-Json
$configurationDirectory = [IO.Path]::GetFullPath((Join-Path $fcDirectory 'Configurations')).TrimEnd('\')
$activeDirectory = if ($cache.CustomConfigFolder) { [IO.Path]::GetFullPath($cache.CustomConfigFolder).TrimEnd('\') } else { $configurationDirectory }
if ($activeDirectory -ine $configurationDirectory -or [IO.Path]::GetFileName($cache.CurrentConfigFileName) -cne $cache.CurrentConfigFileName) { throw 'Active profile is outside the reviewed configuration directory; no computed-path write.' }
$profilePath = Join-Path $activeDirectory $cache.CurrentConfigFileName
$ownIds = @('GigabyteWaterforce/GigabyteWaterforce/X2FanTarget','GigabyteWaterforce/GigabyteWaterforce/X2PumpPreset')
function Read-ReviewedProfile {
    $profile = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
    if ($profile.__VERSION__ -ne '287') { throw 'Unexpected profile version.' }
    foreach ($id in $ownIds) {
        if (@($profile.FanControl.Controls | Where-Object Identifier -ceq $id).Count -ne 1) { throw 'Saved Waterforce card is missing/duplicated. Save the running profile automatically before this runner; no restart or cooling write.' }
    }
    return $profile
}
$null = Read-ReviewedProfile
$run = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup = Join-Path $root ('.research\deployment-backups\plugin-target-' + $run)
$log = Join-Path $PSScriptRoot ('plugin-target-' + $run + '-test.jsonl')
$cpuLog = Join-Path $PSScriptRoot ('plugin-target-' + $run + '-cpu.jsonl')
$postLog = Join-Path $PSScriptRoot ('plugin-target-' + $run + '-post.jsonl')
$statePath = Join-Path $root ('.research\captures\plugin-target-' + $run + '-state.json')
$state = [ordered]@{ phase='preflight'; backup=$backup; testLog=$log; cliSha256=$ReviewedCliSha256; candidateDllSha256=$CandidateDllSha256; candidateSidecarSha256=$CandidateSidecarSha256; error=$null; hardwareRestored=$false; cleanupErrors=@() }
function Save-State { $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath }
function Request-Exit($process) {
    if (-not $process.HasExited) {
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        if (-not $process.WaitForExit(10000)) { throw 'Graceful FanControl exit failed; no forced kill.' }
    }
    if (Get-Process FanControl -ErrorAction SilentlyContinue) { throw 'FanControl remains or restarted; no replacement instance.' }
}
function Start-Observer([string]$token) {
    $old = [Environment]::GetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN','Process')
    try {
        [Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$token,'Process')
        return (Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden -PassThru)
    } finally { [Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$old,'Process') }
}
$needRestart=$false; $observer=$null; $ack=$null; $acknowledged=$false
try {
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile-before-exit.json')
    Save-State
    $needRestart=$true; Request-Exit $fc[0]
    $profile = Read-ReviewedProfile
    foreach ($control in $profile.FanControl.Controls) {
        if ($ownIds -ccontains $control.Identifier) { $control.Enable=$false; $control.ManualControl=$false }
    }
    $temporary = $profilePath + '.plugin-target-' + $run + '.tmp'
    [IO.File]::WriteAllText($temporary, ($profile | ConvertTo-Json -Depth 100), [Text.UTF8Encoding]::new($false))
    [IO.File]::Replace($temporary, $profilePath, (Join-Path $backup 'profile-after-exit-before-disable.json'))
    $state.phase='waterforce-cards-off'; Save-State
    $benchToken=[Guid]::NewGuid().ToString('D'); $observer=Start-Observer $benchToken
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(20)
    do {
        if ($observer.HasExited) { throw 'Observer exited during startup.' }
        try { $ack=[Threading.EventWaitHandle]::OpenExisting(('Local\FanControl.GigabyteWaterforce.X2.Bench.'+$benchToken)); $acknowledged=$ack.WaitOne(0) }
        catch [Threading.WaitHandleCannotBeOpenedException] { }
        if ($acknowledged) { break }
        if ($null -ne $ack) { $ack.Dispose(); $ack=$null }
        Start-Sleep -Milliseconds 250
    } while ([DateTimeOffset]::UtcNow -lt $deadline)
    if (-not $acknowledged) { throw 'Paused-HID acknowledgement absent; no cooler open.' }
    & $dotnetExe $cli cpu-check --wait-ready-ms 30000 --samples 5 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $cpuLog
    if ($LASTEXITCODE -ne 0) { throw 'CPU IPC preflight failed; no cooling write.' }
    $state.phase='plugin-target-harness'; Save-State
    & $dotnetExe $cli plugin-target-interface-test --approve-live-plugin-target-interface-test --plugin-dll $candidateDll --bench-token $benchToken --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $log
    if ($LASTEXITCODE -ne 0) { throw 'Plugin target harness failed/aborted; no retry.' }
    $state.phase='harness-complete'; Save-State
}
catch { $state.error=$_.Exception.Message; $state.phase='stopped'; Save-State }
finally {
    if ($acknowledged -and $null -ne $ack -and $ack.WaitOne(0)) {
        try {
            if (Get-Process GCC,AorusLcdService,RGBFusion,SignalRgb,OpenRGB -ErrorAction SilentlyContinue) { throw 'Competing controller returned; skip final HID reader.' }
            & $dotnetExe $cli inspect --log $postLog
            if ($LASTEXITCODE -ne 0) { throw 'Final original-profile inspection failed.' }
            $configuration=(Get-Content -LiteralPath $postLog | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object kind -eq 'configuration' | Select-Object -Last 1).configuration
            $fan=($configuration.FanCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
            $pump=($configuration.PumpCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
            if ($configuration.Identity.Firmware.Major -ne 2 -or $configuration.Identity.Firmware.Minor -ne 0 -or $configuration.Identity.ModelCode -ne 1 -or $configuration.Identity.FanQuantity -ne 2 -or $configuration.FanMode -ne 6 -or $configuration.PumpMode -ne 0 -or $fan -ne '0:1000,30:1000,50:1500,80:2500' -or $pump -ne '0:2800,30:2800,50:2800,80:2800') { throw 'Original identity/modes/curves not confirmed.' }
            $state.hardwareRestored=$true
        } catch { $state.cleanupErrors+= $_.Exception.Message }
    }
    if ($null -ne $ack) { $ack.Dispose() }
    if ($needRestart) {
        try {
            if ($null -ne $observer) { Request-Exit $observer }
            if (-not (Get-Process FanControl -ErrorAction SilentlyContinue)) {
                # Both Waterforce cards stay off, and the installed plugin is still the earlier build: restart cannot replay old demands.
                $safeProfile=Read-ReviewedProfile
                if (@($safeProfile.FanControl.Controls | Where-Object { $ownIds -ccontains $_.Identifier -and ($_.Enable -or $_.ManualControl) }).Count) { throw 'Waterforce cards are not safely off; do not restart and replay active demands.' }
                $null=Start-Observer $null
                & $dotnetExe $cli cpu-check --wait-ready-ms 30000 --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log ($cpuLog+'.normal.jsonl')
                if ($LASTEXITCODE -ne 0) { throw 'Normal FanControl CPU monitoring did not return.' }
                & $dotnetExe $cli ipc-sensors --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log ($postLog+'.normal.jsonl')
                if ($LASTEXITCODE -ne 0) { throw 'Normal RPM monitoring did not return.' }
                foreach ($sample in (Get-Content -LiteralPath ($postLog+'.normal.jsonl') | ForEach-Object { $_ | ConvertFrom-Json })) {
                    $nFan=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/FanRpm' | Select-Object -First 1).Value
                    $nPump=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/PumpRpm' | Select-Object -First 1).Value
                    $nTemp=($sample.readings | Where-Object Identifier -eq '/amdcpu/0/temperature/2' | Select-Object -First 1).Value
                    if ($null -eq $nFan -or $null -eq $nPump -or $null -eq $nTemp -or $nFan -lt 750 -or $nFan -gt 1600 -or $nPump -lt 2500 -or $nPump -gt 3300 -or $nTemp -le 0 -or $nTemp -gt 75) { throw 'Normal CPU/RPM monitoring outside reviewed range.' }
                }
            }
        } catch { $state.cleanupErrors+=$_.Exception.Message }
    }
    Save-State
}
Write-Output "State: $statePath"
if ($state.cleanupErrors.Count) { throw ('RESTORATION/MONITORING UNCONFIRMED: '+($state.cleanupErrors -join '; ')) }
if ($state.error) { throw $state.error }
