param([switch]$ApproveLiveProbe, [string]$ReviewedCliSha256)
$ErrorActionPreference = 'Stop'
if (-not $ApproveLiveProbe) {
    'PLAN ONLY: verify native fan Turbo fallback, restore; stop fans only with stable CPU<55C, then restart1500/1000 and restore originals.'
    'Pump never changed or stopped. No E0/B6/GCC/DLL changes. Stop/restart CPU60/+5 guard, running CPU75/+10, pump2500..3300, fan2640 maximum; zero allowed only during stopped/startup phase.'
    'Requires fresh approval and an exact CLI hash. Graceful FanControl restarts only; saved profile backed up and only Waterforce controls left off afterward.'
    'Current in-memory settings must first be saved automatically. Missing saved Waterforce cards abort before any restart or cooling write.'
    return
}
$root = Split-Path $PSScriptRoot -Parent
$fcDirectory = 'C:\Program Files (x86)\FanControl'
$fcExe = Join-Path $fcDirectory 'FanControl.exe'
$cli = Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$dotnetExe = 'C:\Program Files\dotnet\dotnet.exe'
$installed = Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
if ($ReviewedCliSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $cli -Algorithm SHA256).Hash -ine $ReviewedCliSha256) { throw 'Exact reviewed CLI hash required; no restart or write.' }
if ((Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ne '61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499') { throw 'Installed plugin changed; review before testing.' }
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
$backup = Join-Path $root ('.research\deployment-backups\fan-stop-' + $run)
$log = Join-Path $PSScriptRoot ('fan-stop-' + $run + '-test.jsonl')
$cpuLog = Join-Path $PSScriptRoot ('fan-stop-' + $run + '-cpu.jsonl')
$postLog = Join-Path $PSScriptRoot ('fan-stop-' + $run + '-post.jsonl')
$statePath = Join-Path $root ('.research\captures\fan-stop-' + $run + '-state.json')
$state = [ordered]@{ phase='preflight'; backup=$backup; testLog=$log; cliSha256=$ReviewedCliSha256; error=$null; cleanupErrors=@() }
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
    $temporary = $profilePath + '.fan-stop-' + $run + '.tmp'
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
    $state.phase='single-probe'; Save-State
    & $dotnetExe $cli fan-stop-probe --approve-live-fan-stop-probe --bench-token $benchToken --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $log
    if ($LASTEXITCODE -ne 0) { throw 'Single pump probe failed/aborted; no retry.' }
    $state.phase='probe-restored'; Save-State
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
                # The two Waterforce cards remain off; restarting cannot replay their old78% demands.
                $safeProfile=Read-ReviewedProfile
                if (@($safeProfile.FanControl.Controls | Where-Object { $ownIds -ccontains $_.Identifier -and ($_.Enable -or $_.ManualControl) }).Count) { throw 'Waterforce cards are not safely off; do not restart and replay active demands.' }
                $normal=Start-Observer $null
                & $dotnetExe $cli cpu-check --wait-ready-ms 30000 --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log ($cpuLog+'.normal.jsonl')
                if ($LASTEXITCODE -ne 0) { throw 'Normal FanControl CPU monitoring did not return.' }
                & $dotnetExe $cli ipc-sensors --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log ($postLog+'.normal.jsonl')
                if ($LASTEXITCODE -ne 0) { throw 'Normal RPM monitoring did not return.' }
                foreach ($sample in (Get-Content -LiteralPath ($postLog+'.normal.jsonl') | ForEach-Object { $_ | ConvertFrom-Json })) {
                    $fan=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/FanRpm' | Select-Object -First 1).Value
                    $pump=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/PumpRpm' | Select-Object -First 1).Value
                    $temperature=($sample.readings | Where-Object Identifier -eq '/amdcpu/0/temperature/2' | Select-Object -First 1).Value
                    if ($null -eq $fan -or $null -eq $pump -or $null -eq $temperature -or $fan -lt 750 -or $fan -gt 1600 -or $pump -lt 2500 -or $pump -gt 3300 -or $temperature -le 0 -or $temperature -gt 75) { throw 'Normal CPU/RPM monitoring outside reviewed range.' }
                }
            }
        } catch { $state.cleanupErrors+=$_.Exception.Message }
    }
    Save-State
}
Write-Output "State: $statePath"
if ($state.cleanupErrors.Count) { throw ('RESTORATION/MONITORING UNCONFIRMED: '+($state.cleanupErrors -join '; ')) }
if ($state.error) { throw $state.error }
