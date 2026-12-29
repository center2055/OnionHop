; The setup of OnionHop for Windows, two forms from one script:
;   preview (/DPreview): a program of its own beside an OnionHop 3, of which it changes nothing
;   real: takes the place of an OnionHop 3, with its id, folder and names
; build.ps1 starts it with the tested folder of the window. The names stand in src/OnionHop.Core/Contracts.cs too, and a test
; compares both.
#ifndef Version
  #error build.ps1 gives App and Version.
#endif

#define Program "OnionHopV3.exe"
#define Helper "OnionHopHelper.exe"
#define Tunnel "sing-box.exe"
#define Mark "of-the-setup.txt"
#define Id "{A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}"
#define Name "OnionHop V3"
#define Folder "{localappdata}\Programs\OnionHop V3"
#define Shortcut "{group}\OnionHop V3"
#define DesktopShortcut "{userdesktop}\OnionHop V3"
#define SetupFile "OnionHop-Setup-v3"
#define AutoStart "OnionHop"
#ifdef Preview
  #define Id "{70F32110-E37B-4D89-AE05-815C6C28AB06}"
  #define Name "OnionHop Preview"
  #define Folder "{commonpf}\OnionHop Preview"
  #define Shortcut "{commonprograms}\OnionHop Preview"
  #define DesktopShortcut "{commondesktop}\OnionHop Preview"
  #define SetupFile "OnionHop-Preview-Setup-" + Version
  #define AutoStart "OnionHop-preview"
#endif

[Setup]
AppId={{#Id}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=center2055
AppPublisherURL=https://github.com/center2055/OnionHop
VersionInfoVersion={#Version}
DefaultDirName={#Folder}
DefaultGroupName={#Name}
DisableProgramGroupPage=yes
#ifdef Preview
; Its programs run with administrator rights, so nobody else may write into their folder.
DisableDirPage=yes
#endif
OutputBaseFilename={#SetupFile}
SetupIconFile=..\..\src\OnionHop.App\Assets\OnionHop.ico
UninstallDisplayIcon={app}\{#Program}
UninstallDisplayName={#Name}
WizardStyle=modern
ShowLanguageDialog=auto
Compression=lzma2/max
SolidCompression=yes
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UsedUserAreasWarning=no
; OnionHop has to undo its connection before it ends, so the script below asks it itself.
CloseApplications=no
RestartIfNeededByRun=no
; In the list of an OnionHop 3 stand commands that end every OnionHop on the computer by force.
UninstallLogMode=overwrite
; A signed release names its tool with /DSignToolName and the command behind it with /S.
#ifdef SignToolName
SignTool={#SignToolName}
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

#include "words.iss"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

; The list of the uninstaller begins anew with each update, and then only this makes it remove folders that were there before.
[Dirs]
Name: "{app}"; Flags: uninsalwaysuninstall
Name: "{commonpf}\OnionHop"; Flags: uninsalwaysuninstall
Name: "{commonpf}\OnionHop\core"; Flags: uninsalwaysuninstall
Name: "{commonpf}\OnionHop\core\{#Version}"; Flags: uninsalwaysuninstall

; What runs with administrator rights lies only where nobody else can write.
[Files]
Source: "{#App}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml,\{#Helper},\vpn"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\..\LICENSE"; DestDir: "{app}\licences"; DestName: "onionhop.txt"; Flags: ignoreversion
Source: "{#App}\{#Helper}"; DestDir: "{commonpf}\OnionHop\core\{#Version}"; Flags: ignoreversion
Source: "{#App}\vpn\{#Tunnel}"; DestDir: "{commonpf}\OnionHop\core\{#Version}"; Flags: ignoreversion
Source: "{#Mark}"; DestDir: "{commonpf}\OnionHop\core\{#Version}"; Flags: ignoreversion

; Whoever does not want it any more has it gone with the next update.
[InstallDelete]
Type: files; Name: "{#DesktopShortcut}.lnk"

[Icons]
Name: "{#Shortcut}"; Filename: "{app}\{#Program}"
Name: "{#DesktopShortcut}"; Filename: "{app}\{#Program}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Program}"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Id}_is1';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunSwitchKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

var
  // What this setup has installed before. Empty: nothing.
  Previous: String;

#include "common.iss"
#ifndef Preview
  #include "old-version.iss"
#endif

function InitializeSetup: Boolean;
begin
  if not RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Previous) then Previous := '';
#ifdef Preview
  Result := True;
#else
  Result := IsForThisUser and MayReplaceOldVersion;
#endif
end;

// Every step is looked at before the next one, and nothing was copied yet. The answer is shown, and then setup ends.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not EndOnionHop then Result := FmtMessage(CustomMessage('StillOpen'), ['{#Name}'])
#ifndef Preview
  else if not RemoveLogonTasks then Result := CustomMessage('TaskStays')
#endif
  else if not WaitUntilFree(ExpandConstant('{app}\{#Program}'), 30) then Result := FmtMessage(CustomMessage('StillOpen'), ['{#Name}'])
  else if not WaitUntilFree(CoreFile('{#Helper}'), 15) or not WaitUntilFree(CoreFile('{#Tunnel}'), 5) then Result := CustomMessage('OtherTunnel')
  else if not RemoveOldFiles then Result := FmtMessage(CustomMessage('FilesStay'), ['{#Name}']);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then RemovePreviousCore;
#ifndef Preview
  if (CurStep = ssPostInstall) and IsOldVersion then RemoveTunnelRule;
#endif
end;

// Before the first file is gone: only OnionHop itself can lift its block and switch off the Tor-only mode.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then PrepareToUninstall;
  if CurUninstallStep = usPostUninstall then RemoveTheRest;
end;
