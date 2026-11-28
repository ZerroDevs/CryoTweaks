; CryoTweaks installer script (Inno Setup 6)
#ifndef AppVersion
#define AppVersion "0.0.100"
#endif

#ifndef Variant
#define Variant "Full"
#endif

#if Variant == "Lite"
#define PublishDir "..\publish\win-x64-lite"
#define SetupBaseName "CryoTweaks-Lite-Setup-" + AppVersion
#define SetupAppName "CryoTweaks Lite"
#else
#define PublishDir "..\publish\win-x64"
#define SetupBaseName "CryoTweaks-Setup-" + AppVersion
#define SetupAppName "CryoTweaks"
#endif

[Setup]
AppId={{B8E4C7D2-9A3E-4F18-92C4-31E9A84F7D02}
AppName={#SetupAppName}
AppVersion={#AppVersion}
AppVerName={#SetupAppName} {#AppVersion}
AppPublisher=ZeroNuxi - ZerroDevs
AppPublisherURL=https://github.com/ZerroDevs/CryoTweaks
AppSupportURL=https://github.com/ZerroDevs/CryoTweaks/issues
AppUpdatesURL=https://github.com/ZerroDevs/CryoTweaks/releases
DefaultDirName={autopf}\CryoTweaks
DefaultGroupName=CryoTweaks
DisableDirPage=yes
UsePreviousAppDir=no
LicenseFile=..\LICENSE
SetupIconFile=..\Images\CryoTweaks.ico
UninstallDisplayIcon={app}\CryoTweaks.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
PrivilegesRequired=admin
OutputDir=Output
OutputBaseFilename={#SetupBaseName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "*.pdb,LICENSE,NOTICE,VERSION,\cs\*,\de\*,\es\*,\fr\*,\it\*,\ja\*,\ko\*,\pl\*,\pt-BR\*,\ru\*,\tr\*,\zh-Hans\*,\zh-Hant\*,\mscordaccore.dll,\mscordbi.dll"
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NOTICE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\VERSION"; DestDir: "{app}"; Flags: ignoreversion

[Dirs]
Name: "{app}"; Permissions: admins-full system-full users-readexec

[InstallDelete]
#if Variant == "Lite"
Type: files; Name: "{app}\*.dll"
#endif

[Icons]
Name: "{group}\CryoTweaks"; Filename: "{app}\CryoTweaks.exe"
Name: "{autodesktop}\CryoTweaks"; Filename: "{app}\CryoTweaks.exe"; Tasks: desktopicon

[Run]
Filename: "{sys}\compact.exe"; Parameters: "/c /s:""{app}"" /i /q"; StatusMsg: "Compressing CryoTweaks application folder..."; Flags: runhidden waituntilterminated
Filename: "{sys}\icacls.exe"; Parameters: """{app}"" /setowner *S-1-5-32-544 /T /C /Q"; StatusMsg: "Protecting CryoTweaks application folder..."; Flags: runhidden waituntilterminated
Filename: "{app}\CryoTweaks.exe"; Description: "{cm:LaunchProgram,CryoTweaks}"; Flags: shellexec nowait postinstall skipifsilent
