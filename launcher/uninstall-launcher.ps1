$ErrorActionPreference = "Stop"
$LauncherDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $LauncherDir
$BackupDir = Join-Path $RepoRoot "backup"

$DesktopLnk = Join-Path $env:USERPROFILE "Desktop\Antigravity.lnk"
$StartMenuLnk = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Antigravity.lnk"

$BackupDesktop = Join-Path $BackupDir "Desktop-Antigravity.lnk"
$BackupStartMenu = Join-Path $BackupDir "StartMenu-Antigravity.lnk"

$Restored = 0
if (Test-Path $BackupDesktop) {
  Copy-Item -Path $BackupDesktop -Destination $DesktopLnk -Force
  Write-Host "Restored: $DesktopLnk"
  $Restored++
}
if (Test-Path $BackupStartMenu) {
  Copy-Item -Path $BackupStartMenu -Destination $StartMenuLnk -Force
  Write-Host "Restored: $StartMenuLnk"
  $Restored++
}

if ($Restored -eq 0) {
  Write-Host "No backed-up shortcuts found in $BackupDir."
} else {
  Write-Host "Restored $Restored shortcut(s) to original Antigravity launcher."
}
