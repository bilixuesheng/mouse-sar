# Installs 电脑端 with the finished installer the way a user does, page by page, then updates it while it runs, and uninstalls it.
# Leaves screenshots of the pages.
# For CI: it installs, stops and removes the Mouse SAR of this computer.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr size, System.Text.StringBuilder text);
'@
if (-not $env:CI) { throw 'Only for CI: this takes the Mouse SAR on this computer away.' }

$Setup = (Resolve-Path $Setup).Path
$Shots = (Resolve-Path $Shots).Path
$log = Join-Path $Shots 'setup-log.txt'
$letters = @([System.IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } | ForEach-Object { $_.Name[0] })
Write-Host "Drives: $letters"
if ($letters -notcontains 'D') { throw 'This computer has no D: to install on.' }
$folder = 'D:\Mouse SAR'
$usual = Join-Path $env:ProgramFiles 'Mouse SAR'
$automation = [System.Windows.Automation.AutomationElement]

function Wait-Until([string]$what, [scriptblock]$done, [int]$seconds = 30) {
    for ($until = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $until; Start-Sleep -Milliseconds 200) {
        $found = & $done
        if ($found) { return $found }
    }
    if (Test-Path $log) { Get-Content $log -Tail 40 }
    throw "Never happened: $what"
}

function Is($property, $value) { New-Object System.Windows.Automation.PropertyCondition $property, $value }

function Get-Wizard { $automation::RootElement.FindFirst('Children', (Is $automation::ClassNameProperty 'TWizardForm')) }

# What the open page shows, of one kind of control.
function Get-Shown([string]$class) {
    $wizard = Get-Wizard
    if ($wizard) { @($wizard.FindAll('Descendants', (Is $automation::ClassNameProperty $class)) | Where-Object { -not $_.Current.IsOffscreen }) }
}

function Press([string]$name) {
    $button = Wait-Until "the button $name can be pressed" {
        Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith($name) -and $_.Current.IsEnabled } | Select-Object -First 1
    } 180
    [Native.Window]::PostMessageW($button.Current.NativeWindowHandle, 0xF5, 0, 0) | Out-Null # BM_CLICK
}

function Get-Folder {
    $text = New-Object System.Text.StringBuilder 260
    [Native.Window]::SendMessageW((Get-Shown 'TNewPathEdit' | Select-Object -First 1).Current.NativeWindowHandle, 0xD, 260, $text) | Out-Null # WM_GETTEXT
    $text.ToString()
}

function Save-Page([string]$name) {
    Start-Sleep -Milliseconds 700
    $at = (Get-Wizard).Current.BoundingRectangle
    $shot = New-Object System.Drawing.Bitmap ([int]$at.Width), ([int]$at.Height)
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen([int]$at.X, [int]$at.Y, 0, 0, $shot.Size)
    $shot.Save((Join-Path $Shots "setup-$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Test-Rule { [bool](Get-NetFirewallRule -DisplayName 'Mouse SAR' -ErrorAction SilentlyContinue) }

function Get-App { Get-Process MouseSar -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'MouseSar.exe') }

# 1. Page by page.
Start-Process $Setup -ArgumentList "/LOG=`"$log`""
Wait-Until 'the first page opens' { Get-Shown 'TNewPathEdit' } | Out-Null
if ((Get-Folder) -ne $folder) { throw "It offers $(Get-Folder), not $folder" }
Save-Page '1-folder'
Press "$($env:SystemDrive[0]) 盘"
Wait-Until 'the button of the system drive fills in its folder' { (Get-Folder) -eq $usual } | Out-Null
Press 'D 盘'
Wait-Until 'the button of D: fills in its folder' { (Get-Folder) -eq $folder } | Out-Null
Press '下一步'
Wait-Until 'the tasks are shown' { Get-Shown 'TNewCheckListBox' } | Out-Null
Save-Page '2-tasks'
Press '下一步'
Wait-Until 'the summary is shown' { Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith('安装') } } | Out-Null
Save-Page '3-ready'
Press '安装'
Wait-Until 'it is installed' { Get-Shown 'TNewButton' | Where-Object { $_.Current.Name.StartsWith('完成') } } 180 | Out-Null
Save-Page '4-finished'
Press '完成'
$first = Wait-Until 'the last page starts the app' { Get-App }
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

# 3. An update while it runs, into the same folder.
$took = Measure-Command { $update = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru -Wait }
if ($update.ExitCode) { Get-Content $log -Tail 40; throw "The update ended with $($update.ExitCode)" }
if (-not $first.HasExited) { throw 'The update left the old one running.' }
if (Test-Path $usual) { throw "The update went to $usual" }
Write-Host "Updated while it ran, in $([int]$took.TotalSeconds) s."

# 4. Away again, also while it runs.
Start-Process (Join-Path $folder 'MouseSar.exe')
Wait-Until 'its firewall rule is there' { (Get-App) -and (Test-Rule) } | Out-Null
Start-Process (Join-Path $folder 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
Wait-Until 'all of it is gone' { -not (Test-Path $folder) } | Out-Null
Wait-Until 'its firewall rule is gone' { -not (Test-Rule) } | Out-Null
Write-Host 'Uninstalled while it ran; nothing is left.'
