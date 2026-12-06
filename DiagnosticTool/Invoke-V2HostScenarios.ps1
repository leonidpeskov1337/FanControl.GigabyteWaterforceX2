param([switch]$ApproveScenarios, [string]$InstalledDllSha256, [string]$ReviewedCliSha256, [string[]]$Only, [switch]$HeatPhase)
$ErrorActionPreference = 'Stop'
if (-not $ApproveScenarios) {
    'PLAN ONLY: exercise the INSTALLED V2 plugin inside the real FanControl host.'
    'Scenarios (each = graceful FanControl exit, edit only the two Waterforce cards in the saved profile, normal restart, read-only IPC sampling):'
    '  1 fans Turbo + pump Turbo | 2 fans Balanced + pump Quiet | 3 manual 78%/78% | 4 manual fan 0% (stop, only if CPU<55C) + manual pump 0% (=2500, never stop) | 5 fans Zero RPM curve (CPU<55C) + pump Balanced.'
    'Always: restore the original saved profile (fans Quiet / pump Balanced, automatic), confirm the cooler returns to Quiet/Balanced with the original curves, restart normal monitoring.'
    'Aborts a scenario on CPU>72C (>=60C during a stop scenario), fan>2640 RPM, or pump outside 2250..3300 RPM. No HID access while the host runs. No E0/B6.'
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
$backup = Join-Path $root ('.research\deployment-backups\host-scenarios-' + $run)
$statePath = Join-Path $root ('.research\captures\host-scenarios-' + $run + '-state.json')
$logDir = Join-Path $root ('.research\captures\host-scenarios-' + $run)
New-Item -ItemType Directory -Path $backup, $logDir | Out-Null
$state = [ordered]@{ heat=$null; phase='preflight'; backup=$backup; scenarios=@(); error=$null; profileRestored=$false; hardwareRestored=$false; cleanupErrors=@() }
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
function Invoke-HeatPhase {
    # Bounded CPU load while the fan is stopped on the Zero RPM curve: the demand must stay 0 below 65C and request 1000 RPM nominal from 65C.
    $h = [ordered]@{ conclusive=$false; passed=$false; note=$null; series=@() }
    $jobs = @()
    try {
        $threads = [Math]::Max(2, [Environment]::ProcessorCount - 2)
        $jobs = @(1..$threads | ForEach-Object { Start-Job { while ($true) { [void][Math]::Sqrt(123456.789) } } })
        $t0 = [DateTimeOffset]::UtcNow; $restartSeenAt = $null
        while (([DateTimeOffset]::UtcNow - $t0).TotalSeconds -lt 150) {
            $s = @(Read-Samples 'heat' 1)[0]
            $h.series += [pscustomobject]@{ t=[int]([DateTimeOffset]::UtcNow - $t0).TotalSeconds; cpu=$s.Cpu; fan=$s.Fan; pump=$s.Pump; fanDemand=$s.FanDemand }
            if ($s.Cpu -gt 74) { $h.note = "CPU guard: $($s.Cpu)"; break }
            if ($s.Pump -lt 2250 -or $s.Pump -gt 3300 -or $s.Fan -gt 2640) { $h.note = "RPM guard: fan $($s.Fan) pump $($s.Pump)"; break }
            if ($null -eq $restartSeenAt -and $s.Fan -ge 800 -and $s.Cpu -ge 62) { $restartSeenAt = [DateTimeOffset]::UtcNow }
            if ($null -ne $restartSeenAt -and ([DateTimeOffset]::UtcNow - $restartSeenAt).TotalSeconds -ge 8) { break }
        }
    } finally {
        foreach ($j in $jobs) { Stop-Job $j -ErrorAction SilentlyContinue; Remove-Job $j -Force -ErrorAction SilentlyContinue }
    }
    $first = $h.series | Where-Object { $_.fanDemand -gt 30 } | Select-Object -First 1
    if (-not $h.note) {
        if ($null -eq $first) { $h.note = 'CPU never reached the 65C threshold; Zero RPM restart not exercised live (inconclusive).' }
        else {
            $h.conclusive = $true
            $before = @($h.series | Where-Object { $_.t -lt $first.t })
            $earlyDemand = @($before | Where-Object { $_.fanDemand -gt 1 })
            $fanOk = @($h.series | Where-Object { $_.t -ge $first.t -and $_.fan -ge 800 }).Count -gt 0
            $h.passed = ($first.cpu -ge 64.5) -and ($earlyDemand.Count -eq 0) -and $fanOk
            $h.note = "first demand $($first.fanDemand) at CPU $($first.cpu) C (t=$($first.t)s); earlier nonzero demands: $($earlyDemand.Count); fan >=800 after: $fanOk"
        }
    }
    # Cool down before the host exits so the plugin can restore the originals (it only does so with a CPU reading under 65C).
    $cool = [DateTimeOffset]::UtcNow.AddSeconds(180)
    while ([DateTimeOffset]::UtcNow -lt $cool) { $s = @(Read-Samples 'cool' 1)[0]; if ($s.Cpu -lt 58) { break }; Start-Sleep -Seconds 2 }
    return $h
}
$scenarios = @(
    @{ Name='1-turbo-turbo'; Fan=@{Curve='Waterforce X II / Fans - Turbo'}; Pump=@{Curve='Waterforce X II / Pump - Turbo'}; Stop=$false;
       Check={ param($m) $m.Fan -ge 2200 -and $m.Fan -le 2640 -and $m.Pump -ge 3050 -and $m.Pump -le 3300 } },
    @{ Name='2-balanced-quiet'; Fan=@{Curve='Waterforce X II / Fans - Balanced'}; Pump=@{Curve='Waterforce X II / Pump - Quiet'}; Stop=$false;
       Check={ param($m) $m.Fan -ge 1150 -and $m.Fan -le 1800 -and $m.Pump -ge 2500 -and $m.Pump -le 3000 } },
    @{ Name='3-manual-78-78'; Fan=@{Manual=78}; Pump=@{Manual=78}; Stop=$false;
       Check={ param($m) $m.Fan -ge 1650 -and $m.Fan -le 2100 -and $m.Pump -ge 2850 -and $m.Pump -le 3300 } },
    @{ Name='4-manual-fan0-pump0'; Fan=@{Manual=0}; Pump=@{Manual=0}; Stop=$true;
       Check={ param($m) $m.Fan -eq 0 -and $m.Pump -ge 2500 -and $m.Pump -le 2850 } },
    @{ Name='5-zero-rpm-curve'; Fan=@{Curve='Waterforce X II / Fans - Zero RPM'}; Pump=@{Curve='Waterforce X II / Pump - Balanced'}; Stop=$true;
       Check={ param($m) $m.Fan -eq 0 -and $m.Pump -ge 2500 -and $m.Pump -le 2850 } }
)
try {
    $null = Get-Process FanControl -ErrorAction Stop
    Wait-HostReady   # a freshly started host must finish loading before it is asked to exit
    Request-Exit    # the plugin restores the original cooler settings on Close; profile is saved by the host
    Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile-original.json')
    $state.phase = 'scenarios'; Save-State
    foreach ($sc in $scenarios) {
        if ($Only -and ($Only -notcontains $sc.Name.Split('-')[0])) { continue }
        $result = [ordered]@{ name=$sc.Name; passed=$false; skipped=$false; note=$null; median=$null }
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
            if ($abort) { $result.note = $abort } else { $result.passed = [bool](& $sc.Check $m) }
            if ($HeatPhase -and $result.passed -and $sc.Name -like '5-*') { $state.heat = Invoke-HeatPhase; Save-State }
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
