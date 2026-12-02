#define AppName "GlobalDesk"
#define AppVersion "1.8.0"
#define AppPublisher "GlobalDesk"
#define AppExe "GlobalDesk.exe"

[Setup]
AppId={{C2BCB8A2-5FB9-4C2B-9DD4-9C2B1EAB3E13}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\GlobalDesk
DefaultGroupName=GlobalDesk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
OutputDir=release
OutputBaseFilename=GlobalDesk_Setup
SetupIconFile=GlobalDesk.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "appdist\*"; DestDir: "{app}"; Excludes: "*.pdb,Acceptance*,WorkspaceChecks*"; Flags: ignoreversion recursesubdirs
Source: "GlobalDesk_GetInfo.exe"; DestDir: "{app}"; Flags: ignoreversion

Source: "GlobalDesk.ico"; DestDir: "{app}"; DestName: "GlobalDesk-1.5.ico"; Flags: ignoreversion

[Icons]
Name: "{group}\GlobalDesk"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\GlobalDesk-1.5.ico"
Name: "{autodesktop}\GlobalDesk"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\GlobalDesk-1.5.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch GlobalDesk"; Flags: nowait postinstall skipifsilent
