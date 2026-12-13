; Tray Folder's installer (NSIS). Built by pack.ps1:
;   makensis /DVERSION=0.8.0 /DSTAGE=folder-with-the-exe /DOUT=setup.exe setup\TrayFolder.nsi
; For this user only, so no administrator question. Settings are kept next to the exe, as in the zip.

Unicode true
!include MUI2.nsh
!include LogicLib.nsh
!include WinVer.nsh
!include FileFunc.nsh

!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define APP_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\TrayFolder"

Name "Tray Folder"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\Tray Folder"
InstallDirRegKey HKCU "${APP_KEY}" "InstallLocation"
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
BrandingText "Tray Folder ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Tray Folder"
VIAddVersionKey "FileDescription" "Tray Folder Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "MIT License"

!define MUI_ICON "..\src\TrayFolder\app.ico"
!define MUI_UNICON "..\src\TrayFolder\app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"

; Own texts: NSIS' Turkish ones have spelling mistakes.
!define MUI_PAGE_HEADER_TEXT "$(FolderTitle)"
!define MUI_PAGE_HEADER_SUBTEXT "$(FolderSub)"
!define MUI_DIRECTORYPAGE_TEXT_TOP "$(FolderText)"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES

; The second tick of the finish page is meant for a readme; here it is "start with Windows".
!define MUI_FINISHPAGE_TITLE "$(DoneTitle)"
!define MUI_FINISHPAGE_TEXT "$(DoneText)"
!define MUI_FINISHPAGE_TEXT_LARGE
!define MUI_FINISHPAGE_RUN "$INSTDIR\TrayFolder.exe"
!define MUI_FINISHPAGE_RUN_TEXT "$(RunNow)"
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED
!define MUI_FINISHPAGE_SHOWREADME_TEXT "$(Autostart)"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION Nothing
!define MUI_PAGE_CUSTOMFUNCTION_SHOW ShowAutostart
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE SetAutostart
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!define MUI_PAGE_HEADER_TEXT "$(Removing)"
!define MUI_PAGE_HEADER_SUBTEXT " "
!define MUI_INSTFILESPAGE_FINISHHEADER_TEXT "$(Removed)"
!define MUI_INSTFILESPAGE_FINISHHEADER_SUBTEXT " "
!insertmacro MUI_UNPAGE_INSTFILES

; The first one is used when Windows speaks neither.
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Turkish"

LangString FolderTitle ${LANG_ENGLISH} "Install Tray Folder"
LangString FolderTitle ${LANG_TURKISH} "Tray Folder'ı kur"
LangString FolderSub ${LANG_ENGLISH} "Only for you; no administrator rights are needed."
LangString FolderSub ${LANG_TURKISH} "Yalnızca senin hesabına kurulur, yönetici izni gerekmez."
LangString FolderText ${LANG_ENGLISH} "Tray Folder will be installed in this folder. Your settings are kept there too."
LangString FolderText ${LANG_TURKISH} "Tray Folder bu klasöre kurulacak. Ayarların da burada tutulur."
LangString DoneTitle ${LANG_ENGLISH} "Tray Folder is installed"
LangString DoneTitle ${LANG_TURKISH} "Tray Folder kuruldu"
LangString DoneText ${LANG_ENGLISH} "If the folder icon ends up inside the ^ menu, drag it onto the taskbar. Right click it to edit your folders."
LangString DoneText ${LANG_TURKISH} "Klasör simgesi ^ menüsünün içinde kalırsa görev çubuğuna sürükle. Klasörleri düzenlemek için simgeye sağ tıkla."
LangString RunNow ${LANG_ENGLISH} "Start Tray Folder"
LangString RunNow ${LANG_TURKISH} "Tray Folder'ı başlat"
LangString Autostart ${LANG_ENGLISH} "Start with Windows"
LangString Autostart ${LANG_TURKISH} "Windows ile başlat"
LangString Needs11 ${LANG_ENGLISH} "Tray Folder is written for the taskbar of Windows 11 and will not work properly here. Install it anyway?"
LangString Needs11 ${LANG_TURKISH} "Tray Folder, Windows 11'in görev çubuğu için yazıldı ve burada düzgün çalışmaz. Yine de kurulsun mu?"
LangString StillRuns ${LANG_ENGLISH} "Tray Folder is still running. Close it (right click a folder, Exit) and try again."
LangString StillRuns ${LANG_TURKISH} "Tray Folder hâlâ çalışıyor. Kapatıp (bir klasöre sağ tık, Çıkış) yeniden dene."
LangString Removing ${LANG_ENGLISH} "Removing Tray Folder"
LangString Removing ${LANG_TURKISH} "Tray Folder kaldırılıyor"
LangString Removed ${LANG_ENGLISH} "Tray Folder is removed"
LangString Removed ${LANG_TURKISH} "Tray Folder kaldırıldı"
LangString DropSettings ${LANG_ENGLISH} "Delete your folders and settings too?"
LangString DropSettings ${LANG_TURKISH} "Klasörlerin ve ayarların da silinsin mi?"

Function .onInit
  ${IfNot} ${AtLeastBuild} 22000
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "$(Needs11)" /SD IDYES IDYES +2
    Abort
  ${EndIf}
FunctionEnd

; Asks the running app to end. A running exe can be neither replaced nor removed.
!macro CLOSE_APP
  ${If} ${FileExists} "$INSTDIR\TrayFolder.exe"
    ${Do}
      ClearErrors
      ExecWait '"$INSTDIR\TrayFolder.exe" --quit' $0
      ${If} ${Errors}
      ${OrIf} $0 == 0
        ${Break}
      ${EndIf}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(StillRuns)" /SD IDCANCEL IDRETRY +2
      Abort
    ${Loop}
  ${EndIf}
!macroend

Section
  !insertmacro CLOSE_APP
  SetOutPath "$INSTDIR"
  File "${STAGE}\TrayFolder.exe"
  File /oname=LICENSE.txt "..\LICENSE"
  ; Also one that runs from another folder (the zip): only one can run at a time.
  !insertmacro CLOSE_APP

  WriteUninstaller "$INSTDIR\uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Tray Folder.lnk" "$INSTDIR\TrayFolder.exe"

  WriteRegStr HKCU "${APP_KEY}" "DisplayName" "Tray Folder"
  WriteRegStr HKCU "${APP_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${APP_KEY}" "DisplayIcon" "$INSTDIR\TrayFolder.exe"
  WriteRegStr HKCU "${APP_KEY}" "Publisher" "YasoDigo"
  WriteRegStr HKCU "${APP_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${APP_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKCU "${APP_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKCU "${APP_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${APP_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K /G=0" $0 $1 $2
  WriteRegDWORD HKCU "${APP_KEY}" "EstimatedSize" $0
SectionEnd

Function Nothing
FunctionEnd

; The tick shows how it is now; the value is the one the app's own menu writes.
Function ShowAutostart
  ReadRegStr $0 HKCU "${RUN_KEY}" "TrayFolder"
  ${If} $0 != ""
    ${NSD_Check} $mui.FinishPage.ShowReadme
  ${EndIf}
FunctionEnd

Function SetAutostart
  ${NSD_GetState} $mui.FinishPage.ShowReadme $0
  ${If} $0 == ${BST_CHECKED}
    WriteRegStr HKCU "${RUN_KEY}" "TrayFolder" '"$INSTDIR\TrayFolder.exe"'
  ${Else}
    DeleteRegValue HKCU "${RUN_KEY}" "TrayFolder"
  ${EndIf}
FunctionEnd

Section Uninstall
  !insertmacro CLOSE_APP
  Delete "$INSTDIR\TrayFolder.exe"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\log.txt"
  Delete "$INSTDIR\uninstall.exe"
  Delete "$SMPROGRAMS\Tray Folder.lnk"

  ReadRegStr $0 HKCU "${RUN_KEY}" "TrayFolder"
  ${If} $0 == '"$INSTDIR\TrayFolder.exe"'          ; not when it starts a copy in another folder
    DeleteRegValue HKCU "${RUN_KEY}" "TrayFolder"
  ${EndIf}

  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "$(DropSettings)" /SD IDNO IDNO +3
  Delete "$INSTDIR\settings.json"
  Delete "$INSTDIR\settings.json.*"
  DeleteRegKey HKCU "${APP_KEY}"
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"                                 ; only when nothing else is in it
SectionEnd
