; Inno Setup script: single-file installer for Swept Path 2D to 3D (Revit 2024-2027).
; Built by build-package.ps1 (or CI) after the bundle is assembled:
;   ISCC.exe /DAppVersion=1.0.3 /DBundleDir=<artifacts>\SweptPath2Dto3D.bundle /DOutputDir=<artifacts> installer.iss
; Installs per user (no administrator rights) into %APPDATA%\Autodesk\ApplicationPlugins, where Revit
; picks up the bundle for every supported version.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef BundleDir
  #define BundleDir "..\artifacts\SweptPath2Dto3D.bundle"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
AppId={{5E2C7B1A-93D4-4F0E-8B6A-2C1D9F7A4E35}
AppName=Swept Path 2D to 3D
AppVersion={#AppVersion}
AppVerName=Swept Path 2D to 3D {#AppVersion}
AppPublisher=Pnyx SG
AppPublisherURL=https://github.com/noddlesskcho/SweptPath-2D-to-3D
AppSupportURL=https://github.com/noddlesskcho/SweptPath-2D-to-3D/issues
DefaultDirName={userappdata}\Autodesk\ApplicationPlugins\SweptPath2Dto3D.bundle
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=SweptPath2Dto3D-Setup-{#AppVersion}
UninstallDisplayName=Swept Path 2D to 3D
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.dll

[Messages]
WelcomeLabel2=This installs [name/ver] for Autodesk Revit 2024, 2025, 2026 and 2027.%n%nClose Revit before you continue.

[InstallDelete]
; Old files of an earlier version (developer installs use the same folder).
Type: filesandordirs; Name: "{app}\Contents"

[Files]
Source: "{#BundleDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  // tasklist exits 0 either way; findstr exits 0 only when Revit.exe is listed.
  if Exec(ExpandConstant('{cmd}'), '/C tasklist /FI "IMAGENAME eq Revit.exe" | findstr /I "Revit.exe" >nul',
          '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
  begin
    MsgBox('Revit is running. Close Revit, then run this installer again.', mbError, MB_OK);
    Result := False;
  end;
end;
