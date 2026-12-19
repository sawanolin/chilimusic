#ifndef AppVersion
#define AppVersion "1.4.3"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist"
#endif
#ifndef OutputDir
  #define OutputDir "..\release"
#endif
#define Payload AddBackslash(SourceDir)

[Setup]
AppId={{65F4E2E7-51E4-46CF-A8A7-10D1406357F4}
AppName=chilimusic
AppVersion={#AppVersion}
AppPublisher=Chili
AppPublisherURL=https://github.com/sawanolin/chilimusic
AppSupportURL=https://github.com/sawanolin/chilimusic/issues
AppUpdatesURL=https://github.com/sawanolin/chilimusic/releases/latest
DefaultDirName={code:DefaultInstallDirectory}
DefaultGroupName=chilimusic
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
DisableProgramGroupPage=yes
DisableWelcomePage=no
UsePreviousAppDir=yes
DisableDirPage=no
AlwaysShowDirOnReadyPage=yes
UsePreviousTasks=yes
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\src\Resources\player.ico
UninstallDisplayIcon={app}\chilimusic.exe
OutputDir={#OutputDir}
OutputBaseFilename=chilimusic-{#AppVersion}-setup-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic windows11
WizardSizePercent=110
WizardResizable=yes
VersionInfoDescription=chilimusic 安装程序
VersionInfoProductName=chilimusic
VersionInfoProductVersion={#AppVersion}
UninstallDisplayName=chilimusic
LicenseFile=..\LICENSE.txt

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："

Name: "fileassociation"; Description: "注册为音乐文件打开候选"; GroupDescription: "Windows 集成："; Flags: unchecked
Name: "foldercontext"; Description: "添加文件夹右键播放入口"; GroupDescription: "Windows 集成："; Flags: unchecked

[Files]
Source: "{#Payload}新版说明.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}taskbar\chilimusic-bloom.wh.cpp"; DestDir: "{app}\taskbar"; Flags: ignoreversion
Source: "{#Payload}chilimusic.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}chilimusic.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}chilimusic.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}chilimusic.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}Microsoft.Windows.SDK.NET.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}WinRT.Runtime.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}TagLibSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}NAudio.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}NAudio.Wasapi.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}Microsoft.Web.WebView2.WinForms.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}Microsoft.Web.WebView2.Wpf.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}QRCoder.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}mpv-2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}vulkan-1.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}licenses\*.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}licenses\Sonora-NOTICE.md"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}docs\images\pool-table.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\pool-rise.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\pool.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\main-product.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\immersive-player.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\album-wall.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\phone-wall.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\phone-table.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\phone-pool.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\phone-player.webp"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\mini-player.png"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\tray-menu.png"; DestDir: "{app}\docs\images"; Flags: ignoreversion
Source: "{#Payload}docs\images\taskbar-playing.png"; DestDir: "{app}\docs\images"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\docs\images\main-product.png"
Type: files; Name: "{app}\docs\images\immersive-player.png"

[Registry]
Root: HKCU; Subkey: "Software\Classes\ChiliMusic.Audio"; ValueType: string; ValueData: "chilimusic 音乐文件"; Flags: uninsdeletekey; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\ChiliMusic.Audio\DefaultIcon"; ValueType: string; ValueData: """{app}\chilimusic.exe"",0"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\ChiliMusic.Audio\shell\open\command"; ValueType: string; ValueData: """{app}\chilimusic.exe"" ""%1"""; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities"; ValueName: "ApplicationName"; ValueType: string; ValueData: "chilimusic"; Flags: uninsdeletekey; Tasks: fileassociation
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueName: "chilimusic"; ValueType: string; ValueData: "Software\ChiliMusic\Capabilities"; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\Directory\shell\ChiliMusic"; ValueType: string; ValueData: "使用 chilimusic 播放文件夹"; Flags: uninsdeletekey; Tasks: foldercontext
Root: HKCU; Subkey: "Software\Classes\Directory\shell\ChiliMusic\command"; ValueType: string; ValueData: """{app}\chilimusic.exe"" ""%1"""; Tasks: foldercontext
Root: HKCU; Subkey: "Software\Classes\.mp3\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".mp3"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.flac\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".flac"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.ape\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".ape"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.aac\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".aac"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.m4a\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".m4a"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.alac\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".alac"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.wav\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".wav"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.ogg\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".ogg"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.opus\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".opus"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.wma\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".wma"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.dsf\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".dsf"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.dff\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".dff"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.aif\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".aif"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.aiff\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".aiff"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.wv\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".wv"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.tta\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".tta"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.tak\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".tak"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.mpc\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".mpc"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.ac3\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".ac3"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.dts\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".dts"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.cue\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".cue"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.m3u\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".m3u"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation
Root: HKCU; Subkey: "Software\Classes\.m3u8\OpenWithProgids"; ValueName: "ChiliMusic.Audio"; ValueType: string; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassociation
Root: HKCU; Subkey: "Software\ChiliMusic\Capabilities\FileAssociations"; ValueName: ".m3u8"; ValueType: string; ValueData: "ChiliMusic.Audio"; Tasks: fileassociation

[Icons]
Name: "{group}\chilimusic"; Filename: "{app}\chilimusic.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\chilimusic"; Filename: "{app}\chilimusic.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\chilimusic.exe"; Description: "启动 chilimusic"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
#include "runtime.iss"
#include "upgrade.iss"

var
  EnvironmentPage: TWizardPage;
  EnvironmentStatus, EnvironmentHint: TNewStaticText;
  DownloadButton, DetectButton: TNewButton;

procedure RefreshEnvironment;
begin
  if DesktopRuntimeInstalled then
  begin
    EnvironmentStatus.Caption := '运行环境已就绪';
    EnvironmentHint.Caption := '已检测到 .NET 8 Desktop Runtime（x64），可以继续安装。';
    DownloadButton.Enabled := False;
  end
  else
  begin
    EnvironmentStatus.Caption := '需要安装 .NET 8 Desktop Runtime（x64）';
    EnvironmentHint.Caption := '点击下方按钮前往微软官网，在 .NET Desktop Runtime 中选择 Windows x64。安装完成后，回到这里点击“重新检测”。';
    DownloadButton.Enabled := True;
  end;
end;

procedure DownloadClick(Sender: TObject);
var
  Code: Integer;
begin
  if not ShellExecAsOriginalUser('open', 'https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0',
    '', '', SW_SHOWNORMAL, ewNoWait, Code) then
    MsgBox('未能打开浏览器，请访问 dotnet.microsoft.com 下载 .NET 8 Desktop Runtime（x64）。', mbError, MB_OK);
end;

procedure DetectClick(Sender: TObject);
begin
  RefreshEnvironment;
end;

procedure InitializeWizard;
var
  PreviousDirectory: String;
begin
  PreviousDirectory := PreviousInstallDirectory;
  if PreviousDirectory <> '' then
  begin
    WizardForm.WelcomeLabel2.Caption := '已检测到安装的 chilimusic，本次将更新到新版本。安装目录默认沿用旧版，账号、歌单和播放记录会保留。';
    WizardForm.SelectDirLabel.Caption := '已识别旧版目录，将在此目录覆盖更新。需要更换目录时，可点击“浏览”。';
  end;
  EnvironmentPage := CreateCustomPage(wpWelcome, '运行环境', '检查电脑是否可以运行 chilimusic');
  EnvironmentStatus := TNewStaticText.Create(EnvironmentPage);
  EnvironmentStatus.Parent := EnvironmentPage.Surface;
  EnvironmentStatus.AutoSize := False;
  EnvironmentStatus.Font.Size := 14;
  EnvironmentStatus.Font.Style := [fsBold];
  EnvironmentStatus.WordWrap := True;
  EnvironmentStatus.SetBounds(0, ScaleY(18), EnvironmentPage.SurfaceWidth, ScaleY(52));
  EnvironmentHint := TNewStaticText.Create(EnvironmentPage);
  EnvironmentHint.Parent := EnvironmentPage.Surface;
  EnvironmentHint.AutoSize := False;
  EnvironmentHint.WordWrap := True;
  EnvironmentHint.SetBounds(0, ScaleY(80), EnvironmentPage.SurfaceWidth, ScaleY(92));
  DownloadButton := TNewButton.Create(EnvironmentPage);
  DownloadButton.Parent := EnvironmentPage.Surface;
  DownloadButton.SetBounds(0, ScaleY(188), ScaleX(190), ScaleY(34));
  DownloadButton.Caption := '前往微软官网下载';
  DownloadButton.OnClick := @DownloadClick;
  DetectButton := TNewButton.Create(EnvironmentPage);
  DetectButton.Parent := EnvironmentPage.Surface;
  DetectButton.SetBounds(ScaleX(202), ScaleY(188), ScaleX(112), ScaleY(34));
  DetectButton.Caption := '重新检测';
  DetectButton.OnClick := @DetectClick;
  RefreshEnvironment;
end;

procedure CurPageChanged(PageID: Integer);
begin
  if PageID = EnvironmentPage.ID then RefreshEnvironment;
end;

function NextButtonClick(PageID: Integer): Boolean;
begin
  Result := True;
  if PageID = EnvironmentPage.ID then
  begin
    RefreshEnvironment;
    Result := DesktopRuntimeInstalled;
    if not Result and not WizardSilent then
      MsgBox('请先安装 .NET 8 Desktop Runtime（x64），然后点击“重新检测”。', mbInformation, MB_OK);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not DesktopRuntimeInstalled then
    Result := '未检测到 .NET 8 Desktop Runtime（x64）。请从微软官网下载并安装后，再运行安装程序。';
end;

function InitializeUninstall: Boolean;
var
  Command: String;
begin
  Result := True;
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ChiliMusic', Command) then
    if Pos(Lowercase(AddBackslash(ExpandConstant('{app}'))), Lowercase(Command)) > 0 then
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ChiliMusic');
end;
