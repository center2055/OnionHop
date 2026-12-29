// Only for the setup that takes the place of an OnionHop 3.

function WTSQuerySessionInformation(Server: DWORD; Session: DWORD; What: Integer; var Text: DWORD; var Bytes: DWORD): Boolean;
external 'WTSQuerySessionInformationW@wtsapi32.dll stdcall';
procedure WTSFreeMemory(Text: DWORD);
external 'WTSFreeMemory@wtsapi32.dll stdcall';
function CopyText(Target: String; Source: DWORD; Size: Integer): DWORD;
external 'lstrcpynW@kernel32.dll stdcall';

// The name of the user who sits at the computer. Empty: nobody does, as when an administrator installs from afar.
function SignedInUser: String;
var
  Text, Bytes: DWORD;
begin
  Result := '';
  if not WTSQuerySessionInformation(0, $FFFFFFFF, 5, Text, Bytes) then exit;
  Result := StringOfChar(#0, Bytes div 2 + 1);
  CopyText(Result, Text, Bytes div 2 + 1);
  WTSFreeMemory(Text);
  Result := Copy(Result, 1, Pos(#0, Result) - 1);
end;

// OnionHop 3 lies in the folder of one user, and so does its successor. If Windows has asked for the password of another
// person, all folders here are the ones of that person.
function IsForThisUser: Boolean;
var
  User: String;
begin
  User := SignedInUser;
  Result := (User = '') or (CompareText(User, GetUserNameString) = 0);
  if not Result then SuppressibleMsgBox(FmtMessage(CustomMessage('OtherUser'), [User, GetUserNameString]), mbError, MB_OK, IDOK);
end;

function IsOldVersion: Boolean;
begin
  Result := (Pos('3.', Previous) = 1) and (Pos('3.99', Previous) <> 1);
end;

// OnionHop 3 writes its files with one entry in each line.
function OldFileSays(FileName, Text: String): Boolean;
var
  Content: AnsiString;
begin
  Result := LoadStringFromFile(ExpandConstant('{userappdata}\OnionHop\') + FileName, Content) and (Pos(Text, String(Content)) > 0);
end;

// Without an answer, as in a silent update, the old version stays: nobody loses an onion service without a word.
function MayReplaceOldVersion: Boolean;
var
  InUse: String;
begin
  Result := True;
  if not IsOldVersion then exit;
  if OldFileSays('onion-services.json', '"Enabled": true') then InUse := InUse + CustomMessage('OnionServices') + #13#10;
  if OldFileSays('settings.json', '"SnowflakeProxyAutoStart": true') then InUse := InUse + CustomMessage('Volunteering') + #13#10;
  if OldFileSays('settings.json', '"SelectedBridgeType": "dnstt"') then InUse := InUse + CustomMessage('Dnstt') + #13#10;
  if InUse = '' then exit;
  Log('In use: ' + InUse);
  Result := SuppressibleMsgBox(FmtMessage(CustomMessage('NotYet'), [InUse]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

// The tunnel program of OnionHop 3 lets itself in through the firewall, and nothing takes that back.
procedure RemoveTunnelRule;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\netsh.exe'), ExpandConstant('advfirewall firewall delete rule name="sing-tun ({localappdata}\OnionHop\vpn\sing-box.exe)"'), '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// They start OnionHop with administrator rights at every logon, one for each user, and they are hidden.
function LogonTasks(Root: Variant): TArrayOfString;
var
  Tasks, Task: Variant;
  Name: String;
  Count, I: Integer;
begin
  // 1: the hidden ones too.
  Tasks := Root.GetTasks(1);
  Count := Tasks.Count;
  for I := 1 to Count do
  begin
    Task := Tasks.Item(I);
    Name := Task.Name;
    if Pos('OnionHop Persistent Admin Helper ', Name) <> 1 then continue;
    SetArrayLength(Result, GetArrayLength(Result) + 1);
    Result[GetArrayLength(Result) - 1] := Name;
  end;
end;

// Whether they are gone is looked up again, because OnionHop 3 took a refusal for "there is none".
function RemoveLogonTasks: Boolean;
var
  Service, Root, Task: Variant;
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  try
    Service := CreateOleObject('Schedule.Service');
    Service.Connect();
    Root := Service.GetFolder('\');
    Names := LogonTasks(Root);
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      Task := Root.GetTask(Names[I]);
      Task.Stop(0);
      Root.DeleteTask(Names[I], 0);
    end;
    Result := GetArrayLength(LogonTasks(Root)) = 0;
  except
    Log(GetExceptionMessage);
  end;
end;
