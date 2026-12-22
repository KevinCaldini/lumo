Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"

!define APPNAME "Lumo"
!ifndef VERSION
  !define VERSION "1.6.1"
!endif
!define PUBLISHER "Lumo"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Lumo"

Name "${APPNAME}"
OutFile "Lumo-Instalador-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\Lumo"
InstallDirRegKey HKLM "Software\Lumo" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "Lumo ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Lumo"
VIAddVersionKey "FileDescription" "Instalador do Lumo"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "Lumo"

!define MUI_ICON "lumo.ico"
!define MUI_UNICON "lumo.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchLumo
!define MUI_FINISHPAGE_RUN_TEXT "Abrir o Lumo agora"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "O Lumo precisa do Windows 64 bits."
    Abort
  ${EndIf}
  SetRegView 64
FunctionEnd

; abre o Lumo como usuário normal (não administrador), senão o Windows bloqueia arrastar e soltar
Function LaunchLumo
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\Lumo.exe"'
FunctionEnd

; atualização automática (instalação silenciosa): abre o Lumo de novo no final
Function .onInstSuccess
  IfSilent 0 +2
    Call LaunchLumo
FunctionEnd

Function un.onInit
  SetRegView 64
FunctionEnd

Section "Lumo" SecMain
  SectionIn RO
  ; fecha o Lumo se estiver aberto (atualização)
  nsExec::Exec 'taskkill /F /IM Lumo.exe'
  Sleep 600
  ; o Lumo precisa do .NET 10 (Desktop Runtime). Baixa e instala se faltar.
  FindFirst $0 $1 "$PROGRAMFILES64\dotnet\shared\Microsoft.WindowsDesktop.App\10.*"
  FindClose $0
  ${If} $1 == ""
    DetailPrint "Baixando o .NET 10 Desktop Runtime da Microsoft (cerca de 55 MB)..."
    ; baixa numa pasta que só administradores podem alterar (não na pasta temporária do usuário)
    CreateDirectory "$INSTDIR\_runtime"
    StrCpy $4 "$INSTDIR\_runtime\dotnet10-desktop.exe"
    Delete $4
    nsExec::ExecToLog `powershell -NoProfile -ExecutionPolicy Bypass -Command "[Net.ServicePointManager]::SecurityProtocol=3072; $$ProgressPreference='SilentlyContinue'; Invoke-WebRequest -UseBasicParsing -Uri 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe' -OutFile '$4'"`
    Pop $2
    ${If} ${FileExists} $4
      ; só executa se a assinatura digital for válida e da Microsoft
      nsExec::ExecToLog `powershell -NoProfile -ExecutionPolicy Bypass -Command "$$s = Get-AuthenticodeSignature -LiteralPath '$4'; if ($$s.Status -eq 'Valid' -and $$s.SignerCertificate.Subject -match 'O=Microsoft Corporation') { exit 0 } else { exit 1 }"`
      Pop $5
      ${If} $5 == "0"
        DetailPrint "Instalando o .NET 10 Desktop Runtime..."
        ExecWait '"$4" /install /quiet /norestart' $3
      ${Else}
        MessageBox MB_ICONEXCLAMATION "O instalador do .NET baixado não tem a assinatura da Microsoft e não foi executado. Instale manualmente em: https://dotnet.microsoft.com/download/dotnet/10.0 (opção .NET Desktop Runtime x64)." /SD IDOK
      ${EndIf}
      Delete $4
      RMDir "$INSTDIR\_runtime"
    ${Else}
      MessageBox MB_ICONEXCLAMATION "Não consegui baixar o .NET 10 Desktop Runtime. Verifique a internet ou instale manualmente em: https://dotnet.microsoft.com/download/dotnet/10.0 (opção .NET Desktop Runtime x64)." /SD IDOK
    ${EndIf}
  ${EndIf}

  SetOutPath "$INSTDIR"
  File "..\publish\Lumo.exe"
  File "lumo.ico"
  WriteUninstaller "$INSTDIR\Desinstalar Lumo.exe"

  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\Lumo.lnk" "$INSTDIR\Lumo.exe" "" "$INSTDIR\Lumo.exe" 0

  WriteRegStr HKLM "Software\Lumo" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "Lumo"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\Lumo.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Desinstalar Lumo.exe"'
  WriteRegStr HKLM "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Desinstalar Lumo.exe" /S'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "EstimatedSize" 8000
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /F /IM Lumo.exe'
  Sleep 600
  SetShellVarContext all
  Delete "$SMPROGRAMS\Lumo.lnk"
  Delete "$DESKTOP\Lumo.lnk"
  Delete "$INSTDIR\Lumo.exe"
  Delete "$INSTDIR\lumo.ico"
  Delete "$INSTDIR\Desinstalar Lumo.exe"
  RMDir "$INSTDIR"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Lumo"
  DeleteRegKey HKLM "${UNINSTKEY}"
  DeleteRegKey HKLM "Software\Lumo"
  SetShellVarContext current
  IfSilent done
  MessageBox MB_YESNO|MB_ICONQUESTION "Apagar também suas configurações e atalhos do Lumo?" IDNO done
    RMDir /r "$APPDATA\Lumo"
  done:
SectionEnd
