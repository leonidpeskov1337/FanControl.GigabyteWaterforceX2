param([switch]$ApproveMeasurement, [string]$InstalledDllSha256, [string]$ReviewedCliSha256)
$ErrorActionPreference = 'Stop'
if (-not $ApproveMeasurement) {
    'PLAN ONLY: measure how far the cooler RPM readings sit from the plugin requests, to choose FanScale and PumpScale.'
    'Five manual steps inside the real FanControl (fan/pump %): 41.67/0, 50/20, 62.5/40, 83.33/60, 100/100 = requests 1000/2500, 1200/2600, 1500/2700, 2000/2800, 2400/3000 RPM.'
    'Each step: graceful FanControl exit, edit only the two Waterforce cards in the saved profile, restart, sample read-only through IPC, report median measured RPM against the request.'
    'Always restores the original profile and verifies the cooler is back on its original modes and curves. Aborts a step on CPU>72C, fan>2640 RPM, or pump outside 2250..3300 RPM.'
    'Run with the plugin settings file WITHOUT FanScale/PumpScale (or at 1.0) so the raw offset is measured.'
    return
}
$root = Split-Path $PSScriptRoot -Parent
$fcDirectory = 'C:\Program Files (x86)\FanControl'
$fcExe = Join-Path $fcDirectory 'FanControl.exe'
$cli = Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$dotnetExe = 'C:\Program Files\dotnet\dotnet.exe'
$installed = Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
if ($InstalledDllSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ine $InstalledDllSha256) { throw 'Installed plugin is not the expected tested V2 build.' }
if ($ReviewedCliSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $cli -Algorithm SHA256).Hash -ine $ReviewedCliSha256) { throw 'Exact reviewed CLI hash required.' }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Requires an elevated PowerShell. No action performed.' }
if (Get-Process GCC,AorusLcdService,RGBFusion,SignalRgb,OpenRGB -ErrorAction SilentlyContinue) { throw 'Competing controller present.' }
$cache = Get-Content -LiteralPath (Join-Path $fcDirectory 'Configurations\CACHE') -Raw | ConvertFrom-Json
$configurationDirectory = [IO.Path]::GetFullPath((Join-Path $fcDirectory 'Configurations')).TrimEnd('\')
$activeDirectory = if ($cache.CustomConfigFolder) { [IO.Path]::GetFullPath($cache.CustomConfigFolder).TrimEnd('\') } else { $configurationDirectory }
if ($activeDirectory -ine $configurationDirectory -or [IO.Path]::GetFileName($cache.CurrentConfigFileName) -cne $cache.CurrentConfigFileName) { throw 'Active profile outside the reviewed directory.' }
$profilePath = Join-Path $activeDirectory $cache.CurrentConfigFileName
$fanId = 'GigabyteWaterforce/GigabyteWaterforce/X2FanTarget'; $pumpId = 'GigabyteWaterforce/GigabyteWaterforce/X2PumpPreset'
$cpuId = '/amdcpu/0/temperature/2'; $fanRpmId = 'GigabyteWaterforce/GigabyteWaterforce/FanRpm'; $pumpRpmId = 'GigabyteWaterforce/GigabyteWaterforce/PumpRpm'
$run = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup = Join-Path $root ('.research\deployment-backups\calibration-' + $run)
$statePath = Join-Path $root ('.research\captures\calibration-' + $run + '-state.json')
$logDir = Join-Path $root ('.research\captures\calibration-' + $run)
New-Item -ItemType Directory -Path $backup, $logDir | Out-Null
$state = [ordered]@{ phase='preflight'; backup=$backup; scenarios=@(); error=$null; profileRestored=$false; hardwareRestored=$false; cleanupErrors=@() }
function Save-State { $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath }
function Request-Exit {
    $fc = @(Get-Process FanControl -ErrorAction SilentlyContinue)
    if ($fc.Count -gt 1) { throw 'More than one FanControl process.' }
    if ($fc.Count -eq 1) {
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        if (-not $fc[0].WaitForExit(20000)) { throw 'Graceful FanControl exit failed; no forced kill.' }
    }
    # The short-lived '--exit' helper instance may still be visible for a moment; wait for every FanControl process to drain.
    $drain = [DateTimeOffset]::UtcNow.AddSeconds(20)
    while ((Get-Process FanControl -ErrorAction SilentlyContinue) -and [DateTimeOffset]::UtcNow -lt $drain) { Start-Sleep -Milliseconds 500 }
    if (Get-Process FanControl -ErrorAction SilentlyContinue) { throw 'FanControl remains or restarted.' }
}
function Wait-HostReady {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(90)
    while ([DateTimeOffset]::UtcNow -lt $deadline) {
        if (Get-Process FanControl -ErrorAction SilentlyContinue) {
            $probe = Join-Path $logDir ('ready-' + [Guid]::NewGuid().ToString('N') + '.jsonl')
            & $dotnetExe $cli ipc-sensors --samples 1 --cpu-sensor $cpuId --fancontrol-directory $fcDirectory --log $probe 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0 -and (Test-Path $probe)) {
                $r = (Get-Content -LiteralPath $probe | ForEach-Object { $_ | ConvertFrom-Json } | Select-Object -First 1).readings
                if (($r | Where-Object Identifier -eq $fanRpmId | Select-Object -First 1).Value) { Start-Sleep -Seconds 20; return }
            }
        }
        Start-Sleep -Seconds 3
    }
    throw 'FanControl did not become ready with the plugin sensors.'
}
function Start-Host { Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null }
function Median($values) { $s = @($values | Sort-Object); if ($s.Count -eq 0) { return $null }; return $s[[int][Math]::Floor(($s.Count - 1) / 2)] }
function Read-Samples([string]$name, [int]$count) {
    $file = Join-Path $logDir ($name + '-' + [Guid]::NewGuid().ToString('N') + '.jsonl')
    & $dotnetExe $cli ipc-sensors --samples $count --cpu-sensor $cpuId --fancontrol-directory $fcDirectory --log $file | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'IPC sampling failed.' }
    foreach ($line in (Get-Content -LiteralPath $file)) {
        $s = $line | ConvertFrom-Json
        $get = { param($id) ($s.readings | Where-Object Identifier -eq $id | Select-Object -First 1).Value }
        [pscustomobject]@{ Cpu=(& $get $cpuId); Fan=(& $get $fanRpmId); Pump=(& $get $pumpRpmId); FanDemand=(& $get $fanId); PumpDemand=(& $get $pumpId) }
    }
}
function Set-Cards($fanSetting, $pumpSetting) {
    $p = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
    if ($p.__VERSION__ -ne '287') { throw 'Unexpected profile version.' }
    foreach ($c in $p.FanControl.Controls) {
        $setting = $null
        if ($c.Identifier -ceq $fanId) { $setting = $fanSetting } elseif ($c.Identifier -ceq $pumpId) { $setting = $pumpSetting } else { continue }
        $c.Enable = $true
        if ($setting.Manual -ne $null) { $c.ManualControl = $true; $c.ManualControlValue = [double]$setting.Manual }
        else { $c.ManualControl = $false; $c.SelectedFanCurve = [pscustomobject]@{ Name = $setting.Curve } }
    }
    $tmp = $profilePath + '.scenario-' + $run + '.tmp'
    [IO.File]::WriteAllText($tmp, ($p | ConvertTo-Json -Depth 100), [Text.UTF8Encoding]::new($false))
    [IO.File]::Copy($tmp, $profilePath, $true); Remove-Item -LiteralPath $tmp
}
$scenarios = @(
    @{ Name='1-fan1000-pump2500'; Fan=@{Manual=41.6667}; Pump=@{Manual=0};   Stop=$false; Fan_=1000; Pump_=2500 },
    @{ Name='2-fan1200-pump2600'; Fan=@{Manual=50};      Pump=@{Manual=20};  Stop=$false; Fan_=1200; Pump_=2600 },
    @{ Name='3-fan1500-pump2700'; Fan=@{Manual=62.5};    Pump=@{Manual=40};  Stop=$false; Fan_=1500; Pump_=2700 },
    @{ Name='4-fan2000-pump2800'; Fan=@{Manual=83.3333}; Pump=@{Manual=60};  Stop=$false; Fan_=2000; Pump_=2800 },
    @{ Name='5-fan2400-pump3000'; Fan=@{Manual=100};     Pump=@{Manual=100}; Stop=$false; Fan_=2400; Pump_=3000 }
)
try {
    $null = Get-Process FanControl -ErrorAction Stop
    Wait-HostReady   # a freshly started host must finish loading before it is asked to exit
    Request-Exit    # the plugin restores the original cooler settings on Close; profile is saved by the host
    Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile-original.json')
    $state.phase = 'scenarios'; Save-State
    foreach ($sc in $scenarios) {
        $result = [ordered]@{ name=$sc.Name; passed=$false; skipped=$false; note=$null; median=$null; requestFan=$sc.Fan_; requestPump=$sc.Pump_ }
        try {
            Set-Cards $sc.Fan $sc.Pump
            Start-Host
            Wait-HostReady
            # CPU gate for stop scenarios: read first, abort the scenario before it matters.
            $first = @(Read-Samples ($sc.Name + '-gate') 3)
            if ($sc.Stop -and (($first | Measure-Object Cpu -Maximum).Maximum -ge 55)) {
                $result.skipped = $true; $result.note = 'CPU not below 55C; stop scenario skipped (plugin leaves fan running when CPU is warm).'
                Request-Exit; $state.scenarios += $result; Save-State; continue
            }
            $all = @(); $abort = $null
            for ($i = 0; $i -lt 8 -and -not $abort; $i++) {
                $batch = @(Read-Samples $sc.Name 5); $all += $batch
                foreach ($s in $batch) {
                    if ($s.Cpu -gt 72 -or ($sc.Stop -and $s.Cpu -ge 60)) { $abort = "CPU guard: $($s.Cpu)" }
                    if ($s.Fan -gt 2640 -or $s.Pump -lt 2250 -or $s.Pump -gt 3300) { $abort = "RPM guard: fan $($s.Fan) pump $($s.Pump)" }
                }
            }
            $tail = @($all | Select-Object -Last 10)
            $m = [pscustomobject]@{ Fan=(Median ($tail | ForEach-Object Fan)); Pump=(Median ($tail | ForEach-Object Pump)); Cpu=(Median ($tail | ForEach-Object Cpu)); FanDemand=(Median ($tail | ForEach-Object FanDemand)); PumpDemand=(Median ($tail | ForEach-Object PumpDemand)) }
            $result.median = $m
            if ($abort) { $result.note = $abort } else { $result.passed = $true }
        } catch { $result.note = $_.Exception.Message }
        $state.scenarios += $result; Save-State
        try { Request-Exit } catch { $state.cleanupErrors += $_.Exception.Message; break }
        if ($result.note -and -not $result.passed -and -not $result.skipped) { break }   # stop at the first failure; restore and diagnose
    }
}
catch { $state.error = $_.Exception.Message }
finally {
    try {
        Request-Exit
        if (Test-Path -LiteralPath (Join-Path $backup 'profile-original.json')) { Copy-Item -LiteralPath (Join-Path $backup 'profile-original.json') -Destination $profilePath -Force; $state.profileRestored = $true }
        # Plugin Close restored the cooler; confirm with a read-only inspection while no plugin owns HID.
        $post = Join-Path $logDir 'post-inspect.jsonl'
        & $dotnetExe $cli inspect --log $post | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Final cooler inspection failed.' }
        $cfg = (Get-Content -LiteralPath $post | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object kind -eq 'configuration' | Select-Object -Last 1).configuration
        $fan = ($cfg.FanCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
        $pump = ($cfg.PumpCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
        if ($cfg.FanMode -ne 6 -or $cfg.PumpMode -ne 0 -or $fan -ne '0:1000,30:1000,50:1500,80:2500' -or $pump -ne '0:2800,30:2800,50:2800,80:2800') { throw "Cooler not at original modes/curves (fan mode $($cfg.FanMode), pump mode $($cfg.PumpMode), fan $fan, pump $pump)." }
        $state.hardwareRestored = $true
    } catch { $state.cleanupErrors += $_.Exception.Message }
    try { if (-not (Get-Process FanControl -ErrorAction SilentlyContinue)) { Start-Host } } catch { $state.cleanupErrors += $_.Exception.Message }
    $state.phase = 'finished'; Save-State
}
Write-Output "State: $statePath"
if ($state.cleanupErrors.Count) { throw ('RESTORATION UNCONFIRMED: ' + ($state.cleanupErrors -join '; ')) }

foreach ($r in $state.scenarios) {
    if ($r.median) { '{0}: request fan {1} / pump {2}; measured fan {3} / pump {4}; ratio fan {5:N3} / pump {6:N3}; CPU {7}' -f $r.name, $r.requestFan, $r.requestPump, $r.median.Fan, $r.median.Pump, ($r.median.Fan / $r.requestFan), ($r.median.Pump / $r.requestPump), $r.median.Cpu }
    else { "$($r.name): $($r.note)" }
}
