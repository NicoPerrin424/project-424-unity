; NSIS 3.13: fixed current-user installation, no shell command files or elevation.
Unicode true
RequestExecutionLevel user
Name "Drive 424"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\PERRINN\Drive424"
BrandingText "PERRINN"
Caption "Install Drive 424"
SetCompressor /SOLID lzma
ShowInstDetails nevershow
!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "nsDialogs.nsh"
Var Automated
Var StartupChoice
Var StartupArgument
Var DeleteChoice
Var DeleteArgument
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\PERRINNDrive424"
Function .onInit
  SetShellVarContext current
  StrCpy $Automated ""
  StrCpy $StartupArgument ""
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/AUTOMATED" $1
  IfErrors normal
  StrCpy $Automated "--automated"
normal:
FunctionEnd
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Drive 424"
!define MUI_WELCOMEPAGE_TEXT "Install Drive 424 on this computer, then download tracks and drive from perrinn.com."
!insertmacro MUI_PAGE_WELCOME
Page custom StartupPage StartupLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Drive 424 is installed"
!define MUI_FINISHPAGE_TEXT "Return to Drive 424 in your browser and press Drive."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open Drive 424"
!define MUI_FINISHPAGE_RUN_FUNCTION OpenDrive424
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.ContentPage un.ContentLeave
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
VIProductVersion "1.1.4.0"
VIAddVersionKey /LANG=1033 "ProductName" "Drive 424"
VIAddVersionKey /LANG=1033 "CompanyName" "PERRINN"
VIAddVersionKey /LANG=1033 "FileDescription" "Drive 424 Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "1.1.4.0"
VIAddVersionKey /LANG=1033 "LegalCopyright" "PERRINN"
Function StartupPage
  StrCmp $Automated "--automated" 0 +2
    Abort
  !insertmacro MUI_HEADER_TEXT "On this computer" "Choose when Drive 424 starts."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 36u "App and downloaded tracks:$\r$\n$INSTDIR"
  Pop $0
  ${NSD_CreateCheckbox} 0 48u 100% 20u "Start at Windows sign-in"
  Pop $StartupChoice
  IfFileExists "$SMSTARTUP\Drive 424.lnk" 0 +2
    ${NSD_Check} $StartupChoice
  ${NSD_CreateLabel} 0 80u 100% 36u "You can also start Drive 424 from the page or Start menu. Change automatic startup later in Windows Settings > Apps > Startup."
  Pop $0
  nsDialogs::Show
FunctionEnd
Function StartupLeave
  ${NSD_GetState} $StartupChoice $0
  StrCpy $StartupArgument "disabled"
  StrCmp $0 ${BST_CHECKED} 0 +2
    StrCpy $StartupArgument "enabled"
FunctionEnd
Section "Install"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR\Drive424"
  File /r "${PAYLOAD}/*"
  ClearErrors
  ExecWait '"$PLUGINSDIR\Drive424\Runtime\pythonw.exe" "$PLUGINSDIR\Drive424\Install.py" --installer $Automated' $0
  IfErrors failed
  IntCmp $0 0 installed failed failed
failed:
  MessageBox MB_OK|MB_ICONSTOP "Drive 424 could not be installed. Close any running Drive 424 connection and try again."
  SetErrorLevel 1
  Abort
installed:
  ; Only change shortcuts after Python verifies the new connection. Automated updates preserve startup.
  SetOutPath "$INSTDIR\Connection"
  CreateShortCut "$DESKTOP\Drive 424.lnk" "$INSTDIR\Runtime\pythonw.exe" '-B "$INSTDIR\Connection\start_connection.py" --open-page' "$INSTDIR\Base\Drive424.exe"
  CreateShortCut "$SMPROGRAMS\Drive 424.lnk" "$INSTDIR\Runtime\pythonw.exe" '-B "$INSTDIR\Connection\start_connection.py" --open-page' "$INSTDIR\Base\Drive424.exe"
  CreateShortCut "$SMPROGRAMS\Drive 424 - Forget this browser.lnk" "$INSTDIR\Runtime\pythonw.exe" '-B "$INSTDIR\Connection\start_connection.py" --forget-browser'
  StrCmp $StartupArgument "enabled" startup
  StrCmp $StartupArgument "disabled" 0 registration
  Delete "$SMSTARTUP\Drive 424.lnk"
  Goto registration
startup:
  CreateShortCut "$SMSTARTUP\Drive 424.lnk" "$INSTDIR\Runtime\pythonw.exe" '-B "$INSTDIR\Connection\start_connection.py"'
registration:
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "Drive 424"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "1.1.4"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "PERRINN"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\Base\Drive424.exe"
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd
Function OpenDrive424
  ExecShell "open" "https://www.perrinn.com/drive-424?setup=windows"
FunctionEnd
Function un.onInit
  SetShellVarContext current
  StrCpy $DeleteArgument ""
  ; NSIS runs its temporary uninstaller copy; accept only our fixed current-user install.
  StrCmp $INSTDIR "$LOCALAPPDATA\PERRINN\Drive424" valid
  MessageBox MB_OK|MB_ICONSTOP "Unrecognised Drive 424 installation folder."
  Abort
valid:
FunctionEnd
Function un.ContentPage
  !insertmacro MUI_HEADER_TEXT "Downloaded tracks" "Keep tracks to reuse them after reinstalling."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateCheckbox} 0 0 100% 20u "Also remove downloaded tracks"
  Pop $DeleteChoice
  ${NSD_CreateLabel} 0 36u 100% 36u "Lap recordings in Documents will be kept. Close the simulator before continuing."
  Pop $0
  nsDialogs::Show
FunctionEnd
Function un.ContentLeave
  ${NSD_GetState} $DeleteChoice $0
  StrCpy $DeleteArgument ""
  StrCmp $0 ${BST_CHECKED} 0 +2
    StrCpy $DeleteArgument "--delete-content"
FunctionEnd
Section "Uninstall"
  ; Reuse the approved idle shutdown. An active simulation or declined approval stops removal.
  ClearErrors
  ExecWait '"$INSTDIR\Runtime\pythonw.exe" -B "$INSTDIR\Connection\uninstall_windows.py" $DeleteArgument' $0
  IfErrors failed
  IntCmp $0 0 remove failed failed
failed:
  MessageBox MB_OK|MB_ICONSTOP "Drive 424 was not uninstalled. Close the simulator and approve closing the connection, then try again."
  SetErrorLevel 1
  Abort
remove:
  SetOutPath "$TEMP"
  RMDir /r "$INSTDIR\Base"
  IfErrors un_failed
  RMDir /r "$INSTDIR\Runtime"
  IfErrors un_failed
  RMDir /r "$INSTDIR\Connection"
  IfErrors un_failed
  Delete "$DESKTOP\Drive 424.lnk"
  Delete "$SMSTARTUP\Drive 424.lnk"
  Delete "$SMPROGRAMS\Drive 424.lnk"
  Delete "$SMPROGRAMS\Drive 424 - Forget this browser.lnk"
  DeleteRegKey HKCU "Software\Classes\perrinn-drive424"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Goto un_done
un_failed:
  MessageBox MB_OK|MB_ICONSTOP "Drive 424 could not be removed. Close Drive 424 and try again."
  SetErrorLevel 1
  Abort
un_done:
SectionEnd
