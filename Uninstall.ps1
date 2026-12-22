<#
    QuickPane uninstaller. Removes the executable, the context menu verb, and the startup entry.
    It deliberately leaves %APPDATA%\QuickPane in place so your groups and settings survive a
    reinstall. Delete that folder by hand if you want a clean wipe.

        powershell -ExecutionPolicy Bypass -File .\Uninstall.ps1
#>

$ErrorActionPreference = 'SilentlyContinue'

$InstallDir = Join-Path $env:LOCALAPPDATA 'QuickPane'

Write-Host 'Uninstalling QuickPane...' -ForegroundColor Cyan

# 1. Ask the running copy to close, and wait until it and its watchdog are gone. Closing restores every Explorer
#    window to its normal layout.
$exe = Join-Path $InstallDir 'QuickPane.exe'
if (Test-Path $exe) { Start-Process -FilePath $exe -ArgumentList '--exit' -Wait }

# 2. Remove the context menu verb (both folder and folder-background variants).
Remove-Item -Path 'HKCU:\Software\Classes\Directory\shell\QuickPanePin' -Recurse -Force
Remove-Item -Path 'HKCU:\Software\Classes\Directory\Background\shell\QuickPanePin' -Recurse -Force

# 3. Remove the startup entry.
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'QuickPane' -Force

# 4. Show Explorer's navigation pane again when Install.ps1 hid it. The 5th byte of the value says whether it is shown.
$NavMarker = Join-Path $InstallDir 'navpane-hidden.txt'
$Sizer = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer'
if (Test-Path $NavMarker) {
    $data = (Get-ItemProperty -Path $Sizer -Name 'PageSpaceControlSizer').PageSpaceControlSizer
    if ($null -ne $data -and $data.Length -ge 8) {
        $data[4] = 1
        Set-ItemProperty -Path $Sizer -Name 'PageSpaceControlSizer' -Value ([byte[]]$data) -Type Binary
    }
}

# 5. Remove the installed files.
Remove-Item -Path $InstallDir -Recurse -Force

Write-Host ''
Write-Host 'QuickPane removed. Your groups and settings in %APPDATA%\QuickPane were kept.' -ForegroundColor Green
Write-Host 'If Explorer still looks shifted, open a new Explorer window or sign out and back in.'
