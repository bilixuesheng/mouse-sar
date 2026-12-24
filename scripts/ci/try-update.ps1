# Updates a 便携版 of an older version from inside, with one press of its button, to what has just been released on GitHub.
# For CI, after a release: it stops the Mouse SAR of this computer.
# -Mirrors: as where GitHub cannot be reached at all.
param([Parameter(Mandatory)][string]$Program, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Shots, [switch]$Mirrors)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Only for CI: this stops the Mouse SAR on this computer.' }
. "$PSScriptRoot/windows.ps1"
$Program = (Resolve-Path $Program).Path
$Shots = (Resolve-Path $Shots).Path
$name = if ($Mirrors) { 'update-mirrors' } else { 'update' }
if ($Mirrors) {
    Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`r`n127.0.0.1 github.com`r`n127.0.0.1 api.github.com"
    Clear-DnsClientCache
    $reached = try { [bool](Invoke-WebRequest 'https://github.com' -UseBasicParsing -TimeoutSec 10) } catch { $false }
    if ($reached) { throw 'GitHub can still be reached.' }
}

Start-Process (Join-Path $Program 'MouseSar.exe')
$bar = Wait-Until 'the window opens' { Find-InApp $Program 'UpdateItem' }
$bar.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
$old = Get-App $Program

# It looks by itself when it opens. Mirrors may still have the release before this one for a while.
$button = Wait-Until "it offers $Version" {
    $button = Find-InApp $Program 'UpdateButton'
    if (-not $button -or -not $button.Current.IsEnabled) { return }
    if ($button.Current.Name -eq "更新到 $Version") { return $button }
    Write-Host (Find-InApp $Program 'UpdateText').Current.Name
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 15
} 480
$window = Get-TopWindow $automation::ProcessIdProperty $old.Id
Save-Window $window (Join-Path $Shots "$name-1-offered.png")
$took = [Diagnostics.Stopwatch]::StartNew()
$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
$said = ''
Wait-Until 'the new version opens and says so' {
    if (Get-TopWindow $automation::ClassNameProperty 'TWizardForm') { throw 'The installer showed itself.' }
    $text = Find-InApp $Program 'UpdateText'
    if (-not $text) { return }
    $now = try { $text.Current.Name } catch { '' } # it may be gone by now
    if ($now -ne $said) { Write-Host "$([int]$took.Elapsed.TotalSeconds) s: $now"; $script:said = $now }
    $now -eq "已更新到 $Version。"
} 300 | Out-Null
$new = Get-App $Program
if ($new.Id -eq $old.Id) { throw 'It is still the old one.' }
Save-Window (Get-TopWindow $automation::ProcessIdProperty $new.Id) (Join-Path $Shots "$name-2-updated.png")
$is = (Get-Item (Join-Path $Program 'MouseSar.exe')).VersionInfo.ProductVersion
if (-not $is.StartsWith($Version)) { throw "MouseSar.exe is $is" }
Stop-Process -Id $new.Id -Force
Write-Host "One press took it to $is in $([int]$took.Elapsed.TotalSeconds) s."
