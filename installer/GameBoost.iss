; Установщик GameBoost. Сначала соберите папку stage командой publish.
#define AppVersion "2.0.0"

[Setup]
AppId={{8F3A1C2E-6B47-4D1A-9E55-7C2B0A91D4E8}
AppName=GameBoost
AppVersion={#AppVersion}
AppPublisher=GameBoost
DefaultDirName={localappdata}\GameBoost
DefaultGroupName=GameBoost
DisableProgramGroupPage=yes
OutputDir=output
OutputBaseFilename=GameBoostSetup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\GameBoost.exe
SetupLogging=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Ярлыки:"; Flags: checkedonce

[Files]
Source: "stage\GameBoost.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\GameBoost"; Filename: "{app}\GameBoost.exe"
Name: "{autodesktop}\GameBoost"; Filename: "{app}\GameBoost.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GameBoost.exe"; Description: "Запустить GameBoost"; Flags: nowait postinstall skipifsilent
