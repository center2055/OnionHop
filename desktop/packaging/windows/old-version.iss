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
  Uses: String;
begin
  Result := True;
  if not IsOldVersion then exit;
  if OldFileSays('onion-services.json', '"Enabled": true') then Uses := Uses + CustomMessage('OnionServices') + #13#10;
  if OldFileSays('settings.json', '"SnowflakeProxyAutoStart": true') then Uses := Uses + CustomMessage('Volunteering') + #13#10;
  if OldFileSays('settings.json', '"SelectedBridgeType": "dnstt"') then Uses := Uses + CustomMessage('Dnstt') + #13#10;
  if Uses = '' then exit;
  Log('In use: ' + Uses);
  Result := SuppressibleMsgBox(FmtMessage(CustomMessage('NotYet'), [Uses]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

// It starts OnionHop with administrator rights at every logon, one for each user.
function IsLogonTask(Task: Variant): Boolean;
begin
  Result := Pos('OnionHop Persistent Admin Helper ', Task.Name) = 1;
end;

// Whether they are gone is looked up again, because OnionHop 3 took a refusal for "there is none".
function RemoveLogonTasks: Boolean;
var
  Service, Root, Tasks, Task: Variant;
  I: Integer;
begin
  Result := False;
  try
    Service := CreateOleObject('Schedule.Service');
    Service.Connect();
    Root := Service.GetFolder('\');
    // 1: the hidden ones too, and these are hidden.
    Tasks := Root.GetTasks(1);
    for I := 1 to Tasks.Count do
    begin
      Task := Tasks.Item(I);
      if not IsLogonTask(Task) then continue;
      Task.Stop(0);
      Root.DeleteTask(Task.Name, 0);
    end;

    Result := True;
    Tasks := Root.GetTasks(1);
    for I := 1 to Tasks.Count do if IsLogonTask(Tasks.Item(I)) then Result := False;
  except
    Log(GetExceptionMessage);
  end;
end;
