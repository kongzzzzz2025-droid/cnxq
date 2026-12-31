#ifndef AppVersion
  #define AppVersion "1.0.63"
#endif

#ifndef PublishDir
  #define PublishDir "..\bin\Release\net10.0-windows\win-x64\publish"
#endif

#ifndef ArtifactDir
  #define ArtifactDir "..\artifacts"
#endif

[Setup]
AppId={{A21A06CA-A751-4F47-A4C4-6B6935B1D0DF}
AppName=象棋助手 · XQ Sight
AppVersion={#AppVersion}
AppPublisher=XQ Sight
DefaultDirName=D:\ChinaChessXQ
UsePreviousAppDir=no
DefaultGroupName=象棋助手 · XQ Sight
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#ArtifactDir}
OutputBaseFilename=ChinaChessAssistant-{#AppVersion}-Setup
SetupIconFile=..\Assets\ChinaChessAssistant.ico
UninstallDisplayIcon={app}\ChinaChessAssistant.exe
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
Uninstallable=yes
AppMutex=Local\ChinaChessAssistant

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "startup"; Description: "Start the assistant when I sign in to Windows"; GroupDescription: "Startup:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "ChinaChessUpdater.exe;release-manifest.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\ChinaChessUpdater.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\release-manifest.json"; DestDir: "{app}\Data\Updates"; DestName: "installed-manifest.json"; Flags: ignoreversion

[Dirs]
Name: "{app}\Data"; Permissions: users-modify
Name: "{app}\Data\Updates"; Permissions: users-modify

[UninstallDelete]
Type: files; Name: "{app}\ChinaChessAssistant.exe"

[Icons]
Name: "{userdesktop}\象棋助手.lnk"; Filename: "{app}\ChinaChessAssistant.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\象棋助手.lnk"; Filename: "{app}\ChinaChessAssistant.exe"; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{app}\ChinaChessAssistant.exe"; Description: "Launch 象棋助手 · XQ Sight"; Flags: postinstall nowait; Check: CanLaunchApplication

[Code]
const
  ExistingInstallRegKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A21A06CA-A751-4F47-A4C4-6B6935B1D0DF}_is1';

var
  ForcedUpdate: Boolean;

function IsDotNet10DesktopRuntimeInstalled(): Boolean;
var
  DotNetRoot: string;
  FindRec: TFindRec;
begin
  DotNetRoot := ExpandConstant('{pf64}\dotnet');
  RegQueryStringValue(
    HKLM64,
    'SOFTWARE\dotnet\Setup\InstalledVersions\x64',
    'InstallLocation',
    DotNetRoot);
  Result := False;
  if FindFirst(
       AddBackslash(DotNetRoot) + 'shared\Microsoft.WindowsDesktop.App\10.0.*',
       FindRec) then
  begin
    try
      repeat
        if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and
           FileExists(
             AddBackslash(DotNetRoot) +
             'shared\Microsoft.WindowsDesktop.App\' +
             FindRec.Name + '\PresentationFramework.dll') then
        begin
          Result := True;
          break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  ForcedUpdate := ExpandConstant('{param:FORCEUPDATE|0}') = '1';
  if ForcedUpdate then
    Exit;
  if RegKeyExists(HKCU, ExistingInstallRegKey) or
     RegKeyExists(HKLM, ExistingInstallRegKey) then
    Result := MsgBox('检测到已安装版本。安装向导默认使用 D:\ChinaChessXQ。若要更新其他目录中的现有安装，请在下一步选择其原目录；否则原位置的程序文件会保留。用户设置和校正数据会保留。是否继续？',
      mbConfirmation, MB_YESNO) = IDYES
  else if not DirExists('D:\') then
    MsgBox('The default installation drive D: is not available. Use Browse on the next page to choose another folder.',
      mbInformation, MB_OK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  NeedsRestart := False;
  if WizardSilent and not IsDotNet10DesktopRuntimeInstalled() then
    Result := '.NET 10 Windows Desktop Runtime is required for silent installation. Install it from https://dotnet.microsoft.com/download/dotnet/10.0, then run Setup again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ErrorCode: Integer;
begin
  if (CurStep <> ssPostInstall) or IsDotNet10DesktopRuntimeInstalled() or WizardSilent then
    Exit;

  if MsgBox(
       '.NET 10 Windows Desktop Runtime 尚未安装。象棋助手已经安装，但暂时无法启动。请打开微软官方下载页面，手动下载并安装 .NET 10 Desktop Runtime（x64）后再启动助手。现在打开下载页面吗？',
       mbConfirmation, MB_YESNO) <> IDYES then
    Exit;

  if not ShellExec(
       'open',
       'https://dotnet.microsoft.com/download/dotnet/10.0',
       '',
       '',
       SW_SHOWNORMAL,
       ewNoWait,
       ErrorCode) then
    MsgBox(
      '无法自动打开微软下载页面。请在浏览器中访问：https://dotnet.microsoft.com/download/dotnet/10.0',
      mbError, MB_OK);
end;

function CanLaunchApplication(): Boolean;
begin
  Result := IsDotNet10DesktopRuntimeInstalled();
end;

procedure InitializeWizard();
begin
  if ForcedUpdate then
  begin
    WizardForm.CancelButton.Enabled := False;
    WizardForm.BorderIcons := WizardForm.BorderIcons - [biSystemMenu];
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if ForcedUpdate then
  begin
    Cancel := False;
    Confirm := False;
  end;
end;
