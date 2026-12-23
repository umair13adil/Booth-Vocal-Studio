; The Windows installer for GitHub Releases. Build it with ..\build-installer.ps1, which passes the version.
; It installs for the current user without admin rights; "for all users" is offered too.

#ifndef AppVersion
  #error Build this with build-installer.ps1, or pass /DAppVersion=1.2.3
#endif
#ifndef AppFiles
  #define AppFiles "..\publish\app"
#endif

[Setup]
; Never change AppId: Windows uses it to find the version that is already installed, and so does WinGet.
AppId={{5265581E-19C5-479C-9A2A-B3214B01639A}
AppName=Booth Vocal Studio
AppVersion={#AppVersion}
AppVerName=Booth Vocal Studio {#AppVersion}
AppPublisher=Umair Adil
AppPublisherURL=https://github.com/umair13adil/booth
AppSupportURL=https://github.com/umair13adil/booth/issues
AppUpdatesURL=https://github.com/umair13adil/booth/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\Booth Vocal Studio
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\publish
OutputBaseFilename=BoothVocalStudio-{#AppVersion}-setup
SetupIconFile=..\src\Booth.App\Assets\booth.ico
UninstallDisplayName=Booth Vocal Studio
UninstallDisplayIcon={app}\Booth.exe
LicenseFile=..\..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Asks to close Booth when an update would replace it while it is open.
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Files of an older version that the new one no longer has.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#AppFiles}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\scripts\fl-studio\*"; DestDir: "{app}\fl-studio"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Booth Vocal Studio"; Filename: "{app}\Booth.exe"
Name: "{autodesktop}\Booth Vocal Studio"; Filename: "{app}\Booth.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Booth.exe"; Description: "{cm:LaunchProgram,Booth Vocal Studio}"; Flags: nowait postinstall skipifsilent

[Code]
{ Songs and settings always stay. AI models that Booth downloaded can be many gigabytes, so ask about those. }
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Data: String;
begin
  if Step <> usPostUninstall then Exit;
  Data := ExpandConstant('{userappdata}\Booth');
  if not DirExists(Data + '\models') then Exit;
  if SuppressibleMsgBox('Also delete the AI models that Booth downloaded? They can take several gigabytes.' + #13#10#13#10 +
      'Your songs and settings stay either way.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
  begin
    DelTree(Data + '\models', True, True, True);
    DelTree(Data + '\llama.cpp', True, True, True);
  end;
end;
