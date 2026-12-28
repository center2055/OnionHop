// What both forms of the setup do, and their uninstallers.

// Windows lets nobody write to the file of a program that runs. The path counts and not the name, because an OnionHop 3 and
// a copy without a setup have the same names.
function IsInUse(FileName: String): Boolean;
var
  Content: TFileStream;
begin
  Result := False;
  if not FileExists(FileName) then exit;
  try
    Content := TFileStream.Create(FileName, fmOpenReadWrite or fmShareExclusive);
    Content.Free;
  except
    Result := True;
  end;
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

#ifdef Preview
// Whether an OnionHop 3 with a setup is open.
function IsOldVersionOpen: Boolean;
var
  Folder: String;
begin
  Result := RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#OldId}_is1', 'InstallLocation', Folder)
    and IsInUse(AddBackslash(Folder) + '{#Program}');
end;
#endif

// It undoes its connection first. An OnionHop that is not the one of this setup would hear the same call, so it is only
// made while ours is open. Ours and an OnionHop 3 are never both open, unless one of them hangs.
function EndOnionHop: Boolean;
begin
  Result := not IsInUse(ExpandConstant('{app}\{#Program}'));
  if Result then exit;
#ifdef Preview
  if IsOldVersionOpen then exit;
#endif
  Result := AskOnionHop('--shutdown-existing');
end;

function AreFree(Folder: String): Boolean;
var
  Found: TFindRec;
begin
  Result := True;
  if not FindFirst(AddBackslash(Folder) + '*', Found) then exit;
  try
    repeat
      if (Found.Name = '.') or (Found.Name = '..') then continue;
      if Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then Result := AreFree(AddBackslash(Folder) + Found.Name)
      else Result := not IsInUse(AddBackslash(Folder) + Found.Name);
    until not Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// All or nothing, because half a program starts no more. The uninstaller stays: it is what removes OnionHop if this update is
// never finished.
function RemoveOldFiles: Boolean;
var
  Folder: String;
  Found: TFindRec;
begin
  Folder := ExpandConstant('{app}');
  Result := AreFree(Folder);

  // Somebody can have chosen a folder with other things in it. There the new files only replace the old ones.
  if not Result or (CompareText(ExtractFileName(Folder), '{#ExtractFileName(Folder)}') <> 0) then exit;
  if not FindFirst(AddBackslash(Folder) + '*', Found) then exit;
  try
    repeat
      if (Found.Name = '.') or (Found.Name = '..') or (Pos('unins', Lowercase(Found.Name)) = 1) then continue;
      if not DelTree(AddBackslash(Folder) + Found.Name, True, True, True) then Result := False;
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
  if AreFree(Folder) then DelTree(Folder, True, True, True);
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

procedure PrepareToUninstall;
var
  CanAsk, SwitchesOff: Boolean;
begin
  if not EndOnionHop or not WaitUntilFree(ExpandConstant('{app}\{#Program}'), 15) then Stop(FmtMessage(CustomMessage('StillOpen'), ['{#Name}']));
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
  if CanAsk then CanAsk := AskOnionHop('--remove-leftovers') else CanAsk := not IsBlocked;
  if not CanAsk then AskWhetherToGoOn(CustomMessage('LeftoversStay'));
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

// The journal of the helper. While another OnionHop has a tunnel, its helper holds the file with the lock.
procedure RemoveTheRest;
var
  Folder: String;
begin
  RemoveAutoStart;
  Folder := ExpandConstant('{commonpf}\OnionHop');
  if not IsInUse(Folder + '\helper\helper.lock') then DelTree(Folder + '\helper', True, True, True);
  RemoveDir(Folder + '\core');
  RemoveDir(Folder);
  RemoveDir(ExpandConstant('{commonappdata}\OnionHop'));
  RemoveDir(ExpandConstant('{localappdata}\OnionHop'));
  if DirExists(Folder) then SuppressibleMsgBox(FmtMessage(CustomMessage('CoreStays'), [Folder]), mbInformation, MB_OK, IDOK);
end;
