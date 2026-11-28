Unicode true
RequestExecutionLevel user
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

Name "Disk Space Analyzer"
OutFile "${SetupPath}"
InstallDir "$LOCALAPPDATA\Programs\DiskSpaceAnalyzer"
SetCompressor /SOLID lzma
Icon "${ProductIcon}"
UninstallIcon "${ProductIcon}"
VIProductVersion "${FileVersion}"
VIAddVersionKey /LANG=1041 "ProductName" "Disk Space Analyzer"
VIAddVersionKey /LANG=1041 "FileDescription" "Disk Space Analyzer セットアップ"
VIAddVersionKey /LANG=1041 "FileVersion" "${AppVersion}"
VIAddVersionKey /LANG=1041 "ProductVersion" "${AppVersion}"
VIAddVersionKey /LANG=1041 "LegalCopyright" "Disk Space Analyzer"
!define RegPath "Software\Microsoft\Windows\CurrentVersion\Uninstall\DiskSpaceAnalyzer"
!define MUI_ICON "${ProductIcon}"
!define MUI_UNICON "${ProductIcon}"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Japanese"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "Windows x64 が必要です。"
    Abort
  ${EndIf}
  SetShellVarContext current
  SetRegView 64
FunctionEnd
Function un.onInit
  SetShellVarContext current
  SetRegView 64
FunctionEnd

!macro CheckClosed
  IfFileExists "$INSTDIR\DiskSpaceAnalyzer.exe" 0 ready
  ClearErrors
  FileOpen $0 "$INSTDIR\DiskSpaceAnalyzer.exe" a
  IfErrors busy
  FileClose $0
  Goto ready
  busy:
    MessageBox MB_OK "Disk Space Analyzer を終了してから再実行してください。" /SD IDOK
    Abort
  ready:
!macroend

Section "アプリ本体" Product
  SectionIn RO
  !insertmacro CheckClosed
  SetOutPath "$INSTDIR"
  File /r "${SourceDir}\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Disk Space Analyzer.lnk" "$INSTDIR\DiskSpaceAnalyzer.exe"
  WriteRegStr HKCU "${RegPath}" "DisplayName" "Disk Space Analyzer"
  WriteRegStr HKCU "${RegPath}" "DisplayVersion" "${AppVersion}"
  WriteRegStr HKCU "${RegPath}" "DisplayIcon" "$INSTDIR\DiskSpaceAnalyzer.exe"
  WriteRegStr HKCU "${RegPath}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${RegPath}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${RegPath}" "NoModify" 1
  WriteRegDWORD HKCU "${RegPath}" "NoRepair" 1
SectionEnd

Section /o "デスクトップにショートカットを作成" Desktop
  CreateShortcut "$DESKTOP\Disk Space Analyzer.lnk" "$INSTDIR\DiskSpaceAnalyzer.exe"
SectionEnd

Section "Uninstall"
  !insertmacro CheckClosed
  !include "${UninstallFiles}"
  Delete "$SMPROGRAMS\Disk Space Analyzer.lnk"
  Delete "$DESKTOP\Disk Space Analyzer.lnk"
  DeleteRegKey HKCU "${RegPath}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
