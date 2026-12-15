<#
.SYNOPSIS
  Installs everything needed to develop and run Earshot on this PC. Safe to run as many times as you like.

.DESCRIPTION
  Every tool that is already present is skipped. Missing tools are installed with winget, except the
  virtual audio cable, which is downloaded from its official site, checked (digital signature) and
  installed with its own elevated installer.

  Works on Windows PowerShell 5.1 and PowerShell 7. Windows may show permission prompts.

.PARAMETER CheckOnly
  Only report what is installed and what is missing. Changes nothing.
#>
param([switch]$CheckOnly)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot "_common.ps1")
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$present = New-Object System.Collections.Generic.List[string]
$installed = New-Object System.Collections.Generic.List[string]
$missing = New-Object System.Collections.Generic.List[string]
$manual = New-Object System.Collections.Generic.List[string]

function Update-SessionPath {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

function Test-AudioCable {
    # A render endpoint called "CABLE Input" is what the driver creates.
    $endpoints = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render' -ErrorAction SilentlyContinue
    foreach ($endpoint in $endpoints) {
        $state = (Get-ItemProperty $endpoint.PSPath -ErrorAction SilentlyContinue).DeviceState
        $properties = Get-ItemProperty (Join-Path $endpoint.PSPath 'Properties') -ErrorAction SilentlyContinue
        $name = $properties.'{a45c254e-df1c-4efd-8020-67d146a850e0},2'
        if ($state -eq 1 -and $name -like 'CABLE Input*') { return $true }
    }
    return $false
}

function Install-WithWinget([string]$label, [string]$id, [scriptblock]$find) {
    $path = & $find
    if ($path) { $present.Add("$label ($path)"); return }
    if ($CheckOnly) { $missing.Add($label); return }
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        $manual.Add("Install $label by hand: winget is not available on this PC.")
        return
    }
    Write-Host "Installing $label ($id)..."
    & winget install --id $id -e --accept-package-agreements --accept-source-agreements
    Update-SessionPath
    $path = & $find
    if ($path) { $installed.Add($label) } else { $manual.Add("$label did not install correctly, try: winget install --id $id -e") }
}

function Install-AudioCable {
    if (Test-AudioCable) { $present.Add('Virtual audio cable'); return }
    if ($CheckOnly) { $missing.Add('Virtual audio cable'); return }

    Write-Host 'Downloading the virtual audio cable from vb-audio.com...'
    $page = (Invoke-WebRequest 'https://vb-audio.com/Cable/' -UseBasicParsing).Content
    $url = [regex]::Matches($page, 'https://download\.vb-audio\.com/Download_CABLE/VBCABLE_Driver_Pack(\d+)\.zip') |
        Sort-Object { [int]$_.Groups[1].Value } -Descending | Select-Object -First 1 -ExpandProperty Value
    if (-not $url) { $manual.Add('Install the virtual audio cable by hand from https://vb-audio.com/Cable/'); return }

    $folder = Join-Path ([IO.Path]::GetTempPath()) ("earshot-cable-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $folder | Out-Null
    $zip = Join-Path $folder 'cable.zip'
    Invoke-WebRequest $url -OutFile $zip -UseBasicParsing
    Expand-Archive $zip -DestinationPath $folder
    $setup = Join-Path $folder 'VBCABLE_Setup_x64.exe'

    $signature = Get-AuthenticodeSignature $setup
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'SERIALNUMBER=423 734 177') {
        $manual.Add("The downloaded audio cable installer is not signed by its author, it was NOT run ($setup).")
        return
    }

    Write-Host 'Accept the Windows prompt and press "Install Driver" in the window that opens.' -ForegroundColor Yellow
    Start-Process $setup -Verb RunAs -Wait
    if (Test-AudioCable) { $installed.Add('Virtual audio cable') }
    $manual.Add('Restart the PC if the audio cable installer asked for it, then run this script again.')
}

function Connect-Tailscale {
    $exe = Find-Tool 'tailscale' @("$env:ProgramFiles\Tailscale\tailscale.exe")
    if (-not $exe) { return }
    $status = $null
    try { $status = (& $exe status --json | Out-String | ConvertFrom-Json) } catch { $status = $null }
    if ($status -and $status.BackendState -eq 'Running') {
        $present.Add("Tailscale session ($($status.Self.DNSName.TrimEnd('.')))")
        return
    }
    if ($CheckOnly) { $missing.Add('Tailscale session'); return }
    Write-Host 'Sign in to Tailscale in the browser window that opens...' -ForegroundColor Yellow
    & $exe up
    if ($LASTEXITCODE -eq 0) { $installed.Add('Tailscale session') } else { $manual.Add('Sign in to Tailscale: tailscale up') }
}

Install-WithWinget '.NET SDK 10' 'Microsoft.DotNet.SDK.10' { Find-DotnetSdk10 }
Install-WithWinget 'Node.js LTS' 'OpenJS.NodeJS.LTS' { Find-Tool 'node' @("$env:ProgramFiles\nodejs\node.exe") }
Install-WithWinget 'Git' 'Git.Git' { Find-Tool 'git' @("$env:ProgramFiles\Git\cmd\git.exe") }
Install-WithWinget 'FFmpeg' 'Gyan.FFmpeg' { Find-Tool 'ffmpeg' @("$env:LOCALAPPDATA\Microsoft\WinGet\Links\ffmpeg.exe") }
Install-WithWinget 'Tailscale' 'Tailscale.Tailscale' { Find-Tool 'tailscale' @("$env:ProgramFiles\Tailscale\tailscale.exe") }
Install-AudioCable
Connect-Tailscale

Write-Host ''
Write-Host 'Versions' -ForegroundColor Cyan
$dotnet = Find-DotnetSdk10
if ($dotnet) { Write-Host ("  {0,-10} {1}" -f 'dotnet', (& $dotnet --list-sdks | Where-Object { $_ -match '^10\.' } | Select-Object -Last 1)) }
foreach ($tool in @(
        @{ Name = 'node'; Paths = @("$env:ProgramFiles\nodejs\node.exe"); Arguments = @('-v') },
        @{ Name = 'git'; Paths = @("$env:ProgramFiles\Git\cmd\git.exe"); Arguments = @('--version') },
        @{ Name = 'ffmpeg'; Paths = @("$env:LOCALAPPDATA\Microsoft\WinGet\Links\ffmpeg.exe"); Arguments = @('-version') },
        @{ Name = 'tailscale'; Paths = @("$env:ProgramFiles\Tailscale\tailscale.exe"); Arguments = @('version') })) {
    $exe = Find-Tool $tool.Name $tool.Paths
    if ($exe) {
        $arguments = $tool.Arguments
        $output = @(& $exe @arguments)
        Write-Host ("  {0,-10} {1}" -f $tool.Name, $output[0])
    }
}

if (-not $CheckOnly) { $manual.Add('On your phone: install Tailscale and sign in with the same account.') }

Write-Host ''
Write-Host 'Summary' -ForegroundColor Cyan
if ($installed.Count) { Write-Host '  Installed now:'; $installed | ForEach-Object { Write-Host "    + $_" -ForegroundColor Green } }
if ($present.Count) { Write-Host '  Already there:'; $present | ForEach-Object { Write-Host "    = $_" } }
if ($missing.Count) { Write-Host '  Missing:'; $missing | ForEach-Object { Write-Host "    - $_" -ForegroundColor Yellow } }
if ($manual.Count) { Write-Host '  To do by hand:'; $manual | ForEach-Object { Write-Host "    ! $_" -ForegroundColor Yellow } }
