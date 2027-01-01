# What the scripts that use the windows of 电脑端 and of its installer share. For those to dot-source.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace Native -Name Window -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr size, System.Text.StringBuilder text);
[StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int icon, x, y; public IntPtr mask, color; }
[DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr module, IntPtr name);
[DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr cursor, out ICONINFO info);
[DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
public static int ArrowTip() {
    ICONINFO info;
    if (!GetIconInfo(LoadCursorW(IntPtr.Zero, new IntPtr(32512)), out info)) return -1;
    DeleteObject(info.mask);
    DeleteObject(info.color);
    return info.x;
}
'@
$automation = [System.Windows.Automation.AutomationElement]

function Wait-Until([string]$what, [scriptblock]$done, [int]$seconds = 30) {
    for ($until = (Get-Date).AddSeconds($seconds); (Get-Date) -lt $until; Start-Sleep -Milliseconds 200) {
        $found = & $done
        if ($found) { return $found }
    }
    throw "Never happened: $what"
}

function Is($property, $value) { New-Object System.Windows.Automation.PropertyCondition $property, $value }

function Get-TopWindow($property, $value) { $automation::RootElement.FindFirst('Children', (Is $property $value)) }

# The 电脑端 that runs from this folder.
function Get-App([string]$folder) { Get-Process MouseSar -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'MouseSar.exe') }

# Something in the window of that one, by the name that it has in the code.
function Find-InApp([string]$folder, [string]$id) {
    $app = Get-App $folder
    $window = if ($app) { Get-TopWindow $automation::ProcessIdProperty $app.Id }
    try { if ($window) { $window.FindFirst('Descendants', (Is $automation::AutomationIdProperty $id)) } }
    catch [System.Windows.Automation.ElementNotAvailableException] { } # it has just been closed
}

# Whether the mouse of this computer looks like a 独立光标 (鼠标换装). That one has its glow around it, so its tip is far from
# the edge of its picture; the arrow of Windows points with its corner.
function Test-Dressed { [Native.Window]::ArrowTip() -gt 40 }

function Save-Window($window, [string]$path) {
    Start-Sleep -Milliseconds 700
    $at = $window.Current.BoundingRectangle
    $shot = New-Object System.Drawing.Bitmap ([int]$at.Width), ([int]$at.Height)
    [System.Drawing.Graphics]::FromImage($shot).CopyFromScreen([int]$at.X, [int]$at.Y, 0, 0, $shot.Size)
    $shot.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
}
