#ifndef AppVersion
  #error AppVersion required
#endif
[Setup]
AppId=GPTManager.Dvoenie
AppName=GPT Manager
AppVersion={#AppVersion}
AppPublisher=Dvoenie
AppPublisherURL=https://github.com/Dvoenie/GptManager
#ifdef SmokeTest
DefaultDirName={tmp}\GPTManager-Test
#else
DefaultDirName={localappdata}\Programs\GPT Manager
#endif
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0
SetupIconFile=assets\GptManager.ico
UninstallDisplayIcon={app}\GptManager.exe
OutputBaseFilename=GPT-Manager-Setup-x64
OutputDir=.
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
#ifdef SmokeTest
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
#else
AppMutex=Local\GptManagerDesktop
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "GptManager.exe"; DestDir: "{app}"
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion

#ifndef SmokeTest
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{autoprograms}\GPT Manager"; Filename: "{app}\GptManager.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\GPT Manager"; Filename: "{app}\GptManager.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\GptManager.exe"; Description: "{cm:LaunchProgram,GPT Manager}"; Flags: nowait postinstall skipifsilent unchecked
#endif

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  SettingsDir: String;
  LanguageFile: String;
begin
  if CurStep = ssPostInstall then
  begin
    SettingsDir := ExpandConstant('{app}\Data');
    LanguageFile := SettingsDir + '\language.txt';
    if (ActiveLanguage = 'english') and not FileExists(LanguageFile) and
       not FileExists(SettingsDir + '\accounts.xml') then
      if ForceDirectories(SettingsDir) then
        SaveStringToFile(LanguageFile, 'en', False);
  end;
end;

function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= 528040);
  if not Result then
    MsgBox('Microsoft .NET Framework 4.8+', mbError, MB_OK);
end;

#ifndef SmokeTest
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Entry: String;
  Key: String;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, Key, 'GptManager', Entry) then
    if CompareText(Entry, ExpandConstant('"{app}\GptManager.exe"')) = 0 then
      RegDeleteValue(HKCU, Key, 'GptManager');
end;
#endif
