Unicode true
RequestExecutionLevel user
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
!ifndef RegPath
!define RegPath "Software\Microsoft\Windows\CurrentVersion\Uninstall\DiskSpaceAnalyzer"
!endif
!ifndef LegacyProductName
!define LegacyProductName "Disk Space Analyzer"
!endif

Name "${ProductName}"
OutFile "${SetupPath}"
InstallDir "$LOCALAPPDATA\Programs\DiskSpaceAnalyzer"
SetCompressor /SOLID zlib
Icon "${ProductIcon}"
UninstallIcon "${ProductIcon}"
VIProductVersion "${FileVersion}"
VIAddVersionKey /LANG=1041 "ProductName" "${ProductName}"
VIAddVersionKey /LANG=1041 "FileDescription" "${ProductName} セットアップ"
VIAddVersionKey /LANG=1041 "FileVersion" "${AppVersion}"
VIAddVersionKey /LANG=1041 "ProductVersion" "${AppVersion}"
VIAddVersionKey /LANG=1041 "LegalCopyright" "${Copyright}"
!define MUI_ICON "${ProductIcon}"
!define MUI_UNICON "${ProductIcon}"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${EulaPath}"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Japanese"

Var Stage
Var Backup
Var InstallerMutex

!macro AcquireInstallerLock
  System::Call 'kernel32::CreateMutexW(p0, i0, w "Local\${ProductName} Setup") p.r0 ?e'
  Pop $1
  StrCpy $InstallerMutex $0
  ${If} $0 == 0
  ${OrIf} $1 == 183
    SetErrorLevel 2
    MessageBox MB_OK "セットアップまたはアンインストールは既に実行中です。" /SD IDOK
    Abort
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "Windows x64 が必要です。"
    Abort
  ${EndIf}
  SetShellVarContext current
  SetRegView 64
  !insertmacro AcquireInstallerLock
FunctionEnd
Function un.onInit
  SetShellVarContext current
  SetRegView 64
  !insertmacro AcquireInstallerLock
FunctionEnd

!macro CheckClosed
  ${If} ${FileExists} "$INSTDIR\DiskSpaceAnalyzer.exe"
    ClearErrors
    FileOpen $0 "$INSTDIR\DiskSpaceAnalyzer.exe" a
    ${If} ${Errors}
      SetErrorLevel 2
      MessageBox MB_OK "${ProductName} を終了してから再実行してください。" /SD IDOK
      Abort
    ${EndIf}
    FileClose $0
  ${EndIf}
!macroend

!include "${UninstallFiles}"

Function PrepareInstall
  StrCpy $Stage "$INSTDIR.__nx-stage"
  StrCpy $Backup "$INSTDIR.__nx-rollback"
  SetOutPath "$TEMP"
  ClearErrors

  ; A pending live directory was promoted before the previous run committed.
  ${If} ${FileExists} "$INSTDIR\.nx-update-pending"
    !insertmacro CheckClosed
    ${If} ${FileExists} "$Stage\."
      Goto recoveryError
    ${EndIf}
    Rename "$INSTDIR" "$Stage"
    IfErrors recoveryError
  ${EndIf}

  ${If} ${FileExists} "$Backup\."
    ${IfNot} ${FileExists} "$Backup\DiskSpaceAnalyzer.exe"
      Goto recoveryError
    ${EndIf}
    ${IfNot} ${FileExists} "$INSTDIR\."
      Rename "$Backup" "$INSTDIR"
      IfErrors recoveryError
    ${Else}
      ; Preserve the old installation and any extra files before the next update.
      GetTempFileName $0 "$TEMP"
      IfErrors recoveryError
      Delete "$0"
      ${GetFileName} "$0" $0
      Rename "$Backup" "$INSTDIR.__nx-prior-$0"
      IfErrors recoveryError
    ${EndIf}
  ${EndIf}

  ${If} ${FileExists} "$Stage\."
    ${IfNot} ${FileExists} "$Stage\.nx-update-pending"
      Goto recoveryError
    ${EndIf}
    !insertmacro RemoveAppPayload "$Stage"
    Delete "$Stage\Uninstall.exe"
    Delete "$Stage\.nx-update-pending"
    ClearErrors
    RMDir "$Stage"
    IfErrors recoveryError
  ${EndIf}

  ${If} ${FileExists} "$INSTDIR\."
  ${AndIfNot} ${FileExists} "$INSTDIR\DiskSpaceAnalyzer.exe"
    Goto recoveryError
  ${EndIf}
  Return

  recoveryError:
    SetErrorLevel 3
    MessageBox MB_OK "インストール先または復旧用フォルダーを確認してください。既存ファイルは保持しています。" /SD IDOK
    Abort
FunctionEnd

Section "アプリ本体" Product
  SectionIn RO
  Call PrepareInstall
  !insertmacro CheckClosed
  ClearErrors
  SetOutPath "$Stage"
  IfErrors installError
  FileOpen $0 "$Stage\.nx-update-pending" w
  IfErrors installError
  FileClose $0
  File /r "${SourceDir}\*.*"
  IfErrors installError
  WriteUninstaller "$Stage\Uninstall.exe"
  IfErrors installError
  SetOutPath "$TEMP"
  !insertmacro CheckClosed
  ClearErrors
  ${If} ${FileExists} "$INSTDIR\."
    Rename "$INSTDIR" "$Backup"
    IfErrors installError
  ${EndIf}
  Rename "$Stage" "$INSTDIR"
  IfErrors promotionError
  ClearErrors
  Delete "$INSTDIR\.nx-update-pending"
  IfErrors promotionError

  ClearErrors
  CreateShortcut "$SMPROGRAMS\${ProductName}.lnk" "$INSTDIR\DiskSpaceAnalyzer.exe"
  ${IfNot} ${Errors}
    ReadRegStr $1 HKCU "${RegPath}" "InstallLocation"
    ${If} $1 == $INSTDIR
      Delete "$SMPROGRAMS\${LegacyProductName}.lnk"
      ${If} ${FileExists} "$DESKTOP\${ProductName}.lnk"
        Delete "$DESKTOP\${LegacyProductName}.lnk"
      ${ElseIf} ${FileExists} "$DESKTOP\${LegacyProductName}.lnk"
        Rename "$DESKTOP\${LegacyProductName}.lnk" "$DESKTOP\${ProductName}.lnk"
      ${EndIf}
    ${EndIf}
  ${EndIf}
  WriteRegStr HKCU "${RegPath}" "DisplayName" "${ProductName}"
  WriteRegStr HKCU "${RegPath}" "DisplayVersion" "${AppVersion}"
  WriteRegStr HKCU "${RegPath}" "DisplayIcon" "$INSTDIR\DiskSpaceAnalyzer.exe"
  WriteRegStr HKCU "${RegPath}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${RegPath}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${RegPath}" "NoModify" 1
  WriteRegDWORD HKCU "${RegPath}" "NoRepair" 1
  Goto installDone

  promotionError:
    ${If} ${FileExists} "$INSTDIR\.nx-update-pending"
      Rename "$INSTDIR" "$Stage"
    ${EndIf}
    ${IfNot} ${FileExists} "$INSTDIR\."
    ${AndIf} ${FileExists} "$Backup\DiskSpaceAnalyzer.exe"
      Rename "$Backup" "$INSTDIR"
    ${EndIf}
  installError:
    SetOutPath "$TEMP"
    SetErrorLevel 3
    MessageBox MB_OK "インストールを完了できませんでした。使用中のアプリを閉じ、空き容量と保存先の権限を確認して再実行してください。" /SD IDOK
    Abort
  installDone:
SectionEnd

Section /o "デスクトップにショートカットを作成" Desktop
  CreateShortcut "$DESKTOP\${ProductName}.lnk" "$INSTDIR\DiskSpaceAnalyzer.exe"
SectionEnd

Section "Uninstall"
  !insertmacro CheckClosed
  !insertmacro RemoveAppPayload "$INSTDIR"
  Delete "$SMPROGRAMS\${ProductName}.lnk"
  Delete "$DESKTOP\${ProductName}.lnk"
  Delete "$SMPROGRAMS\${LegacyProductName}.lnk"
  Delete "$DESKTOP\${LegacyProductName}.lnk"
  DeleteRegKey HKCU "${RegPath}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
