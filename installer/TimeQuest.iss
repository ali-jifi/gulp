#define AppName "TimeQuest"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define PublishDir "..\publish\win-x64"

[Setup]
AppId={{638614C3-F3CF-4672-8D44-3E64207E1C39}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=TimeQuest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=Output
OutputBaseFilename=TimeQuest-Setup-{#AppVersion}
SetupIconFile=..\src\TimeQuest.App\Assets\TimeQuest.ico
UninstallDisplayIcon={app}\TimeQuest.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\TimeQuest.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\TimeQuest.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\TimeQuest.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "TimeQuest"; Flags: uninsdeletevalue dontcreatekey
