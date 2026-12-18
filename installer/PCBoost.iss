; Build with: ISCC.exe installer\PCBoost.iss  (after dotnet publish, see README)
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{6E0B0C64-5B0B-4E0E-9C55-2C1B8A3D7F21}
AppName=PCBoost
AppVersion={#AppVersion}
AppVerName=PCBoost {#AppVersion}
AppPublisher=PCBoost contributors
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\PCBoost
DefaultGroupName=PCBoost
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
AppMutex=PCBoost-SingleInstance
SetupIconFile=..\src\PCBoost.App\Assets\PCBoost.ico
UninstallDisplayIcon={app}\PCBoost.exe
UninstallDisplayName=PCBoost
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\Output
OutputBaseFilename=PCBoost-Setup

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\PCBoost"; Filename: "{app}\PCBoost.exe"
Name: "{autodesktop}\PCBoost"; Filename: "{app}\PCBoost.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PCBoost.exe"; Description: "Launch PCBoost"; Flags: postinstall nowait skipifsilent runascurrentuser
