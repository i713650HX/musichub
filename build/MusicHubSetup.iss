; MusicHub v1.0.0 installer script
; All script messages are ASCII English; the product UI and docs are Chinese.
#define MyAppName "MusicHub"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "MusicHub"
#define MyAppExeName "MusicHub.exe"
#define MyAppId "{{8F2C4B1E-9A73-4D16-B5E0-3C7A1F2D9E64}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={userpf}\{#MyAppName}
PrivilegesRequired=lowest
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\installer-out
OutputBaseFilename=MusicHub-v1.0.0-setup
SetupIconFile=..\build\MusicHub.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\build\installer-src\FFMPEG-LICENSE.txt
VersionInfoVersion=1.0.0.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} {#MyAppVersion} installer

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"
Name: "startupicon"; Description: "Launch MusicHub at Windows startup"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "..\build\installer-src\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\MusicHub.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\校验与回滚说明.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\FFMPEG-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\插件开发说明.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\installer-src\plugins\MusicPlayer.Plugins.Bilibili.dll"; DestDir: "{app}\plugins"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\MusicHub.ico"; Comment: "MusicHub music player"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\MusicHub.ico"; Tasks: desktopicon; Comment: "MusicHub music player"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch MusicHub now"; Flags: postinstall skipifsilent nowait

; Player data lives in %LOCALAPPDATA%\YoMusicPlayer and is intentionally kept on uninstall.
