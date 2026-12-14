param(
  [string]$TargetExe = "",
  [ValidateSet("obsidian", "porcelain", "monolineDark", "monolineLight")]
  [string]$Theme = "obsidian",
  [switch]$Fullscreen,
  [switch]$Sound
)

$ErrorActionPreference = "Stop"
$LauncherDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $LauncherDir
$DistExe = Join-Path $LauncherDir "dist\AntigravitySplash.exe"
$BackupDir = Join-Path $RepoRoot "backup"

# 1. Build launcher if not yet compiled
if (-not (Test-Path $DistExe)) {
  & (Join-Path $LauncherDir "build-launcher.ps1")
}

$Shell = New-Object -ComObject WScript.Shell
$DesktopLnk = Join-Path $env:USERPROFILE "Desktop\Antigravity.lnk"
$StartMenuLnk = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Antigravity.lnk"

# 2. Auto-detect real Antigravity.exe from existing shortcuts or standard paths
if ([string]::IsNullOrWhiteSpace($TargetExe)) {
  foreach ($candLnk in @($DesktopLnk, $StartMenuLnk)) {
    if (Test-Path $candLnk) {
      $sc = $Shell.CreateShortcut($candLnk)
      if ($sc.TargetPath -and ($sc.TargetPath -notlike "*AntigravitySplash.exe") -and (Test-Path $sc.TargetPath)) {
        $TargetExe = $sc.TargetPath
        break
      }
    }
  }
}

if ([string]::IsNullOrWhiteSpace($TargetExe)) {
  $backupDesktop = Join-Path $BackupDir "Desktop-Antigravity.lnk"
  if (Test-Path $backupDesktop) {
    $sc = $Shell.CreateShortcut($backupDesktop)
    if ($sc.TargetPath -and (Test-Path $sc.TargetPath)) {
      $TargetExe = $sc.TargetPath
    }
  }
}

if ([string]::IsNullOrWhiteSpace($TargetExe)) {
  foreach ($p in @(
    (Join-Path $env:LOCALAPPDATA "Programs\Antigravity\Antigravity.exe"),
    (Join-Path $env:ProgramFiles "Antigravity\Antigravity.exe")
  )) {
    if (Test-Path $p) { $TargetExe = $p; break }
  }
}

if ([string]::IsNullOrWhiteSpace($TargetExe) -or -not (Test-Path $TargetExe)) {
  throw "Could not locate Antigravity.exe. Pass -TargetExe 'C:\path\to\Antigravity.exe'."
}

# 3. Write machine-local config (gitignored)
$LocalConfigPath = Join-Path $LauncherDir "config.local.json"
$ConfigObj = [ordered]@{
  targetExe        = $TargetExe
  htmlPath         = "..\..\index.html"
  theme            = $Theme
  sound            = [bool]$Sound
  fullscreen       = [bool]$Fullscreen
  width            = 840
  height           = 500
  launchDelayMs    = 280
  holdAfterReadyMs = 580
  maxWaitMs        = 8500
}
$ConfigObj | ConvertTo-Json -Depth 4 | Set-Content -Path $LocalConfigPath -Encoding UTF8

# 4. Back up original shortcuts (only once, preserving original unpatched .lnk)
New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null

function Update-Shortcut([string]$LnkPath, [string]$BackupName) {
  if (-not (Test-Path $LnkPath)) { return }
  $BackupPath = Join-Path $BackupDir $BackupName
  $Current = $Shell.CreateShortcut($LnkPath)
  if (-not (Test-Path $BackupPath) -and ($Current.TargetPath -notlike "*AntigravitySplash.exe")) {
    Copy-Item -Path $LnkPath -Destination $BackupPath -Force
  }
  $Current.TargetPath = $DistExe
  $Current.Arguments = ""
  $Current.WorkingDirectory = (Split-Path -Parent $DistExe)
  $Current.IconLocation = "$TargetExe,0"
  $Current.Description = "Antigravity (with Minimalist Boot Animation)"
  $Current.Save()
  Write-Host "Updated shortcut: $LnkPath -> $DistExe"
}

Update-Shortcut $DesktopLnk "Desktop-Antigravity.lnk"
Update-Shortcut $StartMenuLnk "StartMenu-Antigravity.lnk"

Write-Host "Installed successfully. Target: $TargetExe | Theme: $Theme | Fullscreen: $([bool]$Fullscreen)"
