# Goes through the pages of the finished 电脑端, and tries 鼠标换装, 配置目录, 接收文件夹 and "启动时只待在托盘" the way a user does,
# through its buttons. Leaves screenshots.
# For CI: it takes this computer's own Mouse SAR configuration apart.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
if (-not $env:CI) { throw 'Only for CI: this replaces the configuration of the Mouse SAR on this computer.' }
. "$PSScriptRoot/windows.ps1"

$Exe = (Resolve-Path $Exe).Path
$program = Split-Path $Exe
$note = Join-Path $program 'config-folder.txt'
$usual = Join-Path $env:LOCALAPPDATA 'MouseSar'
$beside = Join-Path $program 'MouseSarData'
$place = Join-Path $env:SystemDrive '\mousesar-picked'
$picked = Join-Path $place 'MouseSarData'
$received = Join-Path $env:SystemDrive '\mousesar-received'
$desktop = [System.Windows.Automation.AutomationElement]::RootElement
$automation = [System.Windows.Automation.AutomationElement]
$script:app = $null

function Wait-Until([string]$what, [scriptblock]$done) {
    for ($i = 0; $i -lt 100; $i++) {
        $found = & $done
        if ($found) { return $found }
        if ($script:app.HasExited) { throw "MouseSar.exe ended ($($script:app.ExitCode)) before: $what" }
        Start-Sleep -Milliseconds 200
    }
    Save-Shot 'page-failed'
    throw "Never happened: $what"
}

function Is($property, $value) { New-Object System.Windows.Automation.PropertyCondition $property, $value }
function Both($a, $b) { New-Object System.Windows.Automation.AndCondition $a, $b }

function Get-Window {
    $desktop.FindFirst('Children', (Both (Is $automation::ProcessIdProperty $script:app.Id) (Is $automation::NameProperty 'Mouse SAR')))
}

function Find([string]$id) {
    Wait-Until "$id is in the window" { $w = Get-Window; if ($w) { $w.FindFirst('Descendants', (Is $automation::AutomationIdProperty $id)) } }
}

function Press([string]$id) {
    Wait-Until "$id can be pressed" { (Find $id).Current.IsEnabled } | Out-Null
    (Find $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# Chooses a page in the bar at the side, by the name that its item has in the code.
function Open-Page([string]$item) {
    (Find $item).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

# Presses the button, and in the dialog that it opens picks a folder; $done tells when that has been taken.
function Pick-Folder([string]$button, [string]$folder, [string]$shot, [scriptblock]$done) {
    Wait-Until "$button has the focus" { (Find $button).SetFocus(); (Find $button).Current.HasKeyboardFocus } | Out-Null
    [System.Windows.Forms.SendKeys]::SendWait(' ') # not Invoke: that only returns once the dialog is closed
    Wait-Until 'the dialog for a folder opens' {
        $desktop.FindFirst('Descendants', (Both (Is $automation::ProcessIdProperty $script:app.Id) (Is $automation::ClassNameProperty '#32770')))
    } | Out-Null
    Start-Sleep -Seconds 1
    [System.Windows.Forms.SendKeys]::SendWait($folder) # it starts out in the box for the folder's name
    Start-Sleep -Milliseconds 500
    if ($shot) { Save-Shot $shot }
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') # goes into it
    Start-Sleep -Seconds 2
    if (-not (& $done)) { [System.Windows.Forms.SendKeys]::SendWait('{ENTER}') } # and picks it
    Wait-Until "$folder is taken" $done | Out-Null
}

# Shows the 设置 page, scrolled so far that the buttons for the 配置目录 can be seen.
function Show-Config {
    Open-Page 'SettingsItem'
    Find 'ConfigUsualButton' | Out-Null
    $scroller = (Find 'Scroller').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    for ($percent = 0; $percent -le 100 -and $scroller.Current.VerticallyScrollable; $percent += 5) {
        $scroller.SetScrollPercent(-1, $percent)
        Start-Sleep -Milliseconds 150
        $button = (Find 'ConfigUsualButton').Current.BoundingRectangle
        if (-not $button.IsEmpty -and $button.Bottom -lt (Get-Window).Current.BoundingRectangle.Bottom - 110) { break }
    }
    Start-Sleep -Milliseconds 500
}

function Save-Shot([string]$name) {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $shot = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $shot.Save((Join-Path (Resolve-Path $Shots).Path "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
}

function Start-App { $script:app = Start-Process $Exe -PassThru }
function Stop-App { Stop-Process -Id $script:app.Id -Force; $script:app.WaitForExit(); Start-Sleep -Milliseconds 500 }
function Get-Identity([string]$folder) {
    $file = Join-Path $folder 'identity.pfx'
    if (Test-Path $file) { (Get-FileHash $file).Hash }
}
function Assert([bool]$ok, [string]$what) {
    if (-not $ok) { Save-Shot 'page-failed'; throw "WRONG: $what" }
    Write-Host "ok   $what"
}

# Every page, light and dark; as large as it opens on the display of a real computer, where the runner lets us have that.
function Save-Pages([string]$look) {
    foreach ($page in 'Home', 'Transfer', 'Control', 'Update', 'Settings') {
        Open-Page "${page}Item"
        Wait-Until "$page is chosen" { (Find "${page}Item").GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } | Out-Null
        Start-Sleep -Milliseconds 800
        Save-Shot "page-$look-$($page.ToLower())"
    }
}
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "The display stays as it is: $_" }
$looks = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
Set-ItemProperty $looks AppsUseLightTheme 0
Start-App
Save-Pages 'dark'
Stop-App
Set-ItemProperty $looks AppsUseLightTheme 1
Start-App
Save-Pages 'light'

# 鼠标换装: the switch dresses the mouse of this computer, and gives it back what it was.
function Switch-Mouse { (Find 'DressMouseSwitch').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
Open-Page 'ControlItem'
Assert (-not (Test-Dressed)) 'the mouse is the one of Windows at first'
Switch-Mouse
Wait-Until 'the mouse looks like a 独立光标' { Test-Dressed } | Out-Null
Switch-Mouse
Wait-Until 'the mouse is the one of Windows again' { -not (Test-Dressed) } | Out-Null

$mine = Get-Identity $usual
Assert ($null -ne $mine) 'the identity is in the usual folder at first'
Show-Config
Save-Shot 'config-usual'

Press 'ConfigBesideButton'
Wait-Until 'the configuration is beside the program' { (Get-Identity $beside) -eq $mine -and -not (Get-Identity $usual) } | Out-Null
Assert ((Get-Content $note -Raw) -eq 'MouseSarData') 'it moved beside the program'
Wait-Until 'it says so' { (Find 'SettingsHint').Current.Name -like '配置已搬到*' } | Out-Null
Save-Shot 'config-moved'
$access = Get-Acl (Join-Path $beside 'identity.pfx')
$access.Access | ForEach-Object { Write-Host "       $($_.IdentityReference) $($_.FileSystemRights)" }
Assert (-not ($access.Access.IdentityReference.Value -match 'Users|Everyone')) 'nobody else may read the identity there'

# 接收文件夹: another one, but not the program's own.
function Get-ReceiveFolder {
    try { (Get-Content (Join-Path $beside 'settings.json') -Raw | ConvertFrom-Json).ReceiveFolder }
    catch { 'being written' }
}
Open-Page 'TransferItem'
Assert ((Find 'ReceivePathText').Current.Name -like '*\Mouse SAR') 'received files go to the usual folder at first'
New-Item -ItemType Directory -Force $received | Out-Null
Pick-Folder 'ReceivePickButton' $received $null { (Get-ReceiveFolder) -eq $received }
Assert ((Find 'ReceivePathText').Current.Name -eq $received -and -not (Get-ChildItem $received)) 'received files go to the folder that was picked'
Pick-Folder 'ReceivePickButton' $program $null { (Find 'SettingsHint').Current.Name -like '*Mouse SAR 自己的文件*' }
Assert ((Get-ReceiveFolder) -eq $received) 'but not among those of the program'

Open-Page 'SettingsItem'
(Find 'StartInTraySwitch').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
Wait-Until 'the settings are saved beside the program' { (Get-Content (Join-Path $beside 'settings.json') -Raw -ErrorAction SilentlyContinue) -match '"StartInTray": true' } | Out-Null
Show-Config
Save-Shot 'config-beside'

Stop-App
Start-App
Wait-Until 'it answers' { Get-NetTCPConnection -LocalPort 47800 -State Listen -ErrorAction SilentlyContinue } | Out-Null
Start-Sleep -Seconds 3
Assert ($null -eq (Get-Window)) 'started only in the tray'
Assert ((Get-Identity $beside) -eq $mine -and -not (Get-Identity $usual)) 'with the identity beside the program'
Start-Process $Exe
Wait-Until 'the window comes when it is started once more' { Get-Window } | Out-Null
Open-Page 'TransferItem'
Assert ((Find 'ReceivePathText').Current.Name -eq $received) 'the folder for received files is remembered'
Press 'ReceiveUsualButton'
Wait-Until 'the usual folder for received files is back' { (Find 'ReceivePathText').Current.Name -like '*\Mouse SAR' -and -not (Get-ReceiveFolder) } | Out-Null

New-Item -ItemType Directory -Force $place | Out-Null
Open-Page 'SettingsItem'
Pick-Folder 'ConfigPickButton' $place 'config-pick' { (Get-Identity $picked) -eq $mine -and -not (Get-Identity $beside) }
Assert ((Get-Content $note -Raw) -eq $picked) 'it moved to the folder that was picked'

# As after the drive with the program was put back: the place is forgotten, and there is a new identity.
Stop-App
Remove-Item $note
Start-App
Start-Sleep -Seconds 3
Start-Process $Exe
Open-Page 'SettingsItem'
$new = Get-Identity $usual
Assert ($new -and $new -ne $mine) 'without the note it starts anew'
New-Item -ItemType Directory -Force $beside | Out-Null
Copy-Item "$picked\*" $beside
Show-Config
Press 'ConfigBesideButton'
Find 'PrimaryButton' | Out-Null
Start-Sleep -Seconds 1
Save-Shot 'config-conflict'
Press 'PrimaryButton'
Wait-Until 'it takes the configuration that is there' { Test-Path $note } | Out-Null
Assert ((Get-Identity $beside) -eq $mine) 'the configuration that was there already is kept'
Stop-App
Start-App
Start-Sleep -Seconds 3
Start-Process $Exe
Open-Page 'SettingsItem'

# Over the one that is there.
Press 'ConfigUsualButton'
Find 'SecondaryButton' | Out-Null
Press 'SecondaryButton'
Wait-Until 'it is back in the usual folder' { (Get-Identity $usual) -eq $mine -and -not (Test-Path $beside) } | Out-Null
Assert (-not (Test-Path $note)) 'back to the usual folder without a trace'
Stop-App
Remove-Item -Recurse $usual, $place, $received
