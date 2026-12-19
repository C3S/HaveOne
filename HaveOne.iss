; Setup of HaveOne (Inno Setup 6), see README.md, "Setup".
;
; Build the Release|x64 configuration first, then compile this script:
;   ISCC HaveOne.iss            signed with the sign tool "winsdk10sha256" (Inno Setup IDE: Tools > Configure Sign Tools)
;   ISCC /DNoSign HaveOne.iss   unsigned, for testing
;
; Not in the setup on purpose: the pictures of the QR codes of the badges (Documents\HaveOne\badges),
; because whoever has them can collect the badges.

#define AppExe "HaveOne.exe"
#define BuildDir "bin\x64\Release"
; semantic versioning: major.minor.patch from the version of HaveOne.exe (AssemblyVersion in
; Properties\AssemblyInfo.cs; its fourth number is not used)
#define VerMajor 0
#define VerMinor 0
#define VerPatch 0
#define VerBuild 0
#expr GetVersionComponents(BuildDir + "\" + AppExe, VerMajor, VerMinor, VerPatch, VerBuild)
#define AppVersion Str(VerMajor) + "." + Str(VerMinor) + "." + Str(VerPatch)
#define KinectSdk GetEnv("KINECTSDK20_DIR")
#define KinectRuntime "KinectRuntime-v2.0_1409-Setup.exe"

#if KinectSdk == ""
  #error The Kinect for Windows SDK 2.0 is needed to compile the setup (environment variable KINECTSDK20_DIR)
#endif

[Setup]
AppId={{6F2B3C1E-6A1D-4E57-9C61-2F0B8E4D7A31}
AppName=HaveOne
AppVerName=HaveOne {#AppVersion}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoProductName=HaveOne – Habitat Augmented Virtuality Experiment One
AppCopyright=© 2026 Thomas Mielke Softwareentwicklung
VersionInfoCompany=Thomas Mielke Softwareentwicklung
AppPublisher=Thomas Mielke Softwareentwicklung
DefaultDirName={autopf}\HaveOne
DefaultGroupName=HaveOne
UsePreviousAppDir=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=Images\HaveOne.ico
OutputDir=Setup
OutputBaseFilename=HaveOne-Setup-{#AppVersion}
; the Kinect for Windows SDK 2.0 needs Windows 8 or later; the app is built for 64 bit only
MinVersion=6.2
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; German or English as Windows is, the language dialog only for other languages
ShowLanguageDialog=auto
#ifndef NoSign
SignTool=winsdk10sha256
#endif

[Languages]
Name: de; MessagesFile: compiler:Languages\German.isl
Name: en; MessagesFile: compiler:Default.isl

[CustomMessages]
de.KinectRuntime=Laufzeitumgebung für die Kinect v2 installieren (Kinect for Windows Runtime 2.0)
en.KinectRuntime=Install the runtime for the Kinect v2 (Kinect for Windows Runtime 2.0)
de.KinectRuntimeGroup=Kinect:
en.KinectRuntimeGroup=Kinect:
de.InstallingKinectRuntime=Die Kinect for Windows Runtime 2.0 wird installiert ...
en.InstallingKinectRuntime=Installing the Kinect for Windows Runtime 2.0 ...
de.KinectRuntimeFailed=Die Kinect for Windows Runtime 2.0 konnte nicht installiert werden. HaveOne braucht sie auch ohne angeschlossene Kinect.
en.KinectRuntimeFailed=The Kinect for Windows Runtime 2.0 could not be installed. HaveOne needs it even without a Kinect connected.
de.NeedsFramework=HaveOne braucht das .NET Framework 4.8. Bitte zuerst installieren (Windows Update).
en.NeedsFramework=HaveOne needs the .NET Framework 4.8. Please install it first (Windows Update).
de.DataFolder=Datenordner (Turnier, Badges)
en.DataFolder=Data folder (tournament, badges)
de.Launch=HaveOne starten
en.Launch=Start HaveOne

[Tasks]
Name: kinectruntime; Description: {cm:KinectRuntime}; GroupDescription: {cm:KinectRuntimeGroup}; Check: KinectRuntimeMissing
Name: desktopicon; Description: {cm:CreateDesktopIcon}; GroupDescription: {cm:AdditionalIcons}

[Files]
Source: "{#BuildDir}\{#AppExe}"; DestDir: {app}; Flags: ignoreversion signonce
Source: "{#BuildDir}\{#AppExe}.config"; DestDir: {app}; Flags: ignoreversion
; signed by Microsoft
Source: "{#BuildDir}\Microsoft.Kinect.dll"; DestDir: {app}; Flags: ignoreversion
Source: "README.md"; DestDir: {app}; Flags: ignoreversion
Source: "LICENSE"; DestDir: {app}; Flags: ignoreversion
Source: "NOTICE.md"; DestDir: {app}; Flags: ignoreversion
Source: "Fonts\OFL-*.txt"; DestDir: {app}\Fonts; Flags: ignoreversion
Source: "{#KinectSdk}Redist\{#KinectRuntime}"; DestDir: {tmp}; Flags: deleteafterinstall; Tasks: kinectruntime

[Dirs]
; tournament files and the pictures of the badges; kept when HaveOne is uninstalled
Name: "{userdocs}\HaveOne\badges"; Flags: uninsneveruninstall

[Icons]
Name: {group}\HaveOne; Filename: {app}\{#AppExe}
Name: {group}\{cm:DataFolder}; Filename: "{userdocs}\HaveOne"
Name: {group}\{cm:UninstallProgram,HaveOne}; Filename: {uninstallexe}
Name: {autodesktop}\HaveOne; Filename: {app}\{#AppExe}; Tasks: desktopicon

[Run]
Filename: {tmp}\{#KinectRuntime}; Parameters: "/passive /norestart"; StatusMsg: {cm:InstallingKinectRuntime}; Flags: waituntilterminated; Tasks: kinectruntime; AfterInstall: CheckKinectRuntime
Filename: {app}\{#AppExe}; Description: {cm:Launch}; Flags: nowait postinstall skipifsilent

[Code]
function KinectRuntimeMissing: Boolean;
begin
  // the runtime puts the native part of the SDK into the system folder
  Result := not FileExists(ExpandConstant('{sys}\Kinect20.dll'));
end;

procedure CheckKinectRuntime;
begin
  if KinectRuntimeMissing then
    MsgBox(CustomMessage('KinectRuntimeFailed'), mbError, MB_OK);
end;

function FrameworkInstalled: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release)
            and (Release >= 528040);   // 4.8
end;

function InitializeSetup: Boolean;
begin
  Result := FrameworkInstalled;
  if not Result then
    SuppressibleMsgBox(CustomMessage('NeedsFramework'), mbError, MB_OK, IDOK);
end;
