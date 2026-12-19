; Installer für Medal Mover (Inno Setup 6.6 oder neuer). Aufruf über build.ps1 -Installer.
; /DTest baut eine Fassung mit eigenen Kennungen, die eine echte Installation nicht berührt.
#ifdef Test
  #define Id "MedalMoverTest"
  #define Name "Medal Mover Test"
  #define Guid "{{0B0B6C55-6C0C-4B0E-9B57-2F5C7B1E7E57}"
#else
  #define Id "MedalMover"
  #define Name "Medal Mover"
  #define Guid "{{6E2B8B0A-53C4-4D0B-9C57-9A1D3F6C2E41}"
#endif
#define Exe "..\dist\MedalMover.exe"
#define Url "https://github.com/cryd-s/medal-mover"
#define Major
#define Minor
#define Rev
#define Build
#expr GetVersionComponents(Exe, Major, Minor, Rev, Build)
#define Version Str(Major) + "." + Str(Minor) + "." + Str(Rev)

[Setup]
AppId={#Guid}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=Crydteam
AppPublisherURL={#Url}
AppSupportURL={#Url}/issues
AppUpdatesURL={#Url}/releases
VersionInfoVersion={#Version}
; Nur für den angemeldeten Benutzer, deshalb ohne Adminrechte.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#Name}
DisableProgramGroupPage=yes
DefaultGroupName={#Name}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Ab Windows 10 1903 ist .NET Framework 4.8 enthalten.
MinVersion=10.0.18362
; Läuft gerade eine Übertragung, soll der Benutzer entscheiden, wann das Programm endet.
AppMutex=Local\{#Id}
CloseApplications=no
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\MedalMover.exe
WizardStyle=modern dark
Compression=lzma2
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename={#Id}-Setup

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Messages]
SetupAppRunningError=Medal Mover läuft noch.%n%nKlicke mit der rechten Maustaste auf das Symbol neben der Uhr und wähle „Beenden“. Klicke danach hier auf „OK“.
UninstallAppRunningError=Medal Mover läuft noch.%n%nKlicke mit der rechten Maustaste auf das Symbol neben der Uhr und wähle „Beenden“. Klicke danach hier auf „OK“.
ConfirmUninstall=%1 entfernen?%n%nAusgelagerte Aufnahmen bleiben am Ziel liegen und über die Links weiter in Medal sichtbar. Möchtest du welche auf diesen PC zurückholen, mach das vorher im Programm unter „Aufnahmen“.

[Tasks]
Name: "autostart"; Description: "Mit Windows starten"; Flags: unchecked; Check: FirstInstall
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "Lizenz.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\MedalMover.exe"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\MedalMover.exe"; Tasks: desktopicon

[Registry]
; Derselbe Eintrag wie beim Schalter im Programm.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#Id}"; ValueData: """{app}\MedalMover.exe"" /tray"; Tasks: autostart
; Räumt ihn beim Entfernen weg, auch wenn er erst später im Programm eingeschaltet wurde.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#Id}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\MedalMover.exe"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent

[Code]
{ Beim Aktualisieren gilt, was im Programm eingestellt ist. }
function FirstInstall: Boolean;
begin
  Result := not RegKeyExists(HKCU, ExpandConstant('Software\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1'));
end;
