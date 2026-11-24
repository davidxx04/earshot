# Installs Earshot for the current Windows user, without administrator rights:
#
#   irm https://raw.githubusercontent.com/davidxx04/earshot/main/install.ps1 | iex
#
# Downloads the latest Earshot.exe from GitHub Releases to %LOCALAPPDATA%\Earshot, checks its published SHA-256, creates a shortcut
# in the Start menu and opens it. The assistant of the program does the rest.

& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue' # much faster downloads on Windows PowerShell
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $release = 'https://github.com/davidxx04/earshot/releases/latest/download'
    $folder = Join-Path $env:LOCALAPPDATA 'Earshot'
    $exe = Join-Path $folder 'Earshot.exe'
    $download = Join-Path $folder 'Earshot.download'

    if (-not [Environment]::Is64BitOperatingSystem) { throw 'Earshot needs 64-bit Windows.' }
    if ([Environment]::OSVersion.Version.Build -lt 19041) { throw 'Earshot needs Windows 10 2004 or newer.' }

    New-Item -ItemType Directory -Force $folder | Out-Null
    Write-Host 'Downloading Earshot...'
    Invoke-WebRequest "$release/Earshot.exe" -OutFile $download -UseBasicParsing
    $answer = Invoke-WebRequest "$release/Earshot.exe.sha256" -UseBasicParsing
    $text = if ($answer.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($answer.Content) } else { $answer.Content }
    $expected = ($text.Trim() -split '\s+')[0]
    $actual = (Get-FileHash $download -Algorithm SHA256).Hash
    if ($expected -notmatch '^[0-9a-fA-F]{64}$' -or $actual -ne $expected) {
        Remove-Item $download -Force
        throw 'The downloaded file does not match its published SHA-256, so it was deleted.'
    }

    # An older version may be running.
    Get-Process Earshot -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    Move-Item $download $exe -Force

    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Earshot.lnk'))
    $shortcut.TargetPath = $exe
    $shortcut.WorkingDirectory = $folder
    $shortcut.Description = 'Hear your PC from your phone'
    $shortcut.Save()

    Write-Host "Installed in $folder. Opening it..."
    Start-Process $exe
}
