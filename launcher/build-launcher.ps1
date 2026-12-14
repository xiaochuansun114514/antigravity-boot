param(
  [string]$WebView2Version = "1.0.2903.40"
)

$ErrorActionPreference = "Stop"
$LauncherDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$LibDir = Join-Path $LauncherDir "lib"
$DistDir = Join-Path $LauncherDir "dist"

New-Item -ItemType Directory -Force -Path $LibDir, $DistDir | Out-Null

# Locate built-in .NET Framework 4.x x64 C# compiler (no Visual Studio or .NET SDK required)
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $Csc)) {
  throw "Built-in C# compiler not found at $Csc"
}

$CoreDll = Join-Path $DistDir "Microsoft.Web.WebView2.Core.dll"
$WinFormsDll = Join-Path $DistDir "Microsoft.Web.WebView2.WinForms.dll"
$LoaderDll = Join-Path $DistDir "WebView2Loader.dll"

if (-not ((Test-Path $CoreDll) -and (Test-Path $WinFormsDll) -and (Test-Path $LoaderDll))) {
  Write-Host "Fetching Microsoft.Web.WebView2 ($WebView2Version) from NuGet..."
  $PkgZip = Join-Path $LibDir "webview2-$WebView2Version.zip"
  $ExtractDir = Join-Path $LibDir "webview2-$WebView2Version"
  $Url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$WebView2Version/microsoft.web.webview2.$WebView2Version.nupkg"

  if (-not (Test-Path $PkgZip)) {
    Invoke-WebRequest -Uri $Url -OutFile $PkgZip -UseBasicParsing
  }
  if (Test-Path $ExtractDir) {
    Remove-Item -Recurse -Force $ExtractDir
  }
  Expand-Archive -Path $PkgZip -DestinationPath $ExtractDir -Force

  $Net45Dir = Get-ChildItem (Join-Path $ExtractDir "lib") -Directory | Where-Object { $_.Name -match "^net4" } | Select-Object -First 1
  if (-not $Net45Dir) {
    throw "No net4x WebView2 managed assemblies found in package"
  }

  Copy-Item (Join-Path $Net45Dir.FullName "Microsoft.Web.WebView2.Core.dll") $CoreDll -Force
  Copy-Item (Join-Path $Net45Dir.FullName "Microsoft.Web.WebView2.WinForms.dll") $WinFormsDll -Force

  $NativeLoader = Join-Path $ExtractDir "runtimes\win-x64\native\WebView2Loader.dll"
  if (-not (Test-Path $NativeLoader)) {
    throw "WebView2Loader.dll (win-x64) not found in package"
  }
  Copy-Item $NativeLoader $LoaderDll -Force
}

$SourceFile = Join-Path $LauncherDir "AntigravitySplash.cs"
$OutputExe = Join-Path $DistDir "AntigravitySplash.exe"

Write-Host "Compiling AntigravitySplash.exe..."
& $Csc `
  /nologo `
  /target:winexe `
  /platform:x64 `
  /optimize+ `
  /out:$OutputExe `
  /r:System.dll `
  /r:System.Drawing.dll `
  /r:System.Windows.Forms.dll `
  /r:System.Web.Extensions.dll `
  /r:$CoreDll `
  /r:$WinFormsDll `
  $SourceFile

if ($LASTEXITCODE -ne 0) {
  throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Built successfully: $OutputExe"
