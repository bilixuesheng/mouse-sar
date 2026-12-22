# Builds the Windows release assets into $OutDir:
#   MouseSar-<version>-win-x64-portable.zip  (unzip and run MouseSar.exe)
#   MouseSar-<version>-win-x64-setup.exe     (Inno Setup installer; needs ISCC.exe)
# Without -Version, the one in the VERSION file.
# Used by .github/workflows/release.yml; runs the same locally (Windows PowerShell 5.1 or pwsh).
param(
    [string]$Version = (Get-Content "$PSScriptRoot\..\..\VERSION" -Raw).Trim(),
    [string]$OutDir = "dist",
    [switch]$SkipInstaller
)
$ErrorActionPreference = "Stop"

$root = Resolve-Path "$PSScriptRoot\..\.."
$work = Join-Path $root "artifacts\windows"
$app = Join-Path $work "MouseSar"
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
if (Test-Path $work) { Remove-Item -Recurse -Force $work }

dotnet publish "$root\windows\src\MouseSar.App\MouseSar.App.csproj" `
    -c Release -r win-x64 --self-contained -p:Platform=x64 `
    -p:Version=$Version -o $app
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$zip = Join-Path $OutDir "MouseSar-$Version-win-x64-portable.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path $app -DestinationPath $zip
Write-Host "Portable: $zip"

if ($SkipInstaller) { return }

$iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) { throw "ISCC.exe (Inno Setup 6) not found; install it or pass -SkipInstaller" }

& $iscc "/DAppVersion=$Version" "/DSourceDir=$app" "/DOutputDir=$OutDir" "$root\windows\installer\MouseSar.iss"
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
Write-Host "Installer: $(Join-Path $OutDir "MouseSar-$Version-win-x64-setup.exe")"
