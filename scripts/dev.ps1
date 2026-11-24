<#
.SYNOPSIS
  Runs the host for development: safe mode, its own data folder and ports, a fake player and a test tone.
  Nothing on the PC changes.

.PARAMETER RemoteOnly
  Process whose windows the remote view can see. Without it, it sees none.

.PARAMETER RealAudio
  Capture the real audio of the PC instead of the test tone (it only listens).
#>
param([string]$RemoteOnly, [switch]$RealAudio)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

$dotnet = Find-DotnetSdk10
if (-not $dotnet) { throw 'The .NET 10 SDK is missing. Run scripts/setup-dev.ps1.' }
$local = Join-Path $RepoRoot 'local	ools
ode_modulesfmpeg-staticfmpeg.exe'
if (-not $env:EARSHOT_FFMPEG -and (Test-Path $local)) { $env:EARSHOT_FFMPEG = $local }

$data = Join-Path $RepoRoot 'artifactsdev-data'
$arguments = @(
    'run', '--project', (Join-Path $RepoRoot 'hostsrcEarshot.Host'), '--',
    '--safe', '--no-browser', '--data-dir', $data, '--public-port', '47921', '--admin-port', '47922', '--bridge-port', '47974')
if (-not $RealAudio) { $arguments += @('--test-source', 'sine') }
if ($RemoteOnly) { $arguments += @('--remote-only', $RemoteOnly) }

Write-Host 'Open the panel from the tray icon. Close it with Ctrl+C or from the tray.'
& $dotnet @arguments
