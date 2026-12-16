<#
.SYNOPSIS
  Publishes a new version: builds Earshot.exe, signs it and creates the GitHub release that installed copies update to.

.DESCRIPTION
  The version is the one in host/Directory.Build.props: raise it first. The private key stays in local/release-key.pem
  (never in the repository). Installed copies only accept an exe signed with it whose inside version matches the tag.
  Needs the GitHub CLI (gh) signed in. Use -DryRun to build and sign without publishing.
#>
param([switch]$DryRun)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_common.ps1')

$key = Join-Path $RepoRoot 'local\release-key.pem'
if (-not (Test-Path $key)) { throw "The private key is missing: $key" }
$dotnet = Find-DotnetSdk10
if (-not $dotnet) { throw 'The .NET 10 SDK is missing. Run scripts/setup-dev.ps1.' }

[xml]$props = Get-Content (Join-Path $RepoRoot 'host\Directory.Build.props')
$version = "$($props.Project.PropertyGroup.Version)".Trim()
$tag = "v$version"

$gh = Find-Tool 'gh.exe' @("$env:ProgramFiles\GitHub CLI\gh.exe")
if (-not $DryRun) {
    if (-not $gh) { throw 'The GitHub CLI (gh) is missing.' }
    if (git -C $RepoRoot status --porcelain) { throw 'There are changes not committed. A version is made from a commit.' }
    # Versions come from main, the branch of finished work, and only once it is on GitHub: the tag points at that same commit.
    if ((git -C $RepoRoot branch --show-current) -ne 'main') { throw 'Versions are made from main.' }
    git -C $RepoRoot fetch --quiet origin main
    $commit = (git -C $RepoRoot rev-parse HEAD).Trim()
    if ($commit -ne (git -C $RepoRoot rev-parse origin/main).Trim()) { throw 'Push main first: GitHub must have this same commit.' }
    # gh writes "release not found" to stderr, which Windows PowerShell 5.1 turns into an error that stops the script.
    $ErrorActionPreference = 'Continue'
    & $gh release view $tag --repo davidxx04/earshot 2>&1 | Out-Null
    $exists = $LASTEXITCODE -eq 0
    $ErrorActionPreference = 'Stop'
    if ($exists) { throw "$tag already exists. Raise <Version> in host/Directory.Build.props." }
}

& (Join-Path $PSScriptRoot 'publish.ps1')
if (-not $?) { throw 'publish.ps1 failed' }

$exe = Join-Path $RepoRoot 'artifacts\publish\Earshot.exe'
$inside = (Get-Item $exe).VersionInfo.FileVersion
if (-not "$inside".StartsWith("$version.") -and "$inside" -ne $version) { throw "The exe says $inside, not $version" }
Invoke-Checked $dotnet @('run', '--project', (Join-Path $RepoRoot 'host\tools\Earshot.Release'), '-c', 'Release', '--', 'sign', $exe, $key)

if ($DryRun) {
    Write-Host "Built and signed $tag. Not published (dry run)."
    return
}
Invoke-Checked $gh @('release', 'create', $tag, $exe, "$exe.sha256", "$exe.sig", '--repo', 'davidxx04/earshot', '--target', $commit, '--title', "Earshot $version", '--generate-notes')
Write-Host "Published $tag. Installed copies update to it within a few hours, when nobody is listening."
