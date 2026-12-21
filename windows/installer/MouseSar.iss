; Mouse SAR installer (Inno Setup 6). Built by scripts/release/build-windows.ps1, which passes
; /DAppVersion, /DSourceDir (the dotnet publish output) and /DOutputDir.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif

[Setup]
; Never change AppId: it is how new versions find and upgrade the installed one.
AppId={{3C039281-6206-45CF-B8AC-17F0BCD39C44}
AppName=Mouse SAR
AppVersion={#AppVersion}
AppVerName=Mouse SAR {#AppVersion}
AppPublisher=Mouse SAR
DefaultDirName={autopf}\Mouse SAR
DefaultGroupName=Mouse SAR
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
UninstallDisplayIcon={app}\MouseSar.exe
SetupIconFile=..\src\MouseSar.App\Assets\MouseSar.ico
OutputDir={#OutputDir}
OutputBaseFilename=MouseSar-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Mouse SAR"; Filename: "{app}\MouseSar.exe"
Name: "{autodesktop}\Mouse SAR"; Filename: "{app}\MouseSar.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MouseSar.exe"; Description: "{cm:LaunchProgram,Mouse SAR}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Remove the autostart task (SchtasksAutostartPort) so it does not point at a deleted exe.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Mouse SAR"" /F"; Flags: runhidden; RunOnceId: "DeleteAutostartTask"
; Remove the inbound firewall rule the app adds for itself (FirewallRule.cs).
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Mouse SAR"""; Flags: runhidden; RunOnceId: "DeleteFirewallRule"
