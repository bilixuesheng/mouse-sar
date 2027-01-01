# Installs 电脑端 with the finished installer the way a user does, page by page, updates it with the installer and the way the
# app does from inside, and uninstalls it. Leaves screenshots.
# For CI: it installs, stops and removes the Mouse SAR of this computer.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Portable, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Only for CI: this takes the Mouse SAR on this computer away.' }
. "$PSScriptRoot/windows.ps1"

$Setup = (Resolve-Path $Setup).Path
$Shots = (Resolve-Path $Shots).Path
$log = Join-Path $Shots 'setup-log.txt'
trap { if (Test-Path $log) { Get-Content $log -Tail 40 }; break }
$letters = @([System.IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } | ForEach-Object { $_.Name[0] })
Write-Host "Drives: $letters"
if ($letters -notcontains 'D') { throw 'This computer has no D: to install on.' }
$usual = Join-Path $env:ProgramFiles 'Mouse SAR'
$folder = 'D' + $usual.Substring(1)
$around = Split-Path $folder
if (-not (Test-Path $around)) { New-Item -ItemType Directory $around | Out-Null }
# As on a drive that Windows has formatted, where anyone may change what others made. That of CI is stricter.
icacls $around /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
function Get-Rights { (Get-Acl $around).Access | Format-Table IdentityReference, AccessControlType, FileSystemRights, IsInherited, InheritanceFlags -AutoSize | Out-String -Width 200 }
$rights = Get-Rights

function Get-Wizard { Get-TopWindow $automation::ClassNameProperty 'TWizardForm' }

# What the open page of the installer shows, of one kind of control.
function Get-Shown([string]$class) {
    $wizard = Get-Wizard
    if ($wizard) { @($wizard.FindAll('Descendants', (Is $automation::ClassNameProperty $class)) | Where-Object { -not $_.Current.IsOffscreen }) }
}

function Press([string]$name) {
    $button = Wait-Until "the button $name can be pressed" {
        Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith($name) -and $_.Current.IsEnabled } | Select-Object -First 1
    }
    [Native.Window]::PostMessageW($button.Current.NativeWindowHandle, 0xF5, 0, 0) | Out-Null # BM_CLICK
}

function Get-Folder {
    $text = New-Object System.Text.StringBuilder 260
    [Native.Window]::SendMessageW((Get-Shown 'TNewPathEdit' | Select-Object -First 1).Current.NativeWindowHandle, 0xD, 260, $text) | Out-Null # WM_GETTEXT
    $text.ToString()
}

function Test-Rule { [bool](Get-NetFirewallRule -DisplayName 'Mouse SAR' -ErrorAction SilentlyContinue) }

# As the app does it (MainWindow.Update.cs) once the files of the new version are in .update\new, and as if it ended at once.
function Update-Inside([string]$where, [string]$says) {
    $old = Get-App $where
    $stage = Join-Path $where '.update'
    Copy-Item (Join-Path $where 'MouseSar.Updater.exe') $stage
    $took = [Diagnostics.Stopwatch]::StartNew()
    Start-Process (Join-Path $stage 'MouseSar.Updater.exe') -ArgumentList $old.Id
    Stop-Process -Id $old.Id -Force
    Wait-Until "it opens again and says $says" {
        $text = Find-InApp $where 'UpdateText'
        $text -and $text.Current.Name.StartsWith($says)
    } | Out-Null
    Write-Host "$where says $says after $([math]::Round($took.Elapsed.TotalSeconds, 1)) s."
    Wait-Until 'nothing of the update is left' { -not (Test-Path $stage) } | Out-Null
}

# 1. Page by page.
Start-Process $Setup -ArgumentList "/LOG=`"$log`""
Wait-Until 'the first page opens' { Get-Shown 'TNewPathEdit' } | Out-Null
if ((Get-Folder) -ne $folder) { throw "It offers $(Get-Folder), not $folder" }
Save-Window (Get-Wizard) (Join-Path $Shots 'setup-1-folder.png')
Press "$($env:SystemDrive[0]) 盘"
Wait-Until 'the button of the system drive fills in its folder' { (Get-Folder) -eq $usual } | Out-Null
Press 'D 盘'
Wait-Until 'the button of D: fills in its folder' { (Get-Folder) -eq $folder } | Out-Null
Press '下一步'
Wait-Until 'the tasks are shown' { Get-Shown 'TNewCheckListBox' } | Out-Null
Save-Window (Get-Wizard) (Join-Path $Shots 'setup-2-tasks.png')
Press '下一步'
Wait-Until 'the summary is shown' { Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith('安装') } } | Out-Null
Save-Window (Get-Wizard) (Join-Path $Shots 'setup-3-ready.png')
Press '安装'
Wait-Until 'it is installed' { Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith('完成') } } 180 | Out-Null
Save-Window (Get-Wizard) (Join-Path $Shots 'setup-4-finished.png')
Press '完成'
$first = Wait-Until 'the last page starts the app' { Get-App $folder }
Start-Sleep -Seconds 5
if ($first.HasExited) { throw 'The app that the installer started ended again.' }
Write-Host "Installed in $folder; the installer started it."

# 2. Only administrators may change what then runs with their rights.
$rules = @((Get-Acl $folder).Access) + @((Get-Acl (Join-Path $folder 'MouseSar.exe')).Access)
$rules | Format-Table IdentityReference, FileSystemRights, IsInherited -AutoSize | Out-String | Write-Host
$write = [System.Security.AccessControl.FileSystemRights]'WriteData, AppendData, Delete, ChangePermissions, TakeOwnership'
$others = $rules | Where-Object {
    $_.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value -notin 'S-1-5-18', 'S-1-5-32-544' -and ($_.FileSystemRights -band $write)
}
if ($others) { throw "Others may change the program: $($others.IdentityReference -join ', ')" }

# Nor put a folder of their own in the place of the one around it. Another folder, which all may change, shows that the
# account can rename one at all.
$name = 'mouse-sar-other'
$password = "Aa1!$([guid]::NewGuid().ToString('N').Substring(0, 12))"
$account = New-Object pscredential $name, (ConvertTo-SecureString $password -AsPlainText -Force)
New-LocalUser $name -Password $account.Password | Out-Null
Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $name
$open = 'D:\open to all'
New-Item -ItemType Directory $open | Out-Null
try {
    icacls $open /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
    icacls $around | Out-String | Write-Host
    foreach ($path in $open, $around) {
        Start-Process cmd.exe -ArgumentList "/c ren `"$path`" taken" -Credential $account -WorkingDirectory $env:SystemRoot -Wait -WindowStyle Hidden
        Write-Host "Another account renames ${path}: $(-not (Test-Path $path))"
        if (Test-Path 'D:\taken') {
            if ($path -eq $around) { throw "Anyone may rename $path and put another program in the place of this one." }
            Remove-Item 'D:\taken' -Recurse
        }
    }
}
finally {
    Remove-Item $open -Recurse -ErrorAction SilentlyContinue
    Remove-LocalUser $name
}

# 3. The installer over the one that runs, into the same folder.
$took = Measure-Command { $update = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru -Wait }
if ($update.ExitCode) { throw "The update ended with $($update.ExitCode)" }
if (-not $first.HasExited) { throw 'The update left the old one running.' }
if (Test-Path $usual) { throw "The update went to $usual" }
Write-Host "Updated with the installer while it ran, in $([int]$took.TotalSeconds) s."

# 4. Updates from inside. Installed: one file is an old one, and the list of installed programs has an old version.
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{3C039281-6206-45CF-B8AC-17F0BCD39C44}_is1'
$right = (Get-ItemProperty $entry).DisplayVersion
Set-ItemProperty $entry DisplayVersion '0.0.1'
$fresh = Join-Path $folder '.update\new'
New-Item -ItemType Directory $fresh | Out-Null
$changed = Join-Path $folder 'MouseSar.Core.pdb'
Copy-Item $changed $fresh
$new = (Get-FileHash $changed).Hash
Set-Content $changed 'an old one'
Start-Process (Join-Path $folder 'MouseSar.exe')
Wait-Until 'it runs' { Find-InApp $folder 'UpdateItem' } | Out-Null
Update-Inside $folder '已更新到'
Save-Window (Get-TopWindow $automation::ProcessIdProperty (Get-App $folder).Id) (Join-Path $Shots 'setup-5-updated.png')
if ((Get-FileHash $changed).Hash -ne $new) { throw 'The update left an old file.' }
$is = Get-ItemProperty $entry
if ($is.DisplayVersion -ne $right -or $is.DisplayName -ne "Mouse SAR $right") { throw "Windows shows $($is.DisplayName), $($is.DisplayVersion)" }
Stop-Process -Name MouseSar -Force

# A 便携版: a file that is in use stops the update, and all stays as it was. (After this one the installed one is as before.)
$carried = 'D:\便携版 Mouse SAR'
Copy-Item $Portable $carried -Recurse
$mine = Join-Path $carried 'used.txt'
Set-Content $mine 'the old one'
$fresh = Join-Path $carried '.update\new'
New-Item -ItemType Directory $fresh | Out-Null
Set-Content (Join-Path $fresh 'added.txt') 'new'
Set-Content (Join-Path $fresh 'used.txt') 'new'
Start-Process (Join-Path $carried 'MouseSar.exe')
Wait-Until 'the 便携版 runs' { Find-InApp $carried 'UpdateItem' } | Out-Null
$used = [System.IO.File]::Open($mine, 'Open', 'Read', 'Read')
try { Update-Inside $carried '更新失败' } finally { $used.Close() }
Save-Window (Get-TopWindow $automation::ProcessIdProperty (Get-App $carried).Id) (Join-Path $Shots 'setup-6-update-failed.png')
if ((Get-Content $mine) -ne 'the old one' -or (Test-Path (Join-Path $carried 'added.txt'))) { throw 'The update that failed left something behind.' }
if ((Get-ItemProperty $entry).InstallLocation.TrimEnd('\') -ne $folder) { throw 'Windows now has the 便携版 installed.' }
Stop-Process -Name MouseSar -Force

# 5. Away again, also while it runs and the mouse wears its look: Windows would keep that without it.
$settings = Join-Path $env:LOCALAPPDATA 'MouseSar\settings.json'
Set-Content $settings '{ "DressMouse": true }'
Start-Process (Join-Path $folder 'MouseSar.exe')
Wait-Until 'its firewall rule is there' { (Get-App $folder) -and (Test-Rule) } | Out-Null
Wait-Until 'the mouse looks like a 独立光标' { Test-Dressed } | Out-Null
Start-Process (Join-Path $folder 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
Wait-Until 'all of it is gone' { -not (Test-Path $folder) } | Out-Null
Wait-Until 'its firewall rule is gone' { -not (Test-Rule) } | Out-Null
if ((Get-Rights) -ne $rights) { throw "Before, $around had these rights: $rights Now: $(Get-Rights)" }
if (Test-Dressed) { throw 'The mouse was left in the look of a 独立光标.' }
Remove-Item $settings
Write-Host 'Uninstalled while it ran; nothing is left.'
