; Inno Setup script for Drop Uninstaller.
; Compile with: ISCC.exe DropUninstaller.iss
; Expects the self-contained single-file publish output at
; ..\DropUninstaller\bin\Release\publish-v5\DropUninstaller.exe

#define MyAppName "Drop Uninstaller"
#define MyAppVersion "1.46.18"
#define MyAppPublisher "redubbledd1-ops"
#define MyAppExeName "DropUninstaller.exe"
; Stable, not version-suffixed — a hand-maintained "publish-vNNN" name is
; exactly what went stale and shipped a mismatched installer before (release
; automation bumped MyAppVersion but not this folder name).
#define MyPublishDir "..\DropUninstaller\bin\Release\publish"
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
UsePreviousTasks=no
CloseApplications=yes
RestartApplications=yes

[Languages]
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce dontinheritcheck
Name: "startmenuicon"; Description: "Snelkoppeling maken in Startmenu"; GroupDescription: "{cm:AdditionalIcons}"; Flags: dontinheritcheck
Name: "taskbaricon"; Description: "Vastmaken aan taakbalk"; GroupDescription: "{cm:AdditionalIcons}"; Flags: dontinheritcheck
Name: "contextmenu"; Description: "'Verwijder app' tonen bij rechtermuisklik op .exe-bestanden en snelkoppelingen"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce dontinheritcheck

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: startmenuicon; Check: NoStartMenuShortcutYet
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Check: NoDesktopShortcutYet

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "/setcontextmenu=1"; Flags: runhidden; Check: WizardIsTaskSelected('contextmenu')
Filename: "{app}\{#MyAppExeName}"; Parameters: "/setcontextmenu=0"; Flags: runhidden; Check: not WizardIsTaskSelected('contextmenu')
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// On an update the shortcuts are left alone when they already exist.
// Re-creating the .lnk made Windows put the desktop icon back in the top-left
// corner instead of where the user had placed it (and it would also throw
// away the Recycle Bin icon the app writes into the shortcut).
function NoDesktopShortcutYet: Boolean;
begin
  Result := not FileExists(ExpandConstant('{autodesktop}\{#MyAppName}.lnk'));
end;

function NoStartMenuShortcutYet: Boolean;
begin
  Result := not FileExists(ExpandConstant('{group}\{#MyAppName}.lnk'));
end;

// Pinning to the taskbar has no supported public API on Windows 10/11 — this
// uses the shell's "Aan taakbalk vastmaken" context-menu verb via automation,
// the same unsupported trick every installer that offers this relies on.
// Microsoft has progressively restricted it (it silently no-ops on some
// Windows 11 builds), so this is best-effort: if it fails, nothing breaks,
// the user just doesn't get a pinned icon and can pin it manually.
procedure TryPinToTaskbar(FilePath: string);
var
  ShellObj: Variant;
  Folder: Variant;
  FolderItem: Variant;
  Verbs: Variant;
  Verb: Variant;
  VerbName: string;
  i: Integer;
begin
  try
    ShellObj := CreateOleObject('Shell.Application');
    Folder := ShellObj.Namespace(ExtractFileDir(FilePath));
    FolderItem := Folder.ParseName(ExtractFileName(FilePath));
    Verbs := FolderItem.Verbs;
    for i := 0 to Verbs.Count - 1 do
    begin
      Verb := Verbs.Item(i);
      VerbName := Lowercase(String(Verb.Name));
      // Match on the verb's name containing "taakbalk" (NL) or "taskbar" (EN)
      // rather than an exact string, since the exact label is locale-specific.
      if (Pos('taakbalk', VerbName) > 0) or (Pos('taskbar', VerbName) > 0) then
      begin
        Verb.DoIt;
        Break;
      end;
    end;
  except
    // Best-effort only — swallow any failure.
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('taskbaricon') then
    TryPinToTaskbar(ExpandConstant('{app}\{#MyAppExeName}'));
end;

// Cleanup for the "Uninstallen met Drop Uninstaller" context menu entry,
// registered under HKCU by DropUninstaller.exe itself (see
// ContextMenuIntegration.cs) — removed here directly rather than calling the
// exe again, since by this point in an uninstall it may already be gone.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\exefile\shell\DropUninstall');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\lnkfile\shell\DropUninstall');
    // "Empty Recycle Bin" on Drop Uninstaller's own exe/shortcuts.
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\exefile\shell\DropUninstallEmptyBin');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\lnkfile\shell\DropUninstallEmptyBin');
    // "Start with Windows" entry of the background service (see BackgroundHost.cs).
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DropUninstaller');
  end;
end;
