param([switch]$ApproveDeployment, [string]$SuccessfulTestLog)

$ErrorActionPreference='Stop'
if (-not $ApproveDeployment) {
    Write-Output 'PLAN ONLY: after a passing actual-plugin interface test, back up the installed monitoring DLL/dependency/configurations, request graceful FanControl exit, install the exact tested DLL plus explicit opt-in JSON, restart and verify CPU/RPM.'
    return
}
$principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if(-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Approved deployment requires elevated PowerShell.'}
$repository=Split-Path $PSScriptRoot -Parent
$stage=Join-Path $repository '.research\plugin-interface-candidate'
$sourceDll=Join-Path $stage 'FanControl.GigabyteWaterforce.dll'
$sourceOptions=Join-Path $stage 'FanControl.GigabyteWaterforce.json'
$expectedDll='61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499'
$expectedOptions='B33CDD64A6BAF4591A77510BBE21466F7B31BDDCC9E5758F013509DD2204F71C'
$oldDll='030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A'
$fcDirectory='C:\Program Files (x86)\FanControl'
$fcExe=Join-Path $fcDirectory 'FanControl.exe'
$installedDll=Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
$installedOptions=Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.json'
$installedHid=Join-Path $fcDirectory 'Plugins\HidSharp.dll'
$cli=Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
$dotnetExe='C:\Program Files\dotnet\dotnet.exe'
if((Get-FileHash $sourceDll -Algorithm SHA256).Hash -ne $expectedDll -or (Get-FileHash $sourceOptions -Algorithm SHA256).Hash -ne $expectedOptions){throw 'Reviewed candidate changed.'}
if((Get-FileHash $installedDll -Algorithm SHA256).Hash -ne $oldDll){throw 'Installed monitoring DLL changed since review.'}
if((Get-FileHash $installedHid -Algorithm SHA256).Hash -ne '61EB2E22A5620D789A23D389F1AF9D38FAFF4D85F46ADEDBC28FB22CFEC61BF9'){throw 'Shared HidSharp changed; this deployment does not replace it.'}
if(Test-Path -LiteralPath $installedOptions){throw 'An unreviewed plugin options file appeared; preserve and inspect it before replacement.'}
if(-not $SuccessfulTestLog){throw 'A successful exact-candidate interface test is required.'}
$proof=@(Get-Content -LiteralPath $SuccessfulTestLog | ForEach-Object {$_ | ConvertFrom-Json})
$candidate=$proof | Where-Object kind -eq 'plugin-interface-candidate' | Select-Object -Last 1
if($candidate.sha256 -ne $expectedDll -or $candidate.settingsSha256 -ne $expectedOptions -or
    -not ($proof | Where-Object kind -eq 'plugin-interface-complete') -or
    -not ($proof | Where-Object {$_.kind -eq 'plugin-interface-final-configuration' -and $_.restored})){throw 'Exact candidate response and restoration proof missing; no deployment permitted.'}
if(Get-Process GCC,AorusLcdService -ErrorAction SilentlyContinue){throw 'Vendor process returned; no deployment.'}
$fc=@(Get-Process FanControl -ErrorAction SilentlyContinue)
if($fc.Count -ne 1 -or $fc[0].Path -ine $fcExe){throw 'Expected exactly the reviewed running FanControl installation.'}
$runId=[DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup=Join-Path $repository ('.research\deployment-backups\control-'+$runId)
$statePath=Join-Path $repository '.research\captures\control-deployment-state.json'
$state=[ordered]@{phase='preflight';started=[DateTimeOffset]::UtcNow.ToString('o');backup=$backup;testLog=$SuccessfulTestLog;finished=$null}
function Save-State {$state | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $statePath}
function Request-Exit($process) {
    if(-not $process.HasExited){
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        if(-not $process.WaitForExit(10000)){throw 'FanControl did not exit after its application exit request; no forced kill or binary replacement.'}
    }
    if(Get-Process FanControl -ErrorAction SilentlyContinue){throw 'FanControl remains or restarted; no replacement while running.'}
}
function Start-Normal {
    $previous=[Environment]::GetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN','Process')
    try {
        [Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$null,'Process')
        Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden -PassThru
    } finally {[Environment]::SetEnvironmentVariable('FANCONTROL_WATERFORCE_X2_BENCH_TOKEN',$previous,'Process')}
}
$changed=$false; $newProcess=$null
try {
    Save-State
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath $installedDll,$installedHid -Destination $backup
    $configDirectory=Join-Path $fcDirectory 'Configurations'
    $profiles=@(Get-ChildItem -LiteralPath $configDirectory -File -Filter '*.json' -ErrorAction Stop)
    if($profiles.Count){
        $profileBackup=Join-Path $backup 'FanControlConfigurations'; New-Item -ItemType Directory -Path $profileBackup | Out-Null
        foreach($profile in $profiles){Copy-Item -LiteralPath $profile.FullName -Destination $profileBackup}
    }
    $state.profileBackupCount=$profiles.Count; $state.phase='requesting-exit'; Save-State
    Request-Exit $fc[0]
    $changed=$true
    Copy-Item -LiteralPath $sourceDll -Destination $installedDll
    Copy-Item -LiteralPath $sourceOptions -Destination $installedOptions
    if((Get-FileHash $installedDll -Algorithm SHA256).Hash -ne $expectedDll -or (Get-FileHash $installedOptions -Algorithm SHA256).Hash -ne $expectedOptions){throw 'Installed candidate verification failed.'}
    $state.phase='starting-tested-controls'; Save-State
    $newProcess=Start-Normal
    $cpuLog=Join-Path $PSScriptRoot ('deployed-controls-'+$runId+'-cpu.jsonl')
    $rpmLog=Join-Path $PSScriptRoot ('deployed-controls-'+$runId+'-ipc.jsonl')
    & $dotnetExe $cli cpu-check --wait-ready-ms 30000 --samples 3 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $cpuLog
    if($LASTEXITCODE -ne 0){throw 'Deployed FanControl CPU IPC did not become available.'}
    & $dotnetExe $cli ipc-sensors --samples 10 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $rpmLog
    if($LASTEXITCODE -ne 0){throw 'Deployed RPM monitoring failed.'}
    $samples=@(Get-Content -LiteralPath $rpmLog | ForEach-Object {$_ | ConvertFrom-Json})
    foreach($sample in $samples){
        $fan=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/FanRpm' | Select-Object -First 1).Value
        $pump=($sample.readings | Where-Object Identifier -eq 'GigabyteWaterforce/GigabyteWaterforce/PumpRpm' | Select-Object -First 1).Value
        $cpu=($sample.readings | Where-Object Identifier -eq '/amdcpu/0/temperature/2' | Select-Object -First 1).Value
        if($null -eq $fan -or $null -eq $pump -or $null -eq $cpu -or $fan -lt 750 -or $fan -gt 2640 -or $pump -lt 2500 -or $pump -gt 3300 -or $cpu -le 0 -or $cpu -gt 75){throw 'Deployed CPU/RPM outside attended safety window.'}
    }
    $ids=@($samples | ForEach-Object {$_.readings.Identifier} | Sort-Object -Unique)
    $state.exposedIds=$ids; $state.ipcLog=$rpmLog; $state.installedSha256=$expectedDll
    $state.phase='deployed-monitoring-verified'
}
catch {
    $state.phase='failed'; $state.error=$_.Exception.Message; Save-State
    if($changed){
        try {
            if($null -ne $newProcess){Request-Exit $newProcess}
            if(Get-Process FanControl -ErrorAction SilentlyContinue){throw 'FanControl remains; leave files in place for manual review.'}
            # Graceful candidate Close performs one native restoration. Do not invent another hardware write.
            $rollbackLog=Join-Path $PSScriptRoot ('control-deployment-'+$runId+'-rollback-readback.jsonl')
            & $dotnetExe $cli inspect --log $rollbackLog
            $state.rollbackReadbackExitCode=$LASTEXITCODE
            $restored=$false
            if($LASTEXITCODE -eq 0){
                $config=(Get-Content -LiteralPath $rollbackLog | ForEach-Object {$_ | ConvertFrom-Json} | Where-Object kind -eq 'configuration' | Select-Object -Last 1).configuration
                $fanPoints=($config.FanCurve | ForEach-Object {"$($_.Temperature):$($_.Rpm)"}) -join ','
                $pumpPoints=($config.PumpCurve | ForEach-Object {"$($_.Temperature):$($_.Rpm)"}) -join ','
                $restored=$config.FanMode -eq 6 -and $config.PumpMode -eq 0 -and $fanPoints -eq '0:1000,30:1000,50:1500,80:2500' -and $pumpPoints -eq '0:2800,30:2800,50:2800,80:2800'
            }
            $state.rollbackHardwareVerified=$restored
            if(-not $restored){$state.hardwareWarning='Original cooling state remains unconfirmed. Watch CPU/RPM; shut down normally if cooling cannot be restored and temperature rises.'}
            Copy-Item -LiteralPath (Join-Path $backup 'FanControl.GigabyteWaterforce.dll') -Destination $installedDll
            if(Test-Path -LiteralPath $installedOptions){
                if((Get-FileHash $installedOptions -Algorithm SHA256).Hash -ne $expectedOptions){throw 'Plugin options changed externally; preserve them for manual review.'}
                Remove-Item -LiteralPath $installedOptions
            }
            Start-Normal | Out-Null; $state.binaryRollback=true
        } catch {$state.rollbackError=$_.Exception.Message}
    }
    elseif(-not (Get-Process FanControl -ErrorAction SilentlyContinue)){Start-Normal | Out-Null}
    throw
}
finally {$state.finished=[DateTimeOffset]::UtcNow.ToString('o');Save-State}
