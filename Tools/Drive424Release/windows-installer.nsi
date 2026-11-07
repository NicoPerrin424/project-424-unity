; NSIS 3.13: fixed current-user installation, no shell command files or elevation.
Unicode true
RequestExecutionLevel user
Name "Drive 424"
OutFile "${OUTPUT}"
BrandingText "PERRINN"
Caption "Install Drive 424"
SetCompressor /SOLID lzma
ShowInstDetails nevershow
!include "MUI2.nsh"
!include "FileFunc.nsh"
Var Automated
Function .onInit
  StrCpy $Automated ""
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/AUTOMATED" $1
  IfErrors normal
  StrCpy $Automated "--automated"
normal:
FunctionEnd
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Drive 424"
!define MUI_WELCOMEPAGE_TEXT "Install Drive 424 on this computer, then download tracks and drive from perrinn.com.$\r$\n$\r$\nThe connection starts now and at Windows sign-in. Click Install to continue."
!define MUI_WELCOMEPAGE_NEXT "Install"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Drive 424 is installed"
!define MUI_FINISHPAGE_TEXT "Return to Drive 424 in your browser and approve the connection.$\r$\n$\r$\nThe connection starts at Windows sign-in. Use Start connection on the page if needed."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open Drive 424"
!define MUI_FINISHPAGE_RUN_FUNCTION OpenDrive424
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_LANGUAGE "English"
VIProductVersion "1.1.3.0"
VIAddVersionKey /LANG=1033 "ProductName" "Drive 424"
VIAddVersionKey /LANG=1033 "CompanyName" "PERRINN"
VIAddVersionKey /LANG=1033 "FileDescription" "Drive 424 Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "1.1.3.0"
VIAddVersionKey /LANG=1033 "LegalCopyright" "PERRINN"
Section "Install"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR\Drive424"
  File /r "${PAYLOAD}/*"
  ClearErrors
  ExecWait '"$PLUGINSDIR\Drive424\Runtime\pythonw.exe" "$PLUGINSDIR\Drive424\Install.py" --installer $Automated' $0
  IfErrors failed
  IntCmp $0 0 done failed failed
failed:
  MessageBox MB_OK|MB_ICONSTOP "Drive 424 could not be installed. Close any running Drive 424 connection and try again."
  SetErrorLevel 1
  Abort
 done:
SectionEnd
Function OpenDrive424
  ExecShell "open" "https://www.perrinn.com/drive-424?setup=windows"
FunctionEnd
