// What both forms of the setup do, and their uninstallers.

function IsHeld(FileName: String; Share: Word): Boolean;
var
  Content: TFileStream;
begin
  Result := False;
  if not FileExists(FileName) then exit;
  try
    Content := TFileStream.Create(FileName, fmOpenReadWrite or Share);
    Content.Free;
  except
    Result := True;
  end;
end;

// Windows lets nobody write to the file of a program that runs. The path counts and not the name, because an OnionHop 3 and
// a copy without a setup have the same names. A scanner that only reads the file is no program that runs.
function IsInUse(FileName: String): Boolean;
begin
  Result := IsHeld(FileName, fmShareDenyNone);
end;

function WaitUntilFree(FileName: String; Seconds: Integer): Boolean;
var
  Looks: Integer;
begin
  Looks := Seconds * 5;
  while IsInUse(FileName) and (Looks > 0) do
  begin
    Sleep(200);
    Looks := Looks - 1;
  end;
  Result := not IsInUse(FileName);
end;

function CoreFile(Name: String): String;
begin
  Result := ExpandConstant('{commonpf}\OnionHop\core\{#Version}\') + Name;
end;

// Opens no window. 0 means that nothing is left to do.
function AskOnionHop(What: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{app}\{#Program}'), What, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Log(Format('%s ended with %d', [What, Code]));
  Result := Result and (Code = 0);
end;

// It undoes its connection first. An OnionHop 3 would hear the same call, so it is only made while ours is open: of all
// programs with this name only one opens a window.
function EndOnionHop: Boolean;
begin
  Result := not IsInUse(ExpandConstant('{app}\{#Program}')) or AskOnionHop('--shutdown-existing');
end;

// The uninstaller of this setup and its list.
function IsOfUninstaller(Name: String): Boolean;
begin
  Result := Pos('unins', Lowercase(Name)) = 1;
end;

// The first file that somebody has open, or nothing. Nobody may even read one, or it could not be deleted.
function HeldFile(Folder: String): String;
var
  Found: TFindRec;
  Path: String;
begin
  Result := '';
  if not FindFirst(AddBackslash(Folder) + '*', Found) then exit;
  try
    repeat
      Path := AddBackslash(Folder) + Found.Name;
      if Found.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
      begin
        if not IsOfUninstaller(Found.Name) and IsHeld(Path, fmShareExclusive) then Result := Path;
      end
      else if (Found.Name <> '.') and (Found.Name <> '..') then Result := HeldFile(Path);
    until (Result <> '') or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// Windows itself or a scanner can read a file for a moment after OnionHop has ended.
function WaitUntilAllFree(Folder: String; Seconds: Integer): Boolean;
var
  Held: String;
  Looks: Integer;
begin
  Looks := Seconds * 2;
  Held := HeldFile(Folder);
  while (Held <> '') and (Looks > 0) do
  begin
    Log('Somebody holds ' + Held);
    Sleep(500);
    Looks := Looks - 1;
    Held := HeldFile(Folder);
  end;
  Result := Held = '';
end;

// All or nothing, because half a program starts no more. The uninstaller stays: it is what removes OnionHop if this update is
// never finished.
function RemoveOldFiles: Boolean;
var
  Folder: String;
  Found: TFindRec;
  IsFolder, IsOurs: Boolean;
begin
  Folder := ExpandConstant('{app}');
  Result := WaitUntilAllFree(Folder, 20);

  // Somebody can have chosen a folder with other things in it. There the new files only replace the old ones.
  if not Result or (CompareText(ExtractFileName(Folder), '{#ExtractFileName(Folder)}') <> 0) then exit;
  if not FindFirst(AddBackslash(Folder) + '*', Found) then exit;
  try
    repeat
      IsFolder := Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0;
      IsOurs := (Found.Name <> '.') and (Found.Name <> '..') and not IsOfUninstaller(Found.Name);
      if IsOurs and not DelTree(AddBackslash(Folder) + Found.Name, IsFolder, True, True) then
      begin
        Log('Not removed: ' + Found.Name);
        Result := False;
      end;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// Without its mark the helper of any later version removes the folder too. So it is no harm if the old one still runs, for a
// copy without a setup.
procedure RemovePreviousCore;
var
  Folder: String;
begin
  Folder := ExpandConstant('{commonpf}\OnionHop\core\') + Previous;
  if (Previous = '{#Version}') or not DeleteFile(Folder + '\{#Mark}') then exit;
  if HeldFile(Folder) = '' then DelTree(Folder, True, True, True);
end;

procedure Stop(Why: String);
begin
  Log(Why);
  SuppressibleMsgBox(Why, mbError, MB_OK, IDOK);
  Abort;
end;

procedure AskWhetherToGoOn(Why: String);
begin
  Log(Why);
  if SuppressibleMsgBox(Why, mbError, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDNO then Abort;
end;

function TorOnlyRecord: String;
begin
  Result := ExpandConstant('{commonappdata}\OnionHop\tor-only-mode.json');
end;

#ifdef Preview
// An OnionHop 3 does not write who has switched the mode on.
function IsTorOnlyOfOldVersion: Boolean;
var
  Text: AnsiString;
begin
  Result := LoadStringFromFile(TorOnlyRecord, Text) and (Pos('"EnabledBy": "OnionHop 4"', String(Text)) = 0);
end;
#endif

function IsBlocked: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SOFTWARE\OnionHopBlock');
end;

// Of every user who is signed in, because whoever removes OnionHop can be another person. In these files stands what the
// proxy of Windows was before. An OnionHop that runs holds its own, and one that has undone everything leaves it empty.
function ProxyNotes: TArrayOfString;
var
  Users: TArrayOfString;
  Folder: String;
  I: Integer;
begin
  if not RegGetSubkeyNames(HKEY_USERS, '', Users) then exit;
  for I := 0 to GetArrayLength(Users) - 1 do
  begin
    if not RegQueryStringValue(HKEY_USERS, Users[I] + '\Volatile Environment', 'LOCALAPPDATA', Folder) then continue;
    if not FileExists(Folder + '\OnionHop\system-proxy-before.txt') or IsInUse(Folder + '\OnionHop\system-proxy-before.txt') then continue;
    SetArrayLength(Result, GetArrayLength(Result) + 1);
    Result[GetArrayLength(Result) - 1] := Folder + '\OnionHop\system-proxy-before.txt';
  end;
end;

function IsProxyLeft: Boolean;
var
  Notes: TArrayOfString;
  Size, I: Integer;
begin
  Result := False;
  Notes := ProxyNotes;
  for I := 0 to GetArrayLength(Notes) - 1 do
    if FileSize(Notes[I], Size) and (Size > 0) then Result := True;
end;

procedure PrepareToUninstall;
var
  CanAsk, SwitchesOff, IsUndone: Boolean;
begin
  if not EndOnionHop or not WaitUntilFree(ExpandConstant('{app}\{#Program}'), 30) then Stop(FmtMessage(CustomMessage('StillOpen'), ['{#Name}']));
  if not WaitUntilFree(CoreFile('{#Helper}'), 15) or not WaitUntilFree(CoreFile('{#Tunnel}'), 5) then Stop(CustomMessage('OtherTunnel'));

  CanAsk := FileExists(ExpandConstant('{app}\{#Program}'));
  SwitchesOff := FileExists(TorOnlyRecord);
#ifdef Preview
  if IsTorOnlyOfOldVersion then
  begin
    SuppressibleMsgBox(CustomMessage('OldTorOnly'), mbInformation, MB_OK, IDOK);
    SwitchesOff := False;
  end;
#endif
  if SwitchesOff and not (CanAsk and AskOnionHop('--disable-tor-only-mode')) then AskWhetherToGoOn(CustomMessage('TorOnlyStays'));
  if CanAsk then IsUndone := AskOnionHop('--remove-leftovers') else IsUndone := not IsBlocked;
  if not IsUndone or IsProxyLeft then AskWhetherToGoOn(CustomMessage('LeftoversStay'));
end;

// Of every user who is signed in, because the administrator can be another person.
procedure RemoveAutoStart;
var
  Users: TArrayOfString;
  Entry: String;
  I: Integer;
begin
  if not RegGetSubkeyNames(HKEY_USERS, '', Users) then exit;
  for I := 0 to GetArrayLength(Users) - 1 do
  begin
    if not RegQueryStringValue(HKEY_USERS, Users[I] + '\' + RunKey, '{#AutoStart}', Entry) then continue;
    if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Entry)) = 0 then continue;
    RegDeleteValue(HKEY_USERS, Users[I] + '\' + RunKey, '{#AutoStart}');
    RegDeleteValue(HKEY_USERS, Users[I] + '\' + RunSwitchKey, '{#AutoStart}');
  end;
end;

procedure RemoveProxyNotes;
var
  Notes: TArrayOfString;
  I: Integer;
begin
  Notes := ProxyNotes;
  for I := 0 to GetArrayLength(Notes) - 1 do
  begin
    DeleteFile(Notes[I]);
    RemoveDir(ExtractFileDir(Notes[I]));
  end;
end;

// The preview and the one that has taken the place of an OnionHop 3 can both be here.
function HasOtherSetup(Folder: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if not FindFirst(Folder + '\core\*', Found) then exit;
  try
    repeat
      Result := FileExists(Folder + '\core\' + Found.Name + '\{#Mark}');
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// The journal of the helper. While another OnionHop has a tunnel, its helper holds the file with the lock.
procedure RemoveTheRest;
var
  Folder: String;
begin
  RemoveAutoStart;
  RemoveProxyNotes;
  Folder := ExpandConstant('{commonpf}\OnionHop');
  if not IsInUse(Folder + '\helper\helper.lock') then DelTree(Folder + '\helper', True, True, True);
  RemoveDir(Folder + '\core');
  RemoveDir(Folder);
  RemoveDir(ExpandConstant('{commonappdata}\OnionHop'));
  if DirExists(Folder) and not HasOtherSetup(Folder) then SuppressibleMsgBox(FmtMessage(CustomMessage('CoreStays'), [Folder]), mbInformation, MB_OK, IDOK);
end;
