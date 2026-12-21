#define MyAppName "Servy"
#ifndef MyAppVersion
  #define MyAppVersion "1.0"  ; default if not provided
#endif
#ifndef MyAppPlatform
  #define MyAppPlatform "net48"  ; default if not provided
#endif
#define MyAppPublisher "Akram El Assas"
#define MyAppURL "https://servy-win.github.io/"
#define DocsURL "https://github.com/aelassas/servy/wiki"
#define MyAppExeName "Servy.exe"

#define ManagerAppName "Servy Manager"
#define ManagerAppExeName "Servy.Manager.exe"

#define CliExeName "servy-cli.exe"

#define AppIdGuidX64   "8343B121-BE1C-463F-AA5B-FD237DD2F8D0"
#define AppIdGuidArm64 "8343B121-BE1C-463F-AA5B-FD237DD2F8D1"

#define AppIdGuid      AppIdGuidX64

[Setup]
PrivilegesRequired=admin
; NOTE: The value of AppId uniquely identifies this application. Do not use the same AppId value in installers for other applications.
; (To generate a new GUID, click Tools | Generate GUID inside the IDE.)
AppId={{{#AppIdGuid}}
SetupMutex=ServySetupMutex
AppName={#MyAppName}
AppVersion={#MyAppVersion}
;AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DisableDirPage=no
DefaultDirName={autopf}\{#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE.txt
OutputDir=.
OutputBaseFilename=servy-{#MyAppVersion}-{#MyAppPlatform}-x64-installer
SetupIconFile=..\src\Servy\servy.ico

;Compression=lzma
;LZMAAlgorithm=1
;LZMADictionarySize=32768
;LZMADictionarySize=65536
;LZMADictionarySize=131072
;LZMANumFastBytes=273
;LZMAUseSeparateProcess=yes
;SolidCompression=yes

; Compression=bzip/1
; SolidCompression=yes

Compression=lzma/ultra
; LZMAAlgorithm=1
; LZMADictionarySize=32768
; LZMADictionarySize=65536
; LZMADictionarySize=98304
; LZMADictionarySize=131072
; LZMADictionarySize=196608
; LZMANumFastBytes=273
LZMAUseSeparateProcess=yes
SolidCompression=yes

; Allow launch on both x64 and ARM64 systems (runs via x64 emulation on ARM64)
ArchitecturesAllowed=x64compatible arm64
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern dynamic
ShowLanguageDialog=yes

UsePreviousTasks=no
UsePreviousSetupType=no
AlwaysRestart=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "chinesetraditional"; MessagesFile: "Languages\ChineseTraditional.isl"

[Messages]
english.SetupAppRunningError=Setup has detected that %1 is currently running.%n%nPlease close all instances of it now, then click OK to continue, or Cancel to exit.
chinesesimplified.SetupAppRunningError=安装程序检测到 %1 正在运行。%n%n请立即关闭它的所有实例，然后单击“确定”继续，或单击“取消”退出。
french.SetupAppRunningError=Le programme d'installation a détecté que %1 est en cours d'exécution.%n%nFermez maintenant toutes ses instances, puis cliquez sur OK pour continuer, ou sur Annuler pour quitter.
german.SetupAppRunningError=Das Setup hat festgestellt, dass %1 gerade ausgeführt wird.%n%nSchließen Sie jetzt alle Instanzen, und klicken Sie dann auf OK, um fortzufahren, oder auf Abbrechen, um das Setup zu beenden.
spanish.SetupAppRunningError=El programa de instalación detectó que %1 se está ejecutando.%n%nCierre ahora todas sus instancias y, a continuación, haga clic en Aceptar para continuar o en Cancelar para salir.
japanese.SetupAppRunningError=セットアップは %1 が実行中であることを検出しました。%n%n今すぐすべてのインスタンスを閉じてから、[OK] をクリックして続行するか、[キャンセル] をクリックして終了してください。
italian.SetupAppRunningError=Il programma di installazione ha rilevato che %1 è in esecuzione.%n%nChiudere ora tutte le istanze, quindi fare clic su OK per continuare oppure su Annulla per uscire.
portuguese.SetupAppRunningError=O programa de configuração detetou que %1 está em execução.%n%nFeche agora todas as instâncias e, em seguida, clique em OK para continuar ou em Cancelar para sair.
brazilianportuguese.SetupAppRunningError=O programa de instalação detectou que %1 está em execução no momento.%n%nFeche todas as instâncias agora e clique em OK para continuar ou em Cancelar para sair.
korean.SetupAppRunningError=설치 프로그램에서 %1이(가) 현재 실행 중인 것을 감지했습니다.%n%n지금 모든 인스턴스를 닫은 후 [확인]을 클릭하여 계속하거나 [취소]를 클릭하여 종료하십시오.
chinesetraditional.SetupAppRunningError=安裝程式偵測到 %1 正在執行。%n%n請立即關閉它的所有執行個體，然後按一下「確定」繼續，或按一下「取消」結束。

[CustomMessages]
; Types
english.FullInstallation=Full installation
chinesesimplified.FullInstallation=完整安装
french.FullInstallation=Installation complète
german.FullInstallation=Vollständige Installation
spanish.FullInstallation=Instalación completa
japanese.FullInstallation=完全インストール
italian.FullInstallation=Installazione completa
portuguese.FullInstallation=Instalação completa
brazilianportuguese.FullInstallation=Instalação completa
korean.FullInstallation=전체 설치
chinesetraditional.FullInstallation=完整安裝
english.CustomInstallation=Custom installation
chinesesimplified.CustomInstallation=自定义安装
french.CustomInstallation=Installation personnalisée
german.CustomInstallation=Benutzerdefinierte Installation
spanish.CustomInstallation=Instalación personalizada
japanese.CustomInstallation=カスタム インストール
italian.CustomInstallation=Installazione personalizzata
portuguese.CustomInstallation=Instalação personalizada
brazilianportuguese.CustomInstallation=Instalação personalizada
korean.CustomInstallation=사용자 지정 설치
chinesetraditional.CustomInstallation=自訂安裝

; Components
english.InstallDesktopApp=Install Desktop App (%1)
chinesesimplified.InstallDesktopApp=安装桌面应用程序 (%1)
french.InstallDesktopApp=Installer l'application de bureau (%1)
german.InstallDesktopApp=Desktop-App installieren (%1)
spanish.InstallDesktopApp=Instalar la aplicación de escritorio (%1)
japanese.InstallDesktopApp=デスクトップ アプリをインストール (%1)
italian.InstallDesktopApp=Installa l'app desktop (%1)
portuguese.InstallDesktopApp=Instalar a aplicação de ambiente de trabalho (%1)
brazilianportuguese.InstallDesktopApp=Instalar o aplicativo da área de trabalho (%1)
korean.InstallDesktopApp=데스크톱 앱 설치 (%1)
chinesetraditional.InstallDesktopApp=安裝桌面應用程式 (%1)
english.InstallCli=Install CLI (%1)
chinesesimplified.InstallCli=安装命令行工具 (%1)
french.InstallCli=Installer l'interface de ligne de commande (%1)
german.InstallCli=Befehlszeilentool installieren (%1)
spanish.InstallCli=Instalar la herramienta de línea de comandos (%1)
japanese.InstallCli=コマンド ライン ツールをインストール (%1)
italian.InstallCli=Installa lo strumento da riga di comando (%1)
portuguese.InstallCli=Instalar a ferramenta da linha de comandos (%1)
brazilianportuguese.InstallCli=Instalar a ferramenta de linha de comando (%1)
korean.InstallCli=명령줄 도구 설치 (%1)
chinesetraditional.InstallCli=安裝命令列工具 (%1)
english.InstallManagerApp=Install Manager App (%1)
chinesesimplified.InstallManagerApp=安装管理器应用程序 (%1)
french.InstallManagerApp=Installer l'application Manager (%1)
german.InstallManagerApp=Manager-App installieren (%1)
spanish.InstallManagerApp=Instalar la aplicación Manager (%1)
japanese.InstallManagerApp=Manager アプリをインストール (%1)
italian.InstallManagerApp=Installa l'app Manager (%1)
portuguese.InstallManagerApp=Instalar a aplicação Manager (%1)
brazilianportuguese.InstallManagerApp=Instalar o aplicativo Manager (%1)
korean.InstallManagerApp=Manager 앱 설치 (%1)
chinesetraditional.InstallManagerApp=安裝 Manager 應用程式 (%1)

; Tasks & Groups
english.AdditionalOptions=Additional Options
chinesesimplified.AdditionalOptions=附加选项
french.AdditionalOptions=Options supplémentaires
german.AdditionalOptions=Zusätzliche Optionen
spanish.AdditionalOptions=Opciones adicionales
japanese.AdditionalOptions=追加オプション
italian.AdditionalOptions=Opzioni aggiuntive
portuguese.AdditionalOptions=Opções adicionais
brazilianportuguese.AdditionalOptions=Opções adicionais
korean.AdditionalOptions=추가 옵션
chinesetraditional.AdditionalOptions=其他選項
english.AddServyToPath=Add Servy to PATH
chinesesimplified.AddServyToPath=将 Servy 添加到环境变量 PATH
french.AddServyToPath=Ajouter Servy à la variable d'environnement PATH
german.AddServyToPath=Servy zur Umgebungsvariablen PATH hinzufügen
spanish.AddServyToPath=Agregar Servy a la variable de entorno PATH
japanese.AddServyToPath=Servy を環境変数 PATH に追加
italian.AddServyToPath=Aggiungi Servy alla variabile di ambiente PATH
portuguese.AddServyToPath=Adicionar o Servy à variável de ambiente PATH
brazilianportuguese.AddServyToPath=Adicionar o Servy à variável de ambiente PATH
korean.AddServyToPath=Servy를 환경 변수 PATH에 추가
chinesetraditional.AddServyToPath=將 Servy 新增至環境變數 PATH

; Icons & Run
english.UninstallShortcut=Uninstall
chinesesimplified.UninstallShortcut=卸载
french.UninstallShortcut=Désinstaller
german.UninstallShortcut=Deinstallieren
spanish.UninstallShortcut=Desinstalar
japanese.UninstallShortcut=アンインストール
italian.UninstallShortcut=Disinstalla
portuguese.UninstallShortcut=Desinstalar
brazilianportuguese.UninstallShortcut=Desinstalar
korean.UninstallShortcut=제거
chinesetraditional.UninstallShortcut=解除安裝
english.OpenDocumentation=Open Documentation
chinesesimplified.OpenDocumentation=打开在线文档
french.OpenDocumentation=Ouvrir la documentation en ligne
german.OpenDocumentation=Onlinedokumentation öffnen
spanish.OpenDocumentation=Abrir la documentación en línea
japanese.OpenDocumentation=オンライン ドキュメントを開く
italian.OpenDocumentation=Apri la documentazione online
portuguese.OpenDocumentation=Abrir a documentação online
brazilianportuguese.OpenDocumentation=Abrir a documentação online
korean.OpenDocumentation=온라인 설명서 열기
chinesetraditional.OpenDocumentation=開啟線上文件

; [Code] Wizard & Error Messages
english.SelectAtLeastOneComponent=You must select at least one component to continue.
chinesesimplified.SelectAtLeastOneComponent=您必须至少选择一个组件才能继续。
french.SelectAtLeastOneComponent=Vous devez sélectionner au moins un composant pour continuer.
german.SelectAtLeastOneComponent=Sie müssen mindestens eine Komponente auswählen, um fortzufahren.
spanish.SelectAtLeastOneComponent=Debe seleccionar al menos un componente para continuar.
japanese.SelectAtLeastOneComponent=続行するには、少なくとも 1 つのコンポーネントを選択する必要があります。
italian.SelectAtLeastOneComponent=Per continuare è necessario selezionare almeno un componente.
portuguese.SelectAtLeastOneComponent=Tem de selecionar pelo menos um componente para continuar.
brazilianportuguese.SelectAtLeastOneComponent=Você deve selecionar pelo menos um componente para continuar.
korean.SelectAtLeastOneComponent=계속하려면 구성 요소를 하나 이상 선택해야 합니다.
chinesetraditional.SelectAtLeastOneComponent=您必須至少選取一個元件才能繼續。

english.X64Net48OnArm64Warning=This version of Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) is built for x64 systems and will run using Windows x64 emulation on your ARM64 device.%n%nFor optimal performance, an ARM64-native version (servy-%1-arm64-installer.exe) is available.%n%nDo you want to continue with the x64 installation anyway?
chinesesimplified.X64Net48OnArm64Warning=此版本的 Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) 专为 x64 系统构建，将在您的 ARM64 设备上通过 Windows x64 仿真运行。%n%n为获得最佳性能，我们提供了原生 ARM64 版本 (servy-%1-arm64-installer.exe)。%n%n是否仍要继续运行 x64 安装？
french.X64Net48OnArm64Warning=Cette version de Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) est conçue pour les systèmes x64 et s'exécutera grâce à l'émulation x64 de Windows sur votre appareil ARM64.%n%nPour des performances optimales, une version ARM64 native (servy-%1-arm64-installer.exe) est disponible.%n%nVoulez-vous quand même continuer l'installation x64 ?
german.X64Net48OnArm64Warning=Diese Version von Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) ist für x64-Systeme erstellt und wird auf Ihrem ARM64-Gerät mithilfe der x64-Emulation von Windows ausgeführt.%n%nFür optimale Leistung ist eine native ARM64-Version (servy-%1-arm64-installer.exe) verfügbar.%n%nMöchten Sie die x64-Installation trotzdem fortsetzen?
spanish.X64Net48OnArm64Warning=Esta versión de Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) está diseñada para sistemas x64 y se ejecutará mediante la emulación x64 de Windows en su dispositivo ARM64.%n%nPara obtener un rendimiento óptimo, hay disponible una versión nativa para ARM64 (servy-%1-arm64-installer.exe).%n%n¿Desea continuar de todos modos con la instalación x64?
japanese.X64Net48OnArm64Warning=このバージョンの Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) は x64 システム用にビルドされており、お使いの ARM64 デバイスでは Windows の x64 エミュレーションを使用して実行されます。%n%n最適なパフォーマンスを得られる ARM64 ネイティブ版 (servy-%1-arm64-installer.exe) が用意されています。%n%nこのまま x64 版のインストールを続行しますか?
italian.X64Net48OnArm64Warning=Questa versione di Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) è progettata per i sistemi x64 e verrà eseguita tramite l'emulazione x64 di Windows sul dispositivo ARM64.%n%nPer prestazioni ottimali è disponibile una versione nativa ARM64 (servy-%1-arm64-installer.exe).%n%nContinuare comunque con l'installazione x64?
portuguese.X64Net48OnArm64Warning=Esta versão do Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) foi concebida para sistemas x64 e será executada através da emulação x64 do Windows no seu dispositivo ARM64.%n%nPara um desempenho ideal, está disponível uma versão nativa ARM64 (servy-%1-arm64-installer.exe).%n%nPretende continuar mesmo assim com a instalação x64?
brazilianportuguese.X64Net48OnArm64Warning=Esta versão do Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) foi criada para sistemas x64 e será executada usando a emulação x64 do Windows no seu dispositivo ARM64.%n%nPara obter o desempenho ideal, uma versão nativa ARM64 (servy-%1-arm64-installer.exe) está disponível.%n%nDeseja continuar com a instalação x64 mesmo assim?
korean.X64Net48OnArm64Warning=이 버전의 Servy(servy-%1-net48-x64-installer.exe - .NET Framework 4.8)는 x64 시스템용으로 빌드되었으며 ARM64 디바이스에서 Windows x64 에뮬레이션을 사용하여 실행됩니다.%n%n최적의 성능을 위해 ARM64 네이티브 버전(servy-%1-arm64-installer.exe)을 사용할 수 있습니다.%n%n그래도 x64 설치를 계속하시겠습니까?
chinesetraditional.X64Net48OnArm64Warning=此版本的 Servy (servy-%1-net48-x64-installer.exe - .NET Framework 4.8) 是專為 x64 系統建置的，將在您的 ARM64 裝置上透過 Windows x64 模擬執行。%n%n為獲得最佳效能，我們提供原生 ARM64 版本 (servy-%1-arm64-installer.exe)。%n%n仍要繼續執行 x64 安裝嗎？

english.DotNet48RequiredError=Servy requires .NET Framework 4.8 or newer. Please install it and try again.
chinesesimplified.DotNet48RequiredError=Servy 需要 .NET Framework 4.8 或更高版本。请先安装该运行库，然后再试。
french.DotNet48RequiredError=Servy nécessite .NET Framework 4.8 ou une version ultérieure. Installez-le, puis réessayez.
german.DotNet48RequiredError=Servy erfordert .NET Framework 4.8 oder höher. Installieren Sie es, und versuchen Sie es dann erneut.
spanish.DotNet48RequiredError=Servy requiere .NET Framework 4.8 o una versión posterior. Instálelo e inténtelo de nuevo.
japanese.DotNet48RequiredError=Servy には .NET Framework 4.8 以降が必要です。インストールしてから、もう一度お試しください。
italian.DotNet48RequiredError=Servy richiede .NET Framework 4.8 o versione successiva. Installarlo e riprovare.
portuguese.DotNet48RequiredError=O Servy requer o .NET Framework 4.8 ou posterior. Instale-o e tente novamente.
brazilianportuguese.DotNet48RequiredError=O Servy requer o .NET Framework 4.8 ou posterior. Instale-o e tente novamente.
korean.DotNet48RequiredError=Servy를 사용하려면 .NET Framework 4.8 이상이 필요합니다. 설치한 후 다시 시도하십시오.
chinesetraditional.DotNet48RequiredError=Servy 需要 .NET Framework 4.8 或更新版本。請先安裝，然後再試一次。

english.UpgradePrompt=An older version of Servy is already installed. Would you like to upgrade to this newer version?
chinesesimplified.UpgradePrompt=检测到已安装旧版本的 Servy。是否要升级到此新版本？
french.UpgradePrompt=Une version antérieure de Servy est déjà installée. Voulez-vous la mettre à niveau vers cette nouvelle version ?
german.UpgradePrompt=Eine ältere Version von Servy ist bereits installiert. Möchten Sie auf diese neuere Version aktualisieren?
spanish.UpgradePrompt=Ya hay instalada una versión anterior de Servy. ¿Desea actualizarla a esta versión más reciente?
japanese.UpgradePrompt=以前のバージョンの Servy が既にインストールされています。この新しいバージョンにアップグレードしますか?
italian.UpgradePrompt=Una versione precedente di Servy è già installata. Aggiornarla a questa versione più recente?
portuguese.UpgradePrompt=Já está instalada uma versão anterior do Servy. Pretende atualizar para esta versão mais recente?
brazilianportuguese.UpgradePrompt=Uma versão anterior do Servy já está instalada. Deseja atualizar para esta versão mais recente?
korean.UpgradePrompt=이전 버전의 Servy가 이미 설치되어 있습니다. 이 최신 버전으로 업그레이드하시겠습니까?
chinesetraditional.UpgradePrompt=偵測到已安裝舊版的 Servy。是否要升級到此新版本？

english.DowngradePrompt=A newer version of Servy is already installed. Are you sure you want to downgrade to this older version?
chinesesimplified.DowngradePrompt=检测到已安装更新版本的 Servy。确定要降级到此旧版本吗？
french.DowngradePrompt=Une version plus récente de Servy est déjà installée. Voulez-vous vraiment revenir à cette version antérieure ?
german.DowngradePrompt=Eine neuere Version von Servy ist bereits installiert. Möchten Sie wirklich auf diese ältere Version zurückstufen?
spanish.DowngradePrompt=Ya hay instalada una versión más reciente de Servy. ¿Está seguro de que desea cambiar a esta versión anterior?
japanese.DowngradePrompt=新しいバージョンの Servy が既にインストールされています。この古いバージョンにダウングレードしてもよろしいですか?
italian.DowngradePrompt=Una versione più recente di Servy è già installata. Tornare davvero a questa versione precedente?
portuguese.DowngradePrompt=Já está instalada uma versão mais recente do Servy. Tem a certeza de que pretende reverter para esta versão anterior?
brazilianportuguese.DowngradePrompt=Uma versão mais recente do Servy já está instalada. Tem certeza de que deseja reverter para esta versão anterior?
korean.DowngradePrompt=최신 버전의 Servy가 이미 설치되어 있습니다. 이 이전 버전으로 다운그레이드하시겠습니까?
chinesetraditional.DowngradePrompt=偵測到已安裝較新版本的 Servy。確定要降級到此舊版本嗎？

english.ReinstallPrompt=The same version of Servy is already installed. Would you like to reinstall it?
chinesesimplified.ReinstallPrompt=检测到已安装相同版本的 Servy。是否要重新安装？
french.ReinstallPrompt=La même version de Servy est déjà installée. Voulez-vous la réinstaller ?
german.ReinstallPrompt=Dieselbe Version von Servy ist bereits installiert. Möchten Sie sie erneut installieren?
spanish.ReinstallPrompt=Ya está instalada la misma versión de Servy. ¿Desea volver a instalarla?
japanese.ReinstallPrompt=同じバージョンの Servy が既にインストールされています。再インストールしますか?
italian.ReinstallPrompt=La stessa versione di Servy è già installata. Reinstallarla?
portuguese.ReinstallPrompt=Já está instalada a mesma versão do Servy. Pretende reinstalá-la?
brazilianportuguese.ReinstallPrompt=A mesma versão do Servy já está instalada. Deseja reinstalá-la?
korean.ReinstallPrompt=같은 버전의 Servy가 이미 설치되어 있습니다. 다시 설치하시겠습니까?
chinesetraditional.ReinstallPrompt=偵測到已安裝相同版本的 Servy。是否要重新安裝？

english.CreateDataDirFailed=Failed to create the service data directory "%1".
chinesesimplified.CreateDataDirFailed=无法创建服务数据目录“%1”。
french.CreateDataDirFailed=Impossible de créer le répertoire de données du service « %1 ».
german.CreateDataDirFailed=Das Datenverzeichnis des Dienstes „%1“ konnte nicht erstellt werden.
spanish.CreateDataDirFailed=No se pudo crear el directorio de datos del servicio "%1".
japanese.CreateDataDirFailed=サービス データ ディレクトリ "%1" を作成できませんでした。
italian.CreateDataDirFailed=Impossibile creare la directory dei dati del servizio "%1".
portuguese.CreateDataDirFailed=Não foi possível criar a pasta de dados do serviço "%1".
brazilianportuguese.CreateDataDirFailed=Não foi possível criar a pasta de dados do serviço "%1".
korean.CreateDataDirFailed=서비스 데이터 디렉터리 "%1"을(를) 만들지 못했습니다.
chinesetraditional.CreateDataDirFailed=無法建立服務資料目錄「%1」。

english.DataDirReparsePointWarning=The service data directory "%1" is a symbolic link or junction, so setup did not secure it. Replace it with a real directory.
chinesesimplified.DataDirReparsePointWarning=服务数据目录“%1”是符号链接或联接点，因此安装程序未对其进行权限保护。请将其替换为真实目录。
french.DataDirReparsePointWarning=Le répertoire de données du service « %1 » est un lien symbolique ou une jonction ; le programme d'installation ne l'a donc pas sécurisé. Remplacez-le par un répertoire réel.
german.DataDirReparsePointWarning=Das Datenverzeichnis des Dienstes „%1“ ist eine symbolische Verknüpfung oder eine Verzeichnisverbindung, daher hat das Setup es nicht geschützt. Ersetzen Sie es durch ein echtes Verzeichnis.
spanish.DataDirReparsePointWarning=El directorio de datos del servicio "%1" es un vínculo simbólico o una unión, por lo que el programa de instalación no lo protegió. Reemplácelo por un directorio real.
japanese.DataDirReparsePointWarning=サービス データ ディレクトリ "%1" はシンボリック リンクまたはジャンクションであるため、セットアップはアクセス許可を保護しませんでした。実際のディレクトリに置き換えてください。
italian.DataDirReparsePointWarning=La directory dei dati del servizio "%1" è un collegamento simbolico o una giunzione, pertanto il programma di installazione non l'ha protetta. Sostituirla con una directory reale.
portuguese.DataDirReparsePointWarning=A pasta de dados do serviço "%1" é uma ligação simbólica ou uma junção, pelo que o programa de configuração não a protegeu. Substitua-a por uma pasta real.
brazilianportuguese.DataDirReparsePointWarning=A pasta de dados do serviço "%1" é um link simbólico ou uma junção; portanto, o programa de instalação não a protegeu. Substitua-a por uma pasta real.
korean.DataDirReparsePointWarning=서비스 데이터 디렉터리 "%1"은(는) 심볼릭 링크 또는 연결 지점이므로 설치 프로그램에서 보호하지 않았습니다. 실제 디렉터리로 바꾸십시오.
chinesetraditional.DataDirReparsePointWarning=服務資料目錄「%1」是符號連結或連接點，因此安裝程式未對其進行權限保護。請將其取代為實際的目錄。

english.DataDirOwnershipFailed=Failed to give the ownership of the service data directory "%1" to Administrators.
chinesesimplified.DataDirOwnershipFailed=无法将服务数据目录“%1”的所有权授予 Administrators 组。
french.DataDirOwnershipFailed=Impossible d'attribuer la propriété du répertoire de données du service « %1 » au groupe Administrateurs.
german.DataDirOwnershipFailed=Der Besitz des Datenverzeichnisses des Dienstes „%1“ konnte nicht an die Gruppe „Administratoren“ übertragen werden.
spanish.DataDirOwnershipFailed=No se pudo asignar la propiedad del directorio de datos del servicio "%1" al grupo Administradores.
japanese.DataDirOwnershipFailed=サービス データ ディレクトリ "%1" の所有権を Administrators グループに付与できませんでした。
italian.DataDirOwnershipFailed=Impossibile assegnare la proprietà della directory dei dati del servizio "%1" al gruppo Administrators.
portuguese.DataDirOwnershipFailed=Não foi possível atribuir a propriedade da pasta de dados do serviço "%1" ao grupo Administradores.
brazilianportuguese.DataDirOwnershipFailed=Não foi possível atribuir a propriedade da pasta de dados do serviço "%1" ao grupo Administradores.
korean.DataDirOwnershipFailed=서비스 데이터 디렉터리 "%1"의 소유권을 Administrators 그룹에 부여하지 못했습니다.
chinesetraditional.DataDirOwnershipFailed=無法將服務資料目錄「%1」的擁有權授予 Administrators 群組。

english.DataDirPermissionsFailed=Failed to secure the permissions of the service data directory "%1".
chinesesimplified.DataDirPermissionsFailed=无法保护服务数据目录“%1”的访问权限。
french.DataDirPermissionsFailed=Impossible de sécuriser les autorisations du répertoire de données du service « %1 ».
german.DataDirPermissionsFailed=Die Berechtigungen des Datenverzeichnisses des Dienstes „%1“ konnten nicht geschützt werden.
spanish.DataDirPermissionsFailed=No se pudieron proteger los permisos del directorio de datos del servicio "%1".
japanese.DataDirPermissionsFailed=サービス データ ディレクトリ "%1" のアクセス許可を保護できませんでした。
italian.DataDirPermissionsFailed=Impossibile proteggere le autorizzazioni della directory dei dati del servizio "%1".
portuguese.DataDirPermissionsFailed=Não foi possível proteger as permissões da pasta de dados do serviço "%1".
brazilianportuguese.DataDirPermissionsFailed=Não foi possível proteger as permissões da pasta de dados do serviço "%1".
korean.DataDirPermissionsFailed=서비스 데이터 디렉터리 "%1"의 사용 권한을 보호하지 못했습니다.
chinesetraditional.DataDirPermissionsFailed=無法保護服務資料目錄「%1」的存取權限。

english.UninstallPreviousFailed=Failed to uninstall the previous version.
chinesesimplified.UninstallPreviousFailed=卸载旧版本失败。
french.UninstallPreviousFailed=Échec de la désinstallation de la version précédente.
german.UninstallPreviousFailed=Die vorherige Version konnte nicht deinstalliert werden.
spanish.UninstallPreviousFailed=No se pudo desinstalar la versión anterior.
japanese.UninstallPreviousFailed=以前のバージョンをアンインストールできませんでした。
italian.UninstallPreviousFailed=Impossibile disinstallare la versione precedente.
portuguese.UninstallPreviousFailed=Não foi possível desinstalar a versão anterior.
brazilianportuguese.UninstallPreviousFailed=Não foi possível desinstalar a versão anterior.
korean.UninstallPreviousFailed=이전 버전을 제거하지 못했습니다.
chinesetraditional.UninstallPreviousFailed=解除安裝舊版本失敗。

english.UpdateSystemPathFailed=Failed to update system PATH environment variable.
chinesesimplified.UpdateSystemPathFailed=更新系统 PATH 环境变量失败。
french.UpdateSystemPathFailed=Échec de la mise à jour de la variable d'environnement PATH du système.
german.UpdateSystemPathFailed=Die Systemumgebungsvariable PATH konnte nicht aktualisiert werden.
spanish.UpdateSystemPathFailed=No se pudo actualizar la variable de entorno PATH del sistema.
japanese.UpdateSystemPathFailed=システム環境変数 PATH を更新できませんでした。
italian.UpdateSystemPathFailed=Impossibile aggiornare la variabile di ambiente PATH di sistema.
portuguese.UpdateSystemPathFailed=Não foi possível atualizar a variável de ambiente PATH do sistema.
brazilianportuguese.UpdateSystemPathFailed=Não foi possível atualizar a variável de ambiente PATH do sistema.
korean.UpdateSystemPathFailed=시스템 환경 변수 PATH를 업데이트하지 못했습니다.
chinesetraditional.UpdateSystemPathFailed=更新系統 PATH 環境變數失敗。

[Types]
Name: "full"; Description: "{cm:FullInstallation}";
Name: "custom"; Description: "{cm:CustomInstallation}"; Flags: iscustom

[Components]
Name: "install_main_app"; Description: "{cm:InstallDesktopApp,{#MyAppExeName}}"; Types: full
Name: "install_cli"; Description: "{cm:InstallCli,{#CliExeName}}"; Types: full custom
Name: "install_manager"; Description: "{cm:InstallManagerApp,{#ManagerAppExeName}}"; Types: full custom

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalOptions}"; Flags: checkablealone
Name: "addpath"; Description: "{cm:AddServyToPath}"; GroupDescription: "{cm:AdditionalOptions}"; Flags: checkablealone; Components: install_cli

[Files]
Source: "..\src\Servy\bin\x64\Release\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion; Components: install_main_app
; Source: "..\src\Servy\bin\x64\Release\{#MyAppExeName}.config"; DestDir: "{app}"; Flags: ignoreversion onlyifdoesntexist uninsneveruninstall; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\*.dll"; DestDir: "{app}"; Flags: ignoreversion; Components: install_main_app
; Translated satellite assemblies (the CLI ships none: it stays in English)
Source: "..\src\Servy\bin\x64\Release\zh-CN\*.resources.dll"; DestDir: "{app}\zh-CN"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\fr\*.resources.dll"; DestDir: "{app}\fr"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\de\*.resources.dll"; DestDir: "{app}\de"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\es\*.resources.dll"; DestDir: "{app}\es"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\ja\*.resources.dll"; DestDir: "{app}\ja"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\it\*.resources.dll"; DestDir: "{app}\it"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\pt-PT\*.resources.dll"; DestDir: "{app}\pt-PT"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\pt-BR\*.resources.dll"; DestDir: "{app}\pt-BR"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\ko\*.resources.dll"; DestDir: "{app}\ko"; Flags: ignoreversion; Components: install_main_app
Source: "..\src\Servy\bin\x64\Release\zh-TW\*.resources.dll"; DestDir: "{app}\zh-TW"; Flags: ignoreversion; Components: install_main_app

; cli
Source: "..\src\Servy.CLI\bin\x64\Release\Servy.CLI.exe"; DestDir: "{app}"; DestName:"{#CliExeName}"; Flags: ignoreversion; Components: install_cli
; Source: "..\src\Servy.CLI\bin\x64\Release\Servy.CLI.exe.config"; DestDir: "{app}"; DestName:"servy-cli.exe.config"; Flags: ignoreversion onlyifdoesntexist uninsneveruninstall; Components: install_cli
Source: "..\src\Servy.CLI\bin\x64\Release\*.dll"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli

; PowerShell Module and Dump/Restore Scripts
Source: "..\src\Servy.CLI\Servy.psm1"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli
Source: "..\src\Servy.CLI\Servy.psd1"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli
Source: "..\src\Servy.CLI\servy-module-examples.ps1"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli
Source: "..\src\Servy.CLI\Servy-Dump.ps1"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli
Source: "..\src\Servy.CLI\Servy-Restore.ps1"; DestDir: "{app}"; Flags: ignoreversion; Components: install_cli

; Manager
Source: "..\src\Servy.Manager\bin\x64\Release\{#ManagerAppExeName}"; DestDir: "{app}"; Flags: ignoreversion; Components: install_manager
; Source: "..\src\Servy.Manager\bin\x64\Release\Servy.Manager.exe.config"; DestDir: "{app}"; DestName:"Servy.Manager.exe.config"; Flags: ignoreversion onlyifdoesntexist uninsneveruninstall; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\*.dll"; DestDir: "{app}"; Flags: ignoreversion; Components: install_manager
; Translated satellite assemblies
Source: "..\src\Servy.Manager\bin\x64\Release\zh-CN\*.resources.dll"; DestDir: "{app}\zh-CN"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\fr\*.resources.dll"; DestDir: "{app}\fr"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\de\*.resources.dll"; DestDir: "{app}\de"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\es\*.resources.dll"; DestDir: "{app}\es"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\ja\*.resources.dll"; DestDir: "{app}\ja"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\it\*.resources.dll"; DestDir: "{app}\it"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\pt-PT\*.resources.dll"; DestDir: "{app}\pt-PT"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\pt-BR\*.resources.dll"; DestDir: "{app}\pt-BR"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\ko\*.resources.dll"; DestDir: "{app}\ko"; Flags: ignoreversion; Components: install_manager
Source: "..\src\Servy.Manager\bin\x64\Release\zh-TW\*.resources.dll"; DestDir: "{app}\zh-TW"; Flags: ignoreversion; Components: install_manager

; taskschd
; 1. Copy everything EXCEPT the config, credentials, transient state files, and test/temp scripts
Source: ".\taskschd\*"; DestDir: "{app}\taskschd"; Excludes: "smtp-config.xml, smtp-cred.xml, *.dat, *.log, temp.ps1, *.test.ps1"; Flags: ignoreversion

; 2. Preserve the config file on upgrades
Source: ".\taskschd\smtp-config.xml"; DestDir: "{app}\taskschd"; Flags: ignoreversion onlyifdoesntexist uninsneveruninstall

; NOTE: Don't use "Flags: ignoreversion" on any shared system files

[Dirs]
Name: "{commonappdata}\Servy"

[Icons]
Name: "{commonprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Components: install_main_app
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Components: install_main_app

Name: "{commonprograms}\{#MyAppName}\{#ManagerAppName}"; Filename: "{app}\{#ManagerAppExeName}"; Components: install_manager
Name: "{commondesktop}\{#ManagerAppName}"; Filename: "{app}\{#ManagerAppExeName}"; Tasks: desktopicon; Components: install_manager

Name: "{commonprograms}\{#MyAppName}\{cm:UninstallShortcut}"; Filename: "{uninstallexe}";

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: postinstall shellexec skipifsilent unchecked; Components: install_main_app
; Filename: "{app}\{#ManagerAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(ManagerAppName, '&', '&&')}}"; Flags: postinstall shellexec skipifsilent unchecked; Components: install_manager
Filename: "{#DocsURL}"; Description: "{cm:OpenDocumentation}"; Flags: postinstall shellexec skipifsilent unchecked

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/im ""{#MyAppExeName}"" /t /f"; Flags: runhidden waituntilterminated; RunOnceId: StopMainApp
Filename: "{sys}\taskkill.exe"; Parameters: "/im ""{#ManagerAppExeName}"" /t /f"; Flags: runhidden waituntilterminated; RunOnceId: StopManagerApp
Filename: "{sys}\taskkill.exe"; Parameters: "/im ""{#CliExeName}"" /t /f"; Flags: runhidden waituntilterminated; RunOnceId: StopCliApp

[UninstallDelete]
; Type: filesandordirs; Name: "{app}\taskschd"

[Code]
// -----------------------------------------------------
// At least one component is required
// -----------------------------------------------------
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;

  if CurPageID = wpSelectComponents then
  begin
    if not WizardIsComponentSelected('install_main_app') and
       not WizardIsComponentSelected('install_cli') and
       not WizardIsComponentSelected('install_manager') then
    begin
      MsgBox(CustomMessage('SelectAtLeastOneComponent'), mbError, MB_OK);
      Result := False;
    end;
  end;
end;

// -----------------------------------------------------
// Pre-Install actions:
//  - Check if a version is already installed
//  - Prepare install
// -----------------------------------------------------
function QueryUninstallRegistry(const AppIdGuidStr, ValueName: String): String;
var
  sUnInstPath, sValue, FormattedAppId: String;
begin
  sValue := '';

  // Ensure AppId is wrapped in curly braces {...}
  FormattedAppId := AppIdGuidStr;
  if (Length(FormattedAppId) > 0) and (FormattedAppId[1] <> '{') then
    FormattedAppId := '{' + FormattedAppId + '}';

  sUnInstPath := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + FormattedAppId + '_is1';

  // 1. Check 64-bit HKLM
  if not RegQueryStringValue(HKLM64, sUnInstPath, ValueName, sValue) then
  begin
    // 2. Check 32-bit HKLM (HKLM32 automatically redirects SOFTWARE to WOW6432Node).
    // HKCU is deliberately omitted: this setup runs elevated, so it writes to HKLM.
    // Probing HKCU could allow non-elevated user processes to spoof an uninstall path (#7484).
    RegQueryStringValue(HKLM32, sUnInstPath, ValueName, sValue);
  end;

  Result := sValue;
end;

function QueryUninstallValueAnyArch(const ValueName: String): String;
var
  AppIdGuids: array[0..1] of String;
  i: Integer;
  sResult: String;
begin
  Result := '';
  AppIdGuids[0] := '{#AppIdGuid}';
  if AppIdGuids[0] = '{#AppIdGuidArm64}' then
    AppIdGuids[1] := '{#AppIdGuidX64}'
  else
    AppIdGuids[1] := '{#AppIdGuidArm64}';

  for i := 0 to High(AppIdGuids) do
  begin
    sResult := QueryUninstallRegistry(AppIdGuids[i], ValueName);
    if sResult <> '' then
    begin
      Result := sResult;
      Exit;
    end;
  end;
end;

function GetUninstallString(): String;
begin
  Result := QueryUninstallValueAnyArch('UninstallString');
end;

function GetInstalledVersion(): String;
begin
  Result := QueryUninstallValueAnyArch('DisplayVersion');
end;

function IsUpgrade(): Boolean;
begin
  Result := (GetUninstallString() <> '');
end;

function BoolToStr(Value: Boolean): String;
begin
  if Value then
  begin
    Result := 'True';
  end
  else
  begin
    Result := 'False';
  end;
end;

function UnInstallOldVersion(): Integer;
var
  sUnInstallString, sExePath: String;
  iResultCode: Integer;
begin
  Result := 0;
  sUnInstallString := GetUninstallString();
  Log('Uninstalling old version: ' + sUnInstallString);

  if sUnInstallString <> '' then
  begin
    sExePath := RemoveQuotes(sUnInstallString);
    if FileExists(sExePath) then
    begin
      if Exec(sExePath, '/SILENT /NORESTART /SUPPRESSMSGBOXES', '', SW_HIDE, ewWaitUntilTerminated, iResultCode) and (iResultCode = 0) then
        Result := 3
      else
        Result := 2;
    end
    else
    begin
      Log('Uninstall string executable does not exist: ' + sExePath);
      Result := 2;
    end;
  end
  else
    Result := 1;

  Log('UnInstallOldVersion.Result = ' + IntToStr(Result));
end;

function NumericVersion(const Version: string): Int64;
var
  Parts: TStringList;
  Major, Minor, Patch: Integer;
begin
  Parts := TStringList.Create;
  try
    Parts.StrictDelimiter := True;
    Parts.Delimiter := '.';
    Parts.DelimitedText := Version;

    Major := 0;
    Minor := 0;
    Patch := 0;

    if Parts.Count > 0 then Major := StrToIntDef(Parts[0], 0);
    if Parts.Count > 1 then Minor := StrToIntDef(Parts[1], 0);
    if Parts.Count > 2 then Patch := StrToIntDef(Parts[2], 0);

    Result := Int64(Major) * 1000000 + Int64(Minor) * 1000 + Int64(Patch);
  finally
    Parts.Free;
  end;
end;

// 528040 is the release key for .NET Framework 4.8
const DotNet48Release = 528040;

// Checks if .NET Framework 4.8 or newer is installed on the target machine
function IsDotNet48Installed: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= DotNet48Release);
end;

function InitializeSetup(): Boolean;
var
  sInstalledVersion, message: String;
  installedVersion, myAppVersion: Int64;
  v: Integer;
begin
  Result := True;

  // Inform ARM64 users that this installer uses x64 emulation (#7481)
  if IsArm64 then
  begin
    if WizardSilent then
    begin
      Log('Running the x64 installer on an ARM64 system; continuing because setup is silent.');
    end
    else
    begin
      v := MsgBox(
        FmtMessage(CustomMessage('X64Net48OnArm64Warning'), [ExpandConstant('{#MyAppVersion}')]),
        mbInformation,
        MB_YESNO
      );
      if v <> IDYES then
      begin
        Result := False;
        Exit;
      end;
    end;
  end;

  // Check for .NET Framework 4.8 requirement
  if not IsDotNet48Installed then
  begin
    if WizardSilent then
    begin
      Log('Error: Servy requires .NET Framework 4.8 or newer, which is not installed.');
    end
    else
    begin
      MsgBox(
        CustomMessage('DotNet48RequiredError'),
        mbCriticalError,
        MB_OK
      );
    end;

    // Executed in BOTH silent and interactive modes
    Result := False;
    Exit;
  end;

  sInstalledVersion := GetInstalledVersion();

  if IsUpgrade() and (sInstalledVersion <> '') then
  begin
    Log('InitializeSetup.InstalledVersion: ' + sInstalledVersion);
    installedVersion := NumericVersion(sInstalledVersion);
    myAppVersion := NumericVersion(ExpandConstant('{#MyAppVersion}'));
    message := '';

    if installedVersion < myAppVersion then
    begin
      message := CustomMessage('UpgradePrompt');
    end
    else if installedVersion > myAppVersion then
    begin
      message := CustomMessage('DowngradePrompt');
    end
    else
    begin
      message := CustomMessage('ReinstallPrompt');
    end;

    if WizardSilent then
    begin
      // Auto-accept in silent mode
      v := IDYES;
    end
    else
    begin
      // Interactive mode: show dialog
      v := MsgBox(message, mbInformation, MB_YESNO);
    end;

    if v <> IDYES then
    begin
      Result := False;
    end;
  end;
end;

function GetFileAttributes(lpFileName: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

// FILE_ATTRIBUTE_REPARSE_POINT is predefined by Inno Setup
const
  INVALID_FILE_ATTRIBUTES = $FFFFFFFF;

// Runs icacls.exe on the service data directory and reports whether it succeeded
function RunIcacls(const Params: string): Boolean;
var
  ResultCode: Integer;
begin
  Log('Securing service data directory: icacls.exe ' + Params);
  Result := Exec(ExpandConstant('{sys}\icacls.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
  if not Result then
    Log(Format('ERROR: icacls.exe failed with exit code %d.', [ResultCode]));
end;

// Secures the service data directory before anything is installed (#7526). Returns an empty string on success,
// otherwise the reason setup must stop: when the directory cannot be created, owned or locked down, setup fails
// closed rather than install into a vault it could not secure. A directory that is a reparse point is the one
// exception: it is left unchanged, a warning is shown, and an empty string lets the installation continue.
function SecureDataDirectory(): String;
var
  DataDir, Params: string;
  Attributes: Cardinal;
begin
  Result := '';
  DataDir := ExpandConstant('{commonappdata}\Servy');

  if not DirExists(DataDir) and not ForceDirectories(DataDir) then
  begin
    Log(Format('ERROR: Failed to create the service data directory "%s".', [DataDir]));
    Result := FmtMessage(CustomMessage('CreateDataDirFailed'), [DataDir]);
    Exit;
  end;

  // A linked directory would have its owner and ACL written on a directory outside it: refuse it with a warning
  Attributes := GetFileAttributes(DataDir);
  if (Attributes <> INVALID_FILE_ATTRIBUTES) and ((Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0) then
  begin
    Log(Format('WARNING: the service data directory "%s" is a reparse point (symlink/junction); its owner and permissions were left unchanged.', [DataDir]));
    if not WizardSilent then
      MsgBox(FmtMessage(CustomMessage('DataDirReparsePointWarning'), [DataDir]), mbInformation, MB_OK);
    Exit;
  end;

  // 1. Hand the directory to Administrators: a standard user who created it before Servy did stays its owner
  //    otherwise, and an owner can always rewrite the DACL
  Params := Format('"%s" /setowner *S-1-5-32-544', [DataDir]);
  if not RunIcacls(Params) then
  begin
    Result := FmtMessage(CustomMessage('DataDirOwnershipFailed'), [DataDir]);
    Exit;
  end;

  // 2. Reset inheritance, grant Admins/System, and PURGE broad groups
  // *S-1-5-32-544: Administrators
  // *S-1-5-18:     Local System
  // *S-1-5-32-545: Users (Purge)
  // *S-1-5-11:     Authenticated Users (Purge)
  // *S-1-1-0:      Everyone (Purge)
  //
  // NOTE: No personal user ACE is granted here because an elevated installer's user is always covered by the
  // BUILTIN\Administrators grant. Every other explicit entry, on this directory and on everything in it, is purged by
  // SecurityHelper.CreateSecureDirectory and ServyExePermissionsHardener.SecureVaultAsync on the first elevated start
  // of Servy, Servy Manager or the CLI, which grant the custom service accounts their access back right after; setup
  // cannot read their accounts, so it leaves the entries below this directory to them.
  Params := Format('"%s" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F /remove:g *S-1-5-32-545 /remove:g *S-1-5-11 /remove:g *S-1-1-0 /remove:g "%s"', [DataDir, ExpandConstant('{username}')]);
  if not RunIcacls(Params) then
    Result := FmtMessage(CustomMessage('DataDirPermissionsFailed'), [DataDir]);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  sNeedsRestart : String;
begin
  sNeedsRestart := BoolToStr(NeedsRestart);
  Log('PrepareToInstall(' + sNeedsRestart + ') called');

  // Secure the service data directory before anything changes, so a failure leaves the machine as it was
  Result := SecureDataDirectory();
  if Result <> '' then
  begin
    if not WizardSilent then
      MsgBox(Result, mbError, MB_OK);
    Exit;
  end;

  if IsUpgrade() then
  begin
    if UnInstallOldVersion() <> 3 then
    begin
      if not WizardSilent then
        MsgBox(CustomMessage('UninstallPreviousFailed'), mbError, MB_OK);

      Result := CustomMessage('UninstallPreviousFailed');
      Exit;
    end;
  end;
  Result := '';
end;

// -----------------------------------------------------
// Post-Install actions:
//  - Refresh icon cache after install
//  - Clean up the remembered setup state (selected tasks, components, setup type)
//  - Add Servy to PATH if related task selected
//  - Replace XML Placeholders for Task Scheduler paths
// -----------------------------------------------------
// Declare Windows API function for refreshing icon cache
procedure SHChangeNotify(wEventId, uFlags: LongWord; dwItem1, dwItem2: LongWord); external 'SHChangeNotify@shell32.dll stdcall';

// Refresh icon cache after install
procedure RefreshIconCache();
begin
  SHChangeNotify($8000000, $0, 0, 0); // SHCNE_ASSOCCHANGED = $8000000
end;

const
  WM_SETTINGCHANGE = $001A;
  SMTO_ABORTIFHUNG = $0002;

function SendMessageTimeout(hWnd: LongWord; Msg: LongWord; wParam: LongWord;
  lParam: string; fuFlags: LongWord; uTimeout: LongWord; var lpdwResult: LongWord): LongWord;
  external 'SendMessageTimeoutW@user32.dll stdcall';

procedure RefreshEnvironment;
var
  ResultCode: LongWord;
begin
  SendMessageTimeout(
    HWND_BROADCAST,
    WM_SETTINGCHANGE,
    0,
    'Environment',        // pass string directly
    SMTO_ABORTIFHUNG,
    5000,
    ResultCode
  );
end;

// Removes trailing backslash
function NormalizeFolder(const S: string): string;
begin
  Result := S;
  if (Length(Result) > 0) and (Result[Length(Result)] = '\') then
    SetLength(Result, Length(Result) - 1);
end;

procedure SplitPath(const Value: string; Parts: TStringList);
begin
  Parts.StrictDelimiter := True;
  Parts.Delimiter := ';';
  Parts.DelimitedText := Value;
end;

function IsSameFolder(const Entry, NormalizedFolder: string): Boolean;
begin
  Result := CompareText(NormalizeFolder(Trim(Entry)), NormalizedFolder) = 0;
end;

function PathContainsFolder(const OldPath, NormalizedFolder: string): Boolean;
var
  Parts: TStringList;
  i: Integer;
begin
  Result := False;
  Parts := TStringList.Create;
  try
    SplitPath(OldPath, Parts);
    for i := 0 to Parts.Count - 1 do
      if IsSameFolder(Parts[i], NormalizedFolder) then
      begin
        Result := True;
        Exit;
      end;
  finally
    Parts.Free;
  end;
end;

procedure AddToPath(const Folder: string);
var
  OldPath, NewPath, NormalizedFolder: string;
  Parts: TStringList;
  i: Integer;
begin
  // Read the current system PATH
  if not RegQueryStringValue(HKLM64, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', OldPath) then
    OldPath := '';

  NormalizedFolder := NormalizeFolder(Folder);

  Parts := TStringList.Create;
  try
    SplitPath(OldPath, Parts);

    // Drop empty elements the existing value may already carry
    for i := Parts.Count - 1 downto 0 do
      if Trim(Parts[i]) = '' then
        Parts.Delete(i);

    if not PathContainsFolder(OldPath, NormalizedFolder) then
    begin
      Parts.Add(NormalizedFolder);
      NewPath := Parts.DelimitedText;

      // Write the new system PATH preserving REG_EXPAND_SZ type
      if not RegWriteExpandStringValue(HKLM64, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', NewPath) then
      begin
        Log('Failed to update system PATH environment variable.');
        if not WizardSilent then
          MsgBox(CustomMessage('UpdateSystemPathFailed'), mbError, MB_OK);
        Exit;
      end;

      // Notify the system about the environment change
      RefreshEnvironment();
    end;
  finally
    Parts.Free;
  end;
end;

function XmlEscape(const S: string): string;
begin
  Result := S;
  StringChangeEx(Result, '&', '&amp;', True);   // must run first
  StringChangeEx(Result, '<', '&lt;', True);
  StringChangeEx(Result, '>', '&gt;', True);
end;

procedure CleanupOldSetupRegistryState();
var
  UninstKey: String;
  Hives: array[0..2] of Integer;
  Values: array[0..4] of String;
  i, j: Integer;
begin
  UninstKey := ExpandConstant('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1');

  Hives[0] := HKLM64;
  Hives[1] := HKLM32;
  Hives[2] := HKCU;

  Values[0] := 'Inno Setup: Selected Tasks';
  Values[1] := 'Inno Setup: Deselected Tasks';
  Values[2] := 'Inno Setup: Selected Components';
  Values[3] := 'Inno Setup: Deselected Components';
  Values[4] := 'Inno Setup: Setup Type';

  for i := 0 to High(Hives) do
    for j := 0 to High(Values) do
      if RegValueExists(Hives[i], UninstKey, Values[j]) then
        RegDeleteValue(Hives[i], UninstKey, Values[j]);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  InstallDir: string;
  FileLines: TArrayOfString;
  FilesToFix: array[0..1] of String;
  I, J: Integer;
  InstallPath, XmlInstallPath: String;
begin
  if CurStep = ssPostInstall then
  begin
    // 1. Refresh icon cache
    RefreshIconCache();

    // 2. Clean up legacy remembered setup state post-install
    //    (the service data directory is secured before the installation, in PrepareToInstall)
    CleanupOldSetupRegistryState();

    // 3. Add to PATH logic (if selected)
    if WizardIsTaskSelected('addpath') and WizardIsComponentSelected('install_cli') then
    begin
      InstallDir := NormalizeFolder(ExpandConstant('{app}'));
      AddToPath(InstallDir);
      if not RegWriteDWordValue(HKLM64, 'Software\Servy', 'AddedToPath', 1) then
        Log('WARNING: Failed to write AddedToPath registry marker.');
    end;

    // 4. Resolve Hardcoded Paths in Task Scheduler XMLs
    InstallPath := ExpandConstant('{app}');
    XmlInstallPath := XmlEscape(InstallPath);
    FilesToFix[0] := InstallPath + '\taskschd\ServyFailureNotification.xml';
    FilesToFix[1] := InstallPath + '\taskschd\ServyFailureEmail.xml';

    for I := 0 to High(FilesToFix) do
    begin
      if FileExists(FilesToFix[I]) then
      begin
        if LoadStringsFromFile(FilesToFix[I], FileLines) then
        begin
          for J := 0 to GetArrayLength(FileLines) - 1 do
          begin
            StringChangeEx(FileLines[J], '{SERVY_INSTALL_PATH}', XmlInstallPath, True);
          end;

          // Written as UTF-8 with a BOM, which Task Scheduler accepts for task XML.
          if not SaveStringsToUTF8File(FilesToFix[I], FileLines, False) then
            Log('Failed to save updated Task Scheduler XML: ' + FilesToFix[I]);
        end
        else
          Log('Failed to load Task Scheduler XML for substitution: ' + FilesToFix[I]);
      end;
    end;
  end;
end;

// -----------------------------------------------------
// Uninstall actions:
//  - Remove Servy from PATH if necessary
//  - Remove the Servy host service and the binaries in the data folder when no Servy-managed service remains
//  - Clean up marker registry keys
// -----------------------------------------------------
procedure RemoveFromPath(const Folder: string);
var
  OldPath, NewPath: string;
  Parts: TStringList;
  i, InitialCount: Integer;
  NormalizedFolder: string;
begin
  NormalizedFolder := NormalizeFolder(Folder);

  if RegQueryStringValue(
        HKLM64,
        'SYSTEM\CurrentControlSet\Control\Session Manager\Environment',
        'Path',
        OldPath) then
  begin
    Parts := TStringList.Create;
    try
      SplitPath(OldPath, Parts);
      InitialCount := Parts.Count;

      for i := Parts.Count - 1 downto 0 do
        if IsSameFolder(Parts[i], NormalizedFolder) then
          Parts.Delete(i);

      if Parts.Count <> InitialCount then
      begin
        NewPath := Parts.DelimitedText;

        if not RegWriteExpandStringValue(
          HKLM64,
          'SYSTEM\CurrentControlSet\Control\Session Manager\Environment',
          'Path',
          NewPath
        ) then
          Log('WARNING: Failed to write updated PATH environment variable during uninstall.');

        RegWriteDWordValue(HKLM64, 'Software\Servy', 'AddedToPath', 0);

        RefreshEnvironment();
      end;
    finally
      Parts.Free;
    end;
  end;
end;

// -----------------------------------------------------
// The Servy host service ("Servy", Servy.Host.exe / Servy.Host.Net48.exe) is installed at run time by the
// Desktop App, Servy Manager and servy-cli, and every Servy service depends on it. It, and the binaries the
// apps extracted into the data folder, are removed only when no Servy-managed service remains: the services
// the user did not uninstall keep running after Servy is uninstalled, as before (#7293).
// -----------------------------------------------------

// Lower-case file name of the executable a service command line runs: the quoted part, or the first token
function CommandLineExeName(const CommandLine: String): String;
var
  S: String;
  P: Integer;
begin
  Result := '';
  S := Trim(CommandLine);
  if (Length(S) > 0) and (S[1] = '"') then
  begin
    Delete(S, 1, 1);
    P := Pos('"', S);
    if P = 0 then
      Exit;
    S := Copy(S, 1, P - 1);
  end
  else
  begin
    P := Pos(' ', S);
    if P > 0 then
      S := Copy(S, 1, P - 1);
  end;
  Result := Lowercase(ExtractFileName(S));
end;

// The service wrappers of the .NET 10 and the .NET Framework 4.8 build
function IsServyWrapperExe(const ExeName: String): Boolean;
begin
  Result := (ExeName = 'servy.service.exe') or (ExeName = 'servy.service.cli.exe')
    or (ExeName = 'servy.service.net48.exe') or (ExeName = 'servy.service.cli.net48.exe');
end;

function IsServyHostExe(const ExeName: String): Boolean;
begin
  Result := (ExeName = 'servy.host.exe') or (ExeName = 'servy.host.net48.exe');
end;

function DependsOnServyHost(const ServiceKey: String): Boolean;
var
  Dependencies: String;
begin
  Result := False;
  if RegQueryMultiStringValue(HKLM64, ServiceKey, 'DependOnService', Dependencies) then
    Result := Pos(#0 + 'servy' + #0, #0 + Lowercase(Dependencies) + #0) > 0;
end;

// True when a service runs a Servy wrapper or depends on the Servy host service. When the services
// cannot be listed, it answers True, so nothing is removed.
function ServyManagedServiceRemains(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  ServiceKey, ImagePath: String;
begin
  Result := True;
  if not RegGetSubkeyNames(HKLM64, 'SYSTEM\CurrentControlSet\Services', Names) then
  begin
    Log('Could not list the installed services; the Servy service and the extracted binaries are kept.');
    Exit;
  end;

  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    if CompareText(Names[I], 'Servy') <> 0 then
    begin
      ServiceKey := 'SYSTEM\CurrentControlSet\Services\' + Names[I];
      if RegQueryStringValue(HKLM64, ServiceKey, 'ImagePath', ImagePath) and IsServyWrapperExe(CommandLineExeName(ImagePath)) then
      begin
        Log('Servy-managed service remains: ' + Names[I]);
        Exit;
      end;

      if DependsOnServyHost(ServiceKey) then
      begin
        Log('Service depending on the Servy service remains: ' + Names[I]);
        Exit;
      end;
    end;
  end;

  Result := False;
end;

// Deletes the files of one pattern directly in Folder (not in its subfolders)
procedure DeleteFilesMatching(const Folder, Pattern: String);
var
  FindRec: TFindRec;
begin
  if FindFirst(Folder + '\' + Pattern, FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
        begin
          if DeleteFile(Folder + '\' + FindRec.Name) then
            Log('Deleted ' + Folder + '\' + FindRec.Name)
          else
            Log('Could not delete ' + Folder + '\' + FindRec.Name);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

procedure RemoveServyHostWhenUnused();
var
  ImagePath, DataDir: String;
  Attributes: Cardinal;
  ResultCode: Integer;
begin
  if ServyManagedServiceRemains() then
  begin
    Log('Servy-managed services remain; the Servy service and the binaries in the data folder are kept.');
    Exit;
  end;

  if RegQueryStringValue(HKLM64, 'SYSTEM\CurrentControlSet\Services\Servy', 'ImagePath', ImagePath) then
  begin
    // Never remove a service that only borrows the name (#7294)
    if IsServyHostExe(CommandLineExeName(ImagePath)) then
    begin
      // net stop waits for the service to stop, so its executable can be deleted afterwards
      Exec(ExpandConstant('{sys}\net.exe'), 'stop Servy', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
      if Exec(ExpandConstant('{sys}\sc.exe'), 'delete Servy', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
        Log('Removed the Servy service.')
      else
        Log('Could not remove the Servy service. sc.exe exit code: ' + IntToStr(ResultCode));
    end
    else
      Log('The service named Servy runs ' + ImagePath + ', not the Servy host; it is left untouched.');
  end;

  // Executables and DLLs only: db\, security\, logs\ and the .json / .config files are kept
  DataDir := ExpandConstant('{commonappdata}\Servy');
  Attributes := GetFileAttributes(DataDir);
  if (Attributes = INVALID_FILE_ATTRIBUTES) or ((Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0) then
  begin
    Log('The service data directory "' + DataDir + '" is missing or a reparse point; its executables and DLLs are left untouched.');
    Exit;
  end;
  DeleteFilesMatching(DataDir, '*.exe');
  DeleteFilesMatching(DataDir, '*.dll');
end;

// PATH removal, Servy host removal and registry cleanup on uninstall
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  AddedToPath: Cardinal;
begin
  if Step = usUninstall then
  begin
    if RegQueryDWordValue(HKLM64, 'Software\Servy', 'AddedToPath', AddedToPath) then
    begin
      if AddedToPath = 1 then
      begin
        RemoveFromPath(ExpandConstant('{app}'));
        Log('RemoveFromPath("' + ExpandConstant('{app}') + '")');
      end;
    end;
  end;

  if Step = usPostUninstall then
  begin
    // After [UninstallRun] closed the apps
    RemoveServyHostWhenUnused();
    RegDeleteKeyIncludingSubkeys(HKLM64, 'Software\Servy');
  end;
end;
