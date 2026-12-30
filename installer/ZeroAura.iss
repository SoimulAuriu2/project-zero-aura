; Inno Setup installer script for ZERO AURA (per-user, no admin required)
#ifndef AppVersion
  #define AppVersion "1.7.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\ZeroAura"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
AppId={{8F5C4B2D-7B3A-4E91-9C12-2A6D0E4F1B70}
AppName=ZERO AURA
AppVersion={#AppVersion}
AppVerName=ZERO AURA {#AppVersion}
AppPublisher=PROJECT ZERO
AppPublisherURL=https://github.com/SoimulAuriu2/project-zero-aura
AppSupportURL=https://github.com/SoimulAuriu2/project-zero-aura/issues
AppUpdatesURL=https://github.com/SoimulAuriu2/project-zero-aura/releases
DefaultDirName={localappdata}\Programs\ZeroAura
DefaultGroupName=ZERO AURA
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=ZeroAura-Setup-win-x64
SetupIconFile=..\assets\brand\zero-aura.ico
UninstallDisplayIcon={app}\ZeroAuraPersonalization.exe
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\ZERO AURA"; Filename: "{app}\ZeroAuraPersonalization.exe"
Name: "{autodesktop}\ZERO AURA"; Filename: "{app}\ZeroAuraPersonalization.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ZeroAuraPersonalization.exe"; Description: "{cm:LaunchProgram,ZERO AURA}"; Flags: nowait postinstall skipifsilent
