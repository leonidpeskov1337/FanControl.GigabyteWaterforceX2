param([Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][string]$BaseSha, [Parameter(Mandatory)][string]$HeadSha)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ConventionalCommits.ps1')
$failed = $false
if (-not (Get-ConventionalInfo -Subject $Title)) {
    Write-Host "::error::PR title '$Title' is not a conventional commit. Use type(scope)?: subject, e.g. 'feat: add pump curve'. Types: $($script:Types.Replace('|', ', '))."
    $failed = $true
}
foreach ($sha in (git rev-list --no-merges "$BaseSha..$HeadSha")) {
    $subject = git log -1 --format=%s $sha
    if (-not (Get-ConventionalInfo -Subject $subject)) {
        Write-Host "::error::Commit $($sha.Substring(0, 7)) '$subject' is not a conventional commit."
        $failed = $true
    }
}
if ($failed) { exit 1 }
Write-Host 'PR title and commits follow Conventional Commits.'
