# Builds the Windows release assets into $OutDir:
#   MouseSar-<version>-win-x64-portable.zip  (unzip and run MouseSar.exe)
#   MouseSar-<version>-win-x64-update.zip    (what an update from inside the app takes first: the files of Mouse SAR's own,
#                                             and files.txt with the SHA-256 of every file of the version)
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
dotnet build "$root\windows\src\MouseSar.Updater\MouseSar.Updater.csproj" -c Release -p:Version=$Version -o "$work\updater"
if ($LASTEXITCODE -ne 0) { throw "dotnet build of the updater failed" }
Copy-Item "$work\updater\MouseSar.Updater.exe" $app

$zip = Join-Path $OutDir "MouseSar-$Version-win-x64-portable.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path $app -DestinationPath $zip
Write-Host "Portable: $zip"

$list = Join-Path $work "files.txt"
$lines = Get-ChildItem $app -Recurse -File | ForEach-Object {
    "$((Get-FileHash $_.FullName).Hash.ToLowerInvariant())  $($_.FullName.Substring($app.Length + 1).Replace('\', '/'))"
}
[System.IO.File]::WriteAllText($list, ($lines -join "`n") + "`n") # UTF-8, no byte order mark
$zip = Join-Path $OutDir "MouseSar-$Version-win-x64-update.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path "$app\MouseSar*", "$app\Assets", $list -DestinationPath $zip
Write-Host "Update: $zip"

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
