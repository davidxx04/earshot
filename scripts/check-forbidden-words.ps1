<#
.SYNOPSIS
  Fails when a word listed in the git-ignored .forbidden-words file shows up in the repository.

.DESCRIPTION
  Looks, ignoring case, at:
    - the content of every tracked file (the version in the index, so staged changes count)
    - the names of every tracked file
    - every commit message, author and ref name
    - the message being written, when called from the commit-msg hook

  Works on Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER MessageFile
  Path to a commit message to check (used by the commit-msg hook).

.PARAMETER InstallHooks
  Installs the pre-commit and commit-msg hooks in the local clone and exits.
#>
param(
    [string]$MessageFile,
    [switch]$InstallHooks
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if ($InstallHooks) {
        $hooks = (& git rev-parse --git-path hooks).Trim()
        New-Item -ItemType Directory -Force $hooks | Out-Null
        $call = 'exec powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/check-forbidden-words.ps1'
        [IO.File]::WriteAllText((Join-Path (Resolve-Path $hooks) 'pre-commit'), "#!/bin/sh`n$call`n")
        [IO.File]::WriteAllText((Join-Path (Resolve-Path $hooks) 'commit-msg'), "#!/bin/sh`n$call -MessageFile `"`$1`"`n")
        Write-Host "Installed the pre-commit and commit-msg hooks in $hooks"
        exit 0
    }

    $list = Join-Path $root '.forbidden-words'
    if (-not (Test-Path $list)) {
        Write-Host 'No .forbidden-words file in this clone, nothing to check.'
        exit 0
    }
    $words = @(Get-Content $list -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $problems = New-Object System.Collections.Generic.List[string]

    function Test-Text([string]$text, [string]$where) {
        foreach ($word in $words) {
            if ($text.IndexOf($word, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $problems.Add("$where contains a forbidden word")
            }
        }
    }

    # The private files must never be tracked.
    foreach ($path in @(& git ls-files -- CONTEXT.md .forbidden-words local)) {
        $problems.Add("private file is tracked: $path")
    }

    # File names.
    foreach ($path in @(& git -c core.quotepath=off ls-files)) { Test-Text $path "file name '$path'" }

    # File contents.
    foreach ($word in $words) {
        $hits = @(& git -c core.quotepath=off grep --cached -i -n -F -e $word)
        foreach ($hit in $hits) {
            $parts = $hit.Split(':')
            $problems.Add("content: $($parts[0]):$($parts[1])")
        }
    }

    # History.
    & git rev-parse --verify --quiet HEAD | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $history = (& git log --all --format='%H %an %ae%n%B') -join "`n"
        Test-Text $history 'a commit message or author'
    }
    Test-Text ((& git for-each-ref --format='%(refname)') -join "`n") 'a ref name'

    if ($MessageFile) {
        Test-Text ([IO.File]::ReadAllText((Resolve-Path $MessageFile))) 'the commit message'
    }

    if ($problems.Count -gt 0) {
        Write-Host "Forbidden words check FAILED ($($problems.Count)):" -ForegroundColor Red
        $problems | Select-Object -Unique | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
        exit 1
    }
    $files = @(& git ls-files).Count
    Write-Host "Forbidden words check passed ($files tracked files, $($words.Count) words)."
    exit 0
}
finally {
    Pop-Location
}
