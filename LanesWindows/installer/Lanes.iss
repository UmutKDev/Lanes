; Lanes for Windows installer. Per-user: no administrator rights needed.
; Built in CI with: iscc /DAppVersion=<version> /DArch=x64 /DSourceDir=..\..\out\win-x64 Lanes.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\out\win-" + Arch
#endif

[Setup]
AppId={{6F3C1D2A-6E1B-4C55-9A57-2D3C7A1B9E40}
AppName=Lanes
AppVersion={#AppVersion}
AppVerName=Lanes {#AppVersion}
AppPublisher=UmutKDev
AppPublisherURL=https://github.com/UmutKDev/Lanes
AppSupportURL=https://github.com/UmutKDev/Lanes/issues
DefaultDirName={localappdata}\Programs\Lanes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
OutputBaseFilename=Lanes-Setup-{#Arch}
OutputDir=..\..\out\installer
SetupIconFile=..\Lanes.App\Assets\Lanes.ico
UninstallDisplayIcon={app}\Lanes.exe
UninstallDisplayName=Lanes
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\Lanes.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\lanes-browser-host.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Lanes"; Filename: "{app}\Lanes.exe"; AppUserModelID: "UmutKDev.Lanes"
Name: "{userdesktop}\Lanes"; Filename: "{app}\Lanes.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Lanes.exe"; Description: "{cm:LaunchProgram,Lanes}"; Flags: nowait postinstall skipifsilent
; An update started from Lanes runs silently and asks for Lanes to start again.
Filename: "{app}\Lanes.exe"; Flags: nowait; Check: Relaunch

[UninstallRun]
Filename: "{app}\Lanes.exe"; Parameters: "--uninstall-cleanup"; Flags: waituntilterminated; RunOnceId: "LanesCleanup"

[Code]
function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

var
  Done: Boolean;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssDone then Done := True;
end;

{ An update that stops halfway starts the Lanes that is there and lets it say so. It would be gone without a word otherwise. }
procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if Relaunch and not Done then
    Exec(ExpandConstant('{localappdata}\Programs\Lanes\Lanes.exe'), '--update-failed', '', SW_SHOWNORMAL, ewNoWait, Code);
end;
