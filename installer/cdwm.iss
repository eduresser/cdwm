; Compile with: ISCC.exe /DAppVersion=x.y.z /DPublishDir=<folder holding cdwm.exe> installer\cdwm.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\src\Cdwm.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
#endif

#define TaskName "CosmicDWM"

[Setup]
AppId={{A7E9728A-730A-457C-A0FD-0CF37AD31CAE}
AppName=CosmicDWM
AppVersion={#AppVersion}
AppVerName=CosmicDWM {#AppVersion}
AppPublisher=eduresser
AppPublisherURL=https://github.com/eduresser/cdwm
PrivilegesRequired=admin
DefaultDirName={autopf}\CosmicDWM
DisableDirPage=auto
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
UninstallDisplayName=CosmicDWM
UninstallDisplayIcon={app}\cdwm.exe
LicenseFile=..\LICENSE
SetupIconFile=..\assets\icons\cdwm.ico
CloseApplications=no
RestartApplications=no
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputBaseFilename=CosmicDWM-Setup-{#AppVersion}

[Files]
Source: "{#PublishDir}\cdwm.exe"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: RegisterLogonTask
Source: "logon-task.xml"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\CosmicDWM"; Filename: "{app}\cdwm.exe"

[Run]
; A tray app starts on its own once installed, like at every logon; there is nothing to show on a finish page.
Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN ""{#TaskName}"""; StatusMsg: "Starting CosmicDWM..."; Flags: nowait runhidden

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""{#TaskName}"" /F"; RunOnceId: "DeleteLogonTask"; Flags: runhidden

[Code]
const
  WTS_CURRENT_SERVER_HANDLE = 0;
  WTSUserName = 5;
  WTSDomainName = 7;
  NoConsoleSession = $FFFFFFFF;

function WTSGetActiveConsoleSessionId: DWORD;
  external 'WTSGetActiveConsoleSessionId@kernel32.dll stdcall';
function WTSQuerySessionInformation(Server: UINT_PTR; SessionId: DWORD; InfoClass: Integer;
  var Buffer: UINT_PTR; var BytesReturned: DWORD): BOOL;
  external 'WTSQuerySessionInformationW@wtsapi32.dll stdcall';
procedure WTSFreeMemory(Memory: UINT_PTR);
  external 'WTSFreeMemory@wtsapi32.dll stdcall';
function lstrlenW(Text: UINT_PTR): Integer;
  external 'lstrlenW@kernel32.dll stdcall';
function lstrcpynW(Target: String; Source: UINT_PTR; MaxLength: Integer): UINT_PTR;
  external 'lstrcpynW@kernel32.dll stdcall';

function IsCdwmRunning: Boolean;
var
  Locator, Service, Processes: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Service.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name = ''cdwm.exe''');
    Result := Processes.Count > 0;
  except
    Log('Could not query running processes: ' + GetExceptionMessage);
  end;
end;

{ Quits the running instance politely, then makes sure no cdwm.exe keeps the file locked. }
procedure StopCdwm;
var
  Exe: String;
  ResultCode, Waited: Integer;
begin
  Exe := ExpandConstant('{app}\cdwm.exe');
  if FileExists(Exe) then
  begin
    if not Exec(Exe, '--quit', '', SW_HIDE, ewNoWait, ResultCode) then
      Log('Could not run cdwm.exe --quit: ' + SysErrorMessage(ResultCode));
    Waited := 0;
    while IsCdwmRunning and (Waited < 5000) do
    begin
      Sleep(250);
      Waited := Waited + 250;
    end;
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM cdwm.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function QuerySessionString(SessionId: DWORD; InfoClass: Integer): String;
var
  Buffer: UINT_PTR;
  Bytes: DWORD;
  Chars: Integer;
begin
  Result := '';
  Buffer := 0;
  if not WTSQuerySessionInformation(WTS_CURRENT_SERVER_HANDLE, SessionId, InfoClass, Buffer, Bytes) then
    Exit;
  try
    Chars := lstrlenW(Buffer);
    if Chars > 0 then
    begin
      Result := StringOfChar(' ', Chars);
      lstrcpynW(Result, Buffer, Chars + 1);
    end;
  finally
    WTSFreeMemory(Buffer);
  end;
end;

{ The elevating account may be an administrator typing credentials over the shoulder of a
  standard user; the task must belong to whoever owns the console session (its Explorer). }
function InteractiveUser: String;
var
  SessionId: DWORD;
  User, Domain: String;
begin
  Result := '';
  SessionId := WTSGetActiveConsoleSessionId;
  if SessionId = NoConsoleSession then
    Exit;
  User := QuerySessionString(SessionId, WTSUserName);
  Domain := QuerySessionString(SessionId, WTSDomainName);
  if User = '' then
    Exit;
  if Domain = '' then
    Result := User
  else
    Result := Domain + '\' + User;
end;

function XmlEscape(Value: String): String;
begin
  Result := Value;
  StringChangeEx(Result, '&', '&amp;', True);
  StringChangeEx(Result, '<', '&lt;', True);
  StringChangeEx(Result, '>', '&gt;', True);
end;

{ schtasks /XML expects UTF-16 LE with a byte order mark; ADODB's "unicode" charset writes exactly that. The stream
  is a text stream by default; its Type property cannot be named here (reserved word in Pascal Script). }
procedure SaveUtf16File(const FileName, Text: String);
var
  Stream: Variant;
begin
  Stream := CreateOleObject('ADODB.Stream');
  Stream.Charset := 'unicode';
  Stream.Open;
  Stream.WriteText(Text);
  Stream.SaveToFile(FileName, 2);
  Stream.Close;
end;

procedure RegisterLogonTask;
var
  User, XmlPath: String;
  Template: AnsiString;
  Xml: String;
  ResultCode: Integer;
begin
  User := InteractiveUser;
  if User = '' then
    User := GetUserNameString;
  Log('Registering the logon task for ' + User);

  ExtractTemporaryFile('logon-task.xml');
  if not LoadStringFromFile(ExpandConstant('{tmp}\logon-task.xml'), Template) then
    RaiseException('Could not read the logon task definition.');
  Xml := String(Template);
  StringChangeEx(Xml, '__CDWM_USER__', XmlEscape(User), True);
  StringChangeEx(Xml, '__CDWM_EXE__', XmlEscape(ExpandConstant('{app}\cdwm.exe')), True);

  XmlPath := ExpandConstant('{tmp}\cdwm-logon-task.xml');
  SaveUtf16File(XmlPath, Xml);

  if not Exec(ExpandConstant('{sys}\schtasks.exe'),
    '/Create /TN "{#TaskName}" /XML "' + XmlPath + '" /F',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    RaiseException('Could not register the CosmicDWM logon task (schtasks exit code '
      + IntToStr(ResultCode) + '). Without it CosmicDWM would run without administrator rights, '
      + 'so the installation was cancelled.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopCdwm;
  Result := '';
end;

{ A running instance gives the taskbar option back when it quits; this covers a crashed or stopped one. }
procedure RestoreTaskbar;
var
  ResultCode: Integer;
begin
  if not Exec(ExpandConstant('{app}\cdwm.exe'), '--restore-taskbar', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('Could not run cdwm.exe --restore-taskbar: ' + SysErrorMessage(ResultCode))
  else if ResultCode <> 0 then
    Log('cdwm.exe --restore-taskbar exited with code ' + IntToStr(ResultCode));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopCdwm;
    RestoreTaskbar;
  end;
end;
