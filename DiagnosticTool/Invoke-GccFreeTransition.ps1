param([switch]$ApproveLiveTransitionTest, [switch]$RestoreGccUi, [string]$ReviewedPluginSha256, [switch]$VerifyObserverOnly, [switch]$ApproveLiveRemainingControlTest, [switch]$ApproveLivePumpTest, [switch]$ApproveLiveFanRampTest, [switch]$ApproveLivePluginInterfaceTest, [string]$CandidatePluginPath)

$ErrorActionPreference = 'Stop'
if (@($ApproveLiveTransitionTest,$ApproveLiveRemainingControlTest,$ApproveLivePumpTest,$ApproveLiveFanRampTest,$ApproveLivePluginInterfaceTest | Where-Object { $_ }).Count -gt 1) { throw 'Select only one separately approved test group.' }
if ($VerifyObserverOnly -and ($ApproveLiveTransitionTest -or $ApproveLiveRemainingControlTest -or $ApproveLivePumpTest -or $ApproveLiveFanRampTest -or $ApproveLivePluginInterfaceTest -or $ReviewedPluginSha256 -or $RestoreGccUi -or $CandidatePluginPath)) {
    throw 'Observer-only verification cannot deploy binaries, change vendor state, or enable cooling tests.'
}
if ($ApproveLiveRemainingControlTest) { throw 'Remaining-control group is blocked after the947-RPM abort. No automatic retry or continuation.' }
if ($ApproveLivePluginInterfaceTest -and ($ReviewedPluginSha256 -or -not $CandidatePluginPath)) { throw 'Host-interface test requires a staged candidate path and cannot deploy a DLL through this runner.' }
if ($CandidatePluginPath -and -not $ApproveLivePluginInterfaceTest) { throw 'Candidate path applies only to the separately approved host-interface group.' }
if (-not $ApproveLiveTransitionTest -and -not $ApproveLiveRemainingControlTest -and -not $ApproveLivePumpTest -and -not $ApproveLiveFanRampTest -and -not $ApproveLivePluginInterfaceTest -and -not $VerifyObserverOnly) {
    Write-Output 'PLAN ONLY: Restart our bench-capable monitoring plugin in temporary observer mode, preserving FanControl CPU IPC and configuration.'
    Write-Output 'Check CPU IPC, temporarily stop GCC.exe/AorusLcdService, run one automatic 1500-RPM fan diagnostic, restore the service and verify original configuration.'
    Write-Output 'GCC UI stays closed unless -RestoreGccUi is separately approved. No E0/B6/pump writes by DiagnosticTool. New explicit approval is required.'
    Write-Output 'Remaining fan group is blocked after the947-RPM abort. Separate -ApproveLivePumpTest is prepared for pumpTurbo/Balanced only, with no fan commands; fresh approval required.'
    Write-Output 'Separate -ApproveLiveFanRampTest proposal holds Customized through1500→2000→2400, using curve-only updates after entry and original fan restoration at the end; no pump/E0/B6 writes. Fresh approval required.'
    Write-Output 'Separate -ApproveLivePluginInterfaceTest with -CandidatePluginPath tests actual IPlugin2 fan78/pump78, independent pump reset, fan100/fan0 and fan reset; no installation by this runner. Fresh approval required.'
    return
}

$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this explicitly approved test from an elevated PowerShell. No service has been changed.'
}
$gccExe = 'C:\Program Files\GIGABYTE\Control Center\GCC.exe'
$fanControlDirectory = 'C:\Program Files (x86)\FanControl'
$expectedFanControlExe = Join-Path $fanControlDirectory 'FanControl.exe'
$diagnosticDll = Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$repository = Split-Path $PSScriptRoot -Parent
$builtPlugin = Join-Path $repository 'bin\Release\net9.0\FanControl.GigabyteWaterforce.dll'
$installedPlugin = Join-Path $fanControlDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
$installedHid = Join-Path $fanControlDirectory 'Plugins\HidSharp.dll'
if ($ReviewedPluginSha256) {
    if ($ReviewedPluginSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        (Get-FileHash -LiteralPath $builtPlugin -Algorithm SHA256).Hash -ine $ReviewedPluginSha256) {
        throw 'Built plugin differs from the explicitly reviewed artifact; no process has been stopped.'
    }
    if ((Get-FileHash -LiteralPath $installedPlugin -Algorithm SHA256).Hash -ne '0411960A849EEE3A5AE17F149B3F9B432A71E2C806AF26ABD83DC9C0132FE044') {
        throw 'Installed monitoring plugin changed since inspection; review it before replacement.'
    }
    if ((Get-FileHash -LiteralPath $installedHid -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $repository 'bin\Release\net9.0\HidSharp.dll') -Algorithm SHA256).Hash) {
        throw 'HidSharp dependency differs; this reviewed group does not replace it.'
    }
}
$dotnetExe = (Get-Command dotnet -ErrorAction Stop).Source
$sensor = '/amdcpu/0/temperature/2'
if (-not (Test-Path -LiteralPath $diagnosticDll)) { throw 'Build DiagnosticTool in Release first.' }
$fanControlProcesses = @(Get-Process -Name FanControl -ErrorAction SilentlyContinue)
if ($fanControlProcesses.Count -ne 1 -or $fanControlProcesses[0].Path -ine $expectedFanControlExe) {
    throw 'Expected the existing FanControl installation to be running before this test. No GCC component has been stopped.'
}
$gccProcesses = @(Get-Process -Name GCC -ErrorAction SilentlyContinue)
if ($gccProcesses.Count -gt 1 -or ($gccProcesses.Count -eq 1 -and $gccProcesses[0].Path -ine $gccExe)) {
    throw 'GCC process state is ambiguous or its path differs from the reviewed installation. No component has been stopped.'
}
$lcdService = Get-Service -Name AorusLcdService -ErrorAction SilentlyContinue
$lcdProcess = $null
if ($null -ne $lcdService) {
    if ($lcdService.Status -notin 'Running','Stopped') { throw 'Cooler service is transitioning; stop and review the starting state.' }
    if ($lcdService.Status -eq 'Running') {
        $lcdServiceInfo = Get-CimInstance Win32_Service -Filter "Name='AorusLcdService'"
        if ($lcdServiceInfo.ProcessId -eq 0) { throw 'Cooler service process could not be identified.' }
        $lcdProcess = Get-Process -Id $lcdServiceInfo.ProcessId
        if ($lcdProcess.Path -ine 'C:\Program Files\GIGABYTE\Control Center\Lib\GBT_Cooler\Service\AorusLcdService.exe') {
            throw 'Cooler service executable differs from the reviewed path.'
        }
    }
}
elseif (Get-Process AorusLcdService -ErrorAction SilentlyContinue) {
    throw 'Cooler service is absent but a process remains; no test is permitted.'
}

$benchToken = [Guid]::NewGuid().ToString('D')
$benchEnvironment = 'FANCONTROL_WATERFORCE_X2_BENCH_TOKEN'
$runId = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runLabel = if ($ApproveLivePluginInterfaceTest) { 'plugin-interface' } elseif ($ApproveLiveFanRampTest) { 'fan-ramp' } elseif ($ApproveLivePumpTest) { 'pump-response' } elseif ($ApproveLiveRemainingControlTest) { 'remaining-control' } else { '1500' }
$eventsPath = Join-Path $PSScriptRoot ("gcc-free-$runLabel-$runId-events.jsonl")
$cpuLog = Join-Path $PSScriptRoot ("gcc-free-$runLabel-$runId-cpu.jsonl")
$testLog = Join-Path $PSScriptRoot ("gcc-free-$runLabel-$runId-test.jsonl")
$postLog = Join-Path $PSScriptRoot ("gcc-free-$runLabel-$runId-restored.jsonl")
function Record-Event([string]$phase, [string]$message) {
    [ordered]@{ timestamp=[DateTimeOffset]::UtcNow.ToString('o'); phase=$phase; message=$message } |
        ConvertTo-Json -Compress | Add-Content -LiteralPath $eventsPath
}

$restoreFanControl = $false
$acknowledged = $false
$restoreLcd = $false
$vendorQuiescent = $false
$restoreGcc = $false
$testError = $null
$cleanupErrors = [Collections.Generic.List[string]]::new()
try {
    $restoreFanControl = $true
    Stop-Process -Id $fanControlProcesses[0].Id -ErrorAction Stop
    if (-not $fanControlProcesses[0].WaitForExit(5000)) { throw 'FanControl did not exit; no second instance will be launched.' }
    if ($ReviewedPluginSha256) {
        $backupDirectory = Join-Path $repository ('.research\deployment-backups\bench-' + $runId)
        New-Item -Path $backupDirectory -ItemType Directory -ErrorAction Stop | Out-Null
        Copy-Item -LiteralPath $installedPlugin,$installedHid -Destination $backupDirectory -ErrorAction Stop
        try {
            Copy-Item -LiteralPath $builtPlugin -Destination $installedPlugin -ErrorAction Stop
            if ((Get-FileHash -LiteralPath $installedPlugin -Algorithm SHA256).Hash -ine $ReviewedPluginSha256) { throw 'Installed artifact hash mismatch.' }
        }
        catch {
            Copy-Item -LiteralPath (Join-Path $backupDirectory 'FanControl.GigabyteWaterforce.dll') -Destination $installedPlugin -ErrorAction Stop
            throw
        }
        Record-Event 'monitor-plugin-updated' ('Bench-capable monitoring DLL installed; backup ' + $backupDirectory + '; SHA256 ' + $ReviewedPluginSha256)
    }
    $previousBenchToken = [Environment]::GetEnvironmentVariable($benchEnvironment, 'Process')
    try {
        [Environment]::SetEnvironmentVariable($benchEnvironment, $benchToken, 'Process')
        $benchProcess = Start-Process -FilePath $expectedFanControlExe -WorkingDirectory $fanControlDirectory -WindowStyle Hidden -PassThru
    }
    finally { [Environment]::SetEnvironmentVariable($benchEnvironment, $previousBenchToken, 'Process') }
    $startupDeadline = [DateTimeOffset]::UtcNow.AddSeconds(20)
    while ([DateTimeOffset]::UtcNow -lt $startupDeadline) {
        if ($benchProcess.HasExited) { throw 'FanControl observer exited during startup.' }
        $ack = $null
        try {
            $ack = [Threading.EventWaitHandle]::OpenExisting(('Local\FanControl.GigabyteWaterforce.X2.Bench.' + $benchToken))
            $acknowledged = $ack.WaitOne(0)
        }
        catch [Threading.WaitHandleCannotBeOpenedException] { }
        finally { if ($null -ne $ack) { $ack.Dispose() } }
        if ($acknowledged) { break }
        Start-Sleep -Milliseconds 250
    }
    if (-not $acknowledged) { throw 'Our installed plugin did not acknowledge paused HID access; no service stop or cooling write permitted.' }
    Record-Event 'observer-active' 'Our plugin has no X II HID worker; FanControl CPU IPC remains available.'
    & $dotnetExe $diagnosticDll cpu-check --wait-ready-ms 30000 --samples 5 --interval-ms 1000 --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $cpuLog
    if ($LASTEXITCODE -ne 0) { throw 'CPU IPC check failed; vendor components remain untouched.' }
    Record-Event 'cpu-checked' 'Five genuine IPC observations; reception times are not acquisition timestamps. Attended test only.'
    if ($VerifyObserverOnly) {
        Record-Event 'observer-verification-complete' 'Startup acknowledgement and genuine CPU IPC verified. No CLI HID session, vendor change, or cooling test. Normal monitoring resumes in cleanup.'
        return
    }
    # Set restoration intent first, so a partially completed stop still reaches cleanup.
    if ($null -ne $lcdProcess) {
        $restoreLcd = $true
        Stop-Service -Name AorusLcdService -ErrorAction Stop
        (Get-Service AorusLcdService).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(10))
        if (-not $lcdProcess.WaitForExit(10000)) { throw 'Service status is Stopped but its original process has not exited. No cooling test is permitted.' }
    }
    else { Record-Event 'service-already-absent-or-stopped' 'No cooler service was stopped; uninstall/stopped state will be preserved.' }
    if (Get-Process AorusLcdService -ErrorAction SilentlyContinue) { throw 'A cooler-service process remains or returned. No cooling test is permitted.' }
    $restoreGcc = $true
    if ($gccProcesses.Count -eq 1) {
        Stop-Process -Id $gccProcesses[0].Id -ErrorAction Stop
        if (-not $gccProcesses[0].WaitForExit(5000)) { throw 'GCC process stop was not confirmed.' }
    }
    else { Record-Event 'gcc-already-closed' 'GCC UI was already closed; it remains closed during cleanup by default.' }
    $vendorQuiescent = $true
    Record-Event 'vendor-quiescent' 'GCC UI and cooler service process absent; previously absent/stopped components will not be recreated or started.'

    # One approved group. The CLI checks ownership/controllers and real CPU before control,
    # runs only the explicitly selected scope, and restores each touched channel without retries.
    if ($ApproveLivePluginInterfaceTest) {
        & $dotnetExe $diagnosticDll plugin-interface-test --approve-live-plugin-interface-test --plugin-dll $CandidatePluginPath --bench-token $benchToken --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $testLog
    }
    elseif ($ApproveLiveFanRampTest) {
        & $dotnetExe $diagnosticDll fan-ramp-test --approve-live-fan-ramp-test --bench-token $benchToken --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $testLog
    }
    elseif ($ApproveLivePumpTest) {
        & $dotnetExe $diagnosticDll pump-test --approve-live-pump-test --bench-token $benchToken --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $testLog
    }
    elseif ($ApproveLiveRemainingControlTest) {
        & $dotnetExe $diagnosticDll remaining-control-test --approve-live-remaining-control-test --bench-token $benchToken --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $testLog
    }
    else {
        & $dotnetExe $diagnosticDll fan-transition-test --approve-live-fan-transition-test --bench-token $benchToken --cpu-sensor $sensor --fancontrol-directory $fanControlDirectory --log $testLog
    }
    if ($LASTEXITCODE -ne 0) { throw 'The single approved test group failed or aborted. No automatic retry or remaining phase.' }
    Record-Event 'test-complete' 'Approved native group returned success and original-configuration readback.'
}
catch {
    $testError = $_.Exception.Message
    Record-Event 'test-stopped' $testError
}
finally {
    # Inspect before restoring either HID reader. Never compete with a normal plugin worker.
    if ($acknowledged -and $vendorQuiescent) {
        try {
            $ack = [Threading.EventWaitHandle]::OpenExisting(('Local\FanControl.GigabyteWaterforce.X2.Bench.' + $benchToken))
            try { if (-not $ack.WaitOne(0)) { throw 'Bench observer is no longer active; do not open a competing HID reader.' } }
            finally { $ack.Dispose() }
            if (Get-Process GCC,AorusLcdService -ErrorAction SilentlyContinue) { throw 'A vendor reader remains; final HID inspection skipped.' }
            & $dotnetExe $diagnosticDll inspect --log $postLog
            if ($LASTEXITCODE -ne 0) { throw 'Read-only final inspection failed.' }
            $configRecord = Get-Content -LiteralPath $postLog | ForEach-Object { $_ | ConvertFrom-Json } |
                Where-Object kind -eq 'configuration' | Select-Object -Last 1
            $config = $configRecord.configuration
            $fanPoints = ($config.FanCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
            $pumpPoints = ($config.PumpCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
            if ($config.Identity.Firmware.Major -ne 2 -or $config.Identity.Firmware.Minor -ne 0 -or
                $config.Identity.ModelCode -ne 1 -or $config.Identity.FanQuantity -ne 2 -or
                $config.FanMode -ne 6 -or $config.PumpMode -ne 0 -or
                $fanPoints -ne '0:1000,30:1000,50:1500,80:2500' -or
                $pumpPoints -ne '0:2800,30:2800,50:2800,80:2800') {
                throw 'Quiet/Balanced and both original curves were not confirmed.'
            }
            Record-Event 'configuration-restored' 'Read-only inspection verified Quiet/Balanced and both original curves before readers resumed.'
        }
        catch { $cleanupErrors.Add('Final configuration verification: ' + $_.Exception.Message) }
    }
    if ($restoreLcd) {
        try {
            Start-Service -Name AorusLcdService -ErrorAction Stop
            (Get-Service AorusLcdService).WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
            Record-Event 'lcd-restored' 'AorusLcdService running again; startup configuration unchanged.'
        }
        catch { $cleanupErrors.Add('AorusLcdService restoration: ' + $_.Exception.Message) }
    }
    if ($restoreGcc -and $RestoreGccUi) {
        try {
            if (-not (Get-Process -Name GCC -ErrorAction SilentlyContinue)) {
                Start-Process -FilePath (Join-Path (Split-Path $gccExe -Parent) 'LaunchGCC.exe') -WorkingDirectory (Split-Path $gccExe -Parent) -WindowStyle Hidden -ErrorAction Stop | Out-Null
            }
            Record-Event 'gcc-restored' 'GCC restart requested; its normal initialization may send vendor commands.'
        }
        catch { $cleanupErrors.Add('GCC restart: ' + $_.Exception.Message) }
    }

    if ($restoreFanControl) {
        try {
            $remaining = @(Get-Process FanControl -ErrorAction SilentlyContinue)
            foreach ($process in $remaining) {
                if ($process.Path -ine $expectedFanControlExe) { throw 'Unexpected FanControl path during cleanup.' }
                Stop-Process -Id $process.Id -ErrorAction Stop
                if (-not $process.WaitForExit(5000)) { throw 'Bench FanControl did not exit.' }
            }
            $savedToken = [Environment]::GetEnvironmentVariable($benchEnvironment, 'Process')
            try {
                [Environment]::SetEnvironmentVariable($benchEnvironment, $null, 'Process')
                Start-Process -FilePath $expectedFanControlExe -WorkingDirectory $fanControlDirectory -WindowStyle Hidden -ErrorAction Stop | Out-Null
            }
            finally { [Environment]::SetEnvironmentVariable($benchEnvironment, $savedToken, 'Process') }
            Record-Event 'fancontrol-restored' 'Normal FanControl restart requested; plugin RPM monitoring resumes without a bench token. User configuration unchanged.'
        }
        catch { $cleanupErrors.Add('FanControl restoration: ' + $_.Exception.Message) }
    }
}

Write-Output "Test log: $testLog"
Write-Output "Restoration log: $postLog"
if ($cleanupErrors.Count) {
    throw ('RESTORATION NEEDS ATTENTION: ' + ($cleanupErrors -join '; ') + '. Original cooling state must be confirmed; watch temperature/RPM. If cooling cannot be restored and temperature rises, shut down normally; never disconnect pump power.')
}
if ($testError) { throw $testError }
