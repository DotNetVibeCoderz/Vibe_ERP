; Windows installer of Bagus Toolbox (Inno Setup 6). Built by deploy/toolbox/package.ps1, which passes Version, Source, Output and Root.
; Installs for the current user without administrator rights; an administrator may choose all users.
#ifndef Version
  #error Run deploy/toolbox/package.ps1
#endif

[Setup]
AppId={{6F3C2A1E-8B47-4D5E-9C21-B7A0F3D8E6B4}
AppName=Bagus Toolbox
AppVersion={#Version}
AppVerName=Bagus Toolbox {#Version}
AppPublisher=Gravicode Studios
AppPublisherURL=https://github.com/DotNetVibeCoderz/Vibe_ERP
AppSupportURL=https://github.com/DotNetVibeCoderz/Vibe_ERP/issues
AppCopyright=Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil
VersionInfoVersion={#Version}
DefaultDirName={autopf}\Bagus Toolbox
DefaultGroupName=Bagus Toolbox
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#Output}
OutputBaseFilename=bagus-toolbox-{#Version}-win-x64-setup
SetupIconFile={#Root}\tools\BagusErp.Toolbox\Assets\toolbox.ico
UninstallDisplayIcon={app}\bagus-toolbox.exe
UninstallDisplayName=Bagus Toolbox
LicenseFile={#Root}\LICENSE
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Bagus Toolbox"; Filename: "{app}\bagus-toolbox.exe"; Comment: "Check, back up and move Bagus ERP servers"
Name: "{autodesktop}\Bagus Toolbox"; Filename: "{app}\bagus-toolbox.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\bagus-toolbox.exe"; Description: "{cm:LaunchProgram,Bagus Toolbox}"; Flags: nowait postinstall skipifsilent
