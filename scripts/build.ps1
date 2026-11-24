<#
.SYNOPSIS
  Builds the web apps and the host. With -Test, runs every test as well.
#>
param([switch]$Test, [switch]$E2E)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

$dotnet = Find-DotnetSdk10
if (-not $dotnet) { throw 'The .NET 10 SDK is missing. Run scripts/setup-dev.ps1.' }
$npm = Find-Tool 'npm.cmd' @("$env:ProgramFiles\nodejs\npm.cmd")
if (-not $npm) { throw 'Node.js is missing. Run scripts/setup-dev.ps1.' }

$web = Join-Path $RepoRoot 'web'
$solution = Join-Path $RepoRoot 'host\Earshot.sln'

if (-not (Test-Path (Join-Path $web 'node_modules'))) { Invoke-Checked $npm @('ci', '--prefix', $web) }
Invoke-Checked $npm @('run', 'build', '--prefix', $web)
Invoke-Checked $dotnet @('build', $solution, '-v', 'quiet')

if ($Test) {
    Invoke-Checked $npm @('test', '--prefix', $web)
    Invoke-Checked $dotnet @('test', $solution, '--no-build', '-v', 'quiet')
}
if ($E2E) { Invoke-Checked $npm @('run', 'e2e', '--prefix', $web) }
Write-Host 'Build finished.' -ForegroundColor Green
