; Script generated for ParkGate Windows Forms Desktop Application
; Inno Setup Compiler Script (v6.x)

#define MyAppName "ParkGate"
#define MyAppArabicName "بوابة منتزه المرح العائلي"
#ifndef MyAppVersion
  #define MyAppVersion "1.2.0"
#endif
#define MyAppPublisher "منتزه المرح العائلي"
#define MyAppExeName "ParkGate.WinForms.exe"
#define MyAppAssocName MyAppName + " File"
#define MyAppAssocExt ".pgate"
#define MyAppAssocKey StringChange(MyAppAssocName, " ", "") + MyAppAssocExt

[Setup]
; App Identity
AppId={{B81F287A-28B0-4A04-89FD-C76461D22C68}
AppName={#MyAppArabicName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppArabicName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppArabicName}
AllowNoIcons=yes
SetupIconFile=..\src\ParkGate.WinForms\Resources\Icons\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

; Output Settings
OutputDir=..\dist\installer
OutputBaseFilename=ParkGate_Setup_v{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

; Platform & Security
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
CloseApplications=yes
RestartApplications=no

; Visuals
DisableProgramGroupPage=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
english.CreateDesktopIcon=Create a &desktop shortcut
english.CreateDesktopIconAr=إنشاء أيقونة على سطح المكتب
english.LaunchApp=Launch ParkGate (تشغيل المنظومة)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIconAr}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; Ensure %ProgramData%\ParkGate and logs have read/write access for standard domain/local users
Name: "{commonappdata}\ParkGate"; Permissions: users-modify
Name: "{commonappdata}\ParkGate\logs"; Permissions: users-modify

[Files]
; Client binaries from publish output
Source: "..\dist\client\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Cairo font installation to Windows fonts
Source: "..\dist\client\Resources\Fonts\Cairo.ttf"; DestDir: "{autofonts}"; FontInstall: "Cairo"; Flags: onlyifdoesntexist uninsneveruninstall
; Automated backup script
Source: "..\scripts\backup.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
; Server scripts, run by hand as Administrator (DEPLOYMENT.md §4 and §10): Update-Database.ps1 first, then Setup-ProductionDatabase.ps1
Source: "..\scripts\Update-Database.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion; Check: IsServerMode
Source: "..\scripts\Setup-ProductionDatabase.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion; Check: IsServerMode
; ADR-034: makes one machine the office; run in SSMS by IT (DEPLOYMENT.md)
Source: "..\scripts\Set-OfficeWorkstation.sql"; DestDir: "{app}\scripts"; Flags: ignoreversion; Check: IsServerMode
; Database migration bundle (server mode only). The installer does not run it; Update-Database.ps1 does (2026-12-01).
Source: "..\dist\database\ParkGate.Migrations.exe"; DestDir: "{app}\database"; Flags: ignoreversion; Check: IsServerMode
; Sync Agent and its service scripts (server mode only). The service is installed by hand after set-cloud-key (DEPLOYMENT.md §8).
Source: "..\dist\sync-agent\*"; DestDir: "{app}\sync-agent"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsServerMode
Source: "..\scripts\install-sync-service.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion; Check: IsServerMode
Source: "..\scripts\uninstall-sync-service.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion; Check: IsServerMode

[Icons]
Name: "{group}\{#MyAppArabicName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "{#MyAppArabicName}"; IconFilename: "{app}\Resources\Icons\app.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppArabicName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppArabicName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "{#MyAppArabicName}"; IconFilename: "{app}\Resources\Icons\app.ico"

[Run]
; The installer only copies files. On the server the database is updated by hand, as Administrator:
; scripts\Update-Database.ps1 (backup, legacy 1.0.0 objects, migrations), then scripts\Setup-ProductionDatabase.ps1.
; An upgrade from 1.0.0 stopped inside the installer on AdoptEntryCards (2026-12-01), so migrations left the installer.

; Launch ParkGate application
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[Code]
var
  InstallTypePage: TInputOptionWizardPage;

procedure InitializeWizard;
var
  HasSqlServer: Boolean;
begin
  InstallTypePage := CreateInputOptionPage(
    wpSelectDir,
    'نوع التثبيت (Installation Mode)',
    'تحديد دور هذا الجهاز في المنظومة (خادم رئيسي أم جهاز شباك)',
    'يرجى تحديد نمط التثبيت المناسب لهذا الجهاز:' + #13#10 +
    '- السيرفر: يقوم بتهيئة وترقية قاعدة البيانات وضبط الاتصال تلقائياً.' + #13#10 +
    '- الشباك: تثبيت واجهة المنظومة للربط مع السيرفر عبر الشبكة بدون ميقريشن.',
    True, False);

  InstallTypePage.Add('تثبيت خادم رئيسي (Server) - يشمل إنشاء وترقية قاعدة البيانات وضبط الاتصال المحلي');
  InstallTypePage.Add('تثبيت جهاز شباك / بوابة (Client) - تثبيت الواجهة فقط للربط مع السيرفر عبر الشبكة');

  // الاكتشاف التلقائي الذكي لخادم SQL Server
  HasSqlServer := RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Microsoft SQL Server') or
                  RegKeyExists(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\Microsoft SQL Server') or
                  RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\MSSQL$SQLEXPRESS') or
                  RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\MSSQLSERVER');

  if HasSqlServer then
    InstallTypePage.SelectedValueIndex := 0
  else
    InstallTypePage.SelectedValueIndex := 1;
end;

function IsServerMode: Boolean;
var
  CmdMode: String;
begin
  CmdMode := ExpandConstant('{param:MODE|none}');
  if CompareText(CmdMode, 'server') = 0 then
    Result := True
  else if CompareText(CmdMode, 'client') = 0 then
    Result := False
  else
    Result := (InstallTypePage.SelectedValueIndex = 0);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
end;
