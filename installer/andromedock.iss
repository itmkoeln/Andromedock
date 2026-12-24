; Sichtbarer Installer. Er bringt das Setup von Velopack mit und führt es still aus.
; Velopack legt App, Verknüpfungen und den Eintrag unter "Installierte Apps" an und macht später die Updates.
; Deshalb hat dieser Installer selbst keinen Deinstallationseintrag, sonst stünde Andromedock dort doppelt.
; Aufruf aus tools/pack.ps1: ISCC /DAppVersion=0.27.0-preview.1 /DNumber=0.27.0 /DVelopackSetup=...
; Heraus kommt "Andromedock 0.27.0-preview.1.exe".

#define Name "Andromedock " + AppVersion
#define Owner "Thomas Müller"
#define Folder "itmkoeln.Andromedock"
#define Site "https://github.com/itmkoeln/Andromedock"

[Setup]
AppId={#Folder}.Installer
AppName={#Name}
AppVersion={#AppVersion}
AppVerName={#Name}
AppPublisher={#Owner}
AppPublisherURL={#Site}
AppSupportURL={#Site}
AppCopyright=Copyright © 2026 {#Owner}
VersionInfoVersion={#Number}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription={#Name} Setup
VersionInfoCopyright=Copyright © 2026 {#Owner}
SetupIconFile=..\src\Andromedock.App\Assets\andromedock.ico
WizardStyle=modern
WizardImageFile=seite-*.bmp
WizardSmallImageFile=klein-*.bmp
LicenseFile=..\LICENSE.txt
; Der Ordner steht fest: Dort sucht Velopack seine Updates, und Android liegt absichtlich woanders.
DefaultDirName={localappdata}\{#Folder}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
CreateAppDir=no
Uninstallable=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
; Ein laufendes Spiel soll nie mitten im Speichern beendet werden.
AppMutex=Andromedock.SingleInstance,Andromedock.SingleInstance.2
OutputDir=..\build\installer
OutputBaseFilename={#Name}
Compression=none
ShowLanguageDialog=auto

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
en.Desktop=Create a &desktop shortcut
de.Desktop=Verknüpfung auf dem &Desktop anlegen
en.Installing=Installing Andromedock…
de.Installing=Andromedock wird installiert…
en.Failed=Andromedock could not be installed (code %1). Please restart the PC and try again.
de.Failed=Andromedock ließ sich nicht installieren (Code %1). Starte den PC neu und versuche es noch einmal.

[Tasks]
Name: "desktop"; Description: "{cm:Desktop}"

[Files]
Source: "{#VelopackSetup}"; DestDir: "{tmp}"; DestName: "velopack-setup.exe"; Flags: deleteafterinstall; AfterInstall: InstallApp

[Run]
Filename: "{localappdata}\{#Folder}\current\{#Name}.exe"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent

[Code]
procedure InstallApp;
var
  Code: Integer;
begin
  WizardForm.StatusLabel.Caption := CustomMessage('Installing');
  if not Exec(ExpandConstant('{tmp}\velopack-setup.exe'), '--silent', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    RaiseException(FmtMessage(CustomMessage('Failed'), [IntToStr(Code)]));
  if (Code <> 0) or not FileExists(ExpandConstant('{localappdata}\{#Folder}\current\{#Name}.exe')) then
    RaiseException(FmtMessage(CustomMessage('Failed'), [IntToStr(Code)]));
  { Velopack legt die Verknüpfung immer an. Einmal gelöscht, kommt sie auch bei Updates nicht wieder. }
  if not WizardIsTaskSelected('desktop') then
    DeleteFile(ExpandConstant('{userdesktop}\{#Name}.lnk'));
end;
