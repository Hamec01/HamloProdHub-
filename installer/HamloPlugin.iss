; Client installer for one HamloProd VST3 plug-in, Windows x64. The hub builds it ("Для сайта" / --cli release)
; and passes everything that differs per plug-in; do not compile it by hand.
;   AppName, AppGuid (no braces), Bundle (e.g. HamloVerb.vst3), MyAppVersion, MyFileVersion (a.b.c.d),
;   SourceVst3Dir, DocsDir (README.txt etc. + ThirdParty), VCRedistFile, OutputDir, OutputName, InfoAfter (optional)
#ifndef AppGuid
  #error Build the installer with the HamloProd VST HUB
#endif
#define RuntimeRequiredVersion GetFileVersion(VCRedistFile)
[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#MyAppVersion}
AppVerName={#AppName} {#MyAppVersion}
AppPublisher=HamloProd
AppPublisherURL=https://hamloprod.org
VersionInfoVersion={#MyFileVersion}
VersionInfoCompany=HamloProd
VersionInfoProductName={#AppName}
VersionInfoCopyright=Copyright (C) 2026 HamloProd
PrivilegesRequired=admin
OutputBaseFilename={#OutputName}
DefaultDirName={commoncf64}\VST3\{#Bundle}
; The folder is the plug-in itself: never reuse another product's remembered folder.
UsePreviousAppDir=no
DirExistsWarning=no
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutputDir}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll,*.vst3
RestartApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\Contents\x86_64-win\{#Bundle}
#ifdef InfoAfter
InfoAfterFile={#InfoAfter}
#endif
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
[InstallDelete]
; A clean bundle: files of an older version must not stay next to the new ones.
Type: filesandordirs; Name: "{app}\Contents"
[Files]
Source: "{#SourceVst3Dir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#DocsDir}\*"; DestDir: "{app}\Documentation"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#VCRedistFile}"; Flags: dontcopy
[Icons]
Name: "{commonprograms}\HamloProd\{#AppName} README"; Filename: "{app}\Documentation\README.txt"
Name: "{commonprograms}\HamloProd\Uninstall {#AppName}"; Filename: "{uninstallexe}"
[UninstallDelete]
Type: filesandordirs; Name: "{app}"
[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
  RuntimeVersion: String;
  Installed: Cardinal;
  InstalledVersion, RequiredVersion: Int64;
begin
  Result := '';
  if RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed) and (Installed = 1) then
    if RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Version', RuntimeVersion) then
      if StrToVersion(Copy(RuntimeVersion, 2, Length(RuntimeVersion)), InstalledVersion) and StrToVersion('{#RuntimeRequiredVersion}', RequiredVersion) then
        if ComparePackedVersion(InstalledVersion, RequiredVersion) >= 0 then Exit;
  ExtractTemporaryFile('vc_redist.x64.exe');
  if not Exec(ExpandConstant('{tmp}\vc_redist.x64.exe'), '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
  begin
    Result := 'Could not start Microsoft Visual C++ Runtime setup.';
    Exit;
  end;
  if ExitCode = 3010 then NeedsRestart := True
  else if (ExitCode <> 0) and (ExitCode <> 1638) then
    Result := Format('Microsoft Visual C++ Runtime setup failed (code %d).', [ExitCode]);
end;
