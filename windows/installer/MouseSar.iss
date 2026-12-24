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
AppPublisherURL=https://github.com/bilixuesheng/mouse-sar
AppSupportURL=https://github.com/bilixuesheng/mouse-sar/issues
AppUpdatesURL=https://github.com/bilixuesheng/mouse-sar/releases
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Mouse SAR 安装程序
DefaultDirName={code:DefaultFolder}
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

[Languages]
; Inno Setup 6 does not come with this one: it is Files/Languages/Unofficial/ChineseSimplified.isl of its version 6.7.1.
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Mouse SAR"; Filename: "{app}\MouseSar.exe"
Name: "{autodesktop}\Mouse SAR"; Filename: "{app}\MouseSar.exe"; Tasks: desktopicon

[Run]
; runascurrentuser: the app only runs with administrator rights, and the user that started Setup may not have them yet.
Filename: "{app}\MouseSar.exe"; Description: "{cm:LaunchProgram,Mouse SAR}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallDelete]
; What an update from inside the app may have left, which Setup does not know of.
Type: filesandordirs; Name: "{app}\.update"
Type: files; Name: "{app}\MouseSar.*"

[UninstallRun]
; Remove the autostart task (SchtasksAutostartPort) so it does not point at a deleted exe.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Mouse SAR"" /F"; Flags: runhidden; RunOnceId: "DeleteAutostartTask"
; Remove the inbound firewall rule the app adds for itself (FirewallRule.cs).
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Mouse SAR"""; Flags: runhidden; RunOnceId: "DeleteFirewallRule"

[Code]
const
  DRIVE_FIXED = 3;

function GetDriveType(Root: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';

function SystemLetter: Char;
var
  Drive: String;
begin
  Drive := Uppercase(ExpandConstant('{sd}'));
  Result := Drive[1];
end;

{ The drives of this computer that something can be installed on. }
function FixedDrives: String;
var
  I: Integer;
  Root: String;
begin
  Result := '';
  for I := Ord('C') to Ord('Z') do
  begin
    Root := Chr(I) + ':\';
    if (GetDriveType(Root) = DRIVE_FIXED) and DirExists(Root) then
      Result := Result + Chr(I);
  end;
end;

{ Straight in the root of any other drive: a Program Files that Setup makes there could be renamed by anyone, and with it
  the program that then runs with administrator rights. }
function FolderOn(Letter: Char): String;
begin
  if Letter = SystemLetter then
    Result := ExpandConstant('{autopf}\Mouse SAR')
  else
    Result := Letter + ':\Mouse SAR';
end;

function DefaultFolder(Param: String): String;
begin
  if Pos('D', FixedDrives) > 0 then
    Result := FolderOn('D')
  else
    Result := FolderOn(SystemLetter);
end;

procedure DriveButtonClick(Sender: TObject);
begin
  WizardForm.DirEdit.Text := FolderOn(Chr(TNewButton(Sender).Tag));
end;

procedure InitializeWizard;
var
  Drives: String;
  Hint: TNewStaticText;
  Button: TNewButton;
  I, X, Y: Integer;
begin
  Drives := FixedDrives;
  if Length(Drives) < 2 then
    Exit;

  Hint := TNewStaticText.Create(WizardForm);
  Hint.Parent := WizardForm.SelectDirPage;
  Hint.Left := WizardForm.DirEdit.Left;
  Hint.Top := WizardForm.DirEdit.Top + WizardForm.DirEdit.Height + ScaleY(12);
  Hint.Width := WizardForm.SelectDirPage.Width - Hint.Left;
  Hint.WordWrap := True;
  Hint.AutoSize := True;
  Hint.Caption :=
    '如果电脑上有冰点还原这类还原软件，请装到不会被还原的盘（一般是 D 盘）。' + #13#10 +
    '装好后，再在软件的“设置”里把配置目录“放到软件目录”，设置和已配对的手机才不会丢。';

  X := Hint.Left;
  Y := Hint.Top + Hint.Height + ScaleY(10);
  for I := 1 to Length(Drives) do
  begin
    Button := TNewButton.Create(WizardForm);
    Button.Parent := WizardForm.SelectDirPage;
    Button.Height := ScaleY(23);
    if Drives[I] = SystemLetter then
    begin
      Button.Caption := Drives[I] + ' 盘（可能被还原）';
      Button.Width := ScaleX(130);
    end
    else
    begin
      Button.Caption := Drives[I] + ' 盘';
      Button.Width := ScaleX(60);
    end;
    if X + Button.Width > WizardForm.SelectDirPage.Width then
    begin
      X := Hint.Left;
      Y := Y + Button.Height + ScaleY(6);
    end;
    Button.Left := X;
    Button.Top := Y;
    Button.Tag := Ord(Drives[I]);
    Button.OnClick := @DriveButtonClick;
    X := X + Button.Width + ScaleX(8);
  end;
end;

procedure RunHidden(Filename, Params: String);
var
  Code: Integer;
begin
  if Exec(ExpandConstant('{sys}\') + Filename, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Log(Format('%s %s: %d', [Filename, Params, Code]))
  else
    Log(Format('%s did not start: %s', [Filename, SysErrorMessage(Code)]));
end;

{ It stays in the tray when its window is closed, so its files would be in use. }
procedure StopProgram;
begin
  RunHidden('taskkill.exe', '/F /IM MouseSar.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopProgram;
  Result := '';
end;

{ Outside Program Files anyone who uses this computer could put another program in the place of this one, which runs with
  administrator rights: there only administrators may change it. A folder with another name may hold other things too, and
  is left as it is. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  App: String;
begin
  if CurStep <> ssPostInstall then
    Exit;
  App := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  if PathStartsWith(App, ExpandConstant('{autopf}\'), True) or not SameText(ExtractFileName(App), 'Mouse SAR') then
    Exit;
  RunHidden('icacls.exe', '"' + App + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    StopProgram;
end;
