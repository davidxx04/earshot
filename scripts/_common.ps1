# Helpers shared by the other scripts. Dot-source it: . (Join-Path $PSScriptRoot "_common.ps1")

$RepoRoot = Split-Path -Parent $PSScriptRoot

# Finds an executable on PATH, or in the places where installers usually leave it.
function Find-Tool([string]$name, [string[]]$extraPaths) {
    $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    foreach ($path in $extraPaths) { if (Test-Path $path) { return $path } }
    return $null
}

# The first dotnet on PATH may be an old, separate install, so pick one that really carries a .NET 10 SDK.
function Find-DotnetSdk10 {
    $candidates = @(Get-Command dotnet -All -CommandType Application -ErrorAction SilentlyContinue | ForEach-Object { $_.Source })
    $candidates += "$env:ProgramFiles\dotnet\dotnet.exe"
    foreach ($path in ($candidates | Select-Object -Unique)) {
        if (Test-Path $path) {
            $sdks = Join-Path (Split-Path -Parent $path) 'sdk'
            if (Get-ChildItem $sdks -Filter '10.*' -Directory -ErrorAction SilentlyContinue) { return $path }
        }
    }
    return $null
}

# Runs a native command and stops the script when it fails.
function Invoke-Checked([string]$exe, [string[]]$arguments) {
    # Windows PowerShell 5.1 stops at any line a tool writes to stderr when the output is redirected: the exit code decides.
    $ErrorActionPreference = 'Continue'
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed with exit code $LASTEXITCODE" }
}
