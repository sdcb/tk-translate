; Inno Setup script for the Windows installer (adapted from Octopus). Built by CI (release.yml); locally:
;   iscc /DAppVersion=0.1.0 /DArch=x64 /DSourceDir=<publish dir> /DOutputDir=<out dir> packaging\windows\tktranslate.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #error SourceDir is required: the NativeAOT publish output of src/TKTranslate.Desktop
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
; Never change AppId: it is how upgrades and the uninstaller find an existing install.
AppId={{A0756840-4D07-44C0-9955-530D597B6962}
AppName=TKTranslate
AppVersion={#AppVersion}
AppVerName=TKTranslate {#AppVersion}
AppPublisher=sdcb
AppPublisherURL=https://github.com/sdcb/tk-translate
AppSupportURL=https://github.com/sdcb/tk-translate/issues
AppUpdatesURL=https://github.com/sdcb/tk-translate/releases
DefaultDirName={autopf}\TKTranslate
DisableDirPage=no
UsePreviousAppDir=yes
DefaultGroupName=TKTranslate
DisableProgramGroupPage=yes
; Per-user by default (no UAC); the first page lets the user switch to an all-users install under Program Files.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
SetupIconFile={#SourcePath}\..\..\src\TKTranslate.Desktop\Assets\tktranslate.ico
UninstallDisplayIcon={app}\TKTranslate.exe
UninstallDisplayName=TKTranslate
OutputDir={#OutputDir}
OutputBaseFilename=TKTranslate-{#AppVersion}-win-{#Arch}-setup
Compression=lzma2/ultra64
LZMADictionarySize=65536
LZMAUseSeparateProcess=yes
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
ShowLanguageDialog=auto

[Languages]
; Simplified Chinese ships with recent Inno Setup 6 releases; older ones only get English.
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\TKTranslate"; Filename: "{app}\TKTranslate.exe"
Name: "{autodesktop}\TKTranslate"; Filename: "{app}\TKTranslate.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\TKTranslate.exe"; Description: "{cm:LaunchProgram,TKTranslate}"; Flags: nowait postinstall skipifsilent
; Automatic updates run setup silently; /RELAUNCH=1 ("update and restart") starts the new version afterwards.
Filename: "{app}\TKTranslate.exe"; Flags: nowait runasoriginaluser; Check: WantsRelaunch

[Code]
function WantsRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;
