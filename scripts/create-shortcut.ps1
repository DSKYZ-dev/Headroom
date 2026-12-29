# Creates or updates the Headroom shortcut on the current user's Desktop.
# Run build.cmd first so dist\Headroom.exe exists.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\Headroom.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Headroom has not been built yet. Run build.cmd first: $exe was not found."
}
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcutPath = Join-Path $desktop 'Headroom.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = Split-Path -Parent $exe
$shortcut.IconLocation = "$exe,0"
$shortcut.Description = 'Headroom by DAFE Productions'
$shortcut.Save()
Write-Host "Shortcut ready: $shortcutPath"
Write-Host "Target: $exe"
