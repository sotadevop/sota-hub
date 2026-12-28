; Makes SotaHub.Setup.exe, the installer for Windows, with Inno Setup 7 (https://jrsoftware.org/isinfo.php).
;   ISCC -DAppVersion=1.2.3 -DExe=..\publish\SotaHub.exe installer\SotaHub.iss
;
; It installs for the current user only, so no administrator rights are needed and SotaHub can replace its own file
; when it updates itself. The dot in SotaHub.Setup.exe matters: every SotaHub only takes a release file with a plain
; name like SotaHub.exe as an update, and 0.2.0 takes the first one of those.

#ifndef AppVersion
  #error Give the version, for example -DAppVersion=1.2.3
#endif
#ifndef Exe
  #define Exe "..\publish\SotaHub.exe"
#endif

[Setup]
; Also the name of SotaHub's entry in the registry, which UninstallEntry.cs uses. Never change it.
AppId=SotaHub
AppName=SotaHub
AppVersion={#AppVersion}
AppVerName=SotaHub {#AppVersion}
AppPublisher=sota
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\SotaHub
; Nothing to decide, so there is only one page before it installs.
DisableDirPage=yes
DisableProgramGroupPage=yes
; The first Windows 11, as in SotaHub.WinUI.csproj.
MinVersion=10.0.22000
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
WizardStyle=modern dynamic windows11
SetupIconFile=..\src\SotaHub.WinUI\Assets\SotaHub.ico
WizardSmallImageFile=corner.png
WizardImageFile=side.png
UninstallDisplayName=SotaHub
UninstallDisplayIcon={app}\SotaHub.exe
; CloseSotaHub does this, also for a copy that runs from another folder.
CloseApplications=no
OutputDir=..\publish
OutputBaseFilename=SotaHub.Setup

[Messages]
ReadyLabel1=SotaHub installs and updates sota's apps.
ReadyLabel2b=Click Install to put it on this computer. Your settings and your GitHub sign-in stay if you already used SotaHub.
FinishedHeadingLabel=SotaHub is installed
FinishedLabelNoIcons=You find it in the Start menu.
FinishedLabel=You find it in the Start menu. When there is a new version, SotaHub offers it by itself.
ConfirmUninstall=Remove %1?%n%nThis removes SotaHub, its settings and your GitHub sign-in.

[Files]
; An old installer leaves a SotaHub alone that has updated itself since. The same version is replaced, to repair it.
Source: "{#Exe}"; DestDir: "{app}"; DestName: "SotaHub.exe"; Flags: replacesameversion

[Icons]
Name: "{userprograms}\SotaHub"; Filename: "{app}\SotaHub.exe"; Comment: "Installs and updates sota's apps"

[Run]
Filename: "{app}\SotaHub.exe"; Description: "Open SotaHub"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; What an update that was broken off can leave, see SelfUpdate.cs.
Type: files; Name: "{app}\SotaHub.exe.old"
Type: files; Name: "{app}\SotaHub.exe.download"

[Code]
const
  // See App.xaml.cs.
  RunningMutex = 'SotaHub.OnlyOne';

  // See CredentialStore.cs and MainWindow.xaml.cs.
  SignInName = 'SotaHub GitHub sign-in';
  CRED_TYPE_GENERIC = 1;

var
  RemoveApps: Boolean;
  KeepMods: Boolean;

function CredDeleteW(Name: String; CredType, Flags: Cardinal): BOOL;
  external 'CredDeleteW@advapi32.dll stdcall uninstallonly';

function DataFolder: String;
begin
  Result := ExpandConstant('{localappdata}\SotaHub');
end;

// Mod files that SotaHub replaced and that aren't on GitHub, so nobody can download them again.
function ModsFolder: String;
begin
  Result := DataFolder + '\Replaced mods';
end;

function TaskKill(Options: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\taskkill.exe'), Options + ' /IM SotaHub.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function StillRuns(Seconds: Integer): Boolean;
var
  I: Integer;
begin
  for I := 1 to Seconds * 5 do begin
    if not CheckForMutexes(RunningMutex) then Break;
    Sleep(200);
  end;
  Result := CheckForMutexes(RunningMutex);
end;

// First like a click on the X. A copy that hangs can't answer that, so it is ended if the person agrees.
function CloseSotaHub: Boolean;
begin
  if CheckForMutexes(RunningMutex) then begin
    TaskKill('');
    while StillRuns(5) do begin
      if SuppressibleTaskDialogMsgBox('SotaHub is still open', 'It didn''t close when it was asked to.', mbError,
        MB_RETRYCANCEL, ['End SotaHub'#10'Apps it is downloading right now are not installed.', 'Cancel'], 0, IDCANCEL) <> IDRETRY then Break;
      TaskKill('/F');
    end;
  end;
  Result := not CheckForMutexes(RunningMutex);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not CloseSotaHub then Result := 'SotaHub is still open. Close it and try again.';
end;

function HasParam(Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

// The apps that SotaHub installed, for example "GroupLauncher, PhotoBox and SSHEdit". See InstalledPrograms.cs.
function AppNames: String;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := '';
  if not LoadStringsFromFile(DataFolder + '\installed apps.txt', Names) then Exit;
  for I := 0 to GetArrayLength(Names) - 1 do
    if I = 0 then Result := Names[I]
    else if I = GetArrayLength(Names) - 1 then Result := Result + ' and ' + Names[I]
    else Result := Result + ', ' + Names[I];
end;

function HasReplacedMods: Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if not FindFirst(ModsFolder + '\*', Found) then Exit;
  try
    repeat
      if (Found.Name <> '.') and (Found.Name <> '..') then Result := True;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// Silent, it takes the careful answers, unless the command line says otherwise.
procedure AskWhatToRemove;
var
  Note: String;
  Choices: TArrayOfString;
begin
  RemoveApps := HasParam('/REMOVEAPPS');
  KeepMods := HasReplacedMods and not HasParam('/REMOVEMODS');
  if UninstallSilent then Exit;

  if AppNames <> '' then begin
    if FileExists(DataFolder + '\minecraft.json') then Note := 'Minecraft mods stay in Prism either way.';
    Choices := ['Only SotaHub'#10'Your apps stay and keep working.',
      'SotaHub and its apps'#10'Also removes the apps you installed through SotaHub: ' + AppNames + '. They go to the Recycle Bin. Things you made with them stay.'];
    case TaskDialogMsgBox('What should be removed?', Note, mbConfirmation, MB_YESNOCANCEL, Choices, 0) of
      IDYES: RemoveApps := False;
      IDNO: RemoveApps := True;
    else
      Abort;
    end;
  end;

  if HasReplacedMods then begin
    Choices := ['Keep them'#10 + ModsFolder, 'Delete them'#10'They are gone for good.'];
    case TaskDialogMsgBox('Keep the replaced mod files?',
      'SotaHub put mod files aside that aren''t on GitHub, so they can''t be downloaded again.', mbConfirmation, MB_YESNOCANCEL, Choices, 0) of
      IDYES: KeepMods := True;
      IDNO: KeepMods := False;
    else
      Abort;
    end;
  end;
end;

// SotaHub does this itself, because it knows how to close and remove an app. What it couldn't remove stays on the list.
procedure RemoveInstalledApps;
var
  Code: Integer;
begin
  while AppNames <> '' do begin
    if not Exec(ExpandConstant('{app}\SotaHub.exe'), '--remove-apps', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
      Log('SotaHub could not be started: ' + SysErrorMessage(Code));
    if AppNames = '' then Exit;
    if SuppressibleTaskDialogMsgBox('Not everything could be removed', 'Still on this computer: ' + AppNames + '.', mbError,
      MB_RETRYCANCEL, ['Try again'#10'If it is open, close it first.', 'Continue without that'], 0, IDCANCEL) <> IDRETRY then Exit;
  end;
end;

procedure RemoveData;
var
  Found: TFindRec;
  Path: String;
begin
  // Fails if nobody was signed in, which is fine too.
  CredDeleteW(SignInName, CRED_TYPE_GENERIC, 0);

  // .NET unpacks SotaHub there. The folder above it is shared with other programs, so it only goes when it is empty.
  DelTree(GetTempDir + '.net\SotaHub', True, True, True);
  RemoveDir(GetTempDir + '.net');

  if not KeepMods then begin
    DelTree(DataFolder, True, True, True);
    if DirExists(DataFolder) then
      SuppressibleMsgBox('This folder couldn''t be deleted. Maybe one of its files is open.'#13#10#13#10 + DataFolder, mbError, MB_OK, IDOK);
  end
  else if FindFirst(DataFolder + '\*', Found) then
    try
      repeat
        Path := DataFolder + '\' + Found.Name;
        if (Found.Name <> '.') and (Found.Name <> '..') and (CompareText(Path, ModsFolder) <> 0) then
          DelTree(Path, Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0, True, True);
      until not FindNext(Found);
    finally
      FindClose(Found);
    end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  case Step of
    usAppMutexCheck: begin
      AskWhatToRemove;
      if not CloseSotaHub then Abort;
    end;
    usUninstall: if RemoveApps then RemoveInstalledApps;
    usPostUninstall: RemoveData;
  end;
end;
