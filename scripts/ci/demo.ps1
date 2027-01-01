$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/windows.ps1"
Add-Type -Namespace Native -Name Top -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);'
Set-DisplayResolution -Width 1920 -Height 1080 -Force
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme 1
dotnet build windows/tools/MouseSar.CastProbe -c Release -v q
$folder = (Resolve-Path smoke/MouseSar).Path
Start-Process "$folder/MouseSar.exe"
Wait-Until 'the window' { Find-InApp $folder 'ControlItem' } | Out-Null
Start-Sleep 3
(Find-InApp $folder 'ControlItem').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep 2
$window = Get-TopWindow $automation::ProcessIdProperty (Get-App $folder).Id
[Native.Top]::SetWindowPos([IntPtr]$window.Current.NativeWindowHandle, [IntPtr](-1), 0, 0, 0, 0, 0x13) | Out-Null
Start-Sleep 1
$at = $window.Current.BoundingRectangle
$switch = (Find-InApp $folder 'DressMouseSwitch').Current.BoundingRectangle
$box = (Find-InApp $folder 'HotkeyBox').Current.BoundingRectangle
Write-Host "window $at, switch $switch, box $box"
$numbers = ($at.X + 8), $at.Y, ($at.Width - 16), ($at.Height - 8), ($switch.X + 20), ($switch.Y + $switch.Height / 2), ($box.X + 60), ($box.Y + $box.Height / 2) | ForEach-Object { [int]$_ }
New-Item -ItemType Directory -Force dist | Out-Null
& (Get-ChildItem windows/tools/MouseSar.CastProbe/bin/Release -Recurse -Filter MouseSar.CastProbe.exe | Select-Object -First 1).FullName demo @numbers dist/demo.bin
if ($LASTEXITCODE) { throw "recorder: $LASTEXITCODE" }
Save-Window $window "$PWD/dist/demo-window.png"
Write-Host "dressed: $(Test-Dressed)"
