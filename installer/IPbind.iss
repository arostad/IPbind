#ifndef AppVersion
  #error AppVersion must be supplied by Build-Installer.ps1
#endif
#ifndef AppDisplayVersion
  #define AppDisplayVersion AppVersion
#endif
#ifndef ExePath
  #error ExePath must be supplied by Build-Installer.ps1
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif
#ifndef Channel
  #define Channel "prod"
#endif

; Channel "beta" builds the separate IPbind Beta app: own AppId, name, folder,
; shortcuts, uninstall entry and settings folder, so it installs side by side
; with IPbind and never overwrites it. Prod values are unchanged.
#if Channel == "beta"
  #define AppTitle "IPbind Beta"
  #define AppIdGuid "3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27"
  #define AppIdValue "{{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}"
  #define ExeName "IPbind Beta.exe"
  #define SetupIcon "..\app-beta.ico"
  #define OutputName "IPbind-Installer-v" + AppVersion + "-beta"
  #define ReleaseTag "beta"
#else
  #define AppTitle "IPbind"
  #define AppIdGuid "A42A329A-EDE5-4D63-B2C7-92947FE79E14"
  #define AppIdValue "{{A42A329A-EDE5-4D63-B2C7-92947FE79E14}"
  #define ExeName "IPbind.exe"
  #define SetupIcon "..\app.ico"
  #define OutputName "IPbind-Installer-v" + AppVersion
  #define ReleaseTag "latest"
#endif

[Setup]
AppId={#AppIdValue}
AppName={#AppTitle}
AppVersion={#AppVersion}
AppVerName={#AppTitle} {#AppDisplayVersion}
AppPublisher=Andy Rostad
AppPublisherURL=https://github.com/arostad
AppSupportURL=https://github.com/arostad/IPbind/issues
AppUpdatesURL=https://github.com/arostad/IPbind/releases/tag/{#ReleaseTag}
AppComments={#AppTitle} is released under the MIT License.
AppReadmeFile={app}\LICENSE.txt
VersionInfoCompany=Andy Rostad
VersionInfoDescription={#AppTitle} per-user installer
VersionInfoProductName={#AppTitle}
VersionInfoProductVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoCopyright=Copyright (C) 2026 Andy Rostad. MIT License.
DefaultDirName={localappdata}\Programs\{#AppTitle}
DefaultGroupName={#AppTitle}
DisableProgramGroupPage=yes
; NextButtonClick shows this warning only for a folder that is not ours.
DirExistsWarning=no
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename={#OutputName}
SetupIconFile={#SetupIcon}
UninstallDisplayName={#AppTitle}
UninstallDisplayIcon={app}\{#ExeName}
LicenseFile=..\LICENSE
#if Channel == "beta"
InfoBeforeFile=privacy-beta.txt
#else
InfoBeforeFile=privacy.txt
#endif
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartApplications=no
#ifdef Sign
; Release job only (push to main): Build-Installer.ps1 -SignToolCommand passes
; /DSign and /Ssigntool=... so Inno signs the embedded uninstaller (and setup)
; with Azure Artifact Signing. PR/branch builds stay unsigned.
SignTool=signtool
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WizardInfoBefore={#AppTitle} privacy
InfoBeforeLabel=Please read how {#AppTitle} uses the network before continuing.

[Tasks]
; Checked by default (also for silent installs). 2.3.163 (R1): an existing
; update-check.txt (the About choice) wins: a silent/in-app update keeps it, and an
; interactive upgrade shows it on the Tasks page. Saved to update-check.txt.
Name: "autoupdatecheck"; Description: "Check for updates at launch (recommended)"; GroupDescription: "Updates (you can change this later in About):"
; 2.3.163 (R10): the desktop shortcut is a choice; UsePreviousTasks keeps it on updates.
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#ExePath}"; DestDir: "{app}"; DestName: "{#ExeName}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppTitle}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"
Name: "{userdesktop}\{#AppTitle}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Tasks: desktopicon; Check: KeepDesktopIcon

[Run]
; Verb: open + shellexec = ShellExecute so UAC can prompt from unelevated Setup
; (Inno Setup 6.7 renamed the old shellexecute flag to shellexec)
Filename: "{app}\{#ExeName}"; Description: "Launch {#AppTitle}"; Flags: nowait postinstall skipifsilent shellexec; Verb: open
#if Channel == "beta"
; 2.3.153 (Beta only): update helpers from Beta 2.3.152b and older look for
; IPbind.exe after a silent update, not "IPbind Beta.exe", so they never restart
; the app. When this silent install was started by such a helper (its
; .IPbind-update-helper-*.exe is in {app}) and the helper did not pass
; /IPBINDHELPERRELAUNCHES (Beta 2.3.153b and newer do, and restart it
; themselves), start the app here. Prod never has this entry.
Filename: "{app}\{#ExeName}"; Parameters: "--cleanup-update-helper ""{code:OldBetaHelperPath}"""; Flags: nowait skipifnotsilent shellexec; Verb: open; Check: OldBetaHelperNeedsRelaunch
#endif

[Code]
var
  UninstallFinished: Boolean;
  RemoveDataRequested: Boolean;
  RemoveDataCheckBox: TNewCheckBox;

{ Inno's modern-style TNewCheckListBox draws the glyph at Offset (default 4,
  not DPI-scaled). At high scale the left edge of every checkbox square is
  clipped. TNewCheckBox sized exactly to the box also clips the themed glyph.
  Fix once for Setup and Uninstall: scale the list offset, and give standalone
  checkboxes a few pixels of padding around the square. }
procedure UnclipInnoChecks(Root: TWinControl);
var
  I, Pad, Need: Integer;
  C: TControl;
  Box: TNewCheckBox;
  List: TNewCheckListBox;
begin
  if Root = nil then
    Exit;
  Need := ScaleX(8);
  Pad := ScaleX(4);
  if Root is TNewCheckListBox then
  begin
    List := TNewCheckListBox(Root);
    if List.Offset < Need then
      List.Offset := Need;
  end
  else if Root is TNewCheckBox then
  begin
    Box := TNewCheckBox(Root);
    { Only expand once (Tag marks a box we already padded). }
    if Box.Tag <> 1391 then
    begin
      Box.Left := Box.Left - Pad;
      Box.Top := Box.Top - Pad;
      Box.Width := Box.Width + (2 * Pad);
      Box.Height := Box.Height + (2 * Pad);
      Box.Tag := 1391;
    end;
  end;
  for I := 0 to Root.ControlCount - 1 do
  begin
    C := Root.Controls[I];
    if C is TWinControl then
      UnclipInnoChecks(TWinControl(C));
  end;
end;

procedure InitializeWizard;
begin
  UnclipInnoChecks(WizardForm);
end;

function CmdLineParamExists(const Value: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), Value) = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

#if Channel == "beta"
{ 2.3.153: see the Beta-only [Run] entry. }
function OldBetaHelperPath(Param: String): String;
var
  FindRec: TFindRec;
begin
  Result := '';
  if FindFirst(ExpandConstant('{app}\.IPbind-update-helper-*.exe'), FindRec) then
  begin
    try
      Result := ExpandConstant('{app}\') + FindRec.Name;
    finally
      FindClose(FindRec);
    end;
  end;
end;

function OldBetaHelperNeedsRelaunch: Boolean;
begin
  Result := WizardSilent and (not CmdLineParamExists('/IPBINDHELPERRELAUNCHES'))
    and (OldBetaHelperPath('') <> '');
  Log('Old Beta helper relaunch: ' + IntToStr(Ord(Result)));
end;
#endif

function RemoveDataCommandLineRequested: Boolean;
begin
  Result := CmdLineParamExists('/REMOVEDATA=1');
end;

function UninstallRegKey: String;
begin
  Result := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppIdGuid}' + '}_is1';
end;

{ 2.3.163 (R10, review L1): the desktop shortcut task is recorded as ticked, so deleting the
  shortcut by hand did not stick: the next silent update brought it back. On a silent update of an
  existing install the shortcut is created again only if it still exists. A fresh install and an
  interactive install follow the task tick as before. }
var
  DesktopLnkAtStart: Boolean;
  IsUpgradeInstall: Boolean;
  TasksSeeded: Boolean;

function InitializeSetup: Boolean;
begin
  DesktopLnkAtStart := FileExists(ExpandConstant('{userdesktop}\{#AppTitle}.lnk'));
  IsUpgradeInstall := RegKeyExists(HKCU, UninstallRegKey);
  Result := True;
end;

function KeepDesktopIcon: Boolean;
begin
  Result := not (WizardSilent and IsUpgradeInstall and not DesktopLnkAtStart);
end;

{ Apps & Features should open our pre-uninstall prompt, not Inno's Yes/No
  box. /SILENT hides ConfirmUninstall and the "successfully removed" message,
  but still shows the progress bar. QuietUninstallString is left alone so
  winget and /SILENT+/VERYSILENT stay truly silent. }
procedure PatchUninstallString;
var
  Value: String;
begin
  if not RegQueryStringValue(HKCU, UninstallRegKey, 'UninstallString', Value) then
  begin
    Log('Could not read UninstallString');
    Exit;
  end;
  if Pos('/IPBINDPROMPT', Uppercase(Value)) > 0 then
    Exit;
  Value := Value + ' /SILENT /IPBINDPROMPT';
  if not RegWriteStringValue(HKCU, UninstallRegKey, 'UninstallString', Value) then
    Log('Could not update UninstallString');
end;

function KeepDhcpRecordExistsOnly: Boolean;
var
  FindRec: TFindRec;
  Pattern: String;
begin
  Result := False;
  Pattern := ExpandConstant('{userappdata}\{#AppTitle}\keep-dhcp-*.txt');
  if FindFirst(Pattern, FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

procedure DeletePattern(const Pattern: String);
var
  FindRec: TFindRec;
  Dir: String;
begin
  Dir := ExtractFilePath(Pattern);
  if FindFirst(Pattern, FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
          DeleteFile(Dir + FindRec.Name);
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

{ Everything this channel writes under %APPDATA%\<AppTitle> and
  %LOCALAPPDATA%\<AppTitle>, leftover update helpers, and temp netsh
  scripts. The other channel's folders and the Inno uninstall key are
  left alone. }

#if Channel == "beta"
procedure WriteBetaUninstallChoice(Proceeded: Boolean; RemoveData: Boolean);
var
  Dir, Path, Line: String;
begin
  try
    Dir := ExpandConstant('{localappdata}\{#AppTitle}\logs');
    if not DirExists(Dir) then
      ForceDirectories(Dir);
    Path := Dir + '\ipbind-beta-' + GetDateTimeString('yyyy-mm-dd', '-', '-') + '.log';
    Line := GetDateTimeString('yyyy-mm-dd hh:nn:ss.zzz', '-', ':') +
      ' INFO Uninstall prompt: proceed=' + IntToStr(Ord(Proceeded)) +
      ' remove-data=' + IntToStr(Ord(RemoveData)) + #13#10;
    SaveStringToFile(Path, Line, True);
  except
  end;
end;
#else
procedure WriteBetaUninstallChoice(Proceeded: Boolean; RemoveData: Boolean);
begin
  { Prod never writes a log file. }
end;
#endif

{ 2.3.163 (R9): a saved DNS registration (dns-register-*.txt) is also a record of
  a change Return to DHCP still has to undo. }
function ReturnRecordExists: Boolean;
var
  FindRec: TFindRec;
begin
  Result := KeepDhcpRecordExistsOnly;
  if Result then Exit;
  if FindFirst(ExpandConstant('{userappdata}\{#AppTitle}\dns-register-*.txt'), FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

{ 2.3.163 (R8): leftovers in the install folder go on every uninstall (data or
  not), with the real staging names, and the empty folder is removed. }
procedure DeleteAppLeftovers;
var
  AppDir: String;
  Attempt: Integer;
begin
  AppDir := ExpandConstant('{app}');
  if DirExists(AppDir) then
  begin
    DeletePattern(AppDir + '\.IPbind-update-helper-*.exe');
    DeletePattern(AppDir + '\.IPbind-write-*.tmp');
    DeletePattern(AppDir + '\IPbind-Installer-v*.exe.*.new');
    DeletePattern(AppDir + '\IPbind.exe.*.new');
    DeletePattern(AppDir + '\{#ExeName}.*.new');
    DeleteFile(AppDir + '\update-error.txt');
    DeleteFile(AppDir + '\{#ExeName}.update-backup');
    { Release this folder if the uninstaller was started from inside it. }
    SetCurrentDir(ExpandConstant('{tmp}'));
    { RemoveDir removes only an empty directory; unrelated files are preserved. }
    for Attempt := 1 to 20 do
    begin
      if not DirExists(AppDir) then
        Break;
      if RemoveDir(AppDir) then
        Break;
      Sleep(100);
    end;
    Log('IPbind: install folder after uninstall: ' + AppDir +
      ', exists=' + IntToStr(Ord(DirExists(AppDir))));
  end;
end;

procedure DeleteAppData;
var
  TempDir: String;
begin
  DelTree(ExpandConstant('{userappdata}\{#AppTitle}'), True, True, True);
  DelTree(ExpandConstant('{localappdata}\{#AppTitle}'), True, True, True);
  TempDir := GetTempDir;
  DeletePattern(TempDir + 'ipbind-*.netsh');
  DeletePattern(TempDir + '.IPbind-update-helper-*.exe');
  Log('Removed {#AppTitle} data from this user profile');
end;

procedure DataLabelClick(Sender: TObject);
begin
  if RemoveDataCheckBox <> nil then
    RemoveDataCheckBox.Checked := not RemoveDataCheckBox.Checked;
end;

function ButtonWidthFor(Owner: TWinControl; const S: String): Integer;
var
  Tmp: TNewStaticText;
begin
  Tmp := TNewStaticText.Create(Owner);
  try
    Tmp.Parent := Owner;
    Tmp.Left := -ScaleX(2000);
    Tmp.AutoSize := True;
    Tmp.Caption := S;
    Result := Tmp.Width + ScaleX(28);
  finally
    Tmp.Free;
  end;
  if Result < ScaleX(90) then
    Result := ScaleX(90);
end;

{ Hidden AutoSize label used only to measure wrapped height, including descent. }
function MeasureWrappedHeight(Owner: TWinControl; const S: String; W: Integer): Integer;
var
  Tmp: TNewStaticText;
begin
  Tmp := TNewStaticText.Create(Owner);
  try
    Tmp.Parent := Owner;
    Tmp.Left := -ScaleX(2000);
    Tmp.Width := W;
    Tmp.WordWrap := True;
    Tmp.AutoSize := True;
    Tmp.Caption := S;
    Result := Tmp.Height;
  finally
    Tmp.Free;
  end;
end;

{ Windows draws the checkbox glyph at the left of the caption-less control.
  Ask the current visual theme for its real size (TFileTime has the same two
  32-bit fields as SIZE). ScaleX/ScaleY follow the dialog font, so the gap is
  converted from the window's actual DPI instead. }
function GapGetDpiForWindow(hWnd: HWND): Cardinal;
  external 'GetDpiForWindow@user32.dll stdcall';

function GapOpenThemeDataForDpi(hWnd: HWND; ClassList: String; Dpi: Cardinal): INT_PTR;
  external 'OpenThemeDataForDpi@uxtheme.dll stdcall';

function GapGetThemePartSize(Theme: INT_PTR; DC: INT_PTR; PartId: Integer;
  StateId: Integer; Rect: Integer; SizeType: Integer; var Size: TFileTime): Integer;
  external 'GetThemePartSize@uxtheme.dll stdcall';

function GapCloseThemeData(Theme: INT_PTR): Integer;
  external 'CloseThemeData@uxtheme.dll stdcall';

function UninstallPromptDpi(Form: TSetupForm): Integer;
begin
  Result := GapGetDpiForWindow(Form.Handle);
  if Result <= 0 then
    Result := 96;
end;

function UninstallCheckGlyphWidth(Form: TSetupForm): Integer;
var
  Dpi: Integer;
  Theme: INT_PTR;
  Size: TFileTime;
begin
  Dpi := UninstallPromptDpi(Form);
  Result := (13 * Dpi + 48) div 96;
  Theme := GapOpenThemeDataForDpi(Form.Handle, 'Button', Dpi);
  if Theme <> 0 then
  begin
    try
      { BP_CHECKBOX = 3, CBS_UNCHECKEDNORMAL = 1, TS_TRUE = 1. }
      if GapGetThemePartSize(Theme, 0, 3, 1, 0, 1, Size) = 0 then
        if Size.dwLowDateTime > 0 then
          Result := Size.dwLowDateTime;
    finally
      GapCloseThemeData(Theme);
    end;
  end;
end;

{ Builds the prompt's controls on Form and returns the client height the
  content needs. Run once on a throw-away form to measure, then on the real
  form, so the dialog is exactly as tall as its text (no empty band). }
function BuildUninstallPrompt(Form: TSetupForm; ShowWarn: Boolean; FormH: Integer): Integer;
var
  Title, Body, Warn, DataLabel: TNewStaticText;
  UninstallBtn, CancelBtn: TNewButton;
  MarginX, MarginY, InnerW, Y, BoxSize, LabelLeft, LabelW, NeedH, LineH: Integer;
  BtnW1, BtnW2, BtnH, BtnY: Integer;
begin
  MarginX := ScaleX(20);
  MarginY := ScaleY(16);
  InnerW := Form.ClientWidth - (MarginX * 2);
  Y := MarginY;

  Title := TNewStaticText.Create(Form);
  Title.Parent := Form;
  Title.Left := MarginX;
  Title.Top := Y;
  Title.Width := InnerW;
  Title.AutoSize := True;
  Title.WordWrap := True;
  Title.Font.Name := 'Segoe UI';
  Title.Font.Size := 11;
  Title.Font.Style := [fsBold];
  Title.Caption := 'Uninstall {#AppTitle}?';
  Y := Title.Top + Title.Height + ScaleY(10);

  Body := TNewStaticText.Create(Form);
  Body.Parent := Form;
  Body.Left := MarginX;
  Body.Top := Y;
  Body.Width := InnerW;
  Body.AutoSize := True;
  Body.WordWrap := True;
  Body.Caption := 'This removes the app and its shortcuts. Saved IP lists and settings stay on this PC unless you also choose to remove them.';
  Y := Body.Top + Body.Height + ScaleY(12);

  if ShowWarn then
  begin
    Warn := TNewStaticText.Create(Form);
    Warn.Parent := Form;
    Warn.Left := MarginX;
    Warn.Top := Y;
    Warn.Width := InnerW;
    Warn.AutoSize := True;
    Warn.WordWrap := True;
    Warn.Caption := '{#AppTitle} still has a record of changes it made to an adapter. If they are still applied, use Return to DHCP first. Uninstall will also delete the record used to undo them.';
    Y := Warn.Top + Warn.Height + ScaleY(14);
  end;

  BoxSize := ScaleY(18);
  if BoxSize < ScaleX(16) then
    BoxSize := ScaleX(16);
  { UnclipInnoChecks below moves the control left by Pad; the glyph is drawn
    at that left edge. Keep the control's padding so the glyph is not clipped,
    but place the label 8 DIP after the actual glyph. }
  LabelLeft := MarginX - ScaleX(4) + UninstallCheckGlyphWidth(Form) +
    (8 * UninstallPromptDpi(Form) + 48) div 96;
  LabelW := Form.ClientWidth - MarginX - LabelLeft;
  NeedH := MeasureWrappedHeight(Form, 'Also remove all {#AppTitle} data (saved IP lists, settings, and the setup reminder)', LabelW);
  LineH := MeasureWrappedHeight(Form, 'Ag', LabelW);
  { Extra room so descenders are not clipped, at every DPI. }
  if NeedH < BoxSize then
    NeedH := BoxSize;
  NeedH := NeedH + ScaleY(4);

  { The box is centred on the first line of its caption. }
  RemoveDataCheckBox := TNewCheckBox.Create(Form);
  RemoveDataCheckBox.Parent := Form;
  RemoveDataCheckBox.Caption := '';
  RemoveDataCheckBox.Left := MarginX;
  RemoveDataCheckBox.Top := Y + ((LineH - BoxSize) div 2);
  RemoveDataCheckBox.Width := BoxSize;
  RemoveDataCheckBox.Height := BoxSize;
  RemoveDataCheckBox.Checked := RemoveDataRequested;
  RemoveDataCheckBox.TabOrder := 0;
  UnclipInnoChecks(Form);
  { The padded checkbox must not cover the label now sitting beside it. }
  if RemoveDataCheckBox.Left + RemoveDataCheckBox.Width > LabelLeft then
    RemoveDataCheckBox.Width := LabelLeft - RemoveDataCheckBox.Left;

  DataLabel := TNewStaticText.Create(Form);
  DataLabel.Parent := Form;
  DataLabel.Left := LabelLeft;
  DataLabel.Top := Y;
  DataLabel.Width := LabelW;
  DataLabel.AutoSize := True;
  DataLabel.WordWrap := True;
  DataLabel.Caption := 'Also remove all {#AppTitle} data (saved IP lists, settings, and the setup reminder)';
  DataLabel.OnClick := @DataLabelClick;
  Y := Y + NeedH + ScaleY(20);

  BtnH := ScaleY(28);
  BtnW1 := ButtonWidthFor(Form, 'Uninstall');
  BtnW2 := ButtonWidthFor(Form, 'Cancel');
  BtnY := Y;
  if FormH > 0 then
    BtnY := FormH - MarginY - BtnH;
  if BtnY < Y then
    BtnY := Y;
  CancelBtn := TNewButton.Create(Form);
  CancelBtn.Parent := Form;
  CancelBtn.Caption := 'Cancel';
  CancelBtn.Width := BtnW2;
  CancelBtn.Height := BtnH;
  CancelBtn.Left := Form.ClientWidth - MarginX - BtnW2;
  CancelBtn.Top := BtnY;
  CancelBtn.Cancel := True;
  CancelBtn.ModalResult := mrCancel;
  CancelBtn.TabOrder := 2;

  UninstallBtn := TNewButton.Create(Form);
  UninstallBtn.Parent := Form;
  UninstallBtn.Caption := 'Uninstall';
  UninstallBtn.Width := BtnW1;
  UninstallBtn.Height := BtnH;
  UninstallBtn.Left := CancelBtn.Left - ScaleX(8) - BtnW1;
  UninstallBtn.Top := BtnY;
  UninstallBtn.Default := False;
  UninstallBtn.ModalResult := mrOk;
  UninstallBtn.TabOrder := 1;

  { Focus starts on the checkbox, not Uninstall, so a stray Enter or a
    double-click carried over from Installed apps does not remove anything. }
  Form.ActiveControl := RemoveDataCheckBox;
  Result := BtnY + BtnH + MarginY;
end;

function NewPromptForm(DesignH: Integer): TSetupForm;
begin
  { Inno 6.6+: size in 96-DPI design pixels (scaled by the function);
    ClientWidth/ClientHeight are read-only afterwards. }
  Result := CreateCustomForm(470, DesignH, True, True);
  Result.Caption := 'Uninstall {#AppTitle}';
  Result.BorderStyle := bsDialog;
  Result.Position := poScreenCenter;
  Result.Font.Name := 'Segoe UI';
  Result.Font.Size := 9;
  Result.Color := clBtnFace;
end;

{ Blocking first step of an interactive uninstall. Nothing has been removed
  while it is up; Cancel returns False and InitializeUninstall aborts. }
function ShowUninstallDataPrompt: Boolean;
var
  Form: TSetupForm;
  ShowWarn: Boolean;
  NeedPx, DesignH: Integer;
begin
  ShowWarn := ReturnRecordExists;
  Form := NewPromptForm(400);
  try
    NeedPx := BuildUninstallPrompt(Form, ShowWarn, 0);
  finally
    RemoveDataCheckBox := nil;
    Form.Free;
  end;
  { Back to design pixels, rounded up. }
  DesignH := (NeedPx * 1000 + ScaleY(1000) - 1) div ScaleY(1000);
  Form := NewPromptForm(DesignH);
  try
    BuildUninstallPrompt(Form, ShowWarn, Form.ClientHeight);
    Result := Form.ShowModal = mrOk;
    if Result then
      RemoveDataRequested := RemoveDataCheckBox.Checked;
    Log('Uninstall prompt: ' + IntToStr(Ord(Result)) + ', remove data: ' + IntToStr(Ord(RemoveDataRequested)));
    WriteBetaUninstallChoice(Result, RemoveDataRequested);
  finally
    RemoveDataCheckBox := nil;
    Form.Free;
  end;
end;

function QuotedParam(const S: String): String;
begin
  if (Pos(' ', S) > 0) or (Pos('"', S) > 0) then
    Result := AddQuotes(S)
  else
    Result := S;
end;

{ Relaunch as /SILENT /IPBINDPROMPT so Inno skips ConfirmUninstall. }
function RelaunchWithPrompt: Boolean;
var
  Args, P: String;
  I, ResultCode: Integer;
begin
  Result := False;
  Args := '/SILENT /IPBINDPROMPT';
  for I := 1 to ParamCount do
  begin
    P := ParamStr(I);
    if (CompareText(P, '/SILENT') <> 0) and
       (CompareText(P, '/VERYSILENT') <> 0) and
       (CompareText(P, '/IPBINDPROMPT') <> 0) then
      Args := Args + ' ' + QuotedParam(P);
  end;
  if not Exec(ExpandConstant('{uninstallexe}'), Args, '', SW_SHOWNORMAL, ewNoWait, ResultCode) then
  begin
    Log('Could not relaunch the uninstaller with the data prompt');
    { Fall back to showing the prompt in this process (Inno's Yes/No will follow). }
    Result := ShowUninstallDataPrompt;
    Exit;
  end;
  Result := False;
end;

function InitializeUninstall: Boolean;
begin
  RemoveDataRequested := RemoveDataCommandLineRequested;

  if CmdLineParamExists('/IPBINDPROMPT') then
  begin
    { Our interactive path uses /SILENT + /IPBINDPROMPT. Still show the
      form unless this is a truly quiet /VERYSILENT run. }
    if CmdLineParamExists('/VERYSILENT') then
    begin
      Result := True;
      Exit;
    end;
    Result := ShowUninstallDataPrompt;
    Exit;
  end;

  if UninstallSilent then
  begin
    Result := True;
    Exit;
  end;

  Result := RelaunchWithPrompt;
end;

{ 2.3.163 (R1): the user's current launch-check choice (About writes it). }
function ExistingUpdateMode(var Mode: String): Boolean;
var S: AnsiString;
begin
  Result := False;
  if LoadStringFromFile(ExpandConstant('{userappdata}\{#AppTitle}\update-check.txt'), S) then
  begin
    Mode := Lowercase(Trim(String(S)));
    Result := (Mode = 'auto') or (Mode = 'manual');
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  M: String;
begin
  { Review L2: seed the tick from update-check.txt only the first time the Tasks page is shown,
    so going Back and forward again keeps what the user ticked or unticked. }
  if (CurPageID = wpSelectTasks) and (not TasksSeeded) and ExistingUpdateMode(M) then
  begin
    TasksSeeded := True;
    if M = 'auto' then WizardSelectTasks('autoupdatecheck')
    else WizardSelectTasks('!autoupdatecheck');
  end;
  { RunList is filled when the Finished page is shown; re-apply in case a
    later Inno version resets Offset. }
  if (CurPageID = wpSelectTasks) or (CurPageID = wpFinished) then
    UnclipInnoChecks(WizardForm);
end;

{ 2.3.164 (C1, gilfoyle Critical): Inno deletes the old exe before it renames the new copy
  into place, and does not back it up. When that rename failed (MoveFile code 5 while
  Bitdefender held the new file on Dec 5 2026), rollback left no exe at all. Now the old exe
  is copied aside at ssInstall and put back in DeinitializeSetup if the install did not
  finish or the exe is missing; the copy is removed once the install succeeded. A failed backup is retried, then aborts before any replace. }
var
  UpdExe, UpdBackup: String;
  { UpdBackupMade is set only when THIS run copied a backup at ssInstall.
    DeinitializeSetup must not restore a leftover .update-backup from an earlier run
    (for example if Setup is cancelled before ssInstall). }
  UpdBackupMade, UpdInstallDone: Boolean;

function TryBackupExistingExe: Boolean;
var
  I: Integer;
begin
  Result := False;
  UpdExe := ExpandConstant('{app}\{#ExeName}');
  UpdBackup := UpdExe + '.update-backup';
  if not FileExists(UpdExe) then
  begin
    Result := True;
    Exit;
  end;
  DeleteFile(UpdBackup);
  for I := 1 to 5 do
  begin
    if CopyFile(UpdExe, UpdBackup, False) then
    begin
      UpdBackupMade := True;
      Log('IPbind: backed up ' + UpdExe + ' to ' + UpdBackup);
      Result := True;
      Exit;
    end;
    Log('IPbind: backup attempt ' + IntToStr(I) + ' of 5 failed');
    Sleep(500);
  end;
  Log('IPbind: could not back up ' + UpdExe + '; aborting so the existing exe is left in place');
end;

{ 2.3.166: MessageBoxW can be topmost; Inno's MsgBox cannot.
  Flags: MB_OK (0) or MB_ICONERROR ($10) or MB_SYSTEMMODAL ($1000) or
  MB_SETFOREGROUND ($10000) or MB_TOPMOST ($40000) = $51010.
  hWnd 0: do not parent to the hidden /VERYSILENT wizard. }
function MessageBoxW(hWnd: HWND; lpText, lpCaption: String; uType: LongWord): Integer;
  external 'MessageBoxW@user32.dll stdcall';

{ 2.3.165 (RC pass list item 3): the user must be told why an update failed.
  During an in-app update from 148, 163b or 164b, the OLD version's helper runs this
  installer and relaunches the old app, which does not read update-error.txt, so only
  this installer can tell them. Not SuppressibleMsgBox, so it still shows under the
  helper's /VERYSILENT /SUPPRESSMSGBOXES. Every helper (148, 163b, 164b) waits for
  Setup with no timeout, so the box can stay up until the user clicks OK.
  Only for silent runs (R2): an interactive Setup already shows its own error page.
  /IPBINDAPPSHOWSUPDATEERROR (R3): passed by the 2.3.165+ helper, whose app shows
  update-error.txt itself, so the installer skips its box (and logs that it did).
  /IPBINDTESTNOTICELOG (test only, explicit switch) logs the text instead of showing it.
  The curly apostrophe is written as the char code $2019 (Unicode Inno), which keeps
  this file plain ASCII.
  2.3.166: Inno MsgBox cannot be made topmost, so the box is shown with user32
  MessageBoxW and MB_OK or MB_ICONERROR or MB_SYSTEMMODAL ($1000) or
  MB_SETFOREGROUND ($10000) or MB_TOPMOST ($40000). Owner is 0: the in-app
  updater runs /VERYSILENT, and a MessageBox parented to the hidden wizard can
  itself stay hidden or behind another window. }
function UpdateFailedNoticeText: String;
var
  LogPath: String;
begin
  LogPath := ExpandConstant('{log}');
  if LogPath = '' then
    LogPath := 'the Setup log in your Temp folder';
  Result := 'IPbind couldn' + #$2019 + 't install the update, so your current version was kept. ' +
    'Another program, often antivirus, may have blocked the file. Details: ' + LogPath + '.';
end;

procedure ShowUpdateFailedNotice;
var
  Notice: String;
begin
  if not WizardSilent then
  begin
    Log('IPbind: update-failed notice not shown (interactive Setup shows its own error)');
    Exit;
  end;
  Notice := UpdateFailedNoticeText;
  if CmdLineParamExists('/IPBINDAPPSHOWSUPDATEERROR') then
    Log('IPbind: update-failed notice skipped (the app shows update-error.txt): ' + Notice)
  else if CmdLineParamExists('/IPBINDTESTNOTICELOG') then
    Log('IPbind: update-failed notice (test switch, not shown): ' + Notice)
  else
  begin
    Log('IPbind: showing the update-failed notice: ' + Notice);
    MessageBoxW(0, Notice, '{#AppTitle}', $51010);
  end;
end;

{ R1: the restore itself failed, so there is no working exe and no app to show
  update-error.txt. Always shown (silent or not, with or without
  /IPBINDAPPSHOWSUPDATEERROR); only the test switch turns it into a log line. }
function RestoreFailedNoticeText: String;
begin
  Result := 'IPbind couldn' + #$2019 + 't install the update and couldn' + #$2019 +
    't put the previous version back. A copy is saved at ' + UpdBackup +
    '. Reinstall IPbind from ipbind.com.';
end;

procedure ShowRestoreFailedNotice;
var
  Notice: String;
begin
  Notice := RestoreFailedNoticeText;
  if CmdLineParamExists('/IPBINDTESTNOTICELOG') then
    Log('IPbind: restore-failed notice (test switch, not shown): ' + Notice)
  else
  begin
    Log('IPbind: showing the restore-failed notice: ' + Notice);
    MessageBoxW(0, Notice, '{#AppTitle}', $51010);
  end;
end;

function Utf16Needle(const K: String): AnsiString;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to Length(K) do
    Result := Result + Chr(Ord(K[I])) + #0;
end;

{ True when FileName is an IPbind executable: its version resource names the product IPbind. }
function IsIPbindExecutable(const FileName: String): Boolean;
var
  S: AnsiString;
  P: Integer;
  After: AnsiString;
begin
  Result := False;
  if not FileExists(FileName) then
    Exit;
  if not LoadStringFromFile(FileName, S) then
    Exit;
  P := Pos(Utf16Needle('ProductName'), S);
  if P = 0 then
    Exit;
  After := Copy(S, P + Length(Utf16Needle('ProductName')), 80);
  Result := Pos(Utf16Needle('IPbind'), After) > 0;
end;

function FolderIsEmpty(const Dir: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Dir) + '*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
          Result := False;
      until (not FindNext(FindRec)) or (not Result);
    finally
      FindClose(FindRec);
    end;
  end
  else
    Result := False;
end;

{ True when every entry is a file IPbind or its installer creates. }
function IsOwnedInstallEntry(const Name: String): Boolean;
var
  N: String;
begin
  N := Lowercase(Name);
  Result :=
    (N = Lowercase('{#ExeName}')) or
    (N = Lowercase('{#ExeName}.update-backup')) or
    (N = Lowercase('{#ExeName}.settings.ini')) or
    (N = 'license.txt') or
    (N = 'update-error.txt') or
    ((Pos('.ipbind-update-helper-', N) = 1) and (Copy(N, Length(N) - 3, 4) = '.exe')) or
    ((Pos('.ipbind-write-', N) = 1) and (Copy(N, Length(N) - 3, 4) = '.tmp')) or
    ((Pos('ipbind-installer-v', N) = 1) and (Copy(N, Length(N) - 3, 4) = '.new')) or
    ((Copy(N, 1, 5) = 'unins') and (Length(N) = 12) and
      ((Copy(N, 9, 4) = '.exe') or (Copy(N, 9, 4) = '.dat') or (Copy(N, 9, 4) = '.msg')) and
      (Copy(N, 6, 1) >= '0') and (Copy(N, 6, 1) <= '9') and
      (Copy(N, 7, 1) >= '0') and (Copy(N, 7, 1) <= '9') and
      (Copy(N, 8, 1) >= '0') and (Copy(N, 8, 1) <= '9'));
end;

function FolderIsEmptyOrOwned(const Dir: String): Boolean;
var
  FindRec: TFindRec;
  Previous: String;
  HaveApp: Boolean;
begin
  Result := False;
  if RegQueryStringValue(HKCU, UninstallRegKey, 'InstallLocation', Previous) then
    if CompareText(RemoveBackslashUnlessRoot(Previous), RemoveBackslashUnlessRoot(Dir)) = 0 then
    begin
      Result := True;
      Exit;
    end;

  { Without the app exe, only an empty folder is ours. If the folder cannot be listed, warn. }
  Result := True;
  HaveApp := False;
  if FindFirst(AddBackslash(Dir) + '*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
        begin
          if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) or
             (FindRec.Attributes and $400 <> 0) or
             not IsOwnedInstallEntry(FindRec.Name) then
            Result := False;
          if CompareText(FindRec.Name, '{#ExeName}') = 0 then
            HaveApp := IsIPbindExecutable(AddBackslash(Dir) + FindRec.Name);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end
  else
  begin
    Log('IPbind: could not list ' + Dir + '; showing the Folder Exists warning.');
    Result := False;
    Exit;
  end;
  if Result and not HaveApp then
  begin
    { Files with generic names (LICENSE.txt, update-error.txt, unins000.*) are not
      evidence of an IPbind install unless the real app exe is present. }
    Result := FolderIsEmpty(Dir);
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  Dir := WizardForm.DirEdit.Text;
  if not DirExists(Dir) then
    Exit;
  if FolderIsEmptyOrOwned(Dir) then
  begin
    Log('IPbind: destination is empty or belongs to IPbind: ' + Dir);
    Exit;
  end;
  if MessageBoxW(WizardForm.Handle,
       'The folder:' + #13#10 + #13#10 + Dir + #13#10 + #13#10 +
       'already exists. Would you like to install to that folder anyway?',
       'Folder Exists', $00000004 or $00000020 or $00000100) <> 6 then
    Result := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  UpdExe := ExpandConstant('{app}\{#ExeName}');
  UpdBackup := UpdExe + '.update-backup';
  { Test only: abort once the install folder is known and before a backup or
    any file replace, so a leftover .update-backup can be checked against the
    this-run flag. }
  if CmdLineParamExists('/IPBINDTESTABORTBEFOREINSTALL') then
  begin
    Log('IPbind: test abort before ssInstall');
    Result := 'IPbind test abort before install.';
    Exit;
  end;
  if not TryBackupExistingExe then
  begin
    Result := 'IPbind could not back up the existing app and will not replace it.';
    ShowUpdateFailedNotice;
  end;
end;

procedure DeinitializeSetup;
var
  I: Integer;
  Restored: Boolean;
begin
  if not UpdBackupMade then
    Exit;
  if UpdInstallDone and FileExists(UpdExe) then
  begin
    if not DeleteFile(UpdBackup) then
      Log('IPbind: could not delete ' + UpdBackup + ' after a successful update');
    Exit;
  end;
  if not FileExists(UpdBackup) then
  begin
    Log('IPbind: backup missing; cannot restore ' + UpdExe);
    Exit;
  end;
  Log('IPbind: the install did not finish or ' + UpdExe + ' is missing; restoring the previous exe');
  Restored := False;
  for I := 1 to 60 do
  begin
    if CopyFile(UpdBackup, UpdExe, False) then
    begin
      Restored := True;
      Break;
    end;
    Sleep(500);
  end;
  if Restored then
  begin
    Log('IPbind: restored the previous exe from ' + UpdBackup);
    if not DeleteFile(UpdBackup) then
      Log('IPbind: could not delete ' + UpdBackup);
    ShowUpdateFailedNotice;
  end
  else
  begin
    Log('IPbind: could not restore the previous exe; it is kept at ' + UpdBackup);
    ShowRestoreFailedNotice;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  SettingsDir: String;
  Mode, Existing: String;
begin
  if CurStep = ssPostInstall then
  begin
    UpdInstallDone := True;
    SettingsDir := ExpandConstant('{userappdata}\{#AppTitle}');
    if WizardSilent and ExistingUpdateMode(Existing) then
      Mode := Existing   { 2.3.163 (R1): keep the user's About choice on silent/in-app updates }
    else if WizardIsTaskSelected('autoupdatecheck') then
      Mode := 'auto'
    else
      Mode := 'manual';
    { 2.3.156 (gilfoyle L1): CI and test runs set IPBIND_SKIP_UPDATE_PING=1.
      Every install used to write 'auto' here and undo the CI 'manual' guard,
      so with that variable set the installer writes 'manual' instead. }
    if GetEnv('IPBIND_SKIP_UPDATE_PING') = '1' then
    begin
      Mode := 'manual';
      Log('IPBIND_SKIP_UPDATE_PING=1: saving update-check.txt as manual');
    end;
    if not ForceDirectories(SettingsDir) or
       not SaveStringToFile(SettingsDir + '\update-check.txt', Mode, False) then
      Log('Could not save update-check.txt in ' + SettingsDir);
    PatchUninstallString;
    if not RegWriteStringValue(HKCU, UninstallRegKey, 'DisplayVersion', '{#AppDisplayVersion}') then
      Log('Could not set DisplayVersion to {#AppDisplayVersion}');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if RemoveDataRequested then
      DeleteAppData;
    DeleteAppLeftovers;
  end
  else if CurUninstallStep = usDone then
  begin
    { Last chance to remove the empty install folder. }
    DeleteAppLeftovers;
    UninstallFinished := True;
  end;
end;

procedure DeinitializeUninstall;
begin
  if UninstallFinished then
  begin
    { Remove only an empty directory, after the uninstall has finished. }
    if DirExists(ExpandConstant('{app}')) then
    begin
      SetCurrentDir(ExpandConstant('{tmp}'));
      RemoveDir(ExpandConstant('{app}'));
    end;
  end;
end;

[UninstallDelete]
; Remove the install folder only when it is empty.
Type: dirifempty; Name: "{app}"
