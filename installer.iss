; מתקין למשתמש הנוכחי, בלי הרשאת מנהל.
; תוכנה שחייבת מנהל: PrivilegesRequired=admin
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "publish"
#endif

[Setup]
AppId={{E9A9E980-C795-4E1F-81CF-1AAEA9AD8853}
AppName=מטלות
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=talmidhon
AppPublisherURL=https://github.com/talmidhon
UninstallDisplayName=מטלות
UninstallDisplayIcon={app}\Matalot.exe
DisableProgramGroupPage=yes
DisableDirPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DefaultDirName={autopf}\Matalot
PrivilegesRequired=lowest
Compression=lzma2
SolidCompression=yes
OutputDir=Output
OutputBaseFilename=Matalot_Setup
SetupIconFile=Assets\app.ico

[Languages]
Name: "hebrew"; MessagesFile: "compiler:Languages\Hebrew.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\מטלות"; Filename: "{app}\Matalot.exe"

[Registry]
; קישור matalot:// פותח את התוכנה על פרויקט
Root: HKA; Subkey: "Software\Classes\matalot"; ValueType: string; ValueData: "URL:מטלות"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\matalot"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\matalot\DefaultIcon"; ValueType: string; ValueData: "{app}\Matalot.exe,0"
Root: HKA; Subkey: "Software\Classes\matalot\shell\open\command"; ValueType: string; ValueData: """{app}\Matalot.exe"" ""%1"""

[Run]
Filename: "{app}\Matalot.exe"; Description: "{cm:LaunchProgram,מטלות}"; Flags: nowait postinstall skipifsilent
; עדכון מתוך התוכנה: ההתקנה שקטה, והתוכנה נפתחת מחדש בסופה
Filename: "{app}\Matalot.exe"; Flags: nowait; Check: Relaunch

[Code]
function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;
