# Shared conventional-commit rules for the PR policy check and the release job.
$script:Types = 'feat|fix|docs|style|refactor|perf|test|build|ci|chore|revert'
$script:Pattern = "^(?<type>$script:Types)(\((?<scope>[a-z0-9._/-]+)\))?(?<breaking>!)?: (?<subject>\S.*)$"

function Get-ConventionalInfo {
    param([Parameter(Mandatory)][string]$Subject, [string]$Body = '')
    # A squash merge appends " (#123)"; it is not part of the author's title.
    $clean = ($Subject.Trim() -replace '\s+\(#\d+\)$', '')
    $m = [regex]::Match($clean, $script:Pattern)
    if (-not $m.Success -or $clean.Length -gt 100) { return $null }
    $breaking = $m.Groups['breaking'].Success -or ($Body -match '(?m)^BREAKING[ -]CHANGE: ')
    $bump = if ($breaking) { 'major' } elseif ($m.Groups['type'].Value -eq 'feat') { 'minor' } elseif ($m.Groups['type'].Value -eq 'fix') { 'patch' } else { 'none' }
    [pscustomobject]@{ Type = $m.Groups['type'].Value; Breaking = $breaking; Bump = $bump; Title = $clean }
}

function Get-NextVersion {
    param([Parameter(Mandatory)][string]$Current, [Parameter(Mandatory)][ValidateSet('major', 'minor', 'patch')][string]$Bump)
    $p = $Current.Split('.') | ForEach-Object { [int]$_ }
    switch ($Bump) {
        'major' { '{0}.0.0' -f ($p[0] + 1) }
        'minor' { '{0}.{1}.0' -f $p[0], ($p[1] + 1) }
        'patch' { '{0}.{1}.{2}' -f $p[0], $p[1], ($p[2] + 1) }
    }
}
