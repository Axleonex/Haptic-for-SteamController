; Compile through Build-Installer.ps1 using the verified portable release.
#define ProductName "Haptic for SteamController"
#define AppExe ProductName + ".exe"
#define Repo "https://github.com/Axleonex/Haptic-for-SteamController"

[Setup]
AppId=Axleonex.HapticForSteamController
AppName={#ProductName}
AppVersion={#AppVersion}
AppPublisher=Axleonex
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#ProductName}
VersionInfoDescription={#ProductName} Setup
DefaultDirName={localappdata}\Programs\{#ProductName}
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
AppMutex=Local\RiftPulse.FFXIV
SetupMutex=Local\Axleonex.HapticForSteamController.Setup
CloseApplications=no
RestartApplications=no
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#ProductName}
OutputBaseFilename=Haptic-for-SteamController-{#AppVersion}-Setup-x64
Compression=lzma2/normal
SolidCompression=yes

[Messages]
WizardSelectTasks=Install {#ProductName}
SelectTasksDesc=Version {#AppVersion} for Windows 10 (22H2) and Windows 11 x64
SelectTasksLabel2=Install for your Windows account and add a Start menu shortcut. Game audio needs no extra drivers. Choose your shortcut options and click Install.
FinishedHeadingLabel=You're ready to set up your controller
FinishedLabel=Open Steam and connect your controller. In Haptic, choose Guided setup, then Game audio to test both grips.

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"

[Files]
Source: "{#Payload}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\DualSense setup.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\Notices\*.txt"; DestDir: "{app}\Notices"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#ProductName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "Open &{#ProductName}"; Flags: postinstall nowait skipifsilent

[Code]
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
end;
