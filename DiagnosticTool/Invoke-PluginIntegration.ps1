param([switch]$ApproveHostTestAndDeployment)

$ErrorActionPreference='Stop'
if(-not $ApproveHostTestAndDeployment){
    Write-Output 'PLAN ONLY: one actual-plugin IPlugin2 control test under FanControl CPU observation; if every phase and restoration passes, back up/install the exact tested opt-in DLL/options and verify normal FanControl monitoring. No deployment after a failed test.'
    return
}
$repository=Split-Path $PSScriptRoot -Parent
$candidate=Join-Path $repository '.research\plugin-interface-candidate\FanControl.GigabyteWaterforce.dll'
$options=Join-Path $repository '.research\plugin-interface-candidate\FanControl.GigabyteWaterforce.json'
$cli=Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'
if((Get-FileHash $candidate -Algorithm SHA256).Hash -ne '61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499' -or
    (Get-FileHash $options -Algorithm SHA256).Hash -ne 'B33CDD64A6BAF4591A77510BBE21466F7B31BDDCC9E5758F013509DD2204F71C' -or
    (Get-FileHash $cli -Algorithm SHA256).Hash -ne '44E44E8CFA2F62FC49E9EBF8BC4C78C2F58FA9498703058CC0BB75D004B7C7B2'){throw 'Reviewed integration candidate changed; no action permitted.'}
$statePath=Join-Path $repository '.research\captures\plugin-integration-approved-state.json'
$trace=Join-Path $repository ('.research\captures\plugin-integration-approved-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')+'.txt')
$state=[ordered]@{phase='host-test';started=[DateTimeOffset]::UtcNow.ToString('o');trace=$trace;finished=$null}
function Save-State {$state | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $statePath}
try {
    Save-State; $begin=[DateTimeOffset]::UtcNow
    & (Join-Path $PSScriptRoot 'Invoke-GccFreeTransition.ps1') -ApproveLivePluginInterfaceTest -CandidatePluginPath $candidate *> $trace
    $test=Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'gcc-free-plugin-interface-*-test.jsonl' |
        Where-Object {$_.LastWriteTimeUtc -ge $begin.UtcDateTime} | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if($null -eq $test){throw 'Completed host-test log was not found; no installation.'}
    $state.testLog=$test.FullName; $state.phase='deploying-passed-candidate';Save-State
    & (Join-Path $PSScriptRoot 'Deploy-ReviewedPlugin.ps1') -ApproveDeployment -SuccessfulTestLog $test.FullName *>> $trace
    $state.phase='complete'
} catch {$state.phase='failed';$state.error=$_.Exception.Message;$_ | Out-String | Add-Content -LiteralPath $trace;throw}
finally {$state.finished=[DateTimeOffset]::UtcNow.ToString('o');Save-State}
