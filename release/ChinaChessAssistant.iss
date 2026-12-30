#ifndef AppVersion
  #define AppVersion "1.0.55"
#endif

#ifndef PublishDir
  #define PublishDir "..\bin\Release\net8.0-windows\win-x64\publish"
#endif

#ifndef ArtifactDir
  #define ArtifactDir "..\artifacts"
#endif

#ifndef RuntimeInstallerPath
  #define RuntimeInstallerPath "..\net8\windowsdesktop-runtime-8.0.34-win-x64.exe"
#endif

#ifndef RuntimeInstallerName
  #define RuntimeInstallerName "windowsdesktop-runtime-8.0.34-win-x64.exe"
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
Source: "{#RuntimeInstallerPath}"; DestDir: "{tmp}"; DestName: "{#RuntimeInstallerName}"; Flags: dontcopy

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
  RuntimeRestartRequired: Boolean;

function IsDotNet8DesktopRuntimeInstalled(): Boolean;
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
       AddBackslash(DotNetRoot) + 'shared\Microsoft.WindowsDesktop.App\8.0.*',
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
var
  RuntimeInstallerPath: string;
  ResultCode: Integer;
begin
  Result := '';
  NeedsRestart := False;
  if IsDotNet8DesktopRuntimeInstalled() then
    Exit;

  if MsgBox(
       '未检测到 .NET 8 桌面运行环境。安装主程序前需要先安装此运行环境，系统可能会显示管理员权限确认。现在安装吗？',
       mbConfirmation, MB_YESNO) <> IDYES then
  begin
    Result := '.NET 8 桌面运行环境尚未安装，无法继续安装象棋助手。';
    Exit;
  end;

  ExtractTemporaryFile('{#RuntimeInstallerName}');
  RuntimeInstallerPath := ExpandConstant('{tmp}\{#RuntimeInstallerName}');
  if not Exec(
       RuntimeInstallerPath,
       '/install /passive /norestart',
       '',
       SW_SHOWNORMAL,
       ewWaitUntilTerminated,
       ResultCode) then
  begin
    Result := '无法启动 .NET 8 桌面运行环境安装程序。';
    Exit;
  end;

  if (ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1641) and
     not IsDotNet8DesktopRuntimeInstalled() then
  begin
    Result := Format('.NET 8 桌面运行环境安装失败，安装程序退出代码：%d。', [ResultCode]);
    Exit;
  end;

  if (ResultCode = 3010) or (ResultCode = 1641) then
  begin
    NeedsRestart := True;
    RuntimeRestartRequired := True;
    Exit;
  end;
  if not IsDotNet8DesktopRuntimeInstalled() then
    Result := '.NET 8 桌面运行环境安装后仍未检测到，请完成系统重启后重新运行安装程序。';
end;

function CanLaunchApplication(): Boolean;
begin
  Result := not RuntimeRestartRequired;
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
