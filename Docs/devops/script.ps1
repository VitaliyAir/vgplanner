# One-command release for VGoalsPlanner: bump -> build -> tag -> archive -> printed server commands.
# Thin wrapper: the engine (single source of truth) lives in ..\..\..\VDocker\scripts\release.ps1.
#
#   .\docs\devops\script.ps1                 # both: 1.0.3 -> 1.0.4
#   .\docs\devops\script.ps1 -Target api      # only the API
#   .\docs\devops\script.ps1 -Target ui       # only the UI
#   .\docs\devops\script.ps1 -Part minor
#   .\docs\devops\script.ps1 -SkipBump
#   .\docs\devops\script.ps1 -SkipBuild
#   .\docs\devops\script.ps1 -DryRun
[CmdletBinding()]
param(
    [ValidateSet('api', 'ui', 'both')]
    [string]$Target = 'both',

    [ValidateSet('patch', 'minor', 'major')]
    [string]$Part = 'patch',

    [switch]$SkipBump,
    [switch]$SkipBuild,
    [switch]$SkipSave,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

$solutionRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)  # docs\devops -> VGoalsPlanner
$engine = Join-Path (Split-Path -Parent $solutionRoot) 'VDocker\scripts\release.ps1'
if (-not (Test-Path -LiteralPath $engine)) {
    throw "Release engine not found: $engine"
}

& $engine -App vgplanner -Target $Target -Part $Part `
    -SkipBump:$SkipBump -SkipBuild:$SkipBuild -SkipSave:$SkipSave -DryRun:$DryRun

if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
