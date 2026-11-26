; MMTerminal installer (Inno Setup 6). Built by ..\build.ps1, which passes AppVersion (numeric, 1.1.10),
; DisplayVersion (v1.1.10) and SourceDir.
; Installs per user by default (no admin); the wizard offers "all users" when run with admin rights.
;
; Upgrades: every version uses the same AppId and the same folder, so installing any version replaces the
; one already there (v2.1.01 never sits next to v1.1.09) — one entry in "Installed apps", one Start menu entry.

; Technical name (install folder, exe, data folders) and the name people see ("M raised to M").
#define AppName "MMTerminal"
#define AppDisplayName "Mᴹ Terminal"
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef DisplayVersion
  #define DisplayVersion "v" + AppVersion
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

[Setup]
; Never change AppId: it is what makes each new version an upgrade of the previous one.
AppId={{7ACAA1FA-F935-4172-974E-61D5DFDE96D3}
AppName={#AppDisplayName}
AppVersion={#DisplayVersion}
AppVerName={#AppDisplayName} {#DisplayVersion}
; Numeric version in the setup .exe's file properties.
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppDisplayName}
VersionInfoProductTextVersion={#DisplayVersion}
; A reinstall/upgrade reuses the folder chosen the first time, without asking again.
UsePreviousAppDir=yes
DisableDirPage=auto
AppPublisher=Marciel Mascarello
AppCopyright=© 2026 Marciel Mascarello
VersionInfoCopyright=© 2026 Marciel Mascarello
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppDisplayName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\artifacts
OutputBaseFilename=MMTerminal-{#DisplayVersion}-setup
SetupIconFile=..\src\MMTerminal\Assets\mmterminal.ico
UninstallDisplayIcon={app}\MMTerminal.exe
UninstallDisplayName={#AppDisplayName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809+ (ConPTY).
MinVersion=10.0.17763
; Offer to close a running MMTerminal before replacing its files.
CloseApplications=yes

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
brazilianportuguese.RemoveUserData=Remover também as sessões, o cofre de senhas e as configurações do Mᴹ Terminal?
brazilianportuguese.KeepUserDataHint=Escolha "Não" para mantê-los (útil se for reinstalar).
italian.RemoveUserData=Rimuovere anche le sessioni, la cassaforte delle password e le impostazioni di Mᴹ Terminal?
italian.KeepUserDataHint=Scegli "No" per conservarli (utile se reinstallerai).
english.RemoveUserData=Also remove Mᴹ Terminal's sessions, password vault and settings?
english.KeepUserDataHint=Choose "No" to keep them (useful if you will reinstall).

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; On upgrade, clear the previous version's app files first so nothing obsolete lingers.
; User data (sessions, vault, settings) lives in %APPDATA%\MMTerminal and is not touched.
Type: filesandordirs; Name: "{app}\Web"
Type: filesandordirs; Name: "{app}\Tools"
; Shortcuts of versions before the display name became "Mᴹ Terminal".
Type: files; Name: "{autoprograms}\MMTerminal.lnk"
Type: files; Name: "{autodesktop}\MMTerminal.lnk"

[Registry]
; The app shows its UI in the language chosen here (until the user picks another one in the app).
Root: HKCU; Subkey: "Software\MMTerminal"; ValueType: string; ValueName: "Language"; ValueData: "{language}"; Flags: uninsdeletevalue uninsdeletekeyifempty
[Files]
; The portable marker and any test data must never reach an installed copy.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "portable.flag,Data\*"

[Icons]
; Directly in the Start menu list (one app, one entry), not inside a folder.
Name: "{autoprograms}\{#AppDisplayName}"; Filename: "{app}\MMTerminal.exe"
Name: "{autodesktop}\{#AppDisplayName}"; Filename: "{app}\MMTerminal.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MMTerminal.exe"; Description: "{cm:LaunchProgram,{#AppDisplayName}}"; Flags: nowait postinstall skipifsilent

[Code]
{ Sessions, vault and settings live outside the install folder, so a reinstall keeps them.
  On uninstall, ask whether to remove them too. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir, CacheDir: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  DataDir := ExpandConstant('{userappdata}\MMTerminal');
  CacheDir := ExpandConstant('{localappdata}\MMTerminal');
  if not DirExists(DataDir) and not DirExists(CacheDir) then Exit;
  if UninstallSilent then Exit;
  if MsgBox(CustomMessage('RemoveUserData') + #13#10#13#10 +
            DataDir + #13#10#13#10 +
            CustomMessage('KeepUserDataHint'),
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    DelTree(DataDir, True, True, True);
    DelTree(CacheDir, True, True, True);
  end;
end;
