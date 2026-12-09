# Builds ShutdownTimer.exe and its installer with the C# compiler that ships with Windows (.NET Framework 4.x).
#   .\build.ps1                              app + installer
#   .\build.ps1 -Stage app                   only bin\ShutdownTimer.exe
#   .\build.ps1 -Stage setup [-AppExe path]  only the installer, around an already built (e.g. signed) ShutdownTimer.exe
param(
  [ValidateSet('all', 'app', 'setup')] [string]$Stage = 'all',
  [string]$AppExe
)
$ErrorActionPreference = 'Stop'

# Optional local code signing. Set $env:CODESIGN_THUMBPRINT to the SHA-1 thumbprint of a code-signing certificate in the
# Windows certificate store (a cloud/USB token certificate shows up there too); without it the build stays unsigned.
# Release builds are signed by SignPath in GitHub Actions instead (.github/workflows/release.yml).
function Sign-File($path) {
  if (-not $env:CODESIGN_THUMBPRINT) { return }
  $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName | Select-Object -Last 1
  if (-not $signtool) { throw 'signtool.exe not found (Windows SDK)' }
  $ts = if ($env:CODESIGN_TIMESTAMP) { $env:CODESIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
  & $signtool.FullName sign /sha1 $env:CODESIGN_THUMBPRINT /fd sha256 /tr $ts /td sha256 /d (Split-Path $path -Leaf) $path
  if ($LASTEXITCODE) { throw "Signing failed: $path" }
}

$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$bin  = Join-Path $root 'bin'
$obj  = Join-Path $root 'obj'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $bin, $obj, $dist | Out-Null

$refs = @(
  "$wpf\PresentationFramework.dll",
  "$wpf\PresentationCore.dll",
  "$wpf\WindowsBase.dll",
  "$fw\System.Xaml.dll",
  "System.Drawing.dll",
  "System.Windows.Forms.dll"
) | ForEach-Object { "/r:$_" }

# 1) app icon
& $csc /nologo /target:exe "/out:$obj\MakeIcon.exe" /r:System.Drawing.dll "$root\tools\MakeIcon.cs" "$root\src\IconPainter.cs"
if ($LASTEXITCODE) { throw 'MakeIcon build failed' }
& "$obj\MakeIcon.exe" "$obj\app.ico"

# 2) app
if ($Stage -ne 'setup') {
  $sources = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }
  & $csc /nologo /target:winexe /optimize+ /codepage:65001 /platform:anycpu `
    "/out:$bin\ShutdownTimer.exe" "/win32icon:$obj\app.ico" "/win32manifest:$root\app.manifest" `
    "/resource:$root\src\Theme.xaml,ShutdownTimer.Theme.xaml" $refs $sources
  if ($LASTEXITCODE) { throw 'Build failed' }
  Sign-File "$bin\ShutdownTimer.exe"
  Write-Host "OK -> $bin\ShutdownTimer.exe"
}

# 3) installer: one exe with the app inside; installs per user, also serves as the uninstaller
if ($Stage -ne 'app') {
  if (-not $AppExe) { $AppExe = "$bin\ShutdownTimer.exe" }
  if (-not (Test-Path $AppExe)) { throw "App not found: $AppExe (build it first: .\build.ps1 -Stage app)" }
  & $csc /nologo /target:winexe /optimize+ /codepage:65001 /platform:anycpu `
    "/out:$dist\ShutdownTimerSetup.exe" "/win32icon:$obj\app.ico" "/win32manifest:$root\app.manifest" `
    "/resource:$AppExe,ShutdownTimer.Payload.exe" $refs `
    "$root\installer\Setup.cs" "$root\src\IconPainter.cs" "$root\src\AssemblyInfo.cs"
  if ($LASTEXITCODE) { throw 'Setup build failed' }
  Sign-File "$dist\ShutdownTimerSetup.exe"
  Write-Host "OK -> $dist\ShutdownTimerSetup.exe"
}
