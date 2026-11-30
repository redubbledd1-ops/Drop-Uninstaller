; Inno Setup script for Drop Uninstaller.
; Compile with: ISCC.exe DropUninstaller.iss
; Expects the self-contained single-file publish output at
; ..\DropUninstaller\bin\Release\publish-v5\DropUninstaller.exe

#define MyAppName "Drop Uninstaller"
#define MyAppVersion "0.1.0"
#define MyAppPublisher "redubbledd1-ops"
#define MyAppExeName "DropUninstaller.exe"
#define MyPublishDir "..\DropUninstaller\bin\Release\publish-v6"
#define MyIconFile "..\DropUninstaller\Assets\app.ico"

[Setup]
AppId={{B6B8E4B5-6B9A-4B7C-9E9E-6D2F9C0D3F1A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile={#MyIconFile}
OutputDir=output
OutputBaseFilename=DropUninstaller-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
WizardStyle=modern

[Languages]
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#MyPublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
