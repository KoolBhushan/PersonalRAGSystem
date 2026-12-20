#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\dist"
#endif

[Setup]
AppId={{8D4F9B3A-7C21-4E5A-9B0A-1A2B3C4D5E6F}
AppName=Personal RAG System
AppVersion={#AppVersion}
AppPublisher=KoolBhushan
DefaultDirName={autopf}\PersonalRAGSystem
DefaultGroupName=Personal RAG System
OutputDir={#OutputDir}
OutputBaseFilename=PersonalRAGSystem-{#AppVersion}-win-x64-Setup
SetupIconFile=..\..\src\PersonalRAGSystem.Presentation.Desktop\Assets\app-icon.ico
UninstallDisplayIcon={app}\PersonalRAGSystem.Presentation.Desktop.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Personal RAG System"; Filename: "{app}\PersonalRAGSystem.Presentation.Desktop.exe"
Name: "{group}\Uninstall Personal RAG System"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Personal RAG System"; Filename: "{app}\PersonalRAGSystem.Presentation.Desktop.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PersonalRAGSystem.Presentation.Desktop.exe"; Description: "{cm:LaunchProgram,Personal RAG System}"; Flags: nowait postinstall skipifsilent
