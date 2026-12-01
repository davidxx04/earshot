<#
.SYNOPSIS
  Builds Earshot.exe: a single file with everything inside, for 64-bit Windows, and the SHA-256 that install.ps1 checks.

.DESCRIPTION
  The result goes to artifacts/publish. After building, a smoke test starts the exe in safe mode with its own ports and data
  folder, checks that it answers and serves the phone app, and that the dry run of the assistant changes nothing.
#>
param([switch]$SkipSmokeTest)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

$dotnet = Find-DotnetSdk10
if (-not $dotnet) { throw 'The .NET 10 SDK is missing. Run scripts/setup-dev.ps1.' }
$npm = Find-Tool 'npm.cmd' @("$env:ProgramFiles\nodejs\npm.cmd")
if (-not $npm) { throw 'Node.js is missing. Run scripts/setup-dev.ps1.' }

$web = Join-Path $RepoRoot 'web'
$output = Join-Path $RepoRoot 'artifacts\publish'
$exe = Join-Path $output 'Earshot.exe'

if (-not (Test-Path (Join-Path $web 'node_modules'))) { Invoke-Checked $npm @('ci', '--prefix', $web) }
Invoke-Checked $npm @('run', 'build', '--prefix', $web)

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
Invoke-Checked $dotnet @(
    'publish', (Join-Path $RepoRoot 'host\src\Earshot.Host\Earshot.Host.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none', '-p:DebugSymbols=false',
    '-v', 'quiet', '-o', $output)

$extra = @(Get-ChildItem $output -File | Where-Object { $_.Name -ne 'Earshot.exe' })
if ($extra.Count -gt 0) { throw "Unexpected files next to the exe: $($extra.Name -join ', ')" }

$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$exe.sha256", "$hash  Earshot.exe`n")
$size = [Math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Published $exe ($size MB)"
Write-Host "SHA-256 $hash"

if ($SkipSmokeTest) { return }

function Get-FreePort {
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    return $port
}

function Get-FolderState([string]$path) {
    if (-not (Test-Path $path)) { return 'absent' }
    return (Get-ChildItem $path -Recurse -Force | Sort-Object FullName | ForEach-Object { "$($_.FullName)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" }) -join "`n"
}

Write-Host 'Smoke test...'
$data = Join-Path ([IO.Path]::GetTempPath()) ('earshot-smoke-' + [Guid]::NewGuid().ToString('N'))
$publicPort = Get-FreePort
$adminPort = Get-FreePort
$process = Start-Process $exe -PassThru -ArgumentList @(
    '--safe', '--no-tray', '--no-browser', '--test-source', 'sine', '--data-dir', "`"$data`"",
    '--public-port', $publicPort, '--admin-port', $adminPort)
try {
    $health = $null
    for ($i = 0; $i -lt 60 -and -not $health; $i++) {
        Start-Sleep -Milliseconds 500
        try { $health = (Invoke-WebRequest "http://127.0.0.1:$publicPort/health" -UseBasicParsing -TimeoutSec 2).Content } catch { $health = $null }
    }
    if ($health -ne '{"status":"ok"}') { throw "The exe does not answer to /health: '$health'" }
    Write-Host "  /health: $health"

    $page = (Invoke-WebRequest "http://127.0.0.1:$publicPort/" -UseBasicParsing).Content
    if ($page -notmatch '/assets/index-[^"]+\.js') { throw 'The exe does not include the phone app' }
    $script = (Invoke-WebRequest "http://127.0.0.1:$publicPort$($Matches[0])" -UseBasicParsing)
    Write-Host "  phone app: $($Matches[0]) ($($script.RawContentLength) bytes)"
    foreach ($path in '/manifest.webmanifest', '/sw.js', '/icons/icon-512.png') {
        $status = (Invoke-WebRequest "http://127.0.0.1:$publicPort$path" -UseBasicParsing).StatusCode
        if ($status -ne 200) { throw "$path is not served" }
    }

    $panel = (Invoke-WebRequest "http://127.0.0.1:$adminPort/" -UseBasicParsing).Content
    if ($panel -notmatch '/assets/index-') { throw 'The exe does not include the settings panel' }
    Write-Host '  settings panel: served'

    $denied = 0
    try { Invoke-WebRequest "http://127.0.0.1:$publicPort/api/state" -UseBasicParsing | Out-Null } catch { $denied = [int]$_.Exception.Response.StatusCode }
    if ($denied -ne 401) { throw "The API answered $denied without a token" }
    Write-Host '  API without a token: 401'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
}

# The dry run on the real folders and the real registry, which must stay exactly as they were.
$folders = @((Join-Path $env:APPDATA 'Earshot P2P'), (Join-Path $env:LOCALAPPDATA 'Earshot P2P'))
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$before = ($folders | ForEach-Object { Get-FolderState $_ }) -join "`n"
$runBefore = (Get-ItemProperty $runKey | Out-String)
$plan = Join-Path ([IO.Path]::GetTempPath()) ('earshot-plan-' + [Guid]::NewGuid().ToString('N') + '.txt')
$dryRun = Start-Process $exe -ArgumentList @('setup', '--dry-run') -PassThru -Wait -RedirectStandardOutput $plan
$lines = @(Get-Content $plan)
Remove-Item $plan
if ($dryRun.ExitCode -ne 0 -or $lines.Count -ne 6) { throw "The dry run failed ($($dryRun.ExitCode)): $lines" }
if ((($folders | ForEach-Object { Get-FolderState $_ }) -join "`n") -ne $before) { throw 'The dry run changed files' }
if ((Get-ItemProperty $runKey | Out-String) -ne $runBefore) { throw 'The dry run changed the Run key' }
Write-Host '  setup --dry-run:'
$lines | ForEach-Object { Write-Host "    $_" }
Write-Host '  nothing was changed'
Write-Host 'Smoke test passed.' -ForegroundColor Green
