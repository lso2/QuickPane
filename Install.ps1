<#
    QuickPane installer (no administrator rights required).

    This architecture is a single user-mode executable plus two HKCU registry entries, so unlike
    the old COM build there is no regsvr32 and no elevation. The script copies QuickPane.exe into
    %LOCALAPPDATA%\QuickPane, registers the "Pin to Quick Pane" folder verb, adds a startup entry,
    and launches the app.

    Run it by right-clicking and choosing "Run with PowerShell", or from a console:
        powershell -ExecutionPolicy Bypass -File .\Install.ps1
#>

$ErrorActionPreference = 'Stop'

$InstallDir = Join-Path $env:LOCALAPPDATA 'QuickPane'
$AppData    = Join-Path $env:APPDATA   'QuickPane'
$ExeName    = 'QuickPane.exe'

function Find-SourceExe {
    $candidates = @(
        (Join-Path $PSScriptRoot $ExeName),
        (Join-Path $PSScriptRoot "QuickPane\bin\x64\Release\$ExeName"),
        (Join-Path $PSScriptRoot "QuickPane\bin\x64\Debug\$ExeName")
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    throw "Could not find $ExeName. Build the solution in Visual Studio first (Ctrl+Shift+B), or place $ExeName next to this script."
}

Write-Host 'Installing QuickPane...' -ForegroundColor Cyan

# 1. Ask a running copy to close, and wait until it and its watchdog are gone. A copy that is killed counts as
#    crashed, the watchdog starts it again, and the Explorer windows stay as the pane left them.
$src = Find-SourceExe
Start-Process -FilePath $src -ArgumentList '--exit' -Wait

# 2. Copy the executable and its .config, which turns on per-monitor scaling, into the per-user install folder.
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item -Force -Path $src -Destination (Join-Path $InstallDir $ExeName)
Copy-Item -Force -Path "$src.config" -Destination (Join-Path $InstallDir "$ExeName.config")
$exe = Join-Path $InstallDir $ExeName

# 3. Register the "Pin to Quick Pane" context menu verb under HKCU (no admin needed).
$verbCmd = "`"$exe`" --pin `"%1`""
$verbCmdBg = "`"$exe`" --pin `"%V`""

New-Item -Path 'HKCU:\Software\Classes\Directory\shell\QuickPanePin\command' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Classes\Directory\shell\QuickPanePin' -Name '(default)' -Value 'Pin to Quick Pane'
Set-ItemProperty -Path 'HKCU:\Software\Classes\Directory\shell\QuickPanePin' -Name 'Icon' -Value $exe
Set-ItemProperty -Path 'HKCU:\Software\Classes\Directory\shell\QuickPanePin\command' -Name '(default)' -Value $verbCmd

New-Item -Path 'HKCU:\Software\Classes\Directory\Background\shell\QuickPanePin\command' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Classes\Directory\Background\shell\QuickPanePin' -Name '(default)' -Value 'Pin to Quick Pane'
Set-ItemProperty -Path 'HKCU:\Software\Classes\Directory\Background\shell\QuickPanePin\command' -Name '(default)' -Value $verbCmdBg

# 4. Start with Windows.
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QuickPane' -Value "`"$exe`""

# 5. Make sure the data folder exists. The app writes a default settings.json on first run.
New-Item -ItemType Directory -Force -Path (Join-Path $AppData 'Groups') | Out-Null

# 6. Hide Explorer's own navigation pane. Explorer keeps its width in the first 4 bytes of this value and whether it
#    is shown in the next 4, and new Explorer windows read it. A pane that is hidden already stays as it is, and
#    Uninstall.ps1 shows it again only when this script hid it.
$Sizer = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer'
$NavMarker = Join-Path $InstallDir 'navpane-hidden.txt'
$data = (Get-ItemProperty -Path $Sizer -Name 'PageSpaceControlSizer' -ErrorAction SilentlyContinue).PageSpaceControlSizer
if ($null -eq $data -or $data.Length -lt 8) { $data = [byte[]](0xa0,0,0,0,1,0,0,0,0,0,0,0,0xec,0x03,0,0) }
if ($data[4] -ne 0) {
    $data[4] = 0
    New-Item -Path $Sizer -Force | Out-Null
    Set-ItemProperty -Path $Sizer -Name 'PageSpaceControlSizer' -Value ([byte[]]$data) -Type Binary
    Set-Content -Path $NavMarker -Value "Install.ps1 hid Explorer's navigation pane."
}

# 7. Launch.
Start-Process -FilePath $exe

Write-Host ''
Write-Host 'QuickPane installed and running.' -ForegroundColor Green
Write-Host 'A tray icon is now in the notification area. Open any File Explorer window and the sidebar appears on the left.'
Write-Host "Explorer's own navigation pane is hidden in new Explorer windows. Windows that were open keep it until they are closed."
