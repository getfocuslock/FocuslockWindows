; FocusLock for Windows (Windows 7 SP1 -> Windows 11) Installer
; Installs FocusLock.exe, FocusLock.Watchdog.exe Windows Service, and runs silent elevated
; auto-install of inbuilt Chromium + Firefox extensions across every installed browser!

#define MyAppName "FocusLock"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "FocusLock"
#define MyAppExeName "FocusLock.exe"

[Setup]
AppId={{8F3B5F44-6A41-4A1E-A4D9-1B29F4720001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=..\release_out
OutputBaseFilename=FocusLock-Setup-Win7-11
Compression=lzma2/max
SolidCompression=yes
MinVersion=6.1sp1
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern

[Files]
Source: "..\src\FocusLock.Desktop\bin\Release\net48\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\src\FocusLock.Watchdog\bin\Release\net48\FocusLock.Watchdog.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\extensions\*"; DestDir: "{commonappdata}\FocusLock\Extensions"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"

[Registry]
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FocusLock"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue

[Run]
; 1. Install & start LocalSystem Strict-Mode Watchdog Windows Service
Filename: "{sys}\sc.exe"; Parameters: "create FocusLockWatchdog binPath= ""{app}\FocusLock.Watchdog.exe"" start= auto DisplayName= ""FocusLock Strict Shield Watchdog"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "start FocusLockWatchdog"; Flags: runhidden
; 2. Immediately auto-install inbuilt extensions to Chrome, Edge, Brave, Opera, Vivaldi & Firefox while elevated!
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-extensions"; Flags: runhidden waituntilterminated
; 3. Launch FocusLock Desktop after setup finishes
Filename: "{app}\{#MyAppExeName}"; Description: "Launch FocusLock"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\sc.exe"; Parameters: "stop FocusLockWatchdog"; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "delete FocusLockWatchdog"; Flags: runhidden
