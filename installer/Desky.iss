; Inno Setup 6 script. Build with: ISCC.exe /DVersion=0.5.0-preview.1 /DArch=x64 /DSource=..\publish\win-x64 installer\Desky.iss
#ifndef Version
  #define Version "0.0.0"
#endif
; The part before "-preview.1", which is what a file version can hold.
#define NumericVersion (Pos("-", Version) > 0 ? Copy(Version, 1, Pos("-", Version) - 1) : Version)
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef Source
  #define Source "..\publish\win-" + Arch
#endif

; Publishing twice into the same folder can drop WPF's native libraries, and Desky wouldn't start without them.
#if !FileExists(AddBackslash(Source) + "wpfgfx_cor3.dll") || !FileExists(AddBackslash(Source) + "PresentationNative_cor3.dll")
  #error Native WPF libraries are missing. Publish again into an empty folder.
#endif

[Setup]
AppId={{7C0B6F0C-0E0B-4C5B-9D52-2C1E6B1B6F3A}
AppName=Desky
AppVersion={#Version}
VersionInfoVersion={#NumericVersion}
AppPublisher=Desky
DefaultDirName={autopf}\Desky
DisableProgramGroupPage=yes
DisableDirPage=auto
; Per-user install: no administrator rights, no UAC prompt.
PrivilegesRequired=lowest
MinVersion=10.0.17763
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
LicenseFile=..\LICENSE
OutputDir=..\publish
OutputBaseFilename=Desky-{#Version}-{#Arch}-setup
SetupIconFile=..\src\Desky.App\Assets\Desky.ico
UninstallDisplayIcon={app}\Desky.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=no

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Desky"; Filename: "{app}\Desky.exe"; AppUserModelID: "Desky.App"
Name: "{autoprograms}\Desky Quick Switch"; Filename: "{app}\Desky.exe"; Parameters: "--quick-switch"; AppUserModelID: "Desky.QuickSwitch"; Comment: "Switch to the next desktop"

[Registry]
; The app creates this value when the user turns on "Start with Windows". Setup only cleans it up.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Desky"; Flags: dontcreatekey uninsdeletevalue
; The same for the right-click menu. Desky writes it, because it depends on the desktops. Emptied parent keys go too, others stay.
Root: HKCU; Subkey: "Software\Classes\DesktopBackground"; Flags: dontcreatekey uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\DesktopBackground\Shell"; Flags: dontcreatekey uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\DesktopBackground\Shell\Desky.1.Choose"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\DesktopBackground\Shell\Desky.2.Switch"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell"; Flags: dontcreatekey uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Desky.1.Choose"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Desky.2.Switch"; Flags: dontcreatekey uninsdeletekey

[Run]
Filename: "{app}\Desky.exe"; Description: "Start Desky"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Desky.exe"; Flags: nowait; Check: IsUpdate

[Code]
const
  RunOnce = 'Software\Microsoft\Windows\CurrentVersion\RunOnce';

var
  DesktopOk, Replacing, Installed: Boolean;

{ Started by Desky itself, after it checked the signature. }
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

{ The program files of the previous version, kept until the new ones are complete. "complete" is written last, so a copy that was
  interrupted is never used. }
function Backup(Name: String): String;
begin
  Result := AddBackslash(ExpandConstant('{app}')) + '.previous\' + Name;
end;

function CopyFiles(Source, Target: String): Boolean;
var
  Find: TFindRec;
begin
  Result := True;
  if not FindFirst(Source + '*', Find) then Exit;
  try
    repeat
      if (Find.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0) and (Find.Name <> 'complete') then
        Result := FileCopy(Source + Find.Name, Target + Find.Name, False) and Result;
    until not FindNext(Find);
  finally
    FindClose(Find);
  end;
end;

{ Puts the previous version back if an earlier installation stopped half way. }
function RestoreBackup: Boolean;
begin
  Result := True;
  if FileExists(Backup('complete')) then Result := CopyFiles(Backup(''), AddBackslash(ExpandConstant('{app}')));
  if Result then DelTree(Backup(''), True, True, True);
  DelTree(AddBackslash(ExpandConstant('{app}')) + 'is-*.tmp', False, True, False);
end;

{ An older Desky may not understand the settings of a newer one. Previews of the same version count as equal here. }
function InitializeSetup: Boolean;
var
  Existing: String;
  Have, New: Int64;
begin
  Result := True;
  if not RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C0B6F0C-0E0B-4C5B-9D52-2C1E6B1B6F3A}_is1', 'InstallLocation', Existing) then Exit;
  if GetPackedVersion(AddBackslash(Existing) + 'Desky.exe', Have) and StrToVersion('{#NumericVersion}', New) and (ComparePackedVersion(New, Have) < 0) then
    Result := SuppressibleMsgBox('A newer version of Desky is installed. Replace it with {#Version}?' + #13#10#13#10 + 'The older version may not be able to read your settings.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

procedure StopDesky;
var
  Code, I: Integer;
begin
  if not CheckForMutexes('Desky.SingleInstance') then Exit;
  Exec(ExpandConstant('{app}\Desky.exe'), '--exit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 60 do
  begin
    if not CheckForMutexes('Desky.SingleInstance') then Exit;
    Sleep(250);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\Desky.exe')) then StopDesky;
  if CheckForMutexes('Desky.SingleInstance') then
    Result := 'Desky is still running. Choose Exit from its icon next to the clock, then try again.'
  else if not RestoreBackup then
    Result := 'The program files of an earlier, interrupted installation could not be repaired. Restart Windows, then try again.'
  else if FileExists(ExpandConstant('{app}\Desky.exe')) then
  begin
    if ForceDirectories(RemoveBackslash(Backup(''))) and CopyFiles(AddBackslash(ExpandConstant('{app}')), Backup('')) and SaveStringToFile(Backup('complete'), '', False) then
    begin
      Replacing := True;
      { If the PC loses power now, the installation starts over at the next sign-in. }
      RegWriteStringValue(HKCU, RunOnce, 'DeskySetup', '"' + ExpandConstant('{srcexe}') + '" /SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /UPDATE=1');
    end
    else
    begin
      DelTree(Backup(''), True, True, True);
      Result := 'There is not enough space to keep the current version until the new one is installed. Nothing was changed.';
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  Installed := True;
  RegDeleteValue(HKCU, RunOnce, 'DeskySetup');
  DelTree(Backup(''), True, True, True);
end;

procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if Installed then Exit;
  if Replacing then
  begin
    RestoreBackup;
    RegDeleteValue(HKCU, RunOnce, 'DeskySetup');
  end;
  { Desky was closed for the update, so it has to come back, with or without it. }
  if IsUpdate and Replacing then Exec(ExpandConstant('{app}\Desky.exe'), '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

{ Runs before anything is removed. The desktop in use stays as it is; Desky only steps in if its folder can't be opened,
  because nobody could switch away from it later. }
function InitializeUninstall: Boolean;
var
  Code: Integer;
begin
  DesktopOk := Exec(ExpandConstant('{app}\Desky.exe'), '--prepare-uninstall --quiet', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if DesktopOk then
    Result := True
  else
    Result := SuppressibleMsgBox('The folder of your current desktop can''t be opened, and Desky could not switch to another one.' + #13#10#13#10 +
      'You can cancel, connect the drive or start your sync app, and try again. No files are deleted either way.' + #13#10#13#10 +
      'Uninstall anyway?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  if Result then StopDesky;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Keep the data when the desktop needs repair: a new installation can use it. }
  if (CurUninstallStep = usPostUninstall) and DesktopOk and DirExists(ExpandConstant('{localappdata}\Desky')) then
    if SuppressibleMsgBox('Also delete Desky''s settings and saved icon positions?' + #13#10#13#10 + 'Windows keeps the desktop folder it uses now. Your desktop folders and files are kept.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{localappdata}\Desky'), True, True, True);
end;
