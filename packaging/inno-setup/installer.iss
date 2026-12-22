; Android Utility - Inno Setup 6 Installer Script
; Packages the self-contained .NET 10 + WinUI 3 (Windows App SDK) x64 application

#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif

#ifndef RuntimeId
  #define RuntimeId "win-x64"
#endif

#ifndef PublishDir
  #define PublishDir "..\..\artifacts\staging\installer-win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\..\artifacts\releases"
#endif

#ifndef IconFile
  #define IconFile "..\..\src\AndroidUtility.App\Assets\app.ico"
#endif

#define MyAppName "Android Utility"
#define MyAppPublisher "Android Utility"
#define MyAppURL "https://developer.android.com/tools/adb"
#define MyAppExeName "AndroidUtility.exe"

[Setup]
; Stable AppId ensures clean in-place upgrades from v1.x/v2.x and preserves user settings
AppId={{6D2F7A4E-8C91-4B78-A64A-44C21E18F901}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\AndroidUtility
DefaultGroupName={#MyAppName}
DisableDirPage=no
DisableProgramGroupPage=auto
UsePreviousAppDir=yes
UsePreviousGroup=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=AndroidUtility-{#MyAppVersion}-{#RuntimeId}-setup
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
; WinUI 3 / Windows App SDK requires Windows 10 1809 (build 17763) or later (x64)
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Self-contained .NET 10 + Windows App SDK payload (excludes portable.mode so installed mode uses %LOCALAPPDATA%\AndroidUtility)
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "portable.mode,*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\README.md"; DestDir: "{app}"; DestName: "README.md"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  userDataDir: String;
begin
  // Preserve user settings, metadata cache & managed tools unless the user explicitly chooses to delete them
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
  begin
    userDataDir := ExpandConstant('{localappdata}\AndroidUtility');
    if DirExists(userDataDir) then
    begin
      if MsgBox(
        'Do you also want to remove your saved Android Utility settings, metadata cache, and any application-managed scrcpy copy located in:' + #13#10 +
        userDataDir + #13#10 + #13#10 +
        'Click "No" (recommended) to keep your settings for future upgrades or reinstalls.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(userDataDir, True, True, True);
      end;
    end;
  end;
end;
