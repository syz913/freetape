#define AppName "FreeTape"

[Setup]
AppId=FreeTape.Desktop
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\FreeTape
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
SetupIconFile=..\src\FreeTape\Assets\FreeTape.ico
UninstallDisplayIcon={app}\FreeTape.exe
OutputDir={#OutputDir}
OutputBaseFilename=FreeTape-win-x64-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\FreeTape"; Filename: "{app}\FreeTape.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\FreeTape.exe"; Description: "{cm:LaunchProgram,FreeTape}"; Flags: nowait postinstall skipifsilent
