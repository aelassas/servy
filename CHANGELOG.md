# Changelog

## [Servy 11.2](https://github.com/aelassas/servy/releases/tag/v11.2)

**Date:** 2026-12-16 | **Tag:** [`v11.2`](https://github.com/aelassas/servy/tree/v11.2)

Servy v11.2 adds an optional per-service setting that preserves a service's running or stopped state across system reboots, available in the Servy Desktop App, Servy Manager, CLI and PowerShell module. It also refines the translations of all 10 supported display languages, localizes the service operation and startup error messages shown by the Servy Desktop App and Servy Manager while keeping logs in English, and shows durations, counts, CPU and RAM values in the format of the UI language in Servy Manager. Longer translations are no longer clipped in Servy Manager columns and the Console page, and a double-click on a column edge in the Services grid now fits the column to its full content.

Starting, stopping or restarting a service, and switching the build or updating Servy, no longer fail while a start or stop is still in progress, and a service or the Servy host that stops during its start, including during a restart by Servy.Restarter, is now reported at once instead of after the start timeout. The file and Event Log loggers now ignore `LogLevel.None` and out-of-range levels, and the failure notification scheduled tasks no longer drop their log entries when a standard user holds their log mutex. `servy-cli` now writes redirected output as UTF-8, so the PowerShell module shows non-ASCII service names and descriptions intact, and the wiki explains how to display them in an interactive console. The PowerShell module manifest `Servy.psd1` now loads on PowerShell 2.0, the minimum version it declares. Before a new version migrates the database schema, Servy now writes a backup of the database next to it, so you can go back to an earlier version, and a new wiki page explains how to recover services created with a very old release after a direct upgrade. This release also corrects the README and wiki on crash recovery and logging, lists every account type a service can run under, updates dependencies, and includes code cleanup improvements.

Below is a screenshot of the new **Preserve service state across system reboots** setting:

\<kbd\><img alt="preserve-service-state" src="https://github.com/user-attachments/assets/5f8dd615-e7c0-430b-8e40-83d06d6e4879" />\</kbd\>

### Downloads

| Architecture / Runtime | Installer | Portable |
| :--- | :--- | :--- |
| **Windows x64** (.NET 10, recommended) | [servy-11.2-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-x64-installer.exe) | [servy-11.2-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-x64-portable.7z) |
| **Windows ARM64** (.NET 10, recommended) | [servy-11.2-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-arm64-installer.exe) | [servy-11.2-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-arm64-portable.7z) |
| **Windows x64** (.NET Framework 4.8) | [servy-11.2-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-net48-x64-installer.exe) | [servy-11.2-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-net48-x64-portable.7z) |

The .NET 10 builds are self-contained and require no .NET runtime installation or any external dependencies; they work out of the box on Windows 10 (version 1809 and later), Windows 11, and Windows Server 2016 and later, and the ARM64 build on Windows on ARM. The .NET Framework 4.8 build requires the .NET Framework 4.8 runtime, which is pre-installed on Windows 10 (version 1903 and later), Windows 11, and Windows Server 2022 and later, and must be installed manually on Windows 7 SP1, Windows 8.1, Windows 10 versions 1607 to 1809, and Windows Server 2008 R2 SP1 through Windows Server 2019.

### Full Changelog

* feat(desktop,manager,cli,psm1): add the optional **Preserve service state across system reboots** setting (`PreserveServiceState`, off by default) under **Startup Type**, with a selector for the automatic startup type to use (`Automatic` or `Automatic (Delayed Start)`); the checkbox disables the main **Startup Type** dropdown. With it on, the service is installed as `Manual`; Start and Restart (single and bulk) from the Servy Desktop App, Servy Manager, `servy-cli` and the PowerShell module set the selected automatic type before starting and set `Manual` again if the start fails, Restart keeps the automatic type during its stop phase, and Stop sets `Manual` once the service has stopped, so after a reboot the service comes back in the state it was last left in. OS shutdowns, reboots, crashes and changes made outside Servy (`services.msc`, `sc.exe`) leave the Startup Type unchanged. A `Disabled` service with the option on is started instead of refused. New `servy-cli install` options `--preserveServiceState` and `--preservedStartupType`, two new rows in `servy-cli show`, new `Install-ServyService` parameters `-PreserveServiceState` and `-PreservedStartupType`, a new `Servy.db` schema version, JSON/XML import and export of both settings, and updated wiki pages on the Desktop App, Manager, CLI, PowerShell module, import/export, troubleshooting and usage (#8384, #8413, #8432)
* feat(manager,ui): show durations, counts, CPU and RAM values and lists of failed services in the format of the UI language in Servy Manager: translated short time units in the search footer (`min`, `Std.`, `分`, ...), the culture's group and decimal separators for the row count and the CPU/RAM columns and Performance view (the CLI and logs stay invariant), and `、` between service names in Japanese and Simplified Chinese; the Display Language section of the wiki Servy Manager page now says so (#8361, #8414)
* feat(infra): back up the configuration database before a new version migrates its schema: an existing `Servy.db` that needs a migration is first copied with SQLite's online backup API to one self-contained `Servy.db.v<version>_<yyyyMMddHHmmss>.bak` file (UTC time, no `-wal` or `-shm` file) in the same folder, and no migration runs if the backup fails; the backup is taken under the migration's write lock, so Servy processes that start at the same time write one backup of the old version and never delete another start's backup; the new wiki Database page and the Troubleshooting page explain how to restore it (#8440, #8442)
* fix(i18n): audit the translations of all 10 languages in `Servy`, `Servy.Manager`, `Servy.Core`, `Servy.UI`, and `setup/servy.iss`, and refine wording in German, French, Italian, Korean, Brazilian Portuguese, European Portuguese, Simplified Chinese and English to align with standard Windows UI terminology and grammar (#8290)
* fix(i18n): reword two Korean "details unavailable" placeholders in the service Description column as short noun phrases without a period, matching the third placeholder and the other languages (#8299)
* fix(i18n): quote the key path, Event Log source and file path placeholders of five French startup and atomic-write error messages with guillemets (`« »`), like every other French message (#8317)
* fix(i18n): correct 36 translated values in the Servy Desktop App and Servy Manager found by a final check of the translations: "a service named '{0}'" in the already-exists and import confirmation messages in Spanish, German, Italian, Brazilian and European Portuguese, Japanese and Korean, the services.msc startup type and the usual account term in Simplified Chinese, a short delayed-start label again in the Brazilian and European Portuguese Servy Manager, and repeated words and wording fixed in German, Italian, Japanese and Korean; then 20 more values: the pre-stop failure label in Spanish, the user right name, account and file-move messages and a screen-reader legend in German, the built-in account names in Simplified Chinese (本地系统, 本地服务, 网络服务, as in services.msc), the system pre-shutdown setting in French and Italian (no longer worded like the pre-stop hook), and the license line of the About text in Italian and Korean (#8334)
* fix(i18n): say "an account a service can run under" instead of "an executable service account" in the group-identity error in Italian, Spanish, Brazilian and European Portuguese, as in German (#8362)
* fix(i18n): keep the conditional in the Korean and Japanese export refusal for a service whose sensitive fields cannot be decrypted, which said that a file without parameters and environment variables is written, although the export was refused and no file is written (#8363)
* fix(i18n): address the user with the polite 您 in the Simplified Chinese outdated-SQLite security warning of the Servy Desktop App and Servy Manager, like every other Simplified Chinese message and the installer (#8444)
* fix(i18n): name English 英语 in the Simplified Chinese screen-reader help text of the English item of the Language menu in the Servy Desktop App and Servy Manager, as its visible label and the nine other language items do, instead of 英文 (#8446)
* fix(core,ui): localize the install, uninstall, start, stop and restart failure messages of `ServiceManager`, the Servy host install failure of `ServyHostInstaller`, and the embedded resource extraction failure of `AppBootstrapper` in all nine translated languages, while keeping file logs in English (#8291)
* fix(core): localize the remaining ten service operation, timeout, and host-installer error messages in `ServiceManager` and `ServyHostInstaller` in all nine translated languages, while keeping file logs in English (#8293, #8295, #8298)
* fix(core): localize the install and import refusal for a service whose sensitive fields cannot be decrypted with the current key or still use the pre-v2 encryption, shown by `ServiceManager` and the Servy Manager import, in all nine translated languages, while keeping file logs in English (#8296)
* fix(core): localize the hard-link refusal reason of the import path check in `PathSecurityGuard`, so the Servy Desktop App and Servy Manager import dialogs show the whole message in the UI language (#8301)
* fix(core,ui): remove the last English text from Servy Desktop App and Servy Manager dialogs: the parameter-name suffix of the empty user name error (and, on the .NET Framework 4.8 build, of the CPU affinity error), the `<missing>` placeholder of the update check error, and the startup error for a database created by a newer Servy version, now translated in all nine languages while the log stays English (#8334)
* fix(core,ui): localize the remaining Servy.Core messages shown by the Servy Desktop App and Servy Manager in all nine translated languages, while keeping file logs and the Windows Event Log in English: the account validation errors of `ValidateCredentials`, the install failures of `ServiceManager`, the Servy host install, start and stop failures of `ServyHostInstaller` and `ServiceHelper` (including the translated state name in the timeout message), and the startup errors of `ProtectedKeyProvider` and `Helper` (#8305, #8308, #8309, #8310, #8312, #8335)
* fix(core): stop the hardened-file replace failure of the atomic file write in `Helper` from listing the direct-move and fallback-move errors twice in the error message on .NET 10: the message now names the file once and each cause is appended once, in all 10 languages; the .NET Framework 4.8 build already listed them once (#8410)
* fix(core): make `Logger.Report` ignore `LogLevel.None` and out-of-range levels instead of throwing, keeping the logger fail-silent (#8304)
* fix(core): make `EventLogLogger.Report` ignore `LogLevel.None` and out-of-range levels, as `Logger.Report` does, so nothing is written to the Windows Event Log for them (#8306)
* fix(core): stop `ServiceManager` from reporting a failure when a service is started while it is already starting or stopping, or stopped while it is already stopping: a start in progress is joined, a stop in progress is waited out (within the start timeout) before `Start` is sent, and a stop in progress is joined instead of sending `Stop` again, which the SCM refuses (#8366)
* fix(core): stop `ServiceManager` from reporting a failure when a service is stopped or restarted while it is still starting: a start in progress is waited out (within the stop timeout) before `Stop` is sent, which the SCM refuses while the service is starting, and a service that fails during its start counts as stopped (#8370)
* fix(core): stop `ServyHostInstaller` from failing a build switch or an update right after the Servy host starts: a host start in progress is waited out before `Stop` is sent, which the SCM refuses while the host is starting, and a host that fails during its start counts as stopped (#8371)
* fix(core): return at once when a service that is stopped or restarted while still starting fails during its start, instead of waiting out the whole stop timeout first, and report a start that ends with the service stopped as a failed start ("The service stopped during startup.", in all nine translated languages) at once, instead of waiting out the start timeout and saying the service may still be initializing (#8372)
* fix(core): do the same for the Servy host in `ServyHostInstaller`: a build switch or update no longer waits out the 30 s timeout when the host fails during its start, and a host that stops during its start is reported as such at once, in all nine translated languages, instead of as a start timeout after 30 s (#8376)
* fix(core): in Debug builds, grant a non-admin service account Read & Execute on the build output folder the services run from and directly on each wrapper and restarter executable and its companion files there, after they are extracted, and remove those grants when no service runs under the account anymore, so services under such an account can start from a developer build folder; Release builds are unchanged. Every elevated start of the Servy Desktop App, Servy Manager or CLI now re-applies the vault purge and the grants in Debug builds too, the retry log messages no longer say Release builds only, and the revocation failure message now says that the entries on the Debug build output folder and the binaries in it stay until they are removed by hand (#8374, #8378, #8381, #8431)
* perf(infra): read the stored row of a service once in `ServiceRepository.UpsertAsync` and pass it to both the decryptability check and the copy of the preserved runtime state and credentials, so an update or import makes one database lookup per service instead of two, and the row checked is the row copied into the write (#8433)
* fix(restarter): make `Servy.Restarter` fail at once when the service it restarts stops during its start, instead of waiting out the whole restart timeout and reporting a timeout; the log now says the service stopped during its start (#8377)
* fix(desktop): name the **Manager** menu item `Manager` in the Spanish UI, as the Korean, German and Italian UIs do, instead of `Administrador`, the word the same file uses for "administrator" (#8266)
* fix(manager): size the **Log On As** and **Event ID** columns in `MainWindow.xaml` and `LogsView.xaml` to their headers (`Width="SizeToHeader"`, keeping their `MinWidth`), so longer translated headers in French, Spanish, and European Portuguese are not clipped (#8292)
* fix(manager): let the Console page info text wrap instead of being clipped, and size the **Display Name** column to its header, so longer translations are not cut off (#8305, #8311)
* fix(manager): let a double-click on a column header edge in the Services grid fit the **Name**, **Display Name** and **Log On As** columns to their full content instead of keeping the text trimmed with `...`, and keep the fitted text whole after the double-click on any screen DPI and font, where **Log On As** and the Logs **Event ID** column could snap back to `...` because layout rounding made the fitted width up to half a pixel too narrow; the fitted width is still saved and restored across restarts (#8436, #8438)
* fix(manager): disable column virtualization in ServicesDataGrid and LogsDataGrid to prevent horizontal scroll jitter
* fix(cli): write redirected standard output and standard error of `servy-cli` as UTF-8 without a BOM, so non-ASCII text (European diacritics, `©`, Chinese, Japanese and Korean) in service names, display names and descriptions reaches the PowerShell module, pipes and redirected files intact instead of as `?`; the console code page and interactive console output are unchanged; the wiki CLI, PowerShell Module and Troubleshooting pages now explain how to display such text in an interactive PowerShell or Command Prompt window, with a caveat for Windows 7 (#8415, #8420)
* fix(psm1): name the module in the `Servy.psd1` manifest with `ModuleToProcess` instead of `RootModule`, a key PowerShell 2.0 does not know, so `Import-Module` on the manifest or the Servy folder works on PowerShell 2.0, the minimum version the manifest declares (`PowerShellVersion = '2.0'`) (#8429)
* refactor(core,manager,service): remove four unused `using` directives from `Servy.Core/Domain/Service.cs`, `ConsoleViewModel.cs`, `LogsViewModel.cs`, and `Servy.Service/Service.cs` (#8270)
* refactor(core,cli): remove the `HelpText` of the `help` verb in `HelpOptions`, which was never printed because `help` is CommandLineParser's built-in verb, the unreachable `catch` in `ProtectedKeyProvider.TryWriteServyEventLog`, an unreachable second null check in `ServiceHelper.ResolvePreStopTimeout` and `ResolvePreLaunchTimeout`, and a redundant second trim of the user account in `ServiceDtoHelper.ApplyDefaultsAndResetIdentity` (#8329, #8337, #8417, #8430)
* fix(taskschd): stop `Write-ServyLog.ps1` from waiting 10 s and then dropping the log entry of a failure notification scheduled task when a standard user has created and holds the predictable `Global\ServyLog_` log mutex: a log mutex the script did not create, whose owner is not Local System, Administrators or the current user, is no longer waited on, and the entry is written without the cross-process lock (#8409)
* ci(test.yml): bump `codecov/codecov-action` from 5.5.4 to 7.1.1 and `coverallsapp/github-action` from v2.3.6 to v2.3.8
* ci: skip the `build.yml`, `test.yml`, `loc.yml` and `sonar.yml` workflows on pushes (and `build.yml` on pull requests) that cannot change their result: Markdown files, the installer script (`.iss`), `.gitignore`, `.gitattributes`, `LICENSE.txt`, the `llms` files, the gitleaks configuration, `FUNDING.yml`, `dependabot.yml` and the workflows each one does not use, plus `setup/**` and the root PowerShell tooling for `build.yml` and everything outside `src` and `tests` for `loc.yml`; leave `.iss` files out of the line count (#8435)
* docs: say in `README.md` and the wiki Home page that Servy restarts a process that crashes or stops, not one that hangs: the health check only detects that the process has exited, and say the same in the wiki FAQ, Health Monitoring & Recovery and Troubleshooting pages (#8327, #8328, #8330, #8333)
* docs: correct the wiki pages on logging and setup: the Servy Manager Logs tab and the FAQ say the Logs tab searches the Event Log on demand and point to the Console tab for live output, Advanced Configuration limits the Event Log channel to the three services, Examples & Recipes points to `--envVars` (with `--allowOverriddenRuntimeVars` for protected runtime variables such as `JAVA_HOME`) and no longer promises that an app working in a terminal works as a service, and Environment Variables drops "sophisticated" (#8323, #8324, #8325, #8326, #8331, #8332, #8412)
* docs: list in `README.md` and the wiki Home page every account type a service can run under: local, domain, virtual, and Managed Service Accounts (sMSA, gMSA, dMSA) (#8434)
* docs: say on the wiki Security page that the vault purge runs on every elevated start in every build, not only in Release builds (#8382)
* docs: say on the wiki FAQ and Security pages that an elevated `servy-cli` secures the vault again only when it runs `install`, `start`, `restart` or `import`, not on every elevated start (#8437, #8439)
* docs: add a wiki FAQ entry, linked from Advanced Configuration, that explains why an unelevated editor loses access to `%ProgramData%\Servy\logs` each time the Servy Desktop App or Servy Manager starts, and how to view or tail the logs from an elevated editor or PowerShell session; the entry names the right folder for each log file, with `Servy.Service.log` and `Servy.Restarter.log` under `logs\services\<ServiceName>\` (#8343, #8355)
* docs: add a wiki Database page that describes the SQLite configuration database (libraries, file location, connection settings, migration locking, encrypted fields, tables and indexes), lists schema versions 1 to 13 with the Servy release that introduced each one and what each migration does to an existing database, and holds the pre-migration backup and restore steps, moved there from the Backup, Restore & VM Cloning page (#8441)
* docs: add a wiki Upgrading from Very Old Versions page, linked from the sidebar and the Database, Backup, Restore & VM Cloning and Troubleshooting pages, that explains why services created with a very old Servy release may not start after a direct upgrade and how to recover them: restore the pre-migration backup, reinstall the old version, export the services, then import, re-enter credentials and install them on the latest version (#8445)
* chore(dotnet): bump dotnet sdk version from 10.0.404 to 10.0.405
* chore(deps): update dependencies

### Downloads
* [servy-11.2-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-arm64-installer.exe) - 117.49 MB
* [servy-11.2-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-arm64-portable.7z) - 118.74 MB
* [servy-11.2-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-net48-sbom.xml) - 0.03 MB
* [servy-11.2-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-net48-x64-installer.exe) - 4.52 MB
* [servy-11.2-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-net48-x64-portable.7z) - 2.23 MB
* [servy-11.2-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-sbom.xml) - 0.04 MB
* [servy-11.2-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-x64-installer.exe) - 124.08 MB
* [servy-11.2-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.2/servy-11.2-x64-portable.7z) - 122.31 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v11.2.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v11.2.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v11.1...v11.2

## [Servy 11.1](https://github.com/aelassas/servy/releases/tag/v11.1)

**Date:** 2026-12-01 | **Tag:** [`v11.1`](https://github.com/aelassas/servy/tree/v11.1)

Servy v11.1 introduces French, German, Spanish, Brazilian Portuguese, European Portuguese, Italian, Japanese (日本語) and Korean (한국어) display languages for the Servy Desktop App, Servy Manager, and the installer, hardens the key-vault lock against name squatting by local users, and fixes the Configurator and Manager menus on Scoop installs, alongside other bug fixes, code quality improvements, and documentation updates.

### Full Changelog

* feat(i18n): add French, German, Spanish and Japanese display languages for the Servy Desktop App, Servy Manager, and the installer, while the CLI, PowerShell module, logs, and Windows Event Log entries remain in English (#8224)
* feat(i18n): add Brazilian Portuguese (`pt-BR`), European Portuguese (`pt-PT`) and Italian display languages for the Servy Desktop App, Servy Manager, and the installer; **Follow system language** resolves `it-*` to Italian, `pt-BR` and neutral `pt` to Brazilian Portuguese, and `pt-PT` and the other Portuguese regions to European Portuguese (#8227)
* feat(i18n): add the Korean (`ko`) display language for the Servy Desktop App, Servy Manager, and the installer; **Follow system language** resolves `ko` and every `ko-*` region, such as `ko-KR`, to Korean (#8230)
* fix(core): replace the `Global\` key-vault mutex of `ProtectedKeyProvider` with an exclusive lock file in the secured key directory, so a standard user can no longer pre-create the lock name and block or delay first key generation and the entropy migration (#8209)
* fix(core): say in the purge-failure log message of `ServyExePermissionsHardener` that the purge is tried again on the next elevated start of the Desktop App, the Manager or the CLI (Release builds), and that a link (a reparse point, or a file with more than one hard link) is refused every time, so its entries and owner stay until they are changed by hand (#8242)
* refactor(core): read the ACL once as `FileSystemSecurity` in `ServyExePermissionsHardener.RevokeEntries`, as `PurgeEntries` already does, instead of repeating the owner test, `PurgeAccessRules` and the owner hand-over in a folder arm and a file arm (#8243)
* fix(core): log a vault purge in `ServyExePermissionsHardener.SecureVaultAsync` that throws once, with its exception, instead of adding a second Error line with an empty item list and the link remedy (#8245)
* fix(core): check the hard link count in `ServyExePermissionsHardener.RevokeEntries` only when the account holds an entry on the file or owns it, as `PurgeEntries` already does, so a linked file with nothing to revoke is no longer reported as a hardening failure on every elevated start (#8246)
* fix(service): remove unused `LoadCoreSettings` from `IServiceBootstrapEnvironment` and `ServiceBootstrapEnvironment` on `net48` to match `main` (#8200)
* fix(service,restarter): use `AppConfig.ServyRestarterExe` instead of hardcoded `Servy.Restarter.exe` literals in `ServiceHelper.RestartService` and `Servy.Restarter.Program` log messages (#8212)
* fix(ui): keep the language's own name first in the `English` and `简体中文` entries of the **Language** menu in the German, Spanish, French and Japanese UI (#8226)
* fix(ui): write the language names in the parentheses of the Portuguese **Language** menu in lowercase (`English (inglês)`, `Français (francês)`, ...), as Portuguese does (#8229)
* fix(desktop): wrap long localized labels, checkboxes, and radio buttons across the tabs of the Desktop App `MainWindow.xaml` so translated text is not clipped
* fix(desktop): keep the ComboBoxes of the Desktop App `MainWindow.xaml` from stretching vertically in the wrapped label rows
* fix(desktop): Strings.ko.resx - the Manager menu item is translated as "관리자", the word the same file uses for "administrator" (#8264)
* fix(desktop): Strings.pt-PT.resx - three help texts shorten "health check" to "verificação de estado", which reads as "status check"; the rest of the file says "estado de funcionamento" (#8265)
* fix(desktop,manager,ui): consolidate `Language_*` resource strings into `Servy.UI`, bind the Desktop App and Manager `Language` menus directly to `Servy.UI.Resources.Strings`, and remove duplicate entries from `Servy` and `Servy.Manager` (#8216)
* fix(desktop,manager): allow companion app path validation in `PathSecurityGuard` to resolve through the application's own directory junction so **Configurator**, **Open Configuration**, and **Manager** menu actions work on Scoop installs (#8217)
* feat(desktop,manager): order the **Language** menu of the Desktop App and Servy Manager, and the language list in `README.md`, as English, French, German, Spanish, Portuguese (Brazil), Portuguese (European), Italian, Chinese (Simplified), Japanese and Korean (#8236)
* fix(manager): parse UTF-8 history slices with `LogLineSplitter` in `LogTailer.LoadHistory` so lone `\r` characters do not split lines prematurely and drop the newest console output (#8210)
* fix(manager): replace redundant `System.Windows.Visibility.Visible` qualification with `Visibility.Visible` in `DataGridColumnWidths.Capture` (#8211)
* fix(manager): use one noun-phrase style for the Korean status-bar footer templates of the **Services** and **Logs** tabs, and the Desktop App wording, including the Windows term `사용 안 함` for a disabled service, for three messages both apps share (#8232)
* fix(manager): give the Korean **Resume** button, its tooltip and the scroll automation text of the **Console** tab their own wording (`계속`, `재개`) instead of `다시 시작`, the term used for **Restart**, and use the wording of `Msg_ServiceAlreadyExists` in the import confirmation and the Desktop App wording in the documentation help text (#8235)
* refactor(manager): delete the unused `UiAppConfig.LocalSystem`, `LocalService` and `NetworkService` label constants, now that the **Log On As** labels come from the resource file, and pass the account name unchanged to `ServiceMapper.GetLogOnAsDisplayName` (#8239)
* fix(manager): let the Search buttons of the **Services** and **Logs** tabs and of the Console, Performance and Dependencies service lists grow with their caption, keeping today's width as the minimum, so longer translations of `Searching...` (Italian, Japanese, ...) are not clipped (#8240)
* fix(manager): bind the UI Automation name of the **Services** tab Search button to its caption, so a screen reader announces `Searching...` while a search runs, like the **Logs** and sidebar Search buttons (#8241)
* fix(manager): name the F5 hint of the **Dependencies** and **Logs** tabs `Información de métodos abreviados` (keyboard shortcuts) instead of `Información de acceso directo` (a file shortcut) in the Spanish UI (#8260)
* fix(manager): use the third person (`ne monitora`) in the Italian main window help text, like every other Italian help text, instead of the informal imperative `monitorane` (#8261)
* fix(manager): use `正在运行` for the Running status in the dependency legend and `筛选` for the **Console** tab filter label and its automation name in the Simplified Chinese UI, like the Status column and the 12 other filter texts (#8263)
* fix(cli): make `servy-cli export` fail, and leave an existing file at the target path untouched, when the service configuration cannot be serialized or the service is removed during the export, instead of writing an empty file and reporting success (#8252)
* fix(scripts): add `.isl` to `$textExtensions` in `Format-SourceHygiene.ps1` so Inno Setup language files are checked (#8206)
* ci(winget.yml): sync the winget-pkgs fork with upstream master before publishing, and say in the `skip_publish` input description that the fork sync still runs on a dry run (#8183)
* docs(setup): document Servy host service and binary cleanup in the uninstall comments of `servy.iss` (#8207)
* docs(wiki): FAQ.md - correct the additional-time answer: the 20 s threshold is a constant used only at startup, and a stop requests more time on every pulse (#8213)
* docs(wiki): Export-Import-Services.md - list the conditions under which the PowerShell import throws instead of pointing to "the same conditions" (#8214)
* docs(wiki): Advanced-Configuration.md - `ManagerAppPublishPath` and `DesktopAppPublishPath` accept a junctioned application directory such as Scoop's `current` (#8220)
* docs(wiki): Security.md - align the Defense-in-Depth Pipeline list with the checks `PathSecurityGuard` actually makes (#8222)
* docs(wiki): Home.md, Installation-Guide.md, Servy-Desktop-App.md, Servy-Manager.md and Advanced-Configuration.md - document the Italian and Portuguese UI languages and the `/LANG=italian|portuguese|brazilianportuguese` installer values (#8227)
* docs(wiki): Home.md, Installation-Guide.md, Servy-Desktop-App.md, Servy-Manager.md and Advanced-Configuration.md - document the Korean UI language and the `/LANG=korean` installer value (#8230)
* docs(wiki): Servy-Desktop-App.md and Servy-Manager.md - list the **Language** menu items in the order the reordered menu shows them (#8233)
* docs(wiki): Home.md, Installation-Guide.md, Servy-Desktop-App.md, Servy-Manager.md and Advanced-Configuration.md - list the supported languages, the `--lang` values and the `/LANG` installer values in the canonical order (#8236)
* chore(deps): update dependencies

### Downloads
* [servy-11.1-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-arm64-installer.exe) - 117.57 MB
* [servy-11.1-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-arm64-portable.7z) - 118.79 MB
* [servy-11.1-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-net48-sbom.xml) - 0.03 MB
* [servy-11.1-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-net48-x64-installer.exe) - 4.44 MB
* [servy-11.1-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-net48-x64-portable.7z) - 2.16 MB
* [servy-11.1-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-sbom.xml) - 0.04 MB
* [servy-11.1-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-x64-installer.exe) - 124.28 MB
* [servy-11.1-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.1/servy-11.1-x64-portable.7z) - 122.23 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v11.1.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v11.1.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v11.0...v11.1

## [Servy 11.0](https://github.com/aelassas/servy/releases/tag/v11.0)

**Date:** 2026-11-24 | **Tag:** [`v11.0`](https://github.com/aelassas/servy/tree/v11.0)

Servy v11.0 introduces a Simplified Chinese (简体中文) display language for the Servy Desktop App, Servy Manager, and the installer, and window size, position, and column widths persistence across sessions in Servy Manager, alongside fixes to account handling on service import, recovery and stop handling, and Servy Manager refresh behavior, code quality improvements, and documentation updates.

### Full Changelog
* feat(i18n): add a Simplified Chinese (`zh-CN`) display language to the Servy Desktop App and Servy Manager, selectable from a new `Language` menu, the `--lang` command-line option, or the `Language` setting in `appsettings.desktop.json` and `appsettings.manager.json` (`system`, `en`, or `zh-CN`); the menu asks for confirmation and restarts the app to apply the change, the language is shared by both apps, and the CLI, PowerShell module, logs, and Windows Event Log entries remain in English (#8148, thanks to @xiaciyidingde)
* feat(setup): add Simplified Chinese to the installer, which now asks for the setup language at start, preselects the one matching the Windows display language, and accepts `/LANG=english` or `/LANG=chinesesimplified` for silent installs (#8169)
* feat(manager): persist main window size, position, maximized state, and table column widths across sessions, saving automatically after layout changes settle as well as on window close, and add a `View > Reset window layout` menu item (#8009)
* fix(core): clarify `ProcessKiller.KillProcessTree` debug log when root start time is unreadable and descendants are skipped (#8031)
* fix(core): remove unreachable `UnauthorizedAccessException` term from the catch filter in `LogonAsServiceGrant.Ensure` (#8032)
* fix(core): document intentional retention of synchronous `Write<T>` and `Read<T>` in `INamedPipesService` (#8033)
* fix(core): use `ServiceAccounts.ExpandLocalShorthand` in `AccountSidResolver.Resolve` instead of manual `.\` expansion (#8035)
* fix(core): remove redundant `IdentityNotMappedException` catch block in `AccountSidResolver.TryTranslate` (#8036)
* fix(core): reuse static `AdministratorsSid` and `LocalSystemSid` fields in `SecurityHelper.CreateSecureDirectory` and `ApplySecurityRules` instead of allocating them inline (#8037)
* fix(core): document intentional retention of string-returning `ExportXml` and `ExportJson` overloads in `ServiceExporter` (#8038)
* fix(core): throw `Win32Exception` in `ServiceManager.IsDelayedStart` when `QueryServiceConfig2` fails so `GetAllServices` sets `DetailsUnavailable` and preserves stored delayed startup types (#8048)
* fix(core): read the previous log-on account from the Service Control Manager in `ServiceManager.InstallServiceAsync` so service control rights and vault/pipe permissions are revoked when an account is changed via import (#8052)
* fix(core): catch `InvalidOperationException` alongside `ArgumentException` when opening the parent handle in `ProcessKiller.KillParentProcesses` so a parent exiting mid-walk stops the upward walk without aborting target process termination (#8075)
* fix(core): exit the stop-wait loop in `ServiceHelper.StopServicesAsync` as soon as `Refresh()` observes `Stopped`, avoiding an extra 500 ms poll delay and no longer reporting a service that reaches `Stopped` near the deadline as timed out or cancelled (#8077)
* fix(core): remove unreachable `?? new List<string>()` fallback in `ServyHostInstaller.GetRunningServyServices` since `IServiceHelper.GetRunningServyServices` is non-nullable and always returns a list (#8105)
* fix(core): remove unreachable `?.ToList() ?? new List<ServiceDto>()` null fallback in `ServyExePermissionsHardener.RevokeIfUnusedAsync` since `IServiceRepository.GetAllAsync` is non-nullable (#8106)
* fix(core): restrict the `ProtectedKeyProvider` cross-process key-vault mutex ACL from `Authenticated Users` to `Local System` and `Administrators` (retaining the current user on unelevated runs) to match the key files' DACL and prevent unprivileged local users from holding the lock during key generation or migration (#8172)
* fix(core): let a second Servy process (such as the service, Manager, or CLI starting at the same time on a fresh install) wait for the `ProtectedKeyProvider` key-vault mutex during key generation or migration instead of failing with an access-denied error (#8173)
* fix(core,manager): remove six redundant `using` directives already covered by implicit usings in `LogLineSplitter`, `IServyExePermissionsHardener`, and `ExePermissionsHardeningResult` (#8127)
* fix(core,service): initialize `AllowOverriddenRuntimeVars` from `AppConfig.DefaultAllowOverriddenRuntimeVars` in `StartOptions`, `Service`, and `InstallServiceOptions`, like every other option, instead of leaving it at the implicit `false` (#8177)
* fix(infra): reset a stored passwordless account to `LocalSystem` when re-importing a service configuration that names no account (#8050)
* fix(core,infra,dump): clarify import log messages and `Servy-Restore.ps1` / `Servy-Dump.ps1` banners to note that existing services with stored password-protected accounts retain their credentials rather than being reset to `LocalSystem`, and log the retained account on import (#8054)
* fix(service): remove seven redundant `?? string.Empty` fallbacks in `StartOptionsParser` ahead of `EscapeBackslashes` and `EnvironmentVariableParser.Parse` calls that already handle `null` inputs (#7993)
* fix(service): re-check teardown state in `Service.InitiateRecoveryAsync` and synchronize process relaunches with teardown so recovery actions cannot run or leave orphaned processes after service stop begins (#8043)
* fix(service): log `Process restarted.` in `ServiceHelper.RestartProcess` only when the relaunch callback launches a child process rather than when skipped during service stop (#8047)
* fix(ui): wait in `AppBootstrapper.OnExit` for any in-flight `ServyServicesPause.ResumeAsync` to finish (and skip deferred warning dialogs when shutting down) so closing the splash window or ending the session during a post-upgrade update does not leave stopped Servy services and the Servy host unstarted (#8166)
* fix(ui): end `AppBootstrapper.OnExit` wait as soon as `ServyServicesPause.ResumeAsync` completes rather than waiting for the entire start-up task, preventing a Windows session end while a deferred warning dialog is open from blocking shutdown for the full 45s+ timeout and logging a false warning (#8171)
* fix(ui): treat an explicit script subtag as deciding between Simplified and Traditional Chinese in `LocalizationCulture`, so `zh-Hans-HK` and `zh-Hans-MO` select the Simplified Chinese display language instead of being rejected (#8153)
* fix(ui): pass `--lang` when the Servy Desktop App and Servy Manager launch each other, handing over the language saved in the settings file rather than the one the app started in (#8161)
* fix(desktop,manager): invoke `base.OnExit` before `Logger.Shutdown` in `App.xaml.cs` so `AppRestarter` warnings are flushed to the log when an application restart fails (#8178)
* fix(manager): capture only columns configured with an absolute pixel width when saving DataGrid column widths (#8013)
* fix(manager): persist the width of a column auto-fitted by double-clicking its header edge in the Services and Logs grids (#8028)
* fix(manager): restore the star width of a star-sized column after a header-edge double-click instead of pinning and saving a pixel width (#8030)
* fix(manager): raise `HasSelectedServices` in `MainViewModel.RemoveService` so bulk action buttons disable after the last checked service is removed (#8041)
* fix(manager): preserve stored description for uninstalled services during `MainViewModel` refresh ticks instead of overwriting it with stale in-memory row text (#8042)
* fix(manager): prevent `MainViewModel` refresh ticks from overwriting stored service descriptions and delayed startup types when native SCM queries fail or time out (#8044)
* fix(manager): update display name and user account from stored configuration during `MainViewModel` refresh ticks for uninstalled services (#8046)
* fix(manager): preserve the row's existing Log On As account during `MainViewModel` refresh ticks when SCM details are unavailable instead of displaying `Local System` (#8051)
* fix(manager): show the translated level name in the Level column of the Logs grid, matching the Level filter above it (#8164)
* fix(manager): name the `Language` menu in the screen-reader help text of the Servy Manager menu bar (#8175)
* ci(publish.yml): add cooldown before SignPath signing requests to allow GitHub artifact API propagation
* docs(taskschd): correct `.EXAMPLE` help text in `ServyFailureNotification.ps1` to describe one notification per new event
* docs(readme): note the Simplified Chinese display language of the Servy Desktop App and Servy Manager in README.md (#8160)
* docs(wiki): correct the portable package elevation requirement in Installation Guide, the stored-account exception on restore and import in Backup, Restore & VM Cloning, Export & Import Services, and Security, and the scope of `dotnet test` in Building from Source (#8053, #8055, #8057, #8058)
* docs(wiki): document the display language, the `Language` setting, and the `--lang` option in Servy Desktop App, Servy Manager, and Advanced Configuration (#8148)
* docs(wiki): document the installer language and the `/LANG` switch in Installation Guide, and correct the statement in Servy Desktop App and Servy Manager that the installer is in English only (#8169)

### Downloads
* [servy-11.0-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-arm64-installer.exe) - 114.24 MB
* [servy-11.0-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-arm64-portable.7z) - 115.63 MB
* [servy-11.0-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-net48-sbom.xml) - 0.03 MB
* [servy-11.0-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-net48-x64-installer.exe) - 4.33 MB
* [servy-11.0-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-net48-x64-portable.7z) - 2.07 MB
* [servy-11.0-sbom.xml](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-sbom.xml) - 0.04 MB
* [servy-11.0-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-x64-installer.exe) - 122.07 MB
* [servy-11.0-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v11.0/servy-11.0-x64-portable.7z) - 119.97 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v11.0.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v11.0.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.9...v11.0

## [Servy 10.9](https://github.com/aelassas/servy/releases/tag/v10.9)

**Date:** 2026-11-17 | **Tag:** [`v10.9`](https://github.com/aelassas/servy/tree/v10.9)

Servy v10.9 introduces silent installation support for x64 and net48 installers under ARM64 emulation, alongside bug fixes, security patches, code quality improvements, and documentation updates.

### Full Changelog
* fix(core): consolidate duplicate administrative principal checks into `SecurityHelper.IsAdministrativePrincipal` (#7704)
* fix(core): refactor `Harden` and `RevokeIfUnused` to use centralized `SecurityHelper.IsAdministrativePrincipal` (#7705)
* fix(core): remove duplicate two-pass `QueryServiceConfig` reads in `ServyHostInstaller` (#7706)
* fix(core): update `ReportResult` log message to accurately reflect that failed hardening is retried on any elevated start (#7707)
* fix(core): update `ReportRevokeResult` log message to clarify that failed revocations are purged on the next elevated start (#7709)
* fix(core): update `ReportRevokeResult` log message to reflect that vault root DACL is reset on startup (#7712)
* fix(core): remove unused `Parse` method and update XML documentation in `ServiceDependenciesParser` (#7780)
* fix(core): make `FormatLineInfo` abstract in `ServiceDtoSerializer` (#7785)
* fix(core): document `KillProcessTreeAndParents` and the parent-walking logic (`KillParentProcesses`) in `ProcessKiller` as intentionally retained `Servy.Core` API (#7890)
* fix(core): remove unused `NtQueryInformationProcess` P/Invoke declaration and related process-query types (`PROCESS_BASIC_INFORMATION`, `ProcessInfoClass`) from `NativeMethods` (#7893)
* fix(core): encode the leading character of reserved device names case-insensitively in `ServiceLogPaths.GetFolderName` so log folder resolution and permission revocation match regardless of service name casing (#7933)
* fix(core): restore custom service account permissions on the alternate runtime's wrapper and restarter executables in `ServyExePermissionsHardener` after vault purge during `net10.0`/`net48` switches (#7945)
* fix(infra): remove unused `DeleteAsync(int id)` overload from `IServiceRepository` and `ServiceRepository` (#7803)
* fix(infra): report accurate policy refusal and migration guidance for legacy v1 encrypted records in `ServiceRepository` (#7806)
* fix(infra): report accurate policy refusal and migration guidance when exporting or installing legacy v1 encrypted services (#7816)
* fix(host): remove unused `ReportDebug` method from `IServiceBootstrapEnvironment` (#7799)
* fix(restarter): update restart timeout warning log to reference `Servy.Host` (#7716)
* fix(restarter): record warning log entries with the underlying SCM exception when stop, start, or recovery poll operations detect a missing or deleted service (#7985)
* fix(cli): map `AllowOverriddenRuntimeVars` during service installation DTO conversion (#7745)
* fix(cli): deduplicate status-token fallback logic across `ShowServiceCommand` and `ServiceStatusCommand` (#7886)
* fix(cli): remove stale, unreferenced `Servy.Service.Net48.CLI.exe` and `.pdb` binaries left over under their pre-rename filenames on `net48` (#7948)
* fix(ui): pass window owner to deferred startup warning dialog when running without splash screen (#7713)
* fix(ui): encapsulate internal configuration properties in `AppBootstrapper` (#7722)
* fix(desktop,manager): remove unused public connection string and AES key pass-through properties (#7718)
* fix(desktop,manager,cli): restart previously running services across both `net10.0` and `net48` runtimes after resource extraction when switching versions (#7941)
* fix(desktop,manager,cli): ensure outdated DLLs in `%ProgramData%\Servy` are overwritten during resource extraction on `net48` (#7942)
* fix(desktop,manager,cli): resolve `Access denied` errors when restarting services running under custom local accounts after switching between `net10.0` and `net48` (#7946)
* fix(manager): update automation help text string to document all four dependency states (#7708)
* fix(manager): add `\??\` NT prefix handling in `ConsoleViewModel.IsUncOrDevicePath` for UNC path validation (#7710)
* fix(manager): fall back to button data context in `ActionButton_PreviewMouseLeftButtonDown` (#7711)
* fix(manager): remove unused `IsSyntheticTime` property from `LogLine` and `LogTailer` (#7813)
* fix(setup): suppress x64-on-ARM64 emulation warning during silent installations (#7698)
* fix(setup): guard .NET Framework 4.8 check in silent installs
* fix(setup): use `-LiteralPath` with pattern filtering in `Copy-CommonArtifacts` leak check so bracketed checkout paths and nested subdirectories are verified reliably (#7881)
* fix(bump-runtime.ps1): avoid pairing `-LiteralPath` with `-Include` in bulk file walk so runtime bumps do not modify unintended files (#7885)
* fix(dump): update `Servy-Dump.ps1` completion banner to reflect that blank-password local accounts are preserved (#7887)
* ci(test.yml): fetch Codecov PGP key over HTTPS rather than HKPS keyserver lookup
* ci(test.yml): use pwsh to download and import Codecov PGP key
* ci(test.yml): fetch Codecov PGP key from codecovsecops keybase endpoint
* ci(test.yml): set owner trust for Codecov GPG key to suppress the uncertified signature warning
* ci(loc.yml): replace apt-get with npm for cloc installation
* chore(dotnet): bump dotnet sdk version from 10.0.403 to 10.0.404
* chore(deps): update dependencies

### Downloads
* [servy-10.9-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-arm64-installer.exe) - 112.64 MB
* [servy-10.9-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-arm64-portable.7z) - 114.85 MB
* [servy-10.9-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-net48-sbom.xml) - 0.03 MB
* [servy-10.9-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-net48-x64-installer.exe) - 4.31 MB
* [servy-10.9-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-net48-x64-portable.7z) - 2.05 MB
* [servy-10.9-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-sbom.xml) - 0.04 MB
* [servy-10.9-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-x64-installer.exe) - 120.44 MB
* [servy-10.9-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.9/servy-10.9-x64-portable.7z) - 119.00 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.9.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.9.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.8...v10.9

## [Servy 10.8](https://github.com/aelassas/servy/releases/tag/v10.8)

**Date:** 2026-11-07 | **Tag:** [`v10.8`](https://github.com/aelassas/servy/tree/v10.8)

Servy v10.8 adds XML and JSON import/export support for passwordless service logon accounts, alongside bug fixes, security patches, code quality improvements, and documentation updates.

### What's New

You can now import services with passwordless logon accounts (`NT AUTHORITY\LocalService`, `NT AUTHORITY\NetworkService`, `NT SERVICE\...`, `IIS APPPOOL\...`, and `gMSA`) from XML or JSON files, as well as export existing configurations:

**XML:**
* XML element sample: `<UserAccount>NT SERVICE\MyService</UserAccount>`
* Command sample: `servy-cli import --config="xml" --path="C:\path\to\MyService.xml" --install`

**JSON:**
* JSON element sample: `"UserAccount": "NT SERVICE\\MyService"`
* Command sample: `servy-cli import --config="json" --path="C:\path\to\MyService.json" --install`

### Full Changelog
* feat(core): import and export the logon account of passwordless services, keep the LocalSystem reset for accounts with a password (#7695)
* fix(manager): fix config corruption from torn setting writes (#7675)
* fix(cli): sanitize and truncate service display names and descriptions to prevent multiline breaks and excessive table padding in list mode (#7659)
* fix(service): remove unused database namespace import (#7690)
* fix(setup): prevent uninstaller from deleting target files through junction (#7682)
* fix(scripts): fix path resolution failure in bracketed build directories (#7680)
* fix(publish): resolved artifact copying and cleanup failures in `publish-common.ps1` when packaging releases from checkout paths containing square brackets (#7656)
* fix(publish): fixed false build configuration and resource check failures in `publish-res.ps1` when compiling from bracketed directory paths (#7657)
* fix(publish): resolve wildcard path handling in Task Scheduler leak check
* chore(dotnet): bump dotnet sdk version from 10.0.402 to 10.0.403
* chore(deps): update dependencies

### Downloads
* [servy-10.8-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-arm64-installer.exe) - 112.70 MB
* [servy-10.8-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-arm64-portable.7z) - 114.85 MB
* [servy-10.8-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-net48-sbom.xml) - 0.03 MB
* [servy-10.8-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-net48-x64-installer.exe) - 4.30 MB
* [servy-10.8-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-net48-x64-portable.7z) - 2.05 MB
* [servy-10.8-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-sbom.xml) - 0.04 MB
* [servy-10.8-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-x64-installer.exe) - 120.54 MB
* [servy-10.8-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.8/servy-10.8-x64-portable.7z) - 119.17 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.8.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.8.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.7...v10.8

## [Servy 10.7](https://github.com/aelassas/servy/releases/tag/v10.7)

**Date:** 2026-10-27 | **Tag:** [`v10.7`](https://github.com/aelassas/servy/tree/v10.7)

Servy v10.7 introduces user experience enhancements in Servy Manager, bug fixes, security patches, code quality improvements, and documentation updates.

### Full Changelog
* feat(manager): open configuration on service row double-click without checking row checkbox
* feat(manager): improve cursor loading feedback when launching desktop application
* fix(core): fix non-string environment variable handling in registry reader (#7614)
* fix(core): simplify truncation logic in `Logger` exception string formatting (#7616)
* fix(service): clarify pre-launch environment variable fallback semantics (#7591)
* fix(service): report failure to SCM when the pre-launch hook fails during service startup (#7594)
* fix(service): properly append heartbeat query parameters to URLs with existing query strings (#7611)
* fix(service): eliminate duplicate error logging when process startup fails in `OnStart` (#7612)
* fix(service): wrap restart attempt semaphore waits inside try-blocks to handle teardown cancellation cleanly (#7613)
* fix(service): clean up redundant fallback handling in option path resolution (#7621)
* fix(service): update service lookup error message to reflect IPC named-pipe configuration (#7622)
* fix(service): expand sensitive data masking rules to cover keys with trailing digits (#7623)
* fix(service): safely detach process output pumps before disposing stream writers on launch failure (#7624)
* fix(manager): add missing unavailable dependency icon description to the Dependencies tab legend (#7588)
* fix(manager): ensure header preview click handler attaches correctly across all grid columns (#7620)
* fix(manager): remove unused pattern variable in DataGrid row right-click handler (#7626)
* ci(net48): disable MSBuild Fakes targets to prevent path evaluation errors on Windows runner

### Downloads
* [servy-10.7-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-arm64-installer.exe) - 113.03 MB
* [servy-10.7-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-arm64-portable.7z) - 115.16 MB
* [servy-10.7-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-net48-sbom.xml) - 0.03 MB
* [servy-10.7-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-net48-x64-installer.exe) - 4.30 MB
* [servy-10.7-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-net48-x64-portable.7z) - 2.05 MB
* [servy-10.7-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-sbom.xml) - 0.04 MB
* [servy-10.7-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-x64-installer.exe) - 119.92 MB
* [servy-10.7-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.7/servy-10.7-x64-portable.7z) - 118.48 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.7.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.7.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.6...v10.7

## [Servy 10.6](https://github.com/aelassas/servy/releases/tag/v10.6)

**Date:** 2026-10-21 | **Tag:** [`v10.6`](https://github.com/aelassas/servy/tree/v10.6)

Servy v10.6 replaces `handle64.exe` / `handle64a.exe` with native P/Invoke, eliminating all third-party executable dependencies and licensing constraints. This release also focuses on hardening security across the database, ACLs, IPC, resource extraction, vault ownership, and service-account grants.

### Full Changelog

* feat(core): replace `handle64.exe` / `handle64a.exe` with native Restart Manager P/Invoke (#7578)
* fix(security): address security findings across vault hardening, log writing, executable resolution, and host IPC (#7541)
* fix(core): purge non-admin vault entries and re-grant service account permissions on elevated starts (#7526)
* fix(core): enforce reparse-point and final-path validation in RotatingStreamWriter (#7527)
* fix(core): enforce vault binary precedence over application directory lookups in Release builds (#7528)
* fix(core): improve vault binary extraction security and DACL rebuilding (#7530)
* fix(core): revoke legacy recovery folder access and sanitize counter file imports (#7532)
* fix(core): enforce final path equality and hard-link limits in PathSecurityGuard (#7533)
* fix(core): remove unused HasCopiedResources property from ResourceHelper (#7554)
* fix(core): remove unused HardenServiceAccountsAsync method from hardener interface (#7551)
* fix(core,service): align 8.3 short-path validation in ProcessLauncher with PathSecurityGuard (#7553)
* fix(core): remove unused LocalPipeServer overload and clean up duplicate XML documentation (#7562)
* fix(infra): encrypt `HeartbeatUrl` in database by marking it as a sensitive field (#7579)
* fix(host): pin named pipe client process identity at connection time to prevent PID reuse races (#7534)
* fix(host): enforce 256 KB request payload cap and dynamic buffer growth for host named pipes (#7536)
* fix(host): add first-instance probing and diagnostic warnings for named pipe creation in LocalPipeServer (#7537)
* fix(host,manager): validate ActiveStdoutPath and ActiveStderrPath before storage and file inspection (#7535)
* fix(ui): fix dead tag name fallback logic in update check helper (#7522)
* fix(manager): prevent full-file enumeration in LogTailer non-UTF-8 history load when maxLines is zero (#7523)
* fix(manager): clean up unused local variables and redundant conditions in LogTailer UTF-16 history parsing (#7524)
* fix(cli): enforce owner verification and secure permissions on ProtectedKeyProvider DPAPI keys (#7531)
* fix(cli): enforce early elevation check before bootstrapping vault database (#7573)
* fix(dump): create dump archives with hardened ACLs and secure hash sidecar generation (#7538)
* fix(notifications): retain full bracketed message text in toast notification body
* fix(notifications): add Event ID filtering and per-run caps to failure notification scheduled tasks (#7539)
* fix(setup): validate script integrity and file permissions for taskschd scheduled tasks (#7529)

### Downloads
* [servy-10.6-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-arm64-installer.exe) - 113.27 MB
* [servy-10.6-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-arm64-portable.7z) - 115.13 MB
* [servy-10.6-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-net48-sbom.xml) - 0.03 MB
* [servy-10.6-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-net48-x64-installer.exe) - 4.29 MB
* [servy-10.6-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-net48-x64-portable.7z) - 2.05 MB
* [servy-10.6-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-sbom.xml) - 0.04 MB
* [servy-10.6-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-x64-installer.exe) - 120.15 MB
* [servy-10.6-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.6/servy-10.6-x64-portable.7z) - 118.53 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.6.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.6.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.5...v10.6

## [Servy 10.5](https://github.com/aelassas/servy/releases/tag/v10.5)

**Date:** 2026-10-15 | **Tag:** [`v10.5`](https://github.com/aelassas/servy/tree/v10.5)

Servy v10.5 introduces a right-click context menu on service rows and an optional **Display Name** column in the **Servy Manager** Services grid. The column can be toggled by right-clicking any column header, and column visibility preferences persist automatically across sessions. Additionally, confirmation dialogs across Servy Manager and the Servy desktop app explicitly include the targeted service name for improved clarity (#7483).

v10.5 adds explicit architecture checks for x64 and ARM64 installers. Running an installer on an incompatible architecture displays a clear error message, while running an x64 installer under ARM64 emulation prompts a soft warning to encourage using the native build (#7481).

This release also includes security hardening for the installer elevation path, bug fixes, and documentation updates.

The screenshots below illustrate the right-click context menu on service rows and the new **Display Name** column in the Services grid.

<p align="left">
  <img height="295" alt="Right-click context menu on service rows" src="https://github.com/user-attachments/assets/c709438b-72af-4e14-b822-f144676d6de1" />
  <img height="295" alt="Display Name column" src="https://github.com/user-attachments/assets/3a3dd03d-fa61-4617-85d7-92714e1f96f7" />
</p>

### Full Changelog
* feat(manager,desktop): include service name in message box actions (#7483)
* feat(manager): add context menu to Services grid rows
* feat(manager): support DisplayName column in Services grid
* feat(setup): show a clear error when the installer architecture doesn't match the OS (#7481)
* feat(setup): prompt ARM64 users when running x64 installer under emulation (#7481)
* fix(core): remove unused import validation string resources in Servy.Core (#7485)
* fix(core): eliminate duplicate SID fields and helper methods in Servy.Core.Security (#7490)
* fix(core): standardize broad group SID checks across SecurityHelper and PathSecurityGuard (#7493)
* fix(core): stop the ancestor process walk at a recycled PID in ProcessKiller (#7512)
* fix(core): remove unreachable ArgumentException catch block in ServyHostInstaller (#7514)
* fix(infra): add IOException error handling during orphan file import (#7516)
* fix(infra): remove unused public UpdateSet clause constant in SqlConstants (#7517)
* fix(host): remove unused FodyWeavers.xml configuration from Servy.Host (#7494)
* fix(service): remove redundant System namespace import in IConsoleCtrlNative (#7498)
* fix(service): remove unused using directives in Service and IStreamWriterFactory (#7499)
* fix(restarter): remove unused Servy.Infrastructure dependency and trim targets (#7496)
* fix(restarter): fix XML documentation formatting in Restarter Program (#7520)
* fix(manager): resolve BOM alignment and character splitting for UTF-16 logs in LogTailer (#7519)
* fix(notifications): resolve toast error code capture in failure notification handler (#7509)
* fix(setup): restrict upgrade registry probes to HKLM to prevent elevation of privilege (#7484)
* chore(dotnet): bump dotnet sdk version from 10.0.401 to 10.0.402
* chore(deps): update dependencies

### Downloads
* [servy-10.5-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-arm64-installer.exe) - 115.25 MB
* [servy-10.5-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-arm64-portable.7z) - 116.93 MB
* [servy-10.5-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-net48-sbom.xml) - 0.03 MB
* [servy-10.5-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-net48-x64-installer.exe) - 4.43 MB
* [servy-10.5-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-net48-x64-portable.7z) - 2.17 MB
* [servy-10.5-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-sbom.xml) - 0.04 MB
* [servy-10.5-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-x64-installer.exe) - 122.28 MB
* [servy-10.5-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.5/servy-10.5-x64-portable.7z) - 120.74 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.5.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.5.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.4...v10.5

## [Servy 10.4](https://github.com/aelassas/servy/releases/tag/v10.4)

**Date:** 2026-10-12 | **Tag:** [`v10.4`](https://github.com/aelassas/servy/tree/v10.4)

Servy v10.4 introduces enhancements in **Servy Manager**, including the ability to show or hide columns in the Services and Logs grids by right-clicking on a column header, with preferences automatically persisted across sessions (#7412). Additionally, the **Description** column in the Services grid can now be resized and supports horizontal scrolling for better readability.

<p align="left">
  <img alt="v10 4-services-grid" src="https://github.com/user-attachments/assets/402ec9e7-ee9f-47a6-bacd-744fa40d0b0d" />
  <img alt="v10 4-logs-grid" src="https://github.com/user-attachments/assets/a4508f6d-d5c3-443b-8d27-f673c9869d78" />
</p>

This release also includes bug fixes, security patches, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat(manager): persist services table column visibility state (right-click on a column header to show/hide columns) (#7412)
* feat(manager): persist logs table column visibility state (right-click on a column header to show/hide columns) (#7412)
* feat(manager): allow description column resizing and horizontal scrolling (#7412)
* fix(core): ServiceDto.cs - AllowOverriddenRuntimeVars is the only optional property with no ShouldSerialize hook, though the block comment names only Name and ExecutablePath as exceptions (#7413)
* fix(core): AppConfig.cs - DbBatchIdSyncChunkSize lost its last reader when #7376 removed UpsertBatchAsync and its ID-sync loop (#7416)
* fix(core): ServyExePermissionsHardener.cs - GetWritableFolderFileRights ignores its relativePath parameter (#7437)
* fix(core): ServyExePermissionsHardener.cs - the revocation purges a former service account's ACEs but leaves it the owner of the log files it created, so its implicit WRITE_DAC lets it re-grant itself access (#7442)
* fix(core): EventLogLogger.cs - ScopedEventLogLogger's whitespace guards in SanitizePrefixSegment (525) and Format (538) are unreachable (#7450)
* fix(infra): ServiceRepository.cs - the try/catch around field.Set(dto, null) in HandleCorruptServiceDecryption cannot catch anything, every target is an auto-property (#7460)
* fix(service): consolidate active descendant process logging into a single message
* fix(service): ProcessLauncher.cs - Start's catch-all logs 'Failed during synchronous execution or log flushing' for a FireAndForget or never-started launch, where Win32Exception from process.Start() is the real cause (#7421)
* fix(desktop): ServiceCommands.cs (Servy) - OpenRuntimeVariablesLinkAsync discards the Process that IProcessHelper.Start returns, while OpenManagerAsync and HelpService.OpenExternalUrl dispose theirs (#7422)
* fix(manager): decrease bottom scroll threshold for resume in console tab
* fix(manager): MainWindow.xaml (Manager) - the Description column and its cell TextBlock are the only two elements whose attribute continuation lines are not aligned under the element name, a residual of #6076 (#7424)
* fix(manager): LogLine.cs - the static _nextId counter and the public Id it feeds are written on every line and read by nothing (#7456)
* fix(cli): Program.cs (Servy.CLI) - RunAsync never unsubscribes its Console.CancelKeyPress handler, which keeps cancelling a CancellationTokenSource the using block has disposed (#7472)
* fix(psm1): Servy.psm1 - the -EnvVars and -PreLaunchEnv format errors tell the user to escape a double quote as \\" while the parser and the CLI help use \" (#7417)
* fix(psm1): Servy.psm1 - Install-ServyService passes HeartbeatUrl on the servy-cli command line and Format-SecureLogMessage does not mask it, although the service masks the same URL in every log line (#7428)
* fix(bump-runtime.ps1): the TargetFramework now lives only in Directory.Build.props, which no bump step targets, so a runtime bump reports success and leaves every project on the old TFM (#7480)
* ci(loc.yml): actions/checkout is the only action in .github/ pinned to a mutable tag (v4), in a job that holds contents: write (#7478)
* chore(deps): update dependencies

</details>

### Downloads
* [servy-10.4-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-arm64-installer.exe) - 115.51 MB
* [servy-10.4-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-arm64-portable.7z) - 116.93 MB
* [servy-10.4-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-net48-sbom.xml) - 0.03 MB
* [servy-10.4-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-net48-x64-installer.exe) - 4.45 MB
* [servy-10.4-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-net48-x64-portable.7z) - 2.17 MB
* [servy-10.4-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-sbom.xml) - 0.04 MB
* [servy-10.4-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-x64-installer.exe) - 122.25 MB
* [servy-10.4-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.4/servy-10.4-x64-portable.7z) - 120.70 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.4.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.4.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.3...v10.4

## [Servy 10.3](https://github.com/aelassas/servy/releases/tag/v10.3)

**Date:** 2026-10-09 | **Tag:** [`v10.3`](https://github.com/aelassas/servy/tree/v10.3)

* feat(service): add `AllowOverriddenRuntimeVars` option to allow runtime environment variable expansion (#7411)
* feat(manager): add column visibility toggle and enable column resizing in services table (#7412)
* fix(desktop): move `None` date rotation option to top of dropdown
* fix(manager): fix console log tailer scroll bottom gap
* ci(loc.yml): switch to `cloc` for accurate code-only line counts
* docs: add [Embedding in Custom Installers](https://github.com/aelassas/servy/wiki/Embedding-in-Custom-Installers) guide

### Downloads
* [servy-10.3-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-arm64-installer.exe) - 115.13 MB
* [servy-10.3-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-arm64-portable.7z) - 116.41 MB
* [servy-10.3-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-net48-sbom.xml) - 0.03 MB
* [servy-10.3-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-net48-x64-installer.exe) - 4.43 MB
* [servy-10.3-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-net48-x64-portable.7z) - 2.17 MB
* [servy-10.3-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-sbom.xml) - 0.04 MB
* [servy-10.3-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-x64-installer.exe) - 121.41 MB
* [servy-10.3-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.3/servy-10.3-x64-portable.7z) - 119.62 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.3.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.3.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.2...v10.3

## [Servy 10.2](https://github.com/aelassas/servy/releases/tag/v10.2)

**Date:** 2026-10-05 | **Tag:** [`v10.2`](https://github.com/aelassas/servy/tree/v10.2)

Servy v10.2 introduces **full per-service security isolation** (see [Security.md](https://github.com/aelassas/servy/wiki/Security) and [Architecture.md](https://github.com/aelassas/servy/wiki/Architecture) for details), a new CLI [`show`](https://github.com/aelassas/servy/wiki/Servy-CLI#show-command) command, automated ACL hardening, and core engine stability improvements.

### Key Highlights

* **Full Per-Service Security Isolation:** Custom service accounts can no longer read or modify other service configurations, runtime states, or logs. Decryption and database access are now proxied through the isolated `Servy` host Windows service (`Servy.Host.exe`) via a DACL-restricted local Named Pipe.
* **Per-Service Log Isolation:** Each wrapped service now writes its wrapper and restarter logs to an isolated subfolder (`%ProgramData%\Servy\logs\services\<ServiceName>\`). Custom service accounts hold permissions strictly within their own log subfolder and cannot access or tamper with logs from other services.
* **Automated Vault & Binary Hardening:** Now, Servy automatically enforces strict ACL lockdown rules on the `%ProgramData%\Servy` root vault and core binaries (`.exe`/`.dll`), removing the need for manual sysadmin hardening scripts or elevated permissions setup.
* **CLI `show` Command (#7018):** Inspect and print service configurations directly from the terminal in a clean, human-readable format.

### Complete List of Changes

* **Security & IPC Proxy:** Introduced `Servy.Host.exe` for local IPC configuration and state requests, enforced process identity verification (`GetNamedPipeClientProcessId` vs SCM PID), hardened vault permissions, added per-service log folder isolation, improved NTFS hard-link safeguards, and strengthened key-vault access rules.
* **CLI & PowerShell:** Added the `show` command (#7018) and fixed wildcard path resolution issues in `Servy.psm1`.
* **Core Engine & Process Management:** Resolved concurrency race conditions in log stream rotation and handle drain timeouts, corrected environment variable line parsing, and cleaned up unused constants.
* **Desktop App & Servy Manager:** Preserved node expansion states in the Dependencies tab, fixed log-tailing scroll jumps, resolved secondary-tab automation name collisions, and localized event log level displays.
* **Notifications & Task Scheduler:** Prevented stale-read race conditions during watermark updates, improved WinRT type load error classification, and fixed bracket truncation in service message parsing.
* **CI/CD & Release Tooling:** Streamlined test coverage gates, fixed SonarCloud package caching paths, filtered stress tests out of release builds, and hardened Markdown tag escaping in changelog scripts.

### Breaking Changes

1. **Reserved Service Name (`Servy`):** The service name `"Servy"` is now reserved for the Servy Host service (`Servy.Host.exe`) that manages secure IPC communication. If you previously installed a Windows service named `"Servy"`, you must rename it prior to installing v10.2.
2. **Fixed Vault File Locations:** Custom directory paths for `Servy.db` and keying material are no longer supported. The configuration database and security keys must reside in `%ProgramData%\Servy\db` and `%ProgramData%\Servy\security`, where they are automatically hardened and managed by the host process.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat(cli,psm1): Add `show` command to display service configuration in a human-readable format (#7018)
* feat(security): Add per-service security isolation through secure IPC, DACLs and ACLs
* feat(security): harden the vault in C# instead of Set-ServyExePermissions.ps1 and re-apply the hardening whenever a binary is extracted
* fix(security): Set-ServyExePermissions.ps1 - the handle64/handle64a probe is if/elseif, so a machine with both binaries present (after an architecture migration) leaves one unhardened and unreported (#6855)
* fix(security): Set-ServyExePermissions.ps1 - Get-Acl/Set-Acl follow NTFS hard links with no reparse/link-count check, letting the runner account redirect the admin's own hardening run onto an arbitrary file (#6866)
* fix(security): Set-ServyExePermissions.ps1 - the admin-membership warning condition is written twice, and the final-summary copy has already drifted (lost a space around -eq) (#6870)
* fix(security): Set-ServyExePermissions.ps1 - Test-ServyAdminGroupMember's S4U fast path takes a UPN, so none of the five documented -TargetAccount formats can ever reach it and the ADSI fallback always runs (#7008)
* fix(security): Set-ServyExePermissions.ps1 - the #6866 hard-link check fails open: a non-zero fsutil exit or empty output is treated as 'one link' and the file is hardened anyway (#7009)
* fix(security): Set-ServyExePermissions.ps1 - grant Modify on %ProgramData%\Servy itself and drop Delete on db\Servy.db, instead of telling users to grant Modify by hand (#7136)
* fix(security): Set-ServyExePermissions.ps1 - the vault Modify grant gives the runner Delete on db\ and on the vault folder itself, so it can rename db\ away and plant its own Servy.db, bypassing the #7136 no-Delete ACE on the file (#7140)
* fix(security): Set-ServyExePermissions.ps1 - the #7140 Deny Delete ACE on every vault folder is absent from the header, and the root audit line prints only [Modify - Allow] (#7143)
* fix(dump,restore): Servy-Restore.ps1 / Servy-Dump.ps1 - -WhatIf is honoured only by the SCM branch, so a what-if restore still overwrites the database and both scripts leave their plain-text staging directory behind (#7014)
* fix(core): grant service control and status rights on SCM handle during install and update
* fix(core): AppConfig.cs - four public constants have zero consumers; ConsoleSpinnerDelayMs' own call site still hardcodes the literal (residual of #1186) (#5499)
* fix(core): ProcessKiller.cs - two provably-unreachable defensive terms: parentStartTime's MinValue initializer (residue of #2214/#1231) and a ?? on ProcessInfoNode.Name (#5515)
* fix(core): ServiceDtoImportValidator.cs - TryValidate's 'errorMessage set on failure' invariant is prose-only; the #4397 fix's NotNullWhen never reached the repo's other Try-pattern (#5986)
* fix(core): ServiceValidationRules.cs - Validate normalizes three fields and discards the result, so the CLI and Manager import paths persist the un-normalized string that was never validated (#5987)
* fix(core): ServiceManager.cs - four 'repository is not initialized' guards re-check a readonly field the constructor already pinned non-null (#6375)
* fix(core): Domain/Service.cs - GetServiceStartupType has no caller in src, returns ServiceStartType? and documents a null for a missing service that IServiceManager's non-nullable Unknown contract never produces (#6674)
* fix(core): ServiceHelper.cs - StopServicesAsync has no fast-fail for a service that re-enters Running during the stop wait, unlike StartServicesAsync's Stopped fast-fail (#6806)
* fix(core): ProcessKiller.cs - the #6782 provenance check silently reverts to name-only trust when ExecutablePath is null, exactly the failure mode SystemProcessWrapper already documents (#6816)
* fix(core): HandleHelper.cs - the timeout path's unsynchronized errorBuilder read races the still-running async handler when Kill() fails to terminate within the drain window (#6842)
* fix(core): HandleHelper.cs - the lock-protected timeout-path errorBuilder read is atomic but can still be incomplete when Kill() does not confirm termination within the drain window (#6844)
* fix(core): RotatingStreamWriter.cs - the rotation wait-timeout recovery lets a writer reattach to a file PerformPhysicalRotation may still be moving, silently misdirecting writes into the archive (#6873)
* fix(core): Logger.cs - WriteLeveled discards a provided exception when the message argument is null or empty (#6887)
* fix(core): ServiceControllerProvider.cs - GetService throws ArgumentNullException for a blank-but-non-null serviceName, unlike every sibling IsNullOrWhiteSpace guard (#6890)
* fix(core): AppFoldersHelper.cs - rootVaultPath is the only EnsureFolders path parameter without an absolute-path guard, unlike its three siblings (#6897)
* fix(core): AppConfig.cs - the portable deployment's Windows Service ImagePath resolves from an unhardened, arbitrary extraction folder (#6923)
* fix(core): Helper.cs - WriteFileAtomicCore has no fallback for a hardened-ACL UnauthorizedAccessException, unlike its sync sibling WriteFileAtomic (#6928)
* fix(core): Helper.cs - the transient-retry catch's UnauthorizedAccessException arm is unreachable behind the preceding catch clause, in both WriteFileAtomic and WriteFileAtomicCore (#6932)
* fix(core): ServiceHelper.cs - StopServicesAsync's wait loop refreshes AFTER the delay, reintroducing the exact stale-read race #181 already fixed on the Start side (#6943)
* fix(core): ServiceManager.cs - two of GetAllServices' three 'details unavailable' sentinels are hardcoded English while the #5981 one reads a Strings resource (#6957)
* fix(core): ServiceManager.cs - ToScmStartType returns the managed enum's numeric value where UninstallServiceAsync names SERVICE_DEMAND_START for the same native parameter (#6959)
* fix(core): EnvironmentVariableParser.cs - the #6111 fix appends ' (record N).' to two resource messages that already end in a period, so both exceptions now read '... empty. (record 1).' (#6993)
* fix(core): EnvironmentVariablesValidator.cs / Strings.resx (Core) - the #6993 fix moved '(record {0})' into two resource values the validator still assigns unformatted, so Validate now reports '... (record {0}).' verbatim (#6997)
* fix(core): EnvironmentVariableParser.cs - the '(record N)' position is the raw split index, so CRLF-separated input reports the second line as record 3 and every later line as 2n-1 (#6999)
* fix(core): AppFoldersHelper.cs - the relative Data Source guard is the one check in its block that throws ArgumentException, and its ParamName names the local dbFolder (#7017)
* fix(core): ProtectedKeyProvider.cs - the #5953 fix deleted mutexSecurity.AddAccessRule, so the key-vault mutex is created with an empty MutexSecurity and the AuthenticatedUsers rule is built and never applied (#7061)
* fix(core): Helper.cs - IsVolumeMountPoint trusts DirectoryInfo.LinkTarget, which returns the junction's creator-chosen print name, so since #7100 any junction printed as 'Volume{...}\' bypasses HasAncestorReparsePoint and the service's log-path guard (#7141)
* fix(core): Helper.cs - WriteFileAtomic's hardened-target fallback deletes the destination before the move, so a move that keeps failing or a cancellation during the back-off loses both the old file and the new one (#7154)
* fix(core): Helper.cs - after #7154 the hardened-target fallback moves the target aside, but its AggregateException and retry log still say "explicit delete fallback" (net48 already says "fallback move") (#7166)
* fix(infra): DapperExecutor.cs - the retry-exhaustion exception names AppConfig.Db*MaxRetries, which does not exist, and the sync log still says 'Spinning' over a Thread.Sleep (residual of #1381) (#5989)
* fix(infra): ServiceRepository.cs - the decryption-marker strip regex hand-copies two interpolated literals from the same file, so any reword silently persists the UI marker into Description (#5992)
* fix(infra): SqlConstants.cs - UpsertSet hardcodes 'Services.' nine lines below the ServicesTableName constant that owns the name (residual of #3278) (#6394)
* fix(service): ServiceHelper.cs - EnvironmentVariablesToString prints "None" for a null list that StartOptions never produces and a blank for the empty list every service without custom variables has (#6515)
* fix(service): ServiceHelper.cs - LogStartupArguments null-guards an options argument that ValidateAndLog, its only caller, dereferences on the next statement; OnStart already throws on null before either (#6516)
* fix(service): StartOptionsParser.cs - SafeParseEnvVars's ArgumentException catch arm is unreachable; EnvironmentVariableParser.Parse only ever throws FormatException (#6902)
* fix(restarter): ServiceController.cs / IServiceController.cs (Restarter) - re-declare an abstraction Servy.Core already provides as IServiceControllerWrapper, and the copy shadows the BCL type name it wraps (#5620)
* fix(restarter): ServiceRestarter.cs - the Stop/Start pre-wait timeout exceptions say 'while waiting' although WaitForStatus was never called this pass, contradicting the log line one line above (#6901)
* fix(ui): AppBootstrapper.cs - EnsureEventSourceExists and CoreSettingsLoader.Validate still run before the stopwatch starts, so the splash floor is still measured from the wrong origin (residual of #6205) (#6882)
* fix(ui): AppBootstrapper.cs - the #6559 fix restored the message-keyed debounce #6206 removed, so the 'key on the fault SITE' comment now sits above a key that includes the message (#7032)
* fix(desktop): MainViewModel.cs (Servy) - BindServiceDtoToModel is the one DTO consumer that never calls HydrateDefaults, so it keeps a third copy of the default table (30 sites, 11 as four-clause ternaries) that every helper extension leaves behind (#6592)
* fix(desktop): Strings.resx / MainWindow.xaml (Servy) - 17 automation names are verbatim copies of the label they sit next to and one hook hint is stored 5 times; #5260 fixed the drift but not the copies that caused it (#5664)
* fix(desktop): ServiceCommands.cs (Servy) - OpenManagerAsync and OpenSecurityHardeningGuideAsync check the token before the try, so their OperationCanceledException re-throw arms guard nothing in production; the four Export/Import siblings check inside it (#6647)
* fix(desktop,manager): ServiceCommands.cs (Servy + Manager) - the injected XML/JSON serializers are stored but never read since #5964, so the Manager suite's five 'single-parse invariant' Deserialize asserts cannot fail (#7126)
* fix(manager): App.xaml (Manager) - the four-brush selection remap is copy-pasted between the DataGrid and TreeViewItem styles, keeping #0078D7 and White as four literals each after #4833 centralized them into this file (#5582)
* fix(manager): ConsoleViewModel.cs - the #4348 type guard is unreachable; MemberwiseClone cannot return a type other than the one it was called on (#5595)
* fix(manager): PidBadgeControl.xaml / PerformanceView.xaml / App.xaml - the #1B7F9F accent is a literal at five sites in three files, and #757575 at two, after #4833 and #5222 centralized the selection and row-hover colours (#5611)
* fix(manager): ConsoleViewModel.cs - both StartLiveTail guards re-test a condition their result object already encodes, and the stderr comment credits the dead term with preventing duplicate entries (#6005)
* fix(manager): LogsView.xaml / LogsViewModel.cs (Manager) - EventLogLevel is the only user-facing enum in either app with no localized display, so the log-level filter renders raw English enum names (#6072)
* fix(manager): Strings.resx (Manager) - Automation_LogsTab_HelpText scopes the Logs tab to 'the service' although the Logs view filters all services (#6461)
* fix(manager): Strings.resx (Manager) - three sibling string pairs drift by one word each (Console tab/root, the two already-exists confirmations, the two desktop-app errors) (#6462)
* fix(manager): MainViewModel.cs (Manager) - both callers re-catch what RefreshAllServicesAsync already swallows: the step-6 catch blocks are unreachable and 'RefreshAllServicesAsync failed.' can never be logged (#6479)
* fix(manager): DependenciesView.xaml - the cyclic (#F39C12) and unavailable (#E67E22) colours are each written as a literal in three separate styles that must agree (sibling of #5611) (#6488)
* fix(manager): DependenciesView.xaml / ConsoleView.xaml / PerformanceView.xaml - seven single-child StackPanel wrappers left behind by the #4832 PID-badge consolidation (#6499)
* fix(manager): BoolToVisibilityConverter.cs - re-implements the framework's BooleanToVisibilityConverter; the three consumers bind a plain bool, so the only difference (Binding.DoNothing fallback) is unreachable (#6563)
* fix(manager): HistoryResult.cs - constructor's must-be-UTC guard rejects Local but silently accepts Unspecified, which both existing tests happen to pass (#6823)
* fix(manager): ConsoleView.xaml.cs - deselecting a log line resumes tailing and jumps to bottom even when scrolled away, bypassing the documented at-bottom check (#6881)
* fix(manager): DependenciesView.xaml - the toolbar row's Grid declares six ColumnDefinitions but only five children ever use Grid.Column, so the trailing Auto column is dead markup (#6900)
* fix(manager): Strings.resx / MainWindow.xaml / ServiceListControl.xaml - the sidebar search box and grid reuse MainWindow's own automation Names, so two elements answer to 'Search Services' once any secondary tab is opened (#6921)
* fix(manager): DependenciesViewModel.cs - the #6006 expansion capture also runs on selection change, so branches the user opened on one service re-open by name on the next service's tree (#7006)
* fix(cli): InstallServiceOptions.cs - the --user help text still hardcodes the SERVY_PASSWORD literal while --password 20 lines below composes it from AppConfig.PasswordEnvVarName (residual of #1432) (#5888)
* fix(cli): ImportServiceCommand.cs - the Msg_ImportInstallGeneralFailure fallback at line 282 is unreachable, OperationResult.Failure rejects a blank message so a failed result always carries ErrorMessage (#6640)
* fix(cli): InstallServiceOptions.cs - six of seven EnableHealthMonitoring-gated options still omit the Only used when health monitoring is enabled caveat from their --help text (#6744)
* fix(cli): InstallServiceOptions.cs - RecoveryAction is the seventh EnableHealthMonitoring-gated option, and the #6744 fix that added the caveat to its six siblings left it out (#6829)
* fix(cli): ImportServiceCommand.cs - the injected XML/JSON serializers are stored but never read, the CLI twin that the #7126 fix left behind (#7127)
* fix(psm1): Servy.psm1 - the 28,000-character sensitive-value length cap is a magic number repeated at 8 sites (#6712)
* fix(psm1): Servy.psm1 - the 19 remaining Test-Path calls bind the caller's path to -Path, so a bracketed executable, directory or log path fails validation as not found (residual of #6686) (#7015)
* fix(psm1): Servy.psm1 - Set-ServyHardenedFileAcl's PS 2.0 directory branch builds and serializes an empty DirectorySecurity, then overwrites it with GetAccessControl (#7145)
* fix(notifications): Servy-Watermark.psm1 - a service name containing ']' is truncated by the lazy bracket match in ConvertFrom-ServyEventMessage (#6305)
* fix(notifications): ServyFailureEmail.vbs / ServyFailureNotification.vbs - the twins differ only in a hardcoded sibling filename, so #4782's convergence is maintained by hand and no test covers either file (#6683)
* fix(notifications): Servy-Watermark.psm1 - Update-Watermark's compare-then-commit still races across concurrent instances after the #1676/#4207 fixes; the unique temp file stops staging collisions but not a stale-read commit clobbering a newer one (#6750)
* fix(notifications): Write-ServyLog.ps1 - rotated-filename stamp format and 1MB default rotation size still diverge from RotatingStreamWriter.cs / AppConfig.cs (residual of #5880) (#6858)
* fix(notifications): Get-ServyLastErrors.ps1 - the LastProcessed validation catch can never fire, so a malformed watermark silently becomes a bounded first-run fetch instead of an error (#6922)
* fix(notifications): ServyFailureNotification.ps1 - a failed WinRT type load is classified TransientFailure, so a host without the toast stack never advances the watermark and logs one fallback line per Servy error forever (mirror of #5878) (#7012)
* fix(notifications): Write-ServyLog.ps1 - Test-Path, Get-Item and Get-ChildItem take the caller's log path through -Path, so a bracketed log directory silently skips rotation and pruning (the #4997/#7011 class) (#7013)
* fix(notifications): Servy-Watermark.psm1 - #7053 made Read-Watermark's guard literal but not its Get-Content, so a bracketed script directory is never read back and every run drops all but the newest event; ServyFailureEmail.ps1's config and credential reads are still on -Path (#7054)
* ci(test.yml): 'dotnet new tool-manifest' is the one unguarded call of the coverage-merge step's three; its failure is reported as 'dotnet tool install failed' (residual of #3153) (#5833)
* ci(test.yml): the coverage-upload gate expression is repeated verbatim in five step conditions, so a rule change is a five-line edit and a drifted copy skips or runs one upload silently (#6982)
* ci(test-project.yml): project_name accepts 'filename or path', but the Get-ChildItem -Filter lookup cannot match a path and silently takes the first of several partial-name matches (#6961)
* ci(test-project.yml): the project lookup stores its result in $matches, the automatic variable the next -match operator silently replaces (#6981)
* ci(publish.yml): the x64 'Run all tests' step is the only CI dotnet test call without --filter Category!=Stress, so the stress suites #6123 gated out of test.yml still run on every publish (#6962)
* ci(choco.yml): 'choco push' is the release chain's last unretried network call; both downloads and the git push honour MAX_RETRIES, the publish itself is single-shot (#5834)
* ci(choco.yml): the installer URL/filename template staged into GITHUB_ENV is rebuilt by hand in the SHA256 and chocolateyinstall steps (#6273)
* ci(security.yml): CodeQL init lists both security-extended and its superset security-and-quality; the first suite is fully contained in the second (#6278)
* ci(security.yml): gitleaks-action gets GITHUB_TOKEN specifically to comment on PRs with findings, but the job has no pull-requests: write to make that call succeed (#6835)
* ci(security.yml): MAX_RETRIES is declared in both jobs but only reaches setup-dotnet, not the dotnet restore/list/build calls (#6947)
* ci(loc.yml): the badge deploy force-pushes the loc branch with no concurrency group, so two pushes to main can leave the older commit's counts published (residual of #4177) (#5831)
* ci(loc.yml): the badge-deploy push still inlines secrets.GITHUB_TOKEN and github.repository in the run script, missed by the #4963 'last two' inventory (#6274)
* ci(sonar.yml): the 'Cache SonarCloud packages' step caches ~\sonar\cache, a path the scanner never writes, so no cache is ever saved and the JRE is re-downloaded on every run (#6960)
* ci(wiki.yml): the dotnet test/vstest filter for ProtectedVariablesDocumentationTests exits 0 when zero tests match, so a renamed or deleted test class reports the parity check green (#6865)
* ci(changelog.yml): six of the seven explicit code points in dashPattern are already inside the \p{Pd} class the same regex ends with (#6271)
* ci(changelog.yml): the generator still has no tag-escaping, so #6815's fix (a fourth CHANGELOG.md hand-patch, not the generator) does not stop the class recurring (#6834)
* ci(changelog.yml): Protect-MarkdownTags misparses 3+-backtick fences, leaving text after a fence unescaped (the #6834 fix's own gap) (#6837)
* ci(changelog.yml): Protect-MarkdownTags's early-return guard is 'return$Text' (missing space), so an empty/null $Text crashes the step instead of returning (#6838)
* ci(changelog.yml): Protect-MarkdownTags only escapes attribute-free tags, so an attributed raw XML tag still gets silently stripped by GitHub (#6839)
* ci(changelog.yml): MAX_RETRIES is declared and used for the push but the release-fetch gh api call has no retry at all (#6946)
* ci(changelog.yml): unguarded IndexOf(sectionEndTag, secStartIdx) throws ArgumentOutOfRangeException when the Servy.sln ProjectSection(SolutionItems) block is missing (#6949)
* chore: various robustness, security, inconsistency and code quality fixes
* chore(deps): update dependencies

</details>

### Downloads
* [servy-10.2-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-arm64-installer.exe) - 115.27 MB
* [servy-10.2-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-arm64-portable.7z) - 116.55 MB
* [servy-10.2-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-net48-sbom.xml) - 0.03 MB
* [servy-10.2-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-net48-x64-installer.exe) - 4.44 MB
* [servy-10.2-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-net48-x64-portable.7z) - 2.17 MB
* [servy-10.2-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-sbom.xml) - 0.04 MB
* [servy-10.2-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-x64-installer.exe) - 121.78 MB
* [servy-10.2-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.2/servy-10.2-x64-portable.7z) - 119.98 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.2.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.2.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.1...v10.2

## [Servy 10.1](https://github.com/aelassas/servy/releases/tag/v10.1)

**Date:** 2026-09-16 | **Tag:** [`v10.1`](https://github.com/aelassas/servy/tree/v10.1)

This release includes bug fixes, security patches, code quality improvements, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat(manager): LogsView.xaml / LogEntryModel.cs - EventId is read off every Event Log entry, stored in an observable property and unit-tested, but no column, filter or detail pane ever reads it (#6022)
* feat(scripts): add ShouldProcess confirmation prompt for SCM service installation in Servy-Restore.ps1
* fix(core): ProcessKiller.cs / ISystemProcess.cs - the CriticalSystemProcesses safelist trusts a process's self-reported name with no path or SID check, so a renamed executable becomes immune to Servy's kill sweep (#6782)
* fix(core): handle64.exe invocation flagged as malicious by Cortex XDR (shellcode/injection detection) (#6808)
* fix(infra): SQLiteDbInitializer.cs - the whitespace zombie detector and the Version 9 UserAccount migration use SQLite TRIM(), which strips ASCII space only, so tab-padded legacy values are neither detected nor normalized (#6759)
* fix(service): ProcessWrapper.cs - Kill(bool) neither verifies the process died nor reports failure, unlike its own sibling twelve lines above, so ProcessLauncher's orphan-cleanup catch can never fire (#6043)
* fix(service): EnvironmentVariableHelper.cs - the indirect-circular-reference warning is unreachable because protectInjectedValues masks every substituted token before the pass that would need to see it again (#6739)
* fix(service): EnvironmentVariableHelper.cs - ProtectedVariables blocks CA-bundle overrides but not the proxy variables that give the same interception capability (#6797)
* fix(service): EnvironmentVariableHelper.cs - ExpandWithDictionary's own IsNullOrEmpty(value) early return can never fire; every call site already guarantees a non-empty value (#6811)
* fix(manager): StatusConverter.cs / StartupTypeConverter.cs - GetFallbackValue is the only unshared code left after #2986 and the two overrides disagree on null, so adjacent DataGrid columns render the same unloaded state as blank and as 'Fetching...' (#5771)
* fix(manager): EnumLocalizedConverter.cs - GetFallbackValue declares a non-nullable object parameter, but null is precisely the input it exists to handle and both overrides null-check it (#5993)
* fix(manager): PidBadgeControl.xaml - binds Pid and CopyPidCommand off an undeclared inherited DataContext, while its folder-sibling ServiceListControl exposes six dependency properties (residual of #4832) (#6018)
* fix(manager): LogsView.xaml - unlike every Services grid column, none of the four Logs columns give their cells an AutomationProperties.HelpText, only a header Name (#6793)
* ci: build.yml / security.yml / test.yml / loc.yml / wiki.yml - 13 run steps still omit the explicit 'shell:' line that #4665 established for publish.yml; the other 14 CI files are 100% explicit (#5836)
* ci(test.yml): Restore dependencies and both Build solution steps run dotnet as bare native calls with no exit-code check, so a broken restore or build can report green (#6773)
* ci(test-project.yml): Write-Error alone does not stop the script or fail the step, so a Debug test failure can be silently overwritten by a passing Release run (#6761)
* ci(security.yml): Restore dependencies and Build for Analysis steps run dotnet as bare native calls with no exit-code check, letting CodeQL silently scan a build that never compiled (#6772)
* ci(bump-version.yml): bump-version.ps1 - the new copyright patterns' [©\xc2\xa9\w\W] class is just [\w\W]: the three escapes are inert, and \xc2\xa9 is a UTF-8 byte pair, not a character (#6476)
* ci(wiki.yml): Build test project step (net48) never checks msbuild's exit code, so a compile failure surfaces as a vstest file-not-found error instead of the real build failure (#6764)
* ci(wiki.yml): Run parity check (dotnet test) step (main) never checks dotnet test's exit code, so a broken protected-variables parity check reports green (#6774)
* ci(wiki.yml): Restore NuGet packages step (net48) runs nuget restore as a bare native call with no exit-code check (#6775)
* chore(deps): update dependencies
</details>

### Downloads
* [servy-10.1-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-arm64-installer.exe) - 71.46 MB
* [servy-10.1-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-arm64-portable.7z) - 72.36 MB
* [servy-10.1-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-net48-sbom.xml) - 0.03 MB
* [servy-10.1-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-net48-x64-installer.exe) - 4.36 MB
* [servy-10.1-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-net48-x64-portable.7z) - 2.11 MB
* [servy-10.1-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-sbom.xml) - 0.04 MB
* [servy-10.1-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-x64-installer.exe) - 77.61 MB
* [servy-10.1-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.1/servy-10.1-x64-portable.7z) - 75.05 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.1.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.1.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v10.0...v10.1

## [Servy 10.0](https://github.com/aelassas/servy/releases/tag/v10.0)

**Date:** 2026-09-08 | **Tag:** [`v10.0`](https://github.com/aelassas/servy/tree/v10.0)

This major release includes new backup and restore features, a hardened PowerShell module, bug fixes, security patches, code quality improvements, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat: add [Servy-Dump.ps1 and Servy-Restore.ps1](https://github.com/aelassas/servy/wiki/Backup-Restore-&-VM-Cloning) PowerShell backup and recovery scripts
* fix(security): break inheritance and enforce read-only ACLs on configuration files
* fix(security): Set-ServyExePermissions.ps1 - Grant Delete permission strictly to restarter executable
* fix(security): Set-ServyExePermissions.ps1 - binaries absent at run time are skipped in grey text, reported as "complete", and inherit Modify when Servy creates them later (#6201)
* fix(security): Set-ServyExePermissions.ps1 - a present-but-FAILED binary lands in the same skipped bucket as a missing one, and a wholly missing directory exits 0 (residual of #6201) (#6397)
* fix(security): Set-ServyExePermissions.ps1 - explicit ACEs of third-party principals survive hardening and ResourceHelper re-applies them on every re-extract (sibling of fixed #1291) (#6398)
* fix(security): Set-ServyExePermissions.ps1 - explicit Deny ACEs for the target survive the purge the comment claims, and the audit prints them under [Target Granted] (#6412)
* fix(security): Set-ServyExePermissions.ps1 - the step-5 audit translates ACEs to NTAccount in bulk, so one orphaned SID reports a successfully hardened binary as FAILED (#6411)
* fix(security): Set-ServyExePermissions.ps1 - -TargetAccount SYSTEM or Administrators makes step 4 replace the FullControl step 3 just granted (#6438)
* fix(security): Set-ServyExePermissions.ps1 - the unconditional owner rewrite is absent from both the header and the step-5 audit (#6439)
* fix(security): Set-ServyExePermissions.ps1 - the [Target Granted] if-guard wraps an already empty-safe foreach, unlike its two header-gating siblings (sibling of #6421) (#6440)
* fix(security): Set-ServyExePermissions.ps1 - the [Owner] replaced audit line prints before Set-Acl commits, so a failed hardening still logs an owner replacement that never happened (#6465)
* fix(security): Set-ServyExePermissions.ps1 - the SID-to-name translate-with-fallback expression is maintained twice, once per audit fix (#6467)
* fix(security): Set-ServyExePermissions.ps1 - -TargetAccount Everyone, Users or Authenticated Users makes step 4 re-grant the broad group step 2 just purged (sibling of #6438) (#6468)
* fix(security): Set-ServyExePermissions.ps1 - the ARM64 probe reads process-architecture env vars, so an emulated x64 shell on ARM64 hardens the wrong handle binary and exits 2 forever (#6472)
* fix(security): Set-ServyExePermissions.ps1 - an unresolvable -TargetAccount leaves through throw and exits 1, the code the header reserves for 'Privilege Error' (sibling of #6466) (#6536)
* fix(security): Set-ServyExePermissions.ps1 - a target account that is a MEMBER of Administrators keeps FullControl through the group, and the audit reports the ReadAndExecute ACE as if it were the effective access (#6680)
* fix(security): Set-ServyExePermissions.ps1 - Test-ServyAdminGroupMember's ADSI fallback returns $false for a nested-group admin, so the #6680 warning never fires (#6697)
* fix(core): clarify CPU affinity error messages
* fix(core): AppConfig.cs - ServyServiceCLIFileName and AppFolderName are still static readonly after #3181 converted every other plain literal to const (#5501)
* fix(core): AffinityHelper.cs - ValidateAffinity returns the raw exception message, so every CPU affinity validation error shows "(Parameter 'affinityInput')" to the user (#5502)
* fix(core): Helper.cs - IsValidPath and ParseVersion null-check their argument but declare it non-nullable, unlike the seven siblings in the same file that do the same guard (#5510)
* fix(core): ProcessHelper.cs - Math.Max(totalCpu, 0.0) in GetProcessTreeMetrics is provably a no-op; every GetProcessMetrics path returns a non-negative CpuUsage (#5513)
* fix(core): ProcessKiller.cs - KillProcessTreeAndParents(int) catches only ArgumentException from GetProcessById where its string sibling also catches InvalidOperationException, turning an exited target into a logged failure (#5514)
* fix(core): ResourceHelper.cs - a failed host-exe timestamp probe always trips the #4803 downgrade warning, so the log reports a version downgrade that did not happen (#5516)
* fix(core): ResourceHelper.cs / Service.cs (Core) / LogTailer.cs - the last seven unsuffixed async methods in src/; CopyEmbeddedResource is bare while its sync sibling is named ForceSync (#5517)
* fix(core): Helper.cs / ServiceDependenciesValidator.cs - a service name Servy will install can be un-referenceable as a dependency; the charset rules diverge (residual of #5038) (#5518)
* fix(core): EventLogLogger.cs - the constructor prefix bypasses SanitizePrefixSegment, so a top-level prefix can still forge bracket nesting (residual of #2166) (#5521)
* fix(core): EventLogReader.cs - SafeToOffset guards the near-MinValue overflow but not its near-MaxValue mirror, so west-of-UTC hosts can still abort the whole enumeration (residual of #2170) (#5522)
* fix(core): Logger.cs - FormatException's depth cap prunes the exception tree silently while its length cap marks the cut, so a truncated chain reads as complete (residual of #1260) (#5524)
* fix(core): RotatingStreamWriter.cs - Dispose and Flush skip the _rotationInProgress gate WriteInternal waits on, so Shutdown returns mid-rotation and Flush silently no-ops (residual of #1357) (#5526)
* fix(core): NativeMethods.cs - the #3224 fix removed CreateFile and the std-handle imports but left their five constants, LOGON32_LOGON_INTERACTIVE and the single-part 'partial' modifier behind (#5536)
* fix(core): NativeMethods.cs - PROCESSENTRY32 is still CharSet.Auto after #3223 pinned its two functions to the W exports, the two QueryServiceConfig2 overloads bind one export with two CharSets, and CloseHandle carries one it cannot use (#5537)
* fix(core): Strings.resx (Servy.Core) - the #5163 fix lowercased three sentence openers and added its terminal periods only to the four entries it quoted (#5538)
* fix(core): Strings.resx (Servy.Core) - the #5370 fix removed the only consumer of Msg_ImportReadFailure but left the string and its generated accessor shipped (#5539)
* fix(core): Strings.resx (Servy.Core) - the 18 Msg_Security* values announce one outcome with five different prefixes (#5540)
* fix(core): IEventLogService.cs / LogsViewModel.cs - the tailored 'run as Administrator' and 'Event Log service not running' messages never reach the user; the interface documents no exceptions and the handler shows Msg_UnexpectedError (#5548)
* fix(core): AppConfig.cs / Servy.Core.csproj - the missing-BuiltWithFramework error tells the developer to add an \<AssemblyMetadata\> item, but the project declares it as an \<AssemblyAttribute\> with _Parameter1/_Parameter2 (#5551)
* fix(core): ServiceManager.cs - OpenSCManager/CreateService results carry an unreachable null term at five sites while the five OpenService results, same non-nullable SafeHandle contract, carry none (#5553)
* fix(core): ServiceManager.cs - the uninstall ChangeServiceConfig passes eleven positional arguments, six of them null, where its install sibling and CreateService name every one (#5555)
* fix(core): ImportServiceCommand.cs / ServiceValidationRules.cs - the CLI import ignores [ServicePath].ErrorResourceKey that all 12 ServiceDto properties declare, so 11 of 12 path failures get a generic, half-localized message (#5569)
* fix(core): AppFoldersHelper.cs - a relative Data Source or AES path override is anchored to the current working directory, so the CLI and the service silently use different vaults (#5912)
* fix(core): Helper.cs - a failed WriteFileAtomic leaves the destination with its ReadOnly attribute stripped; PrepareDestinationForMove clears it and nothing restores it (#5916)
* fix(core): ProcessKiller.cs - a third dead term #5515 missed: exactStartTime == DateTime.MinValue cannot fire because line 533 reads StartTime directly, not through SafeStartTime (residue of #3205) (#5920)
* fix(core): SecurityHelper.cs - ApplySecurityRules takes IdentityReference but compares against SecurityIdentifier-typed rules, so an NTAccount argument silently disables the anti-squatting purge while the grant still lands (#5959)
* fix(core): IServiceControllerProvider.cs - GetServices hands the caller several hundred IDisposable wrappers holding live SCM handles, and neither the returns nor the remarks says the caller owns them (#5969)
* fix(core): ServiceManager.cs - QueryServiceConfigString's 'return null' is unreachable: a size probe that sets ERROR_INSUFFICIENT_BUFFER always reports a positive bytesNeeded, so the outer guard and the inner test cannot both hold (#5971)
* fix(core): AppFoldersHelper.cs - rootVaultPath is the one path parameter EnsureFolders does not guard, so a blank value reaches SecurityHelper and fails with ParamName 'path' (#6103)
* fix(core): NativeMethodsHelpers.cs - ForbiddenGroupIdentities pairs every name with an NT AUTHORITY\ form but carries no BUILTIN\ form, so BUILTIN\Administrators reaches LogonUser and is reported as a wrong password (#6122)
* fix(core): ProcessKiller.cs - WalkAndKillChildren logs a benign exited-child race as a kill failure, unlike the string overload's handle-open path (sibling of #5514) (#6344)
* fix(core): RotatingStreamWriter.cs - EnforceMaxRotations null-coalesces two NotNullIfNotNull Path APIs and comments a GetFileName null that cannot occur (#6349)
* fix(core): NativeMethods.cs - SERVICE_QUERY_STATUS and SERVICE_QUERY_CONFIG sit in the SCM Access Rights region their prefix and usage contradict (residual of #3227) (#6363)
* fix(core): Strings.resx (Servy.Core) - three pre-launch/pre-stop validation messages start lowercase against every capitalized sibling (#6365)
* fix(core): Strings.resx (Servy.Core) - Msg_ImportXmlFailed carries a trailing period its JSON twin and the ': {0}' template family do not (#6366)
* fix(core): ServiceManager.cs / ServiceCommands.cs - the #4235 orphan-row repair lives only in the CLI, so the Manager lists a DB-only service it can never uninstall (#6374)
* fix(core): ServiceManager.cs - uninstalling an already-stopped service logs a spurious Win32-error warning on every run (residual of #1607) (#6377)
* fix(core): ServicePathValidator.cs - the unchecked 'as string' turns a misapplied [ServicePath] on a non-string property into a silent no-op or a false 'missing' (#6387)
* fix(core): PathSecurityGuard.cs - IsDirectoryAclHardened tests rights against Write|Modify|FullControl, a mask equal to FullControl, so the default Users:ReadAndExecute ACE under Program Files is reported as Write/Modify on every startup (residual of #6602) (#6628)
* fix(core): PathSecurityGuard.cs - IsSafelyContainedWithinAppDirectory documents rejecting reparse points but walks ancestors only, the one of the three #6602/#6525 guards without the file-level symlink check (#6629)
* fix(core): ProcessLauncher.cs / Helper.cs - HasAncestorReparsePoint cannot tell a volume mount point from a junction, so since #6525 a service logging below a mounted volume has its output discarded after one Error line naming a junction nobody created (#6635)
* fix(infra): SQLiteDbInitializer.cs - the LatestSchemaVersion sync check can only fire when the database is NEWER than the build, yet its warning tells the reader to wire a missing migration block (#5570)
* fix(infra): SQLiteDbInitializer.cs - a database newer than LatestSchemaVersion is reconciled and ALTERed instead of refused, and the single warning names the wrong cause (#5991)
* fix(service): Service.cs / ProcessLaunchOptions.cs - the 5 AuditContext values restored by #5234 use 4 different conventions, so Pre-Launch and post-launch bracket differently in the same log (#5624)
* fix(service): ProcessLauncher.cs - Start never cancels the async read pumps or unsubscribes its handlers before the finally disposes the writers they hold, the #262 race in the 1 of 3 Begin sites that only got the #1485 drain (#5628)
* fix(service): Service.cs - OnStart re-derives the cancellation token from the field at two sites after capturing capturedToken for exactly that reason (residual of #2222) (#5632)
* fix(service): Service.cs - SafeKillProcess abandons the timed-out stop task with no orphan-observing continuation, unlike FlushAndShutdownLogger in the same file (#5635)
* fix(service): ServiceHelper.cs - the startup dump records 40 of the 41 StartOptions properties; the one it omits is EnableDebugLogs, the flag that decides whether its own second half is written (#6038)
* fix(service): ServiceHelper.cs - the Pre-Stop and Post-Stop banners in the startup dump are 29 and 30 characters where the other twelve are all 31, so the last two sections step out of the ruler (#6039)
* fix(service): Service.cs - the #5250 fix added the ct local to InitiateRecoveryAsync but passed it to one of the three calls it named; both SaveRestartAttemptsAsync sites are still tokenless (#6046)
* fix(service): Service.cs - EmitHeartbeatPing's second enableFlags test is provably always true: the line-1402 guard already pinned it, and line 1418 writes the same predicate without it (#6049)
* fix(service): ProcessHelper.cs (Service) - ExpandAndAudit runs the unexpanded-placeholder audit over the whole inherited environment, so a machine-wide Path with a literal %VAR% is reported as the service's own misconfigured variable on every launch (#6506)
* fix(service): ServiceHelper.cs / ServySecurity.ps1 - a sensitive keyword followed by a letter is never masked, so AZURE_CREDENTIALS, SECRETS, TOKENS and PASSWORDS leak in full (suffix mirror of #5877) (#6511)
* fix(service): ProcessExtensions.cs / ProcessWrapper.cs - GetChildren returns the same empty list for "did not look" and "no children", so a failed lineage capture logs "No active descendants found for PID 0" (sibling of #4639) (#6512)
* fix(service): ServiceHelper.cs / ServySecurity.ps1 - the #6511 plural S? is accepted only after the last underscore segment, so SECRETS_FILE, TOKENS_PATH and DB_PASSWORDS_ENC leak in full while SECRET_FILE is masked (residual of #6511) (#6627)
* fix(service): Service.cs - SharedPingClient has an infinite PooledConnectionLifetime, so a heartbeat host that changes address is never re-resolved while pings keep the connection warm (#6545)
* fix(service): Service.cs - the three _fileSemaphore.Release() calls are still unguarded against teardown disposal, the pattern #4424 fixed for _healthCheckSemaphore (#6546)
* fix(service): Service.cs - StartPreStopProcess null-tests a non-nullable parameter its only caller guarded fourteen lines earlier (class of #5791 / #6516) (#6547)
* fix(service): Service.cs - EnsureRestartAttemptsFileAsync returns 0 for 'could not read', so an unreadable attempts file (a 229+ character service name, or a denied ACL) silently makes MaxRestartAttempts unlimited (#6550)
* fix(service): ProcessLauncher.cs - the #6525 handle-path verification is skipped silently when the fixed 1024-char resolver fails, the fail-open shape #3523 fixed in PathSecurityGuard, beside a second copy of its prefix stripping (#6630)
* fix(service): Service.cs - the restart counter is written with InvariantCulture and read with culture-sensitive int.TryParse, and line 1420 is the only EndsWith in src/ without a StringComparison; InvariantGlobalization in the csproj is what keeps them correct (#6551)
* fix(service): Service.cs - OnProcessExited declares a non-nullable sender against EventHandler's object?, so all three subscription sites carry a null-forgiving ! on the method group; CheckHealth in the same file already uses object? (#6556)
* fix(restarter): ServiceRestarter.cs - the class doing the entire restart has no logger, so 8 swallowed SCM exceptions and every retry are invisible between Program.cs's two log lines (#5619)
* fix(restarter): ServiceRestarter.cs - a permanent SCM refusal (disabled service, logon failure, access denied) is retried as a pending transition for the full timeout and surfaces as a TimeoutException with no inner cause (sibling of #5116) (#6505)
* fix(ui): BulkObservableCollection.cs - AddRange and TrimToSize bypass CheckReentrancy(), so a mutation during a Reset notification corrupts silently instead of throwing (#5639)
* fix(ui): AppBootstrapper.cs - the last three production CancellationToken.None sites opt a 25.8 MB extraction and a service-stop loop out of shutdown cancellation (family of #4434/#5250) (#5640)
* fix(ui): AppBootstrapper.cs - EnsureEventSourceExists runs on the UI thread and outside the splash stopwatch, so the splash freezes and the minimum-display floor is measured from the wrong origin (residual of #6053) (#6205)
* fix(ui): AppBootstrapper.cs - the error-dialog debounce keys on the exception message, so a varying PID or path in the text reopens the modal spam #1762 closed (#6206)
* fix(ui): AppBootstrapper.cs - the admin and SQLite failure dialogs are the one option set left outside the #5248 validation, so a missing text shows a blank refusal modal (#6243)
* fix(ui): HelpService.cs - a 200 response with no tag_name is reported as 'No updates currently available' with nothing logged, the misleading outcome #2128 removed for an unparseable tag (#6566)
* fix(ui): RelayCommand.cs - a non-null parameter of the wrong type is coerced to default(T) exactly like null, the comment describes only the null case, and all 19 instantiations are RelayCommand\<object\> so the value-type guard has no caller (#6641)
* fix(ui): HelpService.cs - OpenExternalUrl disposes the launched Process through an empty using block, eight lines and two nesting levels for what process.Dispose() says directly (#6644)
* fix(ui): HelpService.cs - the update-check error message's tagName ?? `"<missing>"` fallback only fires for a null tag, not the empty-string case IsNullOrEmpty(tagName) also guards (#6741)
* fix(desktop): App.xaml.cs (Servy) - MessageBoxService still gets a new WpfUiDispatcher(), the line #2696 fixed in the Manager twin, and IUiDispatcher is never registered here at all (#5648)
* fix(desktop): MainViewModel.cs / ServiceConfigurationValidator.cs (Servy) - the four import/export handlers are the only ones not wrapped in Task.Run, and they are the ones whose validation makes a domain logon on the UI thread (#5657)
* fix(desktop): StringHelper.cs / MainViewModel.cs - FormatEnvironmentVariables propagates FormatException into BindServiceDtoToModel, which has no catch, so a legacy row leaves the form half-bound; the ?? that hides it is dead since #1842 (#5923)
* fix(desktop): MainViewModel.cs / MainWindow.xaml (Servy) - IsBusy disables the commands and nothing else, so the form stays editable while Install runs from a snapshot taken on a thread-pool thread, and nothing on screen shows it is busy (#6591)
* fix(desktop): MainWindow.xaml.cs (Servy) - MainViewModel.Dispose() is not called from OnClosed or anywhere else, so the unsubscribe #3851 was closed for is unreachable again (the Manager twin disposes at OnClosed) (#6597)
* fix(desktop): appsettings.desktop.json / App.xaml.cs / ServiceCommands.cs (Servy) - the elevated desktop app launches whatever ManagerAppPublishPath names after a File.Exists check, so the install directory's ACL is the only control (#6602)
* fix(desktop): ServiceCommands.cs (Servy) - OpenSecurityHardeningGuideAsync keeps the empty-using disposal shape #6644 names in HelpService.cs, while OpenManagerAsync twelve lines above and both Manager launch sites use the inline form (#6648)
* fix(manager): ServiceCommands.cs (Manager) - ImportConfigAsync is the one cancellation catch of eight that logs nothing, so a cancelled import leaves no trace at all (#5586)
* fix(manager): MainViewModel.cs - HandleSearchExceptionAsync still shows a Warning dialog, the sibling #4355 fixed in LogsViewModel; and that sibling now double-logs (#5598)
* fix(manager): HistoryResult.cs / LogTailer.cs - the rotation timestamp must be UTC and is compared Kind-blind, but none of its four API surfaces says so (#5602)
* fix(manager): PerformanceViewModel.cs - AddPoint's two Math clamp terms on line 356 are provably dead, and the headroom remark describes the clamp that cannot fire (residual of #4373) (#5603)
* fix(manager): LogLine.cs - the ctor's 'normalized to UTC' promise shifts a Kind.Unspecified timestamp by the local offset, the one Kind a log-line parser produces (#5998)
* fix(manager): ConsoleViewModel.cs / DependenciesViewModel.cs / PerformanceViewModel.cs - only 1 of the 3 CreateServiceItem overrides keeps the Pid it is handed, so 2 tabs show N/A and disable Copy PID for a full refresh interval (#6002)
* fix(manager): LogsView.xaml - the Message column is the only header-bearing column in the Manager with no SortMemberPath, so its header is clickable and inert (#6023)
* fix(manager): ServiceSearchUserControl.cs / MainWindow.xaml.cs - the three 'search if empty' guards treat an empty result as 'never searched', so a search that matches nothing re-runs on every tab switch (#6029)
* fix(manager): DependenciesView.xaml / MainWindow.xaml - the dependency TreeView is the only items control with no local IsVirtualizing, so it inherits False from DependenciesTab and builds every node eagerly (#6034)
* fix(manager): App.xaml.cs (Manager) - the bootstrapper's parsed service-name argument is accepted by the factory and silently dropped, unlike the Servy twin that loads it (#6396)
* fix(manager): LogTailer.cs - the threshold-flush torn-line guard still trusts the buffered fs.Position, so a complete line mid-buffer is held back and merged with its successor (residual of #5200/#3475) (#6471)
* fix(manager): MainViewModel.cs (Manager) - RemoveService matches the row name with a case-sensitive == while every other name lookup in the file is OrdinalIgnoreCase (#6481)
* fix(manager): ConsoleView.xaml.cs / ServiceCommands.cs (Manager) - the #1320 fix added catch (ExternalException) beside catch (COMException) instead of replacing it; COMException derives from ExternalException, so both sites carry a subsumed arm with an identical body (#6489)
* fix(manager): MainViewModel.cs (Manager) - the post-search refresh is dropped, not deferred, when a timer refresh is in flight, and nothing cancels that tick, so new rows wait a full interval (#6491)
* fix(manager): MainViewModel.cs (Manager) - RefreshAllServicesAsync enumerates the SCM and decrypts every DB row before checking whether the snapshot is empty (#6492)
* fix(manager): MainViewModel.cs (Manager) - SearchText and IsConfiguratorEnabled hand-roll the compare-and-raise idiom while every sibling property in the hierarchy uses ViewModelBase.Set (#6494)
* fix(manager): ServiceCommands.cs (Servy + Manager) - a domain-validation rejection on import is a Warn line in the desktop twin and silent in the Manager twin, the one exit of five in that method the Manager log cannot show (#6676)
* fix(manager): ConsoleView.xaml.cs - Clipboard copy failure after exhausted retries is silent, no user feedback (#6714)
* fix(cli): Servy.CLI.csproj - DebuggerSupport is false here but true in the two sibling trimmed executables, and those are the only three files that set it (#5491)
* fix(cli): InstallServiceOptions.cs - four HelpTexts state their default but heartbeatUrlTimeoutSeconds, priority and startupType omit theirs (sibling of #4709) (#6320)
* fix(cli): Program.cs (Servy.CLI) - the unknown-command guard null-checks firstArg on the branch that proves it non-null (#6321)
* fix(cli): Strings.resx (Servy.CLI) - the two '{0}: ' log templates disagree on capitalization after the shared prefix (#6322)
* fix(cli): UninstallServiceCommand.cs / BaseCommand.cs - the shared IsServiceInstalled pre-flight blocks the #6374 orphan-row repair on the CLI path, reintroducing #4235 (#6405)
* fix(cli): InstallServiceOptions.cs - the --user help text's hardening-guide URL is split mid-token by the console wrapper (#6702)
* fix(psm1): Servy.psd1 / Directory.Build.props - the module manifest ships "(c)" with no year while every assembly ships "Copyright © 2026" (#6203)
* fix(psm1): Servy.psm1 - the -Deps ValidatePattern rejects the '+' load-order prefix the CLI accepts (residual of #5547; third instance after #1694/#2312) (#6323)
* fix(psm1): Servy.psm1 - Invoke-ServyCli's EndOfStream drain blocks on a silent pipe, so a quietly hung CLI still defeats ServyTimeoutSeconds (residual of #987) (#6324)
* fix(psm1): Servy.psm1 - Get-ServyServiceStatus help omits Unknown from the possible status results (residual of #4256) (#6325)
* fix(psm1): Servy.psm1 - the rewritten Invoke-ServyCli drain still blocks on a silent or stderr-heavy CLI, and its timeout break lands in an unbounded ReadToEnd (residual of #6324) (#6372)
* fix(psm1): Servy.psm1 - the new per-chunk UTF8.GetString decode corrupts multibyte sequences split across reads, and the #1715 StandardOutputEncoding fix is now inert (residual of #6372) (#6401)
* fix(psm1): Servy.psm1 - the final drain reads at most one chunk per stream and polls IsCompleted once, so a timeout that lands in the exit window returns truncated output as success (residual of #6372) (#6402)
* fix(psm1): Servy.psm1 - the catch block's partial-output report reads stdoutLines, which the #6372 rewrite now fills only on the success path, so a timeout error carries no captured output (#6403)
* fix(psm1): Servy.psm1 - the timeout kill path invokes taskkill.exe by bare name from an elevated session, resolving through PATH (sibling of fixed #6380) (#6404)
* fix(psm1): Servy.psm1 - the #6402 final drain resets its timeout per chunk, so a trickling inherited pipe holds Invoke-ServyCli open unboundedly (residual of #6324/#6372) (#6419)
* fix(psm1): Servy.psm1 - the #6401 stateful decoders are never flushed at end of stream, silently dropping a final split multibyte character (residual of #6401) (#6420)
* fix(psm1): Servy.psm1 - both #6402 drain loops are wrapped in an if on the identical condition the while re-tests (sibling of #6313/#6317/#6339) (#6421)
* fix(psm1): Servy.psd1 / bump-version.ps1 - the #6203 fix puts a raw © into a BOM-less manifest, which Windows PowerShell decodes as ANSI, so the Copyright field reads 'Copyright Â© 2026' (#6474)
* fix(psm1): Servy.psm1 - the #6419 drain deadline gates the loop but not the WaitOne, so the 5s final drain can hold for ~20s (residual of #6419) (#6446)
* fix(psm1): Servy.psm1 - Set-ServyHardenedFileAcl never sets the owner, so a pre-existing file owned by a non-admin keeps implicit WRITE_DAC and can undo the Admin-only hardening (#6692)
* fix(setup): publish-common.ps1 - Copy-CommonArtifacts step 1 copies Set-ServyExePermissions.ps1 with no existence guard, while step 3's comment advertises the guards it got from #550 (#5469)
* fix(setup): servy.iss - GetUninstallString and GetInstalledVersion are the same 20-line cross-arch AppId sweep with one literal changed, and have already drifted on Result initialisation (residual of #4990) (#5471)
* fix(setup): servy.iss - ShouldAddCurrentUser drops the C# rule's administrator condition, so every elevated install leaves a permanent personal Full Control ACE on the Servy data vault (#6207)
* fix(setup): servy.iss - ShouldAddCurrentUser is always False under PrivilegesRequired=admin, so the grant-current-user step and its Win32 plumbing are unreachable (residual of #6207) (#6370)
* fix(setup): servy.iss - the #6207 fix is forward-only: upgrades never remove the personal Full Control ACE earlier installers already planted on the data vault (#6371)
* fix(setup): servy.iss - icacls.exe and taskkill are invoked by bare filename from an elevated process, resolving through the CreateProcess search path (#6380)
* fix(setup): servy.iss - the icacls hardening steps ignore exit codes, so a failed DACL reset leaves the data vault on its default permissive ACL with no signal (#6381)
* fix(setup): servy.iss - the PATH-entry match predicate lives in both PathContainsFolder and RemoveFromPath, the exact drift class #5467 already paid for (#6382)
* fix(setup): servy.iss - trailing spaces and a spaces-only line introduced by the #6371 fix block (#6383)
* fix(setup): servy.iss - InitializeSetup deletes the remembered Setup Type / Components values even when the user cancels, and before Inno ever reads them (#6399)
* fix(setup): servy.iss - AddToPath shows an unguarded modal MsgBox on failure, blocking silent installs, while PrepareToInstall checks WizardSilent (#6400)
* fix(setup): servy.iss - SetupMutex is per-arch while everything else treats both arches as one product, so x64 and arm64 setups can run concurrently on ARM64 (residual of #4990) (#6443)
* fix(setup): servy.iss - the ACL-hardening failure dialog is mbInformation while the PATH failure dialog is mbError, ranking the failures backwards (#6444)
* fix(notifications): Servy-Watermark.psm1 - the only '-ne $null' in the repo; 35 other sites put $null on the left (PSPossibleIncorrectComparisonWithNull) (#5481)
* fix(notifications): Write-ServyLog.ps1 - the taskschd file logger diverges from Logger.cs / RotatingStreamWriter.cs on clock base, timezone marker, line format, rotated-filename stamp and default rotation size (#5880)
* fix(notifications): ServyFailureEmail.ps1 - Port is range-checked but TimeoutMs is not, so a negative TimeoutMs makes every queued alert fail with a generic ArgumentOutOfRangeException and advance the watermark (#5881)
* fix(notifications): ServyFailureEmail.xml / ServyFailureNotification.xml - the task action names wscript.exe without a path while its argument is absolute; resolution is left to the search order at trigger time (#6613)
* fix(notifications): ServyFailureEmail.vbs / ServyFailureNotification.vbs - the #6613 fix pins wscript.exe in the task action, but the script it runs still launches powershell.exe by bare name, so resolution is left to the search order one hop later (residual of #6613) (#6634)
* ci(choco.yml): servy.nuspec - packageSourceUrl is the one Chocolatey metadata field left unset, so nothing on chocolatey.org points at setup/choco/servy (#5866)
* ci(changelog.yml): CHANGELOG.md - 460 KiB and about 5 releases away from GitHub's 512 KiB markdown-render cutoff (#6218)
* ci(changelog.yml): CHANGELOG-v1.0-v5.2.md - the archive links nowhere: the #6218 split's pointer is one-directional (#6425)
* ci(changelog.yml): changelog.yml - the auto-split path lacks the reset path's cleanup, so the next re-chunk (due: main is already 412 KB) strands CHANGELOG-v1.0-v5.2.md orphaned and duplicated (#6435)

</details>

### Downloads
* [servy-10.0-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-arm64-installer.exe) - 71.42 MB
* [servy-10.0-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-arm64-portable.7z) - 71.98 MB
* [servy-10.0-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-net48-sbom.xml) - 0.03 MB
* [servy-10.0-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-net48-x64-installer.exe) - 4.38 MB
* [servy-10.0-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-net48-x64-portable.7z) - 2.11 MB
* [servy-10.0-sbom.xml](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-sbom.xml) - 0.04 MB
* [servy-10.0-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-x64-installer.exe) - 77.65 MB
* [servy-10.0-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v10.0/servy-10.0-x64-portable.7z) - 75.04 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v10.0.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v10.0.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.9...v10.0

## [Servy 9.9](https://github.com/aelassas/servy/releases/tag/v9.9)

**Date:** 2026-08-28 | **Tag:** [`v9.9`](https://github.com/aelassas/servy/tree/v9.9)

This release includes bug fixes, security patches, code quality improvements, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* fix(security): explicitly assign admin owner and streamline single-pass ACL hardening in Set-ServyExePermissions.ps1
* fix(security): add admin privilege check to Set-ServyExePermissions.ps1
* fix(core): ServiceAccounts.cs - IsGmsa trims and whitespace-checks the account but not the password, so a gMSA with a whitespace-only password is sent through the LSA privilege assignment its own doc forbids (#5702)
* fix(core): ProcessHelper.cs - FormatRamUsage prints 1024.0 KB/MB/GB just below each unit boundary because the unit is chosen before rounding (#5716)
* fix(core): SecureXml.cs / JsonSecurity.cs - the eight ignored ServiceDto fields are silently dropped by a JSON import but abort an XML import, and the wiki documents only the JSON behaviour (#5751)
* fix(core): ServiceAccounts.cs - LocalSystemAliases omits the bare 'Local System' and '.\Local System' forms its two sibling sets gained in #4713/#5021, so the Manager's own display label fails IsBuiltInServiceAccount (#5900)
* fix(core): EnvironmentVariablesValidator.cs - the key guard covers CR, LF and NUL but not '=', so an escaped \= smuggles an equals sign into a variable NAME and slips past the ProtectedVariables check (third case of #3768/#4716) (#5905)
* fix(core): ServiceAccounts.cs / NativeMethodsHelpers.cs / ServiceManager.cs - three consumers trim the service account name, no producer does, so a padded name passes validation as built-in and reaches CreateService un-trimmed (#5909)
* fix(core): AffinityHelper.cs - an inverted range and a zero hex mask are both reported as "Core index in range ... is out of bounds", which is false for both (#5911)
* fix(core): ConfigParser.cs - the Flags parity check in ParseEnum(string) uses long.TryParse, which fails open for ulong-backed values and is culture-sensitive; the third site the #1341 invariant sweep missed (#5913)
* fix(core): ReservedNames.cs - the list is shared but the normalisation is not: "CON .txt" is blocked by PathSecurityGuard, accepted by IsServiceNameValid and left unescaped by MakeFilenameSafe (residual of #2141) (#5921)
* fix(core): ResourceHelper.cs - every re-extraction freezes the vault ACL onto the extracted binaries, so a grant or revocation on the vault root never reaches Servy.Service.exe again (#5922)
* fix(core): EventLogReader.cs - SafeToOffset's DateTimeKind.Utc branch is unreachable from its only caller (EventRecord.TimeCreated comes from DateTime.FromFileTime, always Local), and the MinValue guard precedes the one path that cannot overflow (#5939)
* fix(core): LogonAsServiceGrant.cs - #5532's 'this is expected, service creation will proceed' catch guards only the grant; the LSA check one line above throws the same exception uncaught, and #3218's exception docs are gone again (#5943)
* fix(core): RotatingStreamWriter.cs - EnforceMaxRotations resets the failure counter on every successful delete, so the 'disk space growth is no longer bounded' alarm can never fire in the partial-failure case that actually grows the disk (#5944)
* fix(core): RotatingStreamWriter.cs - the Daily arm's 23-hour DST guard measures from the last rotation rather than from midnight, so local-time daily rotation walks an hour earlier each day instead of aligning to calendar days (#5945)
* fix(core): Logger.cs - the levelName bounds check in Log() is provably always true and its 'Fallback for safety' arm is unreachable (sibling of #5156) (#5946)
* fix(core): ProtectedKeyProvider.cs - the #1854 mutex DACL grants WorldSid Synchronize on the lock guarding the key vault, the same SID SecurityHelper.ApplySecurityRules purges from that vault by name (#5953)
* fix(core): ProtectedKeyProvider.cs - GetOrGenerate's key-generation block sits outside the try that wraps every other failure, so a first-run DPAPI Protect error skips the workaround message the read path gets (#5954)
* fix(core): SecureData.cs - Decrypt's marked-payload catch logs SecureDataLegacyBlockedException as 'Integrity failure', the classification #5545/#5568 exist to prevent, and duplicates the correct Warn two lines above the throw (#5955)
* fix(core): SecureData.cs - Encrypt/Decrypt read the key arrays with no lock against ZeroSensitiveData, the TOCTOU the sibling ProtectedKeyProvider takes _cacheLock to prevent; a racing Dispose persists a blob encrypted under a zeroed key (#5956)
* fix(core): SecurityHelper.cs - the non-admin create fallback returns success with no directory on disk, and its warning promises inherited permissions that cannot exist (#5957)
* fix(core): ServiceControllerWrapper.cs - unresolvable dependencies sort under the first letter of the localized error sentence, because Msg_DependencyUnavailable is written into DisplayName and DisplayName is the sort key (residual of #1828) (#5966)
* fix(core): ServiceManager.cs - MapStartupType's protected-service catch expects Win32Exception, but ServiceController.StartType wraps it in InvalidOperationException, so every protected service logs at Error as 'Unexpected' on each service-list refresh (#5970)
* fix(core): ServiceManager.cs - StartServiceAsync and StopServiceAsync never refresh before their wait loop, so the first check re-reads the status cached by the pre-flight test and every start and stop sleeps a full 500 ms poll interval it does not need (#5979)
* fix(core): HandleHelper.cs - the InvalidOperationException guard on Process.Start cannot fire with UseShellExecute=false, and the real unstartable-exe failure is an undocumented Win32Exception the test suite already asserts (#6089)
* fix(core): EventLogReader.cs / EventLogService.cs - the '\<unavailable\>' fallbacks that #1295 and #2061 added are unreachable; the bracket filter discards every record carrying one (#6128)
* fix(core): ServiceManager.cs - GetServiceStartupType discards the start type it already resolved when the delayed-auto-start probe throws, while GetAllServices keeps it (#6134)
* fix(service): Service.cs - a crashing child is the one EvaluateExitOutcome arm that logs no exit code, and its failure counter reports the exit as a failed health check (#5754)
* fix(service): Service.cs - IsRecoveryEnabled's options != null conjunct is provably always true; OnStart throws on null 39 lines earlier and is its only caller (#5791)
* fix(service): ServySecurity.ps1 / ServiceHelper.cs - a sensitive keyword preceded by letters with no separator is never masked, so PGPASSWORD= and APITOKEN= leak in full (prefix mirror of #3765) (#5877)
* fix(service): Service.cs - the RestartProcess recovery action never re-applies Priority or CpuAffinity, so every automatic restart silently drops both settings (#6044)
* fix(service): Service.cs - the heartbeat fail-flag still reads RecoveryOnCleanExit without the health-monitoring gate #5235 added, so a clean exit-0 stop pings /fail (residual of #5235) (#6045)
* fix(service): Service.cs - UpdateServiceStatus zeroes dwControlsAccepted for SERVICE_STOPPED but reports the accumulated dwCheckPoint, so a pre-shutdown teardown ends on a stopped-but-progressing status (#6050)
* fix(service): Service.cs / StreamWriterFactory.cs - a syntactically-bad log path degrades gracefully, but an unreachable one throws out of the factory and aborts OnStart before the child process is launched (residual of #2068) (#6054)
* fix(service): ProcessLauncher.cs / Service.cs - the !Start() guards cannot fire with UseShellExecute=false, and the real unstartable-exe failure (Win32Exception) is undocumented on ProcessLauncher.Start (residual of #6089) (#6097)
* fix(ui): AppBootstrapper.cs - the embedded-resource extraction failure dialog is captioned 'Elevation Required', a cause the admin check twelve steps earlier has already ruled out (#6052)
* fix(ui): AppBootstrapper.cs - the splash floor pads by a fixed 500 ms instead of by the time remaining, so a 50 ms start shows it for 550 ms and a 1001 ms start shows it for less than a 999 ms one (#6053)
* fix(ui): HelpService.cs - a failed browser launch after a successful update check is reported as 'Failed to check updates', while the sibling documentation path has a purpose-built message (residual of #1585) (#6055)
* fix(ui): AppBootstrapper.cs - UpdateAvailabilityState re-tests a path its only caller already pinned to non-empty, so the guard is provably always true (class of #1943 / #2007) (#6056)
* fix(desktop): Strings.resx / MainWindow.xaml (Servy) - the Pre-Launch and Pre-Stop timeouts are the only two second-valued fields whose unit appears nowhere on screen, though their screen-reader text states it (#6061)
* fix(desktop): ServiceCommands.cs / IServiceCommands.cs (Servy) - the Install path's null-DTO guard returns false without the error report its contract promises, while Export routes the same null into the validator (#6062)
* fix(desktop): MainViewModel.cs (Servy) - LoadServiceConfigurationAsync's not-found exit is silent, so opening the desktop app for an unknown service shows a defaults form as if it were that service's configuration (#6068)
* fix(desktop): MainViewModel.cs (Servy) - BindServiceDtoToModel casts all four enum settings from int with no membership check, so an imported out-of-range value renders as a blank ComboBox and still installs (#6069)
* fix(manager): LogsViewModel.cs - the default log-search window is computed once in the constructor, so a Manager left running past midnight keeps searching a window that ends on the day it started (#6007)
* fix(manager): DependenciesView.xaml - an unavailable dependency renders as a stopped service, tooltip included; IsUnavailable is the one node flag the template never binds (#6020)
* fix(manager): MainViewModel.cs (Servy.Manager) - GetServiceUpdateInfo casts the DB StartupType with no membership check, so a not-installed row with an out-of-range value renders as a raw number (residual of #319/#6069) (#6073)
* fix(manager): ServiceControllerWrapper.cs / DependenciesView.xaml - a shared (diamond) dependency is one node instance at two tree positions, so the TwoWay-bound IsExpanded mirrors between them (residual of #578/#1400) (#6131)
* fix(cli): ExportServiceCommand.cs - SaveFile probes and creates the directory chain before the UNC guard runs, so an elevated export to a UNC target authenticates to the remote host first (residual of #3162) (#5885)
* fix(cli): InstallServiceCommand.cs - the #5909 trim landed on the validator's throwaway DTO, not on the InstallServiceOptions that reaches CreateService, so 'servy install --user' still writes a padded account name (#5949)
* fix(cli): IServiceManager.cs / ServiceStatusCommand.cs - GetServiceStatus returns null for access-denied and unexpected failures as well as for 'not installed', and the CLI publishes every null as the machine-readable token NotInstalled (residual of #5153) (#5976)
* fix(psm1): Servy.psm1 / servy-module-examples.ps1 - the only 2 of 48 PowerShell files indented by 2 spaces, against .editorconfig's indent_size = 4, and Format-SourceHygiene.ps1 does not check that rule (#5494)
* fix(psm1): Servy.psm1 - 7 of 20 ValidateScript blocks fall back to PowerShell's generic error, including -EnvVars and -PreLaunchEnv whose format is a 92-character escaping regex (#5894)
* fix(psm1): Servy.psm1 - the parent-directory ValidateScript block is copied verbatim at 5 sites, the same defect #1029 consolidated for the env-var pattern (and the sites #2289 had to patch one by one) (#5895)
* fix(psm1): servy-module-examples.ps1 - never demonstrates Import-ServyServiceConfig -Install, which its wiki counterpart shows and annotates, and omits 2 of the 11 exported functions the module header calls complete (#5497)
* fix(psm1): Servy.psm1 - $script:ServyMaxBufferChars is written twice and never read, so Set-ServyConfig -MaxBufferChars is a no-op and the buffers it documents a cap for grow unbounded (#6088)
* fix(notifications): ServyFailureEmail.ps1 - after #2318 every transport-level SMTP failure is classified PermanentFailure and the alert is discarded; the network catch arm below can never fire for the send (#5878)
* fix(notifications): ServyFailureEmail.vbs / ServyFailureNotification.vbs - the missing-script error uses WScript.Echo, which is an invisible modal dialog under wscript.exe and blocks the queued task until the 5-minute limit kills it (#5879)
* fix(setup): servy.iss - AddToPath concatenates onto the raw PATH, so a machine PATH ending in a semicolon gains an empty ';;' element; RemoveFromPath rebuilds through the list (residual of #5467) (#5873)
* fix: All 22 csproj - AssemblyDescription is not an SDK property, so every assembly ships with a blank Description while its AssemblyTitle neighbour binds (#5988)
* chore(deps): update dependencies
</details>

### Downloads
* [servy-9.9-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-arm64-installer.exe) - 73.30 MB
* [servy-9.9-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-arm64-portable.7z) - 74.14 MB
* [servy-9.9-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-net48-sbom.xml) - 0.03 MB
* [servy-9.9-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-net48-x64-installer.exe) - 4.36 MB
* [servy-9.9-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-net48-x64-portable.7z) - 2.09 MB
* [servy-9.9-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-sbom.xml) - 0.04 MB
* [servy-9.9-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-x64-installer.exe) - 79.55 MB
* [servy-9.9-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.9/servy-9.9-x64-portable.7z) - 76.95 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.9.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.9.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.8...v9.9

## [Servy 9.8](https://github.com/aelassas/servy/releases/tag/v9.8)

**Date:** 2026-08-24 | **Tag:** [`v9.8`](https://github.com/aelassas/servy/tree/v9.8)

This release includes bug fixes, security patches, code quality improvements, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* fix(security): Set-ServyExePermissions.ps1 - the -TargetAccount regex forbids spaces, so 11 of the 23 aliases in ServiceAccounts.cs are rejected, including the 'NT AUTHORITY\LocalService' and 'NT AUTHORITY\NetworkService' const values the product itself stores (#5479)
* fix(core): ConfigParser.cs / ServiceInstallValidator.cs - Enum.TryParse ORs comma-separated names on non-Flags enums, so "RestartService, RestartProcess" silently installs as RestartComputer (#5507)
* fix(core): ServiceManager.cs / LogonAsServiceGrant.cs - the EnsureLogOnAsServiceRight guard matches 1 of the 23 built-in account aliases ValidateCredentials accepts, so installing under .\NetworkService aborts with a Cannot resolve SID error (#5531)
* fix(core): LogonAsServiceGrant.cs - HasLogonAsService only sees directly-assigned rights, so an account granted SeServiceLogonRight through a group is treated as lacking it and Ensure attempts a privileged LSA write (#5532)
* fix(core): SecureData.cs - DecryptV2 discards the TryHashData result and verifies whatever is in the stackalloc buffer; Encrypt discards TryToBase64Chars and would persist a marker followed by NUL characters (#5542)
* fix(core): SecureDataIntegrityException.cs / ServiceRepository.cs - two of the seven throw sites are policy refusals, not integrity failures, so an intact legacy record is shown to the user as corrupt and has its credential fields scrubbed (#5545)
* fix(core): ServiceDependenciesValidator.cs - the name regex has no '+', so a load-order group dependency (+TDI) is rejected even though the SCM accepts one in lpDependencies (#5547)
* fix(core): ServiceManager.cs - SetServiceDescription documents 'a null value removes the description', but a NULL lpDescription is Win32 for 'leave unchanged'; the empty string is what deletes it (#5554)
* fix(core): Strings.resx / Helper.cs (Core) - Msg_InvalidServiceName is shown for four rejection branches but describes only the character one, so a service named CON is told to avoid nine characters it does not contain (sibling of #5169) (#5583)
* fix(core): EnvironmentVariableParser.cs / StartOptionsParser.cs - 3 of 4 FormatException arms echo the whole KEY=VALUE record, and SafeParseEnvVars writes it unmasked to the service log (residual of #5029) (#5621)
* fix(core): Strings.resx / ServiceDependenciesValidator.cs - the '+' load-order prefix added by #5547 reached the regex but none of the four documented character lists, so the rejection message still tells the user '+' is not allowed (#5650)
* fix(infra): ServiceRepository.cs / SecureDataLegacyBlockedException.cs - the #5545 fix added the policy-refusal exception but no consumer branches on it, so an intact legacy record is still labelled corrupt and still scrubbed (#5568)
* fix(infra): ServiceRepository.cs - UpsertBatchAsync preserves credentials from a SafeDecrypt-scrubbed row, so a Manager refresh writes NULL over the stored Password of any service whose secrets will not decrypt (#5572)
* fix(infra): ServiceRepository.cs - SearchAsync is the only name lookup left on SQLite's ASCII-only LIKE, so the Manager search box cannot find a non-ASCII service name typed in the wrong case (#5573)
* fix(infra): DatabaseInitializer.cs / SQLiteDbInitializer.cs - UNICODE_NOCASE is registered after connection.Open(), so a pooled connection fails every write to Services with 'no such collation sequence' (#5631)
* fix(service): Servy fails to restart process (#5584)
* fix(service): ProcessWrapper.cs / ProcessExtensions.cs - StopTree and StopDescendants leak the unvisited Process handles when the Toolhelp32 snapshot throws, and Service.cs swallows the fault without a log line (residual of #3770) (#5625)
* fix(service): IServiceHelper.cs - LogStartupArguments' Security Note assigns masking to the logger, but all 8 masking calls are in the caller and every mask member is private/internal to ServiceHelper (#5627)
* fix(service): ProcessLauncher.cs / EnvironmentVariableHelper.cs - PYTHONIOENCODING is on the ProtectedVariables denylist AND set by ApplyLanguageFixes, so the user's value is refused with a security warning and replaced (undoes #1141 for 1 of its 4 keys) (#5629)
* fix(service): Service.cs - EvaluateExitOutcome's isHealthCheck term can never widen either condition, and the comment above it describes telemetry the code never collects (#5633)
* fix(restarter): ServiceHelper.cs / Program.cs (Restarter) - the host kills Servy.Restarter.exe at 240s while RestartTimeoutSeconds accepts up to 86400, so a configured budget over 4 minutes aborts mid-restart and leaves the service stopped (#5618)
* fix(ui): SplashWindow.xaml / AppBootstrapper.cs - the Topmost splash sits over the owner-less extraction-failure MessageBox, so startup blocks on a dialog hidden behind the splash (#5646)
* fix(desktop): Strings.resx (Servy) / ServiceDto.cs - Info_PreLaunchTimeout says fire-and-forget disables logging, which it does not, and omits that the configured Pre-Launch Stdout/Stderr paths are silently ignored (#5651)
* fix(desktop): Strings.resx (Servy) - Info_UserAccount omits the built-in and virtual service identities the Log On tab accepts, and the rule that their password fields must be left empty (#5653)
* fix(desktop): ServiceCommands.cs (Servy) - OpenSecurityHardeningGuideAsync is the 1 of 31 message-box calls not awaited, so the error dialog no longer blocks the caller and a dispatcher fault is lost (#5658)
* fix(manager): DependenciesViewModel.cs - LoadDependencyTreeAsync cancels its CTS but never passes the token to GetDependencies, so a superseded SCM walk runs to completion (#5560)
* fix(manager): DependenciesViewModel.cs / ConsoleViewModel.cs - switching from a running service to a stopped one leaves the previous PID on screen; the #3313 latch cannot clear it and only PerformanceViewModel resets on selection (#5591)
* fix(manager): MainViewModel.cs / LogsViewModel.cs - Dispose(bool) is virtual instead of override, so SearchableViewModelBase.Dispose never runs and its atomic guard stays 0 (#5593)
* fix(cli): Msg_ServiceOperationFailed duplicates the service name - {1} is the action string, which already embeds it, so start/stop/restart/uninstall failures log "service 'X' for 'X'" (#5490)
* fix(cli): the install --help paste reproduces the pre-#5547 --deps character set and the incomplete --user account list; the wiki documents load-order group dependencies nowhere (#5656)
* fix(psm1): Servy.psm1 - the 32,000-character guard tells the user to shorten the environment variables and parameters, which are the only inputs that never reach the command line (#5492)
* fix(psm1): Servy.psm1 - Invoke-ServyCli never re-checks HasExited after the poll loop, so a CLI that exits during the final sleep is reported as a timeout and a kill (#5493)
* fix(notifications): ServyFailureEmail.ps1 - Server/From/To are read untrimmed while Port/UseSsl/TimeoutMs are trimmed, so an indented smtp-config.xml value is rejected or silently drops the alert (residual of #1626) (#5484)
* fix(style): Format-SourceHygiene.ps1 - trims trailing whitespace from .md, which .editorconfig's [*.md] section sets to false; two trailing spaces are a Markdown hard break (residual of #5032) (#5475)
* fix(style): Servy.CLI.IntegrationTests.csproj - the last of #4944's six BOM'd project files still carries a UTF-8 BOM, and Format-SourceHygiene.ps1 only strips it as a side effect of a whitespace fix the file does not need (#5476)
* fix(setup): servy.iss / publish-sc.ps1 - the installer's [Files] paths hardcode Release and net10.0-windows, so build-config.ps1's BuildConfiguration key is honoured by the portable package but not by the installer (#5465)
* fix(setup): servy.iss - the install path is substituted into the Task Scheduler XMLs unescaped, so an install directory containing '&' produces malformed task definitions (residual of #1345) (#5466)
* fix(setup): servy.iss - AddToPath's presence check does not Trim/NormalizeFolder the existing PATH entries the way RemoveFromPath does, so an entry with a trailing backslash gets a duplicate appended (residual of #4989) (#5467)

</details>

### Downloads
* [servy-9.8-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-arm64-installer.exe) - 73.31 MB
* [servy-9.8-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-arm64-portable.7z) - 74.18 MB
* [servy-9.8-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-net48-sbom.xml) - 0.03 MB
* [servy-9.8-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-net48-x64-installer.exe) - 4.34 MB
* [servy-9.8-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-net48-x64-portable.7z) - 2.09 MB
* [servy-9.8-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-sbom.xml) - 0.04 MB
* [servy-9.8-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-x64-installer.exe) - 79.52 MB
* [servy-9.8-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.8/servy-9.8-x64-portable.7z) - 76.91 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.8.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.8.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.7...v9.8

## [Servy 9.7](https://github.com/aelassas/servy/releases/tag/v9.7)

**Date:** 2026-08-21 | **Tag:** [`v9.7`](https://github.com/aelassas/servy/tree/v9.7)

* feat(security): add [Set-ServyExePermissions.ps1](https://github.com/aelassas/servy/wiki/Security#servy-101-and-earlier) to harden service binaries with explicit Read & Execute rights
* feat(security): update service account documentation and UI to require Set-ServyExePermissions.ps1 hardening
* fix(core): preserve file ACLs across atomic resource extractions in ResourceHelper.cs
* fix(cli): align install command options sequence with core service schema
* test: migrate test runner and coverage collection from VSTest to MTP
* chore(deps): update dependencies
* ci(publish.yml): signed exe injected into Resources without a matching pdb, leaving embedded debug symbols stale for the shipped binary (#5436)

### Downloads
* [servy-9.7-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-arm64-installer.exe) - 73.32 MB
* [servy-9.7-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-arm64-portable.7z) - 74.21 MB
* [servy-9.7-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-net48-sbom.xml) - 0.03 MB
* [servy-9.7-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-net48-x64-installer.exe) - 4.35 MB
* [servy-9.7-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-net48-x64-portable.7z) - 2.09 MB
* [servy-9.7-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-sbom.xml) - 0.04 MB
* [servy-9.7-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-x64-installer.exe) - 79.50 MB
* [servy-9.7-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.7/servy-9.7-x64-portable.7z) - 76.89 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.7.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.7.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.6...v9.7

## [Servy 9.6](https://github.com/aelassas/servy/releases/tag/v9.6)

**Date:** 2026-08-19 | **Tag:** [`v9.6`](https://github.com/aelassas/servy/tree/v9.6)

This release includes UI/UX improvements for low and HD resolutions, bug fixes, security patches, code quality improvements, and documentation updates. The full changelog is listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* fix(core): ResourceHelper.cs - log messages still say GetHostProcessLastWriteTimeUTC after the #4804 Utc rename (#5154)
* fix(core): Logger.cs - Initialize(null) wipes the re-init baseline while the writer stays live, turning every setter into a silent no-op (#5155)
* fix(core): ServiceMapper.cs - ToDomain silently mutates its input DTO (HydrateDefaults fills nulls in place), losing null-vs-default semantics the persistence layer relies on (#5157)
* fix(core): NativeMethodsHelpers.cs - GetFileIdentity's string.Empty pre-initialization makes IsDifferentFrom's SAFE DEFAULT unreachable; a failed content probe reads as 'proven same' (regression of #1456) (#5160)
* fix(core): Strings.resx (Servy.Core) - style drift between sibling messages: Pre-Launch/pre-launch casing, two range-message phrasings, terminal-punctuation flips, lone contraction (#5163)
* fix(core): SecureData.cs - raw-legacy security block is swallowed by its own catch filter; Decrypt still returns ciphertext as plaintext (the #1371 fix never took effect) (#5167)
* fix(core): Strings.resx / ServiceDependenciesValidator.cs - Msg_InvalidServiceDependencyName omits 'periods' again; the #1294 fix regressed when the sentence was rebuilt for #2600/#3388 (#5169)
* fix(core): ServiceManager.cs - UninstallServiceAsync alone rethrows unexpected exceptions; Install/Start/Stop convert them to OperationResult.Failure (#5176)
* fix(core): ServiceManager.cs - InstallServiceAsync's second IsServiceInstalled call drops the cancellation token its sibling at line 253 forwards (#5177)
* fix(core): ServicePathValidator.cs - FindAllViolations reflects over typeof(T), not target.GetType(); a base-typed call silently validates nothing (#5181)
* fix(core): ServiceValidationRules.cs - the CpuAffinity error is the only rule gated on 'errorMessage != null'; if the guard ever fired it would accept the invalid config silently (#5182)
* fix(core): AffinityHelper.cs - comma-only affinity strings bypass validation and silently return IntPtr.Zero, while the hex branch rejects the same zero mask loudly (#5307)
* fix(core): ServiceDependenciesValidator.cs - the length error omits the offending dependency name, the defect #1601 fixed in ServiceValidationRules before this check was written (#5341)
* fix(core): ServiceManager.cs / ServiceHelper.cs - only the SCM-registering call site zeroes the pre-stop timeout when no pre-stop hook exists, so the runtime stop wait outlives the pre-shutdown deadline (residual of #4465) (#5367)
* fix(core): ImportGuard.cs - the fileStream null guard is unreachable once IsValid is established, and Msg_ImportReadFailure is dead with it (#5370)
* fix(infra): ServiceRepository.cs - HandleCorruptServiceDecryption's UI marker is written into the stored Description on the next save and stacks on every load/save cycle (#5186)
* fix(service): ServiceHelper.cs - MaskRawArguments masks only the last token of an unquoted value, so the credential itself leaks whenever a positional argument follows it (#5223)
* fix(service): ServiceHelper.cs - RestartService logs a non-zero restarter exit code at Info level; the failure case is the only path that reaches the line (#5226)
* fix(service): ProcessWrapper.cs - SendCtrlC reads Marshal.GetLastWin32Error after process.HasExited has clobbered it, so attach failures classify on a stale error code (#5232)
* fix(service): ProcessLauncher.cs / Service.cs - centralizing hook launches dropped the per-hook audit prefix; every hook's expansion warnings now read '[ProcessLauncher.Start]' (#5234)
* fix(service): Service.cs - clean-exit path honors RecoveryOnCleanExit without the health-monitoring gate, leaving a zombie service that neither stops nor recovers (#5235)
* fix(service): Service.cs - StartPreStopProcess's LogIssue still drops the Exception in the ignore-failure branch (the pre-stop half of #1484's All-fixed close) (#5236)
* fix(service): Service.cs - RunFireAndForgetPreLaunch logs launch failure at Error even when PreLaunchIgnoreFailure is true, contradicting its own LogErrorAsWarning setting (#5238)
* fix(service): Service.cs - SetProcessCpuAffinity's early-return warning names a nonexistent SetProcessAffinity method (#5239)
* fix(service): Service.cs - the pre-launch back-off SCM pulse loop passes _logger while both kill-path pulse loops deliberately pass null, logging one Info line per wait slice (#5242)
* fix(service): RotatingStreamWriterAdapter.cs / TimerAdapter.cs - Dispose nulls the inner instance before raising _disposed, so a racing WriteLine surfaces as NullReferenceException instead of the ObjectDisposedException Service.cs deliberately swallows (#5245)
* fix(service): Service.cs - InitiateRecoveryAsync calls the restart-attempts helpers without the CancellationToken every sibling caller passes (sites missed by the #1093 fix) (#5250)
* fix(service): Service.cs - EmitHeartbeatPing logs the full unmasked heartbeat URL on a non-success status code, while both sibling log lines in the same method call MaskUrl (#5383)
* fix(service): EnvironmentVariableHelper.cs - ProtectedVariables omits JDK_JAVA_OPTIONS and the OpenSSL/TLS trust-store family, both inside categories the list already enumerates (#5388)
* fix(ui): AppBootstrapper.cs - the shared extraction-failure message says 'Manager cannot start safely', so the Servy desktop app reports the wrong application name in its startup error (#5246)
* fix(desktop): fix height issues on low resolutions
* fix(desktop): adjust main window MinHeight for 1080p+ displays
* fix(desktop): Strings.resx (Servy) - Info_FailureProgram still says the failure program runs 'when the process fails to start'; the last surviving copy of the wording fixed by #2280/#3832/#2279 (#5259)
* fix(desktop): Strings.resx (Servy) - automation names 'Cpu Affinity' and 'Heartbeat Url' keep the identifier casing #4830 fixed in the visible labels (#5260)
* fix(desktop): Strings.resx (Servy) - 'expansion, example:' comma splice in three info texts vs '. Example:' in the fourth (#5262)
* fix(desktop): ServiceCommands.cs (Servy) - import rejection is the only failure logged at Info, and the message reads 'XML File ... not valid' (#5264)
* fix(desktop): MainWindow.xaml (Servy) - FailureProgramParameters and PreLaunchParameters get single-line editors while their four sibling parameter fields are 80 px multi-line boxes (#5269)
* fix(desktop,manager): ServiceCommands.cs (Servy + Manager) - a null Process.Start result is logged as a launch failure but never surfaced to the user, unlike the exception path (#5263)
* fix(desktop,cli): Strings.resx (Servy) - Info_ServiceDependencies says 'without spaces or special characters', contradicting the validator that deliberately allows both (#3240) (#5261)
* fix(manager): Strings.resx (Servy / Servy.Manager) - StartupType labels still drifted after #4797, plus new one-word drift in Msg_ServiceAlreadyExists (#5165)
* fix(manager): Servy.Manager.csproj - None Remove set omits the two embedded Servy.Service binaries, and resx metadata order is flipped vs the desktop twin (#5197)
* fix(manager): HistoryResult.cs - the Lines remark promises snapshot immutability, but the constructor aliases the caller's list instead of copying it (#5198)
* fix(manager): LogTailer.cs - both #4867 holes partially survive: the threshold flush still publishes the torn line, and a mid-pass exception after a flush still replays published lines (#5200)
* fix(manager): LogTailer.cs - rollback comments describe a re-scan that provably never happens; lastTerminatedLineEndOffset always equals fs.Position at its only use site (#5201)
* fix(manager): LogTailer.cs - the CancellationToken added for #3658 never reaches LoadHistory, so an in-flight history load still cannot be cancelled (#5203)
* fix(manager): ConsoleViewModel.cs - stderr-only services still load only half the history budget (residual of #3309) (#5204)
* fix(manager): SearchableViewModelBase.cs - XML docs and the error log use invented jargon: 'tracking execution task container handle', 'format constraint', 'critical anomaly' (#5207)
* fix(manager): MainViewModel.cs - RefreshAllServicesAsync's 'parallel' step is provably sequential (the async lambda never yields) and runs all process-metric collection on the UI thread from OnTick (#5209)
* fix(manager): MainWindow.xaml.cs (Manager) - F5 on the Dependencies tab calls LoadDependencyTreeAsync directly, bypassing RefreshCommand's CanExecute/re-entrancy gate its sibling branches respect (#5219)
* fix(cli): ExportServiceCommand.cs - the existence check decrypts every stored secret it never reads; last surviving sibling of the #3296/#1839 decrypt:false cleanup (#5267)
* fix: Servy.csproj (+ 4 sibling executables) - StripSymbols is set in every executable project but is a Native AOT-only property; no project publishes with AOT (#5265)
* ci: fix Node.js 20 runner deprecation warnings

</details>

### Downloads
* [servy-9.6-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-arm64-installer.exe) - 71.00 MB
* [servy-9.6-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-arm64-portable.7z) - 71.93 MB
* [servy-9.6-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-net48-sbom.xml) - 0.03 MB
* [servy-9.6-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-net48-x64-installer.exe) - 4.35 MB
* [servy-9.6-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-net48-x64-portable.7z) - 2.08 MB
* [servy-9.6-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-sbom.xml) - 0.04 MB
* [servy-9.6-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-x64-installer.exe) - 77.19 MB
* [servy-9.6-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.6/servy-9.6-x64-portable.7z) - 74.59 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.6.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.6.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.5...v9.6

## [Servy 9.5](https://github.com/aelassas/servy/releases/tag/v9.5)

**Date:** 2026-08-15 | **Tag:** [`v9.5`](https://github.com/aelassas/servy/tree/v9.5)

This release brings ARM64 support to the Patch My PC Enterprise catalog, bug fixes, security patches, code quality improvements, and documentation updates. Full changelog listed below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat: add ARM64 support to the Patch My PC Enterprise catalog
* fix: resolve DeepInstinct false positives for net48 and ARM64 builds
* fix(core): log and report legacy DPAPI unprotect fallback
* fix(core): validate path buffer size bounds before uint to int cast in PathSecurityGuard.cs
* fix(core): ProcessHelper.cs - move RAM sampling inside per-PID lock for consistent metrics snapshot
* fix(core): Logger.cs - ensure old log writer is disposed in try-finally during swap
* fix(core): EventLogReader.cs - Event log field failures swallowed without diagnostics
* fix(core): ServiceManager.cs - StartServiceAsync's inline timeout calc omits PreLaunchRetryAttempts, reintroducing the #2211 false-timeout bug (#5043)
* fix(core): AppConfig.cs - HandleExeRegexTimeout uses FromSeconds on a millisecond constant, yielding a 2000-second timeout (#5104)
* fix(core): ServiceAccounts.cs - alias hash-sets carry case-only-duplicate literals redundant under OrdinalIgnoreCase (#5105)
* fix(core): ServiceHelper.cs - CalculateStartTimeout can throw OverflowException from two individually-valid PreLaunch fields (#5106)
* fix(core): EventLogLogger.cs - ScopedEventLogLogger's own log level is never consulted for Info/Warn/Error (residual of #1443) (#5107)
* fix(core): ProtectedKeyProvider.cs - InvalidateCache wipes both cached Key and IV even when only one material migrates (#5109)
* fix(core): ServiceManager.cs - Unicode-casing rename silently reverts when the legacy OS service is already gone (#5110)
* fix(core): PathSecurityGuard.cs / ExportServiceCommand.cs - late validation failure leaves the OpenOrCreate stub file behind (regression of closed #2167) (#5111)
* fix(core): ServiceManager.cs - InstallServiceAsync's stale-casing DeleteAsync runs unguarded, unlike the sibling SCM-cleanup branch (#5129)
* fix(infra): SQLiteDbInitializer.cs - Missing DROP before CREATE TABLE IF NOT EXISTS in migration in ApplyVersion4()
* fix(service): Servy.Service.exe - orphan 5-byte dummy placeholder in Servy.Service's own Resources folder (#5045)
* fix(service): ServiceHelper.cs - LogStartupArguments Recovery block logs every health-monitoring-gated field but omits EnableHealthMonitoring itself (#5118)
* fix(service): Service.cs - RunFireAndForgetPreLaunch drops the process wrapper without disposing it when UnderlyingProcess is not a native Process (#5119)
* fix(service,restarter): DatabaseValidator.cs - CVE-2025-6965 SQLite version check missing from Servy.Service and Servy.Restarter (#5044)
* fix(restarter): ServiceRestarter.cs - missing exception type in transitional-error retry filter
* fix(restarter): ServiceRestarter.cs - Stop()/Start() command calls still catch only InvalidOperationException, not Win32Exception (last sibling of #2110/#4385/#4088) (#5050)
* fix(restarter): ServiceRestarter.cs - HandleTransitionalError treats a vanished service like a busy SCM, burning the full timeout instead of returning ServiceNotFound (#5116)
* fix(ui): AppBootstrapper.cs - bare catch in AppDomain unhandled-exception handler
* fix(ui): CursorService.cs - application.Current re-checked non-atomically before dispatcher use
* fix(ui): Strings.resx (Servy.UI) - Msg_InvalidPath has no consumer anywhere in the project (#5051)
* fix(desktop): ServiceCommands.cs (Servy) - InstallServiceAsync, UninstallServiceAsync and Start/Stop/Restart swallow OperationCanceledException as unexpected error (#5053)
* fix(desktop): MainWindow.xaml (Servy) - MaxLines=2147483647 repeated raw on 7 multi-line TextBoxes instead of a shared resource (#5122)
* fix(desktop): MainWindow.xaml (Servy) - RequiredFields legend hardcodes Foreground=Gray while every other hint text uses the system brush (#5123)
* fix(desktop): ServiceCommands.cs (Servy) - Export/Import/OpenManager show generic 'Unexpected error' on UnauthorizedAccessException (#5120)
* fix(manager): Manager views - inactive-selection brush is #0078D7 in three list surfaces but #E5E5E5 in the dependency tree; #0078D7 repeated as a literal in four files (#4833)
* fix(manager): PerformanceViewModel.cs - ApplyTickAsync calls SetPidText twice on the PID-changed branch (#5046)
* fix(manager): ConsoleView/DependenciesView/PerformanceView.xaml - Loaded="UserControl_Loaded" targets a private base-class method (#5047)
* fix(manager): MainViewModel.cs - Dispose(bool) disposes Performance/Console/DependenciesVM but not LogsVM (#5048)
* fix(manager): MainWindow.xaml.cs - constructor's logsViewModel parameter is unused; App.xaml.cs constructs an orphan LogsViewModel that is never disposed (#5049)
* fix(manager): ConsoleView.xaml - LogList uses VirtualizationMode=Standard while every sibling list uses Recycling (#5115)
* fix(cli): ConsoleHelper.cs - ConsoleHelper cleanup only handles IOException
* fix(cli): ServiceStatusCommand.cs - status of a missing service prints a blank field, never the documented 'NotInstalled' (the #4060 fix corrected the wrong premise) (#5153)
* fix(Format-SourceHygiene.ps1): line-ending normalization target contradicts stated intent
* fix(signpath.ps1): plaintext API token fallback only warns, does not block
* fix: All 8 csproj - AllowUnsafeBlocks is enabled everywhere but no project uses unsafe code (#5052)
* fix: Update-FileHelpers.ps1 - ExpectMatch checks the combined match count across MultiEdit patterns, masking a single failed edit (#5101)
* chore: csproj files - PackageReference versions duplicated across 20 projects with no Directory.Packages.props (#5054)
* ci(test.yml): PowerShell *.test.ps1 verification scripts are never run by CI (#5150)
* ci(sonar.yml): dotnet tool update for the SonarCloud scanner has no exit-code check (#5146)
* ci(changelog.yml): CHANGELOG.md - Download-section asset sizes render with 1 decimal when the second digit is 0, inconsistent with the other 420 lines (#5099)
* docs(wiki): update documentation

</details>

### Downloads
* [servy-9.5-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-arm64-installer.exe) - 70.99 MB
* [servy-9.5-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-arm64-portable.7z) - 71.96 MB
* [servy-9.5-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-net48-sbom.xml) - 0.03 MB
* [servy-9.5-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-net48-x64-installer.exe) - 4.35 MB
* [servy-9.5-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-net48-x64-portable.7z) - 2.08 MB
* [servy-9.5-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-sbom.xml) - 0.04 MB
* [servy-9.5-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-x64-installer.exe) - 77.16 MB
* [servy-9.5-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.5/servy-9.5-x64-portable.7z) - 74.57 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.5.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.5.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.4...v9.5

## [Servy 9.4](https://github.com/aelassas/servy/releases/tag/v9.4)

**Date:** 2026-08-13 | **Tag:** [`v9.4`](https://github.com/aelassas/servy/tree/v9.4)

* feat(config): add [EnableSizeRotation](https://github.com/aelassas/servy/wiki/Advanced-Configuration#settings-reference) option to control log size rotation for Servy's internal log files
* fix(core): correct property ordering in XML and JSON exports
* fix(core): ServiceDependenciesValidator.cs - dependency names are charset-checked but never length-checked, unlike Helper.IsServiceNameValid (#5038)
* fix(service): add debug logs for heartbeat ping URLs
* fix(desktop): resolve PasswordBox styling issues
* fix(desktop): crisp textbox cursor on low resolutions
* chore(deps): update dependencies
* style: normalize source code line endings to CRLF
* style: add .gitattributes to enforce CRLF line endings
* ci: fix Node.js 20 runner deprecation warnings
* docs(wiki): update documentation

### Downloads
* [servy-9.4-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-arm64-installer.exe) - 70.68 MB
* [servy-9.4-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-arm64-portable.7z) - 71.96 MB
* [servy-9.4-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-net48-sbom.xml) - 0.03 MB
* [servy-9.4-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-net48-x64-installer.exe) - 4.34 MB
* [servy-9.4-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-net48-x64-portable.7z) - 2.08 MB
* [servy-9.4-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-sbom.xml) - 0.04 MB
* [servy-9.4-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-x64-installer.exe) - 76.73 MB
* [servy-9.4-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.4/servy-9.4-x64-portable.7z) - 74.60 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.4.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.4.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.3...v9.4

## [Servy 9.3](https://github.com/aelassas/servy/releases/tag/v9.3)

**Date:** 2026-08-11 | **Tag:** [`v9.3`](https://github.com/aelassas/servy/tree/v9.3)

* fix(core): reject unknown properties in JSON and XML imports (#4653)
* fix(core): ServiceControllerWrapper.cs - GetDependenciesInternal's injectable factory cannot exercise tree building; every mock wrapper is cast away (#5027)
* fix(service): EnableEventLog=false does not suppress the ServiceBase.AutoLog entries written under the "Servy" event source (#5036)
* fix(desktop,manager): crisp textbox cursor on low resolutions
* fix(setup): resolve InitializeSetup issues and type mismatches
* ci(publish.yml): Verify-PublishExclusions.ps1 - the script contains a byte-identical copy of publish.yml's filter block rather than invoking it, so all nine assertions pass no matter how the real filter changes (#4684)

### Downloads
* [servy-9.3-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-arm64-installer.exe) - 70.64 MB
* [servy-9.3-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-arm64-portable.7z) - 71.94 MB
* [servy-9.3-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-net48-sbom.xml) - 0.03 MB
* [servy-9.3-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-net48-x64-installer.exe) - 4.34 MB
* [servy-9.3-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-net48-x64-portable.7z) - 2.08 MB
* [servy-9.3-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-sbom.xml) - 0.04 MB
* [servy-9.3-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-x64-installer.exe) - 76.71 MB
* [servy-9.3-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.3/servy-9.3-x64-portable.7z) - 74.58 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.3.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.3.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.2...v9.3

## [Servy 9.2](https://github.com/aelassas/servy/releases/tag/v9.2)

**Date:** 2026-08-09 | **Tag:** [`v9.2`](https://github.com/aelassas/servy/tree/v9.2)

* fix(core): AppFoldersHelper.cs / AppConfig.cs - vault subfolder names 'recovery' and 'logs' are duplicated literals that can drift between default and custom vaults (#4791)
* fix(core): ResourceHelper.cs - the staleness check is one-directional, so a version downgrade never re-extracts and the newer wrapper stays in the vault silently (#4803)
* fix(core): ServiceHelper.cs (Core) - StopServicesAsync never settles transitional SCM states, so stopping a StartPending service fails the batch (stop-side sibling of the #2025 fix) (#4807)
* fix(core): ServiceAccounts.cs / NativeMethodsHelpers.cs - display alias sets and RunnableServiceAccounts have drifted apart again; BUILTIN/dot/spaced forms accepted at install show raw in the Manager UI (#5021)
* fix(core): EnvironmentVariablesValidator.cs - the value-side illegal-character message echoes the full value, unlike its key-side twin (residual of #4716) (#5029)
* fix(core): ServiceManager.cs - ToScmStartType coerces AutomaticDelayedStart but not Unknown, sending dwStartType=0 (SERVICE_BOOT_START) to the SCM (#5031)
* fix(infra): DapperExecutor.cs - BeginTransaction/BeginTransactionAsync are the only members without the Busy/Locked retry policy; transaction acquisition fails on the first SQLITE_BUSY the class remarks promise to ride out (#5007)
* fix(desktop,manager): SplashWindow.xaml (Servy + Manager) - AllowsTransparency=True on a fully opaque window adds layered-window overhead for nothing (#4841)
* fix(cli): ExportServiceCommand.cs - createdByUs length heuristic deletes a pre-existing empty file on write failure (residual of #2039) (#5000)
* fix(psm1): Servy.psm1 / EnvironmentVariablesValidator.cs - the module's EnvVars pre-validation regex rejects keys with spaces and multi-space separators that the CLI's authoritative validator accepts (#5012)
* fix(notifications): Write-ServyLog.ps1 - retention pruning glob ${baseName}_*${ext} matches sibling live logs and their rotations, deleting files it does not own (#4994)
* fix(setup): setup/servy.iss - uninstall leaves HKLM\Software\Servy (AddedToPath marker) behind; the key is written but never deleted (#4779)
* fix(setup): setup/servy.iss - ShouldAddCurrentUser compares the localized account name to 'SYSTEM' while claiming to replicate the C# SID comparison (#4781)
* fix(setup): setup/servy.iss - x64 and arm64 installers share {autopf}\Servy but have different AppIds; on ARM64 both install side-by-side and uninstalling one breaks the other (#4990)
* fix(setup): tools-config.ps1 - Resolve-Tool validates paths with bare Test-Path: bracketed paths fail as wildcards and a directory passes as a tool (#4997)
* fix: Format-SourceHygiene.ps1 - Set-Content -Encoding UTF8 emits a BOM on PowerShell 5.1, re-introducing what #4944/#4966 cleaned (11 of 21 .github files now BOM'd, was 2) (#5033)
* ci(resolve-version/action.yml): latest-release API fallback is a single-shot Invoke-RestMethod; one transient API error fails the job with a misleading 'no tag' message (residual of the #3635 class) (#4956)
* ci(download-with-retry/action): negative max_retries yields zero attempts and a silently successful step (boundary residual of the #4663 fix) (#4953)
* ci(download-with-retry/action.yml): every failure is retried and logged as 'Transient', including permanent 404/403s (sibling of the #1384 class) (#4954)
* ci(bump-version.yml): pushes to main/net48 via single-shot Invoke-Git push while dot-sourcing the Invoke-PushWithRetry helper its three sibling workflows use for exactly this race (#4959)
* ci(sbom.yml): generate-sbom.ps1 - BaseVersion is unvalidated (siblings publish.ps1/publish-sc.ps1 call Assert-ServyVersion); a malformed value is stamped silently into the published SBOM (#4984)
* ci(servy.json): setup/scoop/servy.json - description drifted from the README feature sentence: 'CPU affinity' is missing (autoupdate never rewrites the description) (#4987)
* chore: various robustness, security, inconsistency and code quality fixes

### Downloads
* [servy-9.2-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-arm64-installer.exe) - 70.65 MB
* [servy-9.2-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-arm64-portable.7z) - 71.93 MB
* [servy-9.2-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-net48-sbom.xml) - 0.03 MB
* [servy-9.2-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-net48-x64-installer.exe) - 4.33 MB
* [servy-9.2-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-net48-x64-portable.7z) - 2.08 MB
* [servy-9.2-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-sbom.xml) - 0.04 MB
* [servy-9.2-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-x64-installer.exe) - 76.72 MB
* [servy-9.2-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.2/servy-9.2-x64-portable.7z) - 74.58 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.2.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.2.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.1...v9.2

## [Servy 9.1](https://github.com/aelassas/servy/releases/tag/v9.1)

**Date:** 2026-08-07 | **Tag:** [`v9.1`](https://github.com/aelassas/servy/tree/v9.1)

* feat(desktop): add recovery action help button (#4828)
* fix(cli): Servy.CLI.dll flagged by ESET Server Security (#5024)
* fix(core): AffinityHelper.cs - hex affinity masks skip the processor-bounds check the range/list forms enforce; invalid masks pass validation and silently fail at runtime (#4788)
* fix(core): AffinityHelper.cs - both 'start < 0' and 'core < 0' guards are provably unreachable: the '-' split consumes every minus sign before parsing (#4789)
* fix(core): HandleHelper.cs - 'match.Success' is always true for matches enumerated from Regex.Matches; the term is provably constant (#4792)
* fix(core): ProcessHelper.cs - GetProcessTree's TryGetValue-miss continue is provably unreachable: both enqueue sites record the start time first (#4794)
* fix(core): ProcessKiller.cs - CriticalSystemProcesses protects the Hyper-V management services but not the per-VM worker processes (vmwp, vmmem) (#4799)
* fix(restarter): Servy.Restarter Program.cs - logs 'Successfully restarted service' and exits 0 when the service does not exist in the SCM (void RestartService hides its vanished-service clean returns) (#4893)
* fix(desktop,manager): app.manifest (Servy + Manager) - no DPI-awareness declaration; both WPF apps blur on mixed-DPI monitor setups (#4842)
* fix(manager): DependenciesView.xaml - five DataTriggers bind 'IsCycle' but the model property is 'IsCyclic', so all cycle visuals are dead (#4816)
* fix(manager): LogTailer.cs - flush-torn handling still leaks a truncated line through the threshold flush and replays published lines on exception-reopen (residual of #4084/#3302) (#4867)
* fix(setup/servy.iss): SetupAppRunningError says '%n%Please', so the dialog renders a literal '%' and loses the blank line (#4778)
* fix(setup/servy.iss): task XMLs declare UTF-8 but are saved with ANSI SaveStringsToFile; a non-ASCII install path corrupts them (#4780)
* fix(license): handle64.exe / handle64a.exe - Sysinternals binaries committed and redistributed in four projects with no attribution, version record, or redistribution license (#4756)
* ci(security.yml): .gitleaks.toml - allowlist-only config without [extend] replaces the default ruleset, so the CI secret scan runs with zero rules (#4749)
* chore: various robustness, security, inconsistency and code quality fixes

### Downloads
* [servy-9.1-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-arm64-installer.exe) - 76.21 MB
* [servy-9.1-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-arm64-portable.7z) - 77.56 MB
* [servy-9.1-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-net48-sbom.xml) - 0.03 MB
* [servy-9.1-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-net48-x64-installer.exe) - 4.34 MB
* [servy-9.1-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-net48-x64-portable.7z) - 2.08 MB
* [servy-9.1-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-sbom.xml) - 0.04 MB
* [servy-9.1-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-x64-installer.exe) - 82.25 MB
* [servy-9.1-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.1/servy-9.1-x64-portable.7z) - 80.12 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.1.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.1.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v9.0...v9.1

## [Servy 9.0](https://github.com/aelassas/servy/releases/tag/v9.0)

**Date:** 2026-08-04 | **Tag:** [`v9.0`](https://github.com/aelassas/servy/tree/v9.0)

* fix(core): ServiceValidationRules.cs - the shared validator hardcodes the 12 [ServicePath] fields that the CLI-import and service-startup validators reflect over, so a new path property is silently unvalidated for the Manager and desktop app (#4401)
* fix(core): AppFoldersHelperTests.cs / AppFoldersHelper.cs - EnsureFolders_ValidPaths looks temp-dir scoped but EnsureFolders unconditionally re-ACLs the real C:\ProgramData\Servy vault plus its recovery and logs folders (#4491)
* fix(core): InstallServiceOptions.cs (Core) - HeartbeatUrl and its two companions omit the 'Only used when EnableHealthMonitoring is true' caveat their five siblings carry, and the gate silently drops every ping (#4498)
* fix(core): NativeMethodsHelpers.cs / NativeMethodsHelpersTests.cs - AtomicSecureMove guards with IsNullOrWhiteSpace but its message says 'null or empty' and neither theory has a whitespace row; ValidateCredentials in the same file does all three correctly (#4506)
* fix(core): ServiceDependenciesValidator.cs - Validate emits one error per duplicate occurrence while Parse de-duplicates the same token stream (#4513)
* fix(core): SecurityHelper.cs - the breakInheritance:true non-admin fallback cannot fall back: both downstream catch filters require !breakInheritance (#4556)
* fix(core): EventLogService.cs - a whitespace-only sourceName disables both provider filters and skips the allowlist (IsNullOrWhiteSpace at line 55 vs IsNullOrEmpty at line 130) (#4561)
* fix(core): IServiceManager.cs / ServiceManager.cs - GetDependencies checks cancellation before its argument guard, so the documented ArgumentException becomes an OperationCanceledException; its three sibling reads do the opposite (#4564)
* fix(core): SafeWinProcessHandle.cs - DangerousGetHandle hides the non-virtual base member with 'new', so the documented "IntPtr.Zero when closed" guarantee is bypassed through any base-typed reference (#4640)
* fix(manager): PerformanceViewModel.cs - AddPoint takes both the history queue and the MetricType that already selects it; a mismatched pair compiles and silently renders the wrong graph (#4374)
* fix(manager): MainViewModel.cs (Manager) - five minor items: ServiceCommands setter (null guard / notification / field placement), ServicesView private set, Refresh() naming, cursor reset on early returns, no disposed guard on CreateAndStartTimer (#4369)
* fix(manager): ServiceRowViewModel.cs - ConfigureCommand is the only one of the ten row commands built without the shared CanExecuteServiceCommand predicate (#4594)
* fix(cli): BaseCommand.cs - a failed service operation with a blank OperationResult.ErrorMessage logs nothing at all; the #3387 fix hardened only the user-facing path (residual) (#4701)
* ci(publish.yml): $env:SEVEN_ZIP assignment in the install step is a no-op; only the GITHUB_ENV export on the next line reaches the packaging step (#4664)
* ci(publish.yml): setup/servy.iss and setup/servy-arm64.iss are 575 of 582 lines identical; the 7 differing lines are all expressible with an Inno /DArch define, which both callers already use for /DMyAppVersion (#4688)
* ci(dependabot.yml): schedule.interval is inert while open-pull-requests-limit is 0, so the nuget/github-actions daily-vs-weekly split implies a cadence difference that does not exist (#4662)
* ci(scoop.yml): the Extras branch probe is wrapped in Invoke-Git, which exits on non-zero; 'rev-parse --verify --quiet' always exits 1 on a fresh clone, so run_extras_pr:true can never succeed (#4667)
* ci(changelog.yml): 'git add' runs before the porcelain check, so the following 'git diff --staged' else branch is unreachable; choco.yml and bump-version.yml order the same two guards the other way (#4659)
* ci(wiki.yml): the 'workspace files are present' guard uses 'ls -A .', which always lists .git after actions/checkout, so the empty/inaccessible branch is unreachable (#4678)
* ci(security.yml): the concurrency group falls back to github.sha for push/schedule/dispatch, making it unique per run and inert; all five sibling workflows key on github.ref (residual of #1098) (#4673)
* ci(download-with-retry/action.yml): output_path is run through ExpandString, which evaluates $(...) subexpressions as code; no caller uses the environment-variable expansion it was added for (#4657)
* chore: various robustness, security, inconsistency and code quality fixes

### Downloads
* [servy-9.0-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-arm64-installer.exe) - 76.19 MB
* [servy-9.0-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-arm64-portable.7z) - 77.53 MB
* [servy-9.0-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-net48-sbom.xml) - 0.03 MB
* [servy-9.0-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-net48-x64-installer.exe) - 4.31 MB
* [servy-9.0-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-net48-x64-portable.7z) - 2.07 MB
* [servy-9.0-sbom.xml](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-sbom.xml) - 0.04 MB
* [servy-9.0-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-x64-installer.exe) - 82.24 MB
* [servy-9.0-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v9.0/servy-9.0-x64-portable.7z) - 80.11 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v9.0.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v9.0.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.9...v9.0

## [Servy 8.9](https://github.com/aelassas/servy/releases/tag/v8.9)

**Date:** 2026-07-30 | **Tag:** [`v8.9`](https://github.com/aelassas/servy/tree/v8.9)

* fix(core): JsonServiceSerializer.cs - FormatLineInfo casts the exception to IJsonLineInfo, which no Newtonsoft exception implements, so JSON parse errors never report line/position (#4459)
* fix(core): ServiceControllerWrapper.cs - the 'if (deps != null)' guard in BuildDependencyTree's disposal finally is provably always true (#4460)
* fix(core): ServiceDtoImportValidator.cs - the manual CR/LF strip duplicates Logger's central SanitizeToSingleLine, and renders the same name differently from every other log line (#4463)
* fix(service): ProcessLauncher.cs - three provably-always-true path-emptiness terms at lines 205, 239 and 249, already folded into psi.RedirectStandardOutput/Error at 148-149 (#4404)
* fix(ui): AppBootstrapper.cs - critical-configuration failure tells operators to check an appsettings.json file that no app ships (#4437)
* fix(desktop): MainViewModel.cs (Servy) - three minor items: ManagerCommand is the only busy-block command without the !IsBusy guard, LoadServiceConfiguration missed the #3858 Async rename, trailing whitespace at 915 (#4447)
* fix(desktop,manager): DesignTimeAppConfig.cs / DesignTimeMocks.cs / DesignTimeServiceCommands.cs - the five design-time stand-ins follow four different implementation and documentation conventions (#4440)
* fix(manager): ConsoleViewModel.cs - t.IsFaulted is provably always true inside a TaskContinuationOptions.OnlyOnFaulted continuation (#4347)
* fix(manager): ConsoleViewModel.cs - ConsoleSearchText setter lacks the equality guard every sibling setter uses; a no-op write cancels the in-flight debounce and re-filters the whole buffer (#4349)
* fix(manager): Console/DependenciesViewModel.cs - SetPidText runs on every monitoring tick, defeating the change-detection branch immediately above it (#4353)
* fix(manager): MainViewModel.cs (Manager) - Select All raises HasSelectedServices once per row; the _isUpdatingSelectAll guard covers UpdateSelectAllState but not the notification (O(N²)) (#4367)
* fix(manager): PerformanceViewModel.cs - AddPoint's two 'valueHistory.Count > 0' guards (319, 361) are provably always true after the unconditional Enqueue at 311 (#4373)
* fix(cli): UninstallServiceCommand.cs - when the SCM service is already gone, the pipeline fails before onSuccess, so the repository row can never be cleaned from the CLI (#4235)
* fix(cli): Program.cs (Servy.CLI) - status/export still run the full runtime bootstrap (wrapper-exe extraction, event source, DB init); a corrupt servy.db breaks even 'status' (follow-up to #1760) (#4242)
* fix: linker.shared.xml - three trimmer roots preserve capabilities the trimmed projects do not have (Claims unused, FileSystemWatcher only in an untrimmed project, no STA code at all) (#4445)
* ci: resolve-version/action.yml - unused step 'id: resolve' left over from the removed outputs block (#2832) (#4172)
* ci: bump-version.yml - 'update-index --chmod=+x bump-version.ps1' is a no-op (mode already 100755, and Windows execution never needs it) (#4174)
* ci: loc.yml - badge deploy lacks force_orphan, so the loc branch accumulates one junk commit per push to main forever (#4177)
* ci: scoop.yml - step env re-maps HASH/VERSION to themselves; sibling Extras step proves the mapping is unnecessary (#4191)
* ci: bump-version.ps1 - no -DryRun preview mode, unlike sibling bump-runtime.ps1 (#4202)

### Downloads
* [servy-8.9-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-arm64-installer.exe) - 76.19 MB
* [servy-8.9-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-arm64-portable.7z) - 77.51 MB
* [servy-8.9-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-net48-sbom.xml) - 0.03 MB
* [servy-8.9-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-net48-x64-installer.exe) - 4.31 MB
* [servy-8.9-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-net48-x64-portable.7z) - 2.07 MB
* [servy-8.9-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-sbom.xml) - 0.04 MB
* [servy-8.9-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-x64-installer.exe) - 82.22 MB
* [servy-8.9-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.9/servy-8.9-x64-portable.7z) - 80.10 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v8.9.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v8.9.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.8...v8.9

## [Servy 8.8](https://github.com/aelassas/servy/releases/tag/v8.8)

**Date:** 2026-07-29 | **Tag:** [`v8.8`](https://github.com/aelassas/servy/tree/v8.8)

* feat: allow configuring CPU affinity in service definitions (#4436)
* feat: Add ARM64 architecture support to WinGet, Chocolatey and Scoop (#4199,#4206)
* fix(core): ResourceHelper.cs - CopyEmbeddedResource generic catch logs OperationCanceledException as 'Failed to copy' Error and swallows the cancellation (post-#3222) (#4331)
* fix(core): ServiceHelper.cs - StartServices/StopServices catch OperationCanceledException from the wait loops as a service failure (mislogged Error; last-service cancel throws AggregateException not OCE) (#4332)
* fix(core): ImportGuard.cs / ServiceDtoImportValidator.cs - the same MaxConfigFileSizeBytes rejection is logged as Error in one half of the import guard and Warn in the other (#4419)
* fix(service): ProcessLauncher.cs - CreateStartInfo documents a null-or-whitespace working-directory fallback but uses ??, so an empty string silently inherits the service's System32 directory (#4405)
* fix(service): ProcessWrapper.cs - SendCtrlC's finally clears the service's Ctrl+C ignore flag instead of restoring it, undoing what OnStart set and StartProcess carefully preserves (#4408)
* fix(service): EnvironmentVariableHelper.cs - a custom variable referencing another whose value holds a system placeholder never resolves it; the class's own \<example\> documents output the engine cannot produce (#4409)
* fix(restarter): ServiceRestarter.cs - stop-phase timeout message says 'No time remaining to stop' although Stop() was already issued; the service is left stopped and never started (residual of #949) (#4388)
* fix(desktop): ServiceConfigurationValidator.cs (Servy vs Manager) - a null DTO is silently swallowed in the desktop validator but reported to the user in the Manager one (#4361)
* fix(desktop): ServiceValidationRules.cs - an empty Confirm password field skips the mismatch check entirely, so an unconfirmed password installs in the desktop app (#4400)
* fix(manager): Manager monitoring ViewModels - shared _isDisposed guard tripped in every Dispose(bool) override makes base.Dispose() skip its cleanup (DispatcherTimer/CTS leak) (#4323)
* fix(manager): ServiceCommands.cs (Manager) - export path is the only GetByNameAsync call site that relies on the implicit decrypt:true default (#4337)
* fix(manager): ServiceCommands.cs (Manager) - ImportConfigAsync silently overwrites an existing service; InstallServiceAsync confirms first (#4341)
* fix(manager): ConsoleViewModel.cs - unchecked 'as' cast on Clone() makes a type mismatch silently clear the console every tick (#4348)
* fix(manager): LogTailer.cs - Dispose nulls OnNewLines but not OnLoopCompleted, though the doc says it detaches event handlers (#4357)
* fix(manager): MonitoringViewModelBase.cs - StartMonitoring has no _isDisposed gate; it rebuilds the timer and CTS on a disposed view model and re-hooks the Tick handler Dispose removed (#4370)
* fix(cli): Helper.cs (Servy.CLI) - TryParseFileType digit guard misses sign-prefixed numerics: '+1' is accepted as Json, '-0' as Xml (#4237)
* fix(cli): InstallServiceOptions.cs - 'Maximum time context in seconds' word salad leaks into user-facing --help; preLaunch/preStop timeout HelpTexts omit their unit (#4238)
* fix(psm1): Servy.psm1 - timeout-kill path leaks WaitForExit's Boolean return into the pipeline (missing [void]) (#4252)
* fix(psm1): Servy.psm1 - HeartbeatUrlTimeoutSeconds help promises 'Set to 0 for unlimited wait' but ValidateRange(2,30) rejects 0 (#4253)
* ci: changelog.yml - [datetime]::Parse converts the Z-suffixed published_at to runner-local time; release dates shift by a day on non-UTC runners (#4268)
* chore(deps): update dependencies
* chore: various robustness, security, inconsistency and code quality fixes

### Downloads
* [servy-8.8-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-arm64-installer.exe) - 76.22 MB
* [servy-8.8-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-arm64-portable.7z) - 77.62 MB
* [servy-8.8-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-net48-sbom.xml) - 0.03 MB
* [servy-8.8-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-net48-x64-installer.exe) - 4.33 MB
* [servy-8.8-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-net48-x64-portable.7z) - 2.07 MB
* [servy-8.8-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-sbom.xml) - 0.04 MB
* [servy-8.8-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-x64-installer.exe) - 82.26 MB
* [servy-8.8-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.8/servy-8.8-x64-portable.7z) - 80.13 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v8.8.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v8.8.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.7...v8.8

## [Servy 8.7](https://github.com/aelassas/servy/releases/tag/v8.7)

**Date:** 2026-07-21 | **Tag:** [`v8.7`](https://github.com/aelassas/servy/tree/v8.7)

* feat: add External Heartbeat Ping URL (#2700)
* fix(service): move constructor guard clauses outside try-catch to prevent premature runner crash
* fix(service): wrap masking regex value patterns in atomic groups to eliminate ReDoS timeouts
* fix(service): move state cleanup inside the lock boundary to eliminate telemetry snapshot sync races
* fix(ui): BulkObservableCollectionTests.cs - TrimToSize_NonListImplementation_UsesManualLoop never reaches the manual-loop branch: every ObservableCollection ctor copies into a List\<T\> (#3129)

### Downloads
* [servy-8.7-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-arm64-installer.exe) - 76.23 MB
* [servy-8.7-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-arm64-portable.7z) - 77.58 MB
* [servy-8.7-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-net48-sbom.xml) - 0.03 MB
* [servy-8.7-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-net48-x64-installer.exe) - 4.32 MB
* [servy-8.7-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-net48-x64-portable.7z) - 2.06 MB
* [servy-8.7-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-sbom.xml) - 0.04 MB
* [servy-8.7-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-x64-installer.exe) - 82.26 MB
* [servy-8.7-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.7/servy-8.7-x64-portable.7z) - 80.13 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v8.7.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v8.7.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.6...v8.7

## [Servy 8.6](https://github.com/aelassas/servy/releases/tag/v8.6)

**Date:** 2026-07-12 | **Tag:** [`v8.6`](https://github.com/aelassas/servy/tree/v8.6)

* fix(core): separate atomic and progressive creation paths to preserve inheritance when breakInheritance is false (#3896)
* fix(manager): prevent tab switching from prematurely freezing search commands
* chore(deps): update dependencies

### Downloads
* [servy-8.6-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-arm64-installer.exe) - 76.02 MB
* [servy-8.6-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-arm64-portable.7z) - 77.40 MB
* [servy-8.6-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-net48-sbom.xml) - 0.03 MB
* [servy-8.6-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-net48-x64-installer.exe) - 4.32 MB
* [servy-8.6-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-net48-x64-portable.7z) - 2.06 MB
* [servy-8.6-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-sbom.xml) - 0.04 MB
* [servy-8.6-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-x64-installer.exe) - 82.02 MB
* [servy-8.6-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.6/servy-8.6-x64-portable.7z) - 79.91 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v8.6.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v8.6.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.5...v8.6

## [Servy 8.5](https://github.com/aelassas/servy/releases/tag/v8.5)

**Date:** 2026-06-28 | **Tag:** [`v8.5`](https://github.com/aelassas/servy/tree/v8.5)

Servy 8.5 focuses on stability, security, and maintainability, with a large number of fixes across all components and full native support for ARM64. The full changelog is available below.

### Full Changelog
<details>
  <summary>Click to expand release notes!</summary>

* feat: provide ARM64 binaries (#2243)
* fix: Wrapper executable not found (#4134)
* fix(core): XmlServiceValidator.TryValidate / JsonServiceValidator.TryValidate - Compares string.Length (chars) against MaxConfigFileSizeBytes (bytes), allowing 2-3x oversized payloads with multibyte UTF-8 content (#1441)
* fix(core): AppConfig.cs - Doc comment references non-existent constant 'MaxBulkOperationParallelism' (actual is 'DefaultMaxBulkOperationParallelism') (#1445)
* fix(core): AppConfig.cs - MaxPreLaunchRetryAttempts = int.MaxValue is inconsistent with bounded MaxMaxRestartAttempts (100_000); allows unbounded retry loops (#1446)
* fix(core): AppConfig.cs - Confusingly similar names: DefaultStopTimeout (5s) vs DefaultServiceStopTimeoutSeconds (60s) (#1448)
* fix(core): ProcessKiller.cs - parentProcess.WaitForExit return value ignored; inconsistent with KillProcessTree/WalkAndKillChildren which log on timeout (#1449)
* fix(core): ResourceHelper.cs - ShouldCopyResource XML doc lists 'targetFileName' as out parameter, but the actual signature has no such parameter (#1453)
* fix(core): Helper.IsServiceNameValid - missing length check inconsistent with ServiceValidationRules.Validate (allows long names through start/stop/uninstall paths) (#1457)
* fix(core): Logger.FormatException - 'truncation to LoggerMaxFormattedExceptionLength' overshoots by 14+ chars (writes '... [truncated]' AFTER setting Length) (#1458)
* fix(core): AppConfig.cs - Static constructor invariant check between two const ints is dead code (compile-time folded) (#1460)
* fix(core): ServiceHelper.CalculateStopTimeout - Math.Max(total, floor) is always 'total' (dead floor guard) (#1462)
* fix(core): Logger.Log() - log entry timestamps reuse '_useLocalTimeForRotation' flag, conflating rotation policy with log formatting (#1464)
* fix(core): Helper.Quote() - whitespace-only inputs are coerced to empty quotes; literal-whitespace arguments cannot be passed (#1465)
* fix(core): SecureData.Encrypt - plainBytes allocated outside try, not zeroed on early failure (Aes.Create / aes.Key throws) (#1488)
* fix(core): StringHelper.cs - unused 'using System.Text.RegularExpressions' import (#1490)
* fix(core): ProtectedKeyProvider.cs - defensive 'encrypted is null' branch throws FileNotFoundException with a 'failed to read' message (#1501)
* fix(core): ServiceHelper.StartServices - Math.Max(startTimeout, DefaultServiceStartTimeoutSeconds) is dead floor (same family as #1462) (#1502)
* fix(core): SecureData.Decrypt - 'Returning original input' log message contradicts the immediately-thrown SecureDataIntegrityException (#1509)
* fix(core): ProtectedKeyProvider.GetOrGenerate - inconsistent retry backoff between IOException (exponential) and UnauthorizedAccessException (fixed 100ms) (#1512)
* fix(core): AppConfig.AllowLegacyV1Decryption - documented as a runtime migration toggle but is a static-readonly hard-coded false (no runtime override) (#1517)
* fix(core): AppConfig.ResolveExe - XML doc claims it throws FileNotFoundException but the implementation never throws (#1518)
* fix(core): Helper.WriteFileAtomic / WriteFileAtomicCore - duplicated 'retries = 3' and '100ms backoff' magic numbers across sync and async (#1522)
* fix(core): AppConfig.cs - TargetFramework field throws unconditionally even though it is only consumed inside #if DEBUG blocks (#1525)
* fix(core): SecureData.Decrypt - legacy fallback path emits two redundant 'returning as plaintext' warnings on a single decrypt failure (#1526)
* fix(core): ProcessKiller.KillParentProcesses - parent Process handle opened twice (once for StartTime, then re-opened to Kill) (#1527)
* fix(core): ProcessKiller.WalkAndKillChildren / KillParentProcesses - generic Logger.Warn drops the Exception (no stack), inconsistent with Logger.Error sites in the same file (#1528)
* fix(core): StringHelper.cs - XML doc cref points to wrong namespace 'Servy.Core.Security.EnvironmentVariableParser' (#1534)
* fix(core): ServiceValidationRules.Validate - service-dependency errors are joined into one Errors entry while every other check adds individual strings (#1547)
* fix(core): RotatingStreamWriter.EnforceMaxRotations - 'consecutiveDeletionFailures >= 10' threshold duplicated as a magic literal across the enumerate-failure and delete-failure paths (#1555)
* fix(core): RotatingStreamWriter.TripCircuitBreaker - 'CooldownMs / 60000' inline magic number for ms->minutes conversion in error message (same family as #1549) (#1556)
* fix(core): Logger.cs fallback log entries - inconsistent timestamp format vs. main log (no TZ marker) (#1559)
* fix(core): NativeMethods.ValidateCredentials - 'if (username.Contains("\\"))' is dead-conditional after regex pre-check, plus dead initialisations of 'domain'/'user' (#1563)
* fix(core): NativeMethods.ValidateCredentials - generic catch wraps Exception in SecurityException without preserving inner exception (#1575)
* fix(core): ProcessHelper.ResolvePath - throws InvalidOperationException but IProcessHelper XML doc declares ArgumentException (#1583)
* fix(core): Servy.Core Helper.IsValidPath / Helper.CreateParentDirectory - bare 'catch { return false; }' silently swallows IO/Access errors with no telemetry (same family as #1519) (#1586)
* fix(core): ServiceDependenciesValidator.Validate - error message '[ServiceDependencies] Invalid service name...' hardcoded in English; inconsistent with localized Strings.Msg_* in sibling validators (#1592)
* fix(core): XmlServiceValidator vs JsonServiceValidator - asymmetric parse-failure logging and inconsistent error wording across symmetric API pair (#1595)
* fix(core): ServiceDto.cs - ShouldSerialize methods redundant for properties already marked [JsonIgnore] + [XmlIgnore] (#1597)
* fix(core): SecureData ctor - second HKDF.DeriveKey throw leaves _v2EncryptionKey unzeroed in half-constructed instance (#1599)
* fix(core): ServiceValidationRules.Validate - Description-too-long uses Warnings while every other length check uses Errors (#1600)
* fix(core): ServiceValidationRules.Validate - paramFields length error doesn't identify which of 6 parameters exceeded the limit (#1601)
* fix(core): AppConfig.RecoverySchedulingDelay - missing 'Ms' suffix on a milliseconds constant, inconsistent with every other Ms-valued constant (#1603)
* fix(core): ServiceManager.InstallServiceAsync - Math.Max(total, floor) dead floor on totalWaitTime (same family as #1462) (#1604)
* fix(core): ServiceManager.StartServiceAsync - Math.Max(timeout, floor) dead floor (same family as #1462) (#1605)
* fix(core): ServiceManager.InstallServiceAsync - DeleteService rollback return value ignored on pre-shutdown/delayed-autostart failure (#1606)
* fix(core): ServiceManager.UninstallServiceAsync - ControlService(STOP) return value ignored, masking SCM stop-command failures (#1607)
* fix(core): EventLogLogger.SetIsEventLogEnabled - non-atomic _eventLog.Dispose()+null sequence racing with concurrent WriteEntry causes ObjectDisposedException (#1615)
* fix(core): ResourceHelper.CopyEmbeddedResource - returns success even when StartServices throws in finally; caller cannot detect stopped-and-not-restarted services (#1616)
* fix(core): Servy.psm1 / AppConfig.cs - 'SERVY_PASSWORD' env var name duplicated as a string literal in PowerShell and C# (same family as #1396) (#1631)
* fix(core): HandleHelper.GetProcessesUsingFile - unbounded WaitForExit() after a failed Kill can hang the caller indefinitely (#1634)
* fix(core): EventLogReader.MapToDto - garbled XML doc comment 'as as local on this OS' (duplicate 'as') (#1635)
* fix(core): EventLogReader.ParseLevel - Critical (1) silently collapsed to Error with no diagnostic (#1636)
* fix(core): NativeMethods.AtomicSecureMove - ERROR_NOT_SAME_DEVICE (0x11) inline magic number; Errors.cs is the central location (#1637)
* fix(core): NativeMethods.GetFileIdentity - 4KB prefix-digest false-negatives on files with identical headers (e.g. rotated logs with same log prologue) (#1638)
* fix(core): ProcessKiller.KillChildren - bypasses ancestor protection; descendants matching the Servy process chain can be killed (#1639)
* fix(core): ProcessKiller - '.exe' stripping logic duplicated three times with subtle skip in KillProcessesUsingFile (#1640)
* fix(core): EnvironmentVariableParser / EnvironmentVariablesValidator - delimiter array { ';', '\r', '\n' } duplicated between parser and validator (#1642)
* fix(core): ServiceControllerWrapper.BuildDependencyTree - ServicesDependedOn[] disposed twice on happy path (loop + finally) (#1643)
* fix(core): XmlServiceValidator.TryValidate / JsonServiceValidator.TryValidate - 90% identical logic; only parser differs (#1645)
* fix(core): ProtectedKeyProvider - 'try { EventLog.WriteEntry... } catch (Exception) { Logger.Debug... }' block duplicated 3 times (#1646)
* fix(core): LoggerConfigurator.ConfigureFromAppSettings - inconsistent warning logging: LogLevel parse failure warns, every other field silently falls back (#1650)
* fix(core): Helper.IsRunningUnderXunit - public static method with zero callers in src/ and tests/ (dead code) (#1655)
* fix(core): ProcessKiller.KillParentProcesses - hardcoded '2' for PID-reuse tolerance instead of AppConfig.PidReuseToleranceSeconds (inconsistent with line 122 in same file) (#1659)
* fix(core): ResourceHelper.CopyEmbeddedResource - currentResourceName / currentTargetPath locals assigned but never read (dead variables) (#1660)
* fix(core): HandleHelper.GetProcessesUsingFile - inline magic 2000ms drain timeout inconsistent with AppConfig.HandleExeTimeoutMs/HandleExeRegexTimeout used in the same method (#1662)
* fix(core): ServiceDtoHelper.ApplyDefaults - name and XML doc hide that RunAsLocalSystem/UserAccount/Password are unconditionally overwritten (hidden side-effect) (#1663)
* fix(core): ValidationResult.IsValid - contradicts its own XML doc: returns false on any Warning even though docs state warnings 'may not block the operation' (#1664)
* fix(core): Logger.cs - dead null-conditional access on message after earlier null-empty guard (#1665)
* fix(core): ProtectedKeyProvider.cs - Migration warning logs use inconsistent EventIds across file log and Windows Event Log (#1666)
* fix(core): AppConfig.cs - MaxConfigFileSizeBytes recomputes the MB-to-bytes factor instead of using BytesInMegabyte (#1667)
* fix(core): AppConfig.cs - leftover '// MaxConsoleMaxLines already exists in AppConfig' placeholder comment (#1668)
* fix(core): ServiceManager.cs - delayed auto-start rollback doesn't check DeleteService return value (inconsistent with pre-shutdown rollback) (#1685)
* fix(core): Helper.cs - WriteFileAtomicCore async retry loop missing CancellationToken check that the sync version has (#1695)
* fix(core): ProtectedKeyProvider.cs - multi-process race during first run can produce divergent keys (#1701)
* fix(core): ProcessKiller.cs - KillProcessTreeAndParents(string) aborts all kills if any Process.ProcessName access throws Win32Exception (#1705)
* fix(core): ProcessKiller.cs - KillChildren skips PID-reuse identity check on first-level children (parentStartTime = DateTime.MinValue) (#1706)
* fix(core): NativeMethods.cs - class-wide [ExcludeFromCodeCoverage] hides coverage for ValidateCredentials/AtomicSecureMove/GetFileIdentity logic (#1710)
* fix(core): Helper.cs - EscapeArgs and EscapeBackslashes are ~90% duplicate; extract a shared core (#1712)
* fix(core): Logger.cs - FormatException truncation skips closing brackets, leaving unmatched [Inner -> markers (#1716)
* fix(core): Logger.cs - _initFallbackWriteCount / _logFallbackWriteCount never reset; long-running services go silent forever after 10 lifetime failures (#1717)
* fix(core): SecureData.cs - DecryptV2 HMAC failures bypass Logger.Error in catch filter (#1723)
* fix(core): HandleHelper.cs - GetProcessesUsingFile ignores handle.exe ExitCode; non-zero exits silently yield an empty list (#1726)
* fix(core): AppConfig.cs - hardcoded Version string '8.5' duplicates Servy.Core.csproj Version/AssemblyVersion and will drift after release bumps (#1732)
* fix(core): Logger.cs - log timestamp format 'yyyy-MM-dd HH:mm:ss' lacks milliseconds; events within same second cannot be ordered (#1736)
* fix(core): ServiceValidationRules.cs - duplicate Name-length check is unreachable dead code (#1737)
* fix(core): AppConfig.cs - static-ctor invariant check throws TypeInitializationException; better expressed as a unit test (#1739)
* fix(core): Helper.cs - NormalizePath trims drive-root backslash ('C:\' → 'C:'), changing semantics, and ignores AltDirectorySeparatorChar (#1744)
* fix(core): HandleHelper.cs - RegexMatchTimeoutException is swallowed, returning silent partial process list (#1745)
* fix(core): Helpers/ServiceHelper.cs - GetRunningServyServices enumerates SCM and registry twice (#1751)
* fix(core): ProcessKiller.cs - KillProcessTreeAndParents(string) duplicates work by calling Process.GetProcesses() after already building a Toolhelp32 snapshot (#1753)
* fix(core): EventLogService.cs / EventLogReader.cs - Error filter silently includes Critical events while comment claims they are collapsed (#1754)
* fix(core): [wiki] Security - Subdirectory list mentions a 'recovery' folder that the code never creates (#1755)
* fix(core): ResourceHelper.cs - GetHostProcessLastWriteTimeUTC logs Debug on dual probe failure, silently disabling resource re-extraction (#1759)
* fix(core): ServiceHelper.cs - StartServices timeout formula is inconsistent with CalculateStopTimeout; should be extracted into a symmetric helper (#1763)
* fix(core): ProcessHelper.cs - GetProcessTree has no parent-PID start-time check; metrics can include unrelated descendants of recycled PIDs (#1770)
* fix(core): EventLogLogger.cs - SourceExists matches ALL logs; existing 'Servy' source in a different log silently redirects events away from Application (#1773)
* fix(core): ServiceDtoImportValidator.cs - TException=Exception in both JSON/XML subclasses makes the catch-all unreachable and erases the intended parser-vs-unexpected error split (#1784)
* fix(core): Helper.cs / SecurityHelper.cs - duplicate, divergent reserved Windows device-name lists (#1798)
* fix(core): Helper.cs - HasAncestorReparsePoint throws NullReferenceException when passed a root-drive path (#1799)
* fix(core): NativeMethodsHelpers.cs - PrefixDigest embeds fs.Length, causing false-positive rotation detection on every poll for actively growing logs on FAT32/SMB (#1806)
* fix(core): ProtectedKeyProvider.cs - AbandonedMutexException is not caught; service fails to start after any process is killed while holding the key-generation mutex (#1808)
* fix(core): ProcessHelper.cs - GetProcessTree leaks Win32Exception from Process.StartTime, crashing metrics collection on permission-denied process queries (#1813)
* fix(core): ResourceHelper.cs - CopyEmbeddedResource logs 'successfully copied' in the restart-failure branch even when the copy itself was aborted by TerminateBlockingProcesses (#1817)
* fix(core): Service.cs - Stop is the only virtual public method; Start/Restart/Install/Uninstall asymmetrically sealed (#1818)
* fix(core): Helper.cs - IsServiceNameValid uses Msg_ServiceNameContainsTrailingWhitespace for both leading AND trailing whitespace (#1819)
* fix(core): ServiceManager.cs - InstallServiceAsync calls GetByNameAsync with decrypt:true but only reads Pid and PreviousStopTimeout; credentials are never used (preserveExistingCredentials:false) (#1820)
* fix(core): Helper.cs - WriteFileAtomic / WriteFileAtomicCore swallow retry exceptions silently; root cause is lost when retries are exhausted (#1821)
* fix(core): ServiceManager.cs - InstallServiceAsync leaves a partially-installed SCM service if SetServiceDescription or UpsertAsync throws after CreateService succeeds (no rollback) (#1823)
* fix(core): InstallServiceOptions.cs - three booleans typed as bool? (EnableConsoleUI, RecoveryOnCleanExit, PreStopLogAsError) while the other six are bool, with no documented reason (#1824)
* fix(core): IServiceRepository.cs - UpsertBatchAsync xmldoc claims 'NOT executed within an atomic transaction', but implementation wraps the batch in BeginTransaction/Commit (#1826)
* fix(core): ServiceControllerWrapper.cs - '(Unavailable)' / '(Access Denied)' display-name suffixes are hardcoded English, shown directly in the Manager dependency tree (#1828)
* fix(core): Helper.cs - HasAncestorReparsePoint silently returns false when target's immediate parent doesn't exist, bypassing reparse-point security guard (#1829)
* fix(core): ImportServiceCommand.cs - \?\UNC\ resolved-path prefix bypasses the post-handle UNC guard (#1837)
* fix(core): ExportServiceCommand.cs - UNC exfiltration guards do not cover subst / DefineDosDevice mappings to remote shares (#1838)
* fix(core): ServiceHelper.cs + ServiceManager.cs - three batch-loop call sites pay for unnecessary GetByNameAsync decryption (#1839)
* fix(core): Helper.cs - IsServiceNameValid reserved-name check is bypassed when service name starts with '.' (#1840)
* fix(core): StringHelper.cs - FormatServiceDependencies returns null while sibling FormatEnvironmentVariables always returns non-null, forcing every caller to defend with '?? string.Empty' (#1842)
* fix(core): Helper.cs - IsValidPath uses Path.IsPathRooted, accepts drive-relative paths like '\foo\log.txt' as 'absolute' (#1849)
* fix(core): Helper.cs - GetUniqueTempPath appends 37 chars; near-MAX_PATH destinations throw PathTooLongException on first write (#1850)
* fix(core): ResourceHelper.cs - TerminateBlockingProcesses kills locking processes (and stops Servy services) BEFORE checking the embedded resource exists (#1851)
* fix(core): ProtectedKeyProvider.cs - Global\ Mutex created without explicit DACL; SYSTEM service and user Manager fall into separate Local\ mutexes and can race key generation (#1854)
* fix(core): NativeMethodsHelpers.cs - ValidateCredentials rejects valid service accounts via LOGON32_LOGON_NETWORK when network logon is policy-denied (#1855)
* fix(core): EventLogLogger.cs - ScopedEventLogLogger.CreateScoped loses intermediate scope's prefix when scopes are nested (#1859)
* fix(core): RotatingStreamWriter.cs - disabled-rotation oversize warning is emitted on EVERY write while the circuit breaker is tripped (#1865)
* fix(core): LogTailer.cs - ReadLineAsync called without CancellationToken; tailer can't be cancelled while a slow-network/locked-file read is in flight (#1867)
* fix(core): ProcessKiller.cs - KillParentProcesses recurses UP before verifying the parent's identity; a PID-recycled immediate parent leaks the walk into unrelated ancestors (#1870)
* fix(core): Helper.cs - EscapeArgs xmldoc claims null-or-whitespace input returns empty string, but code only checks IsNullOrEmpty (#1872)
* fix(core): AppConfig.cs / HelpService.cs - Version uses ToString(2), causes false 'update available' prompt when assembly has a Build component (#1874)
* fix(core): ProcessKiller.cs - KillProcessTree reads process.StartTime unguarded; the entire tree kill is silently aborted on access-denied (#1877)
* fix(core): ServiceManager.cs - UpdateServiceConfig always returns true or throws; bool return type hides the contract, caller's '!updated' branch is dead code (#1880)
* fix(core): SecureData.cs - Decrypt xmldoc says 'returns the original cipherText' on failure, but actually throws SecureDataIntegrityException for marked payloads and raw-Base64 with legacy disabled (#1882)
* fix(core): EventLogReader.cs - ParseLevel(0) logs a spurious 'Unknown event log level' warning; level 0 is the documented LogAlways severity (#1890)
* fix(core): IProcessKiller.cs - KillProcessesUsingFile xmldoc states a hardcoded 'C:\Program Files\Sysinternals\handle64.exe' path that no longer matches the implementation (#1891)
* fix(core): EventLogService.cs - provider heuristic filter is dead in wildcard mode; redundant in normal mode (#1893)
* fix(core): ProcessMetrics.cs - RamUsage xmldoc claims 'Private Working Set' but ProcessHelper reads PrivateMemorySize64 (private bytes / commit) (#1894)
* fix(core): ProtectedKeyProvider.cs - SaveProtected compares the current user's SID against BuiltinAdministratorsSid (a group SID), so the guard never matches and the user ACL is always added (#1897)
* fix(core): ResourceHelper.cs - GetHostProcessLastWriteTimeUTC silently returns DateTime.MinValue when MainModule is null (no exception), skipping AppDomain fallback (#1903)
* fix(core): StringHelper.cs - FormatEnvironmentVariables does not escape literal CR/LF in values, breaking round-trip through Parse (#1902)
* fix(core): ProtectedKeyProvider.cs - 'Exponential backoff: 100ms, 200ms, 400ms' comment is misleading; the 400ms sleep never executes (#1904)
* fix(core): NativeMethodsHelpers.cs - ValidateCredentials trims username but not domain; whitespace in DOMAIN\User splits leak into LogonUser (#1905)
* fix(core): ProcessHelper.cs - GetProcessMetrics evicts CPU sample on ArgumentException but not on InvalidOperationException (process-exited mid-call), causing stale baseline after PID reuse (#1914)
* fix(core): Servy.Core/Helpers/StringHelper.cs vs EscapedTokenizer.cs - Escape emits letter sequences \r/\n, but Unescape only recognizes literal CR/LF bytes; CR/LF in env-var values is lost on round-trip (#1920)
* fix(core): RotatingStreamWriter.cs - CloseWriter abandons _writer/_baseStream if Flush throws, leaking handles and wedging future writes/Dispose (#1928)
* fix(core): HandleHelper.cs - 'No matching handles found' English string match is fragile; locale or future Sysinternals rewording silently fails the operation (#1931)
* fix(core): ServiceExporter.cs - ExportJson(file) buffers the full JSON to a string before writing, while ExportXml(file) streams directly (#1932)
* fix(core): StringHelper.cs - NormalizeString silently merges adjacent env vars when a value ends with an unescaped backslash (#1934)
* fix(core): ResourceHelper.cs - CopyEmbeddedResource leaks the embedded resource Stream if the pre-using service-enumeration step throws (#1935)
* fix(core): Helper.cs - IsServiceNameValid calls segment.ToUpperInvariant() before lookup in a case-insensitive HashSet (#1938)
* fix(core): ProcessKiller.cs - WalkAndKillChildren reads child.StartTime without SafeStartTime guard; access-denied throws abort the whole descendant subtree (#1945)
* fix(core): ServiceDto.cs - ShouldSerializeDisplayName missing; null DisplayName appears in exports while sibling Description is suppressed (#1949)
* fix(core): HandleHelper.cs - HandleOutputRegex.IsMatch is not wrapped in try/catch for RegexMatchTimeoutException, while Matches() is (#1953)
* fix(core): AppFoldersHelper.cs - EnsureFolders self-skip compares normalized folder against raw AppConfig.ProgramDataPath (#1955)
* fix(core): EventLogReader.cs - ParseLevel xmldoc claims it 'prevents information loss' but body folds Critical (level 1) into Error (#1956)
* fix(core): ServiceHelper.cs - malformed 'bypasses prevents' xmldoc + asymmetric catch-all error wording between StartServices/StopServices (#1957)
* fix(core): Logger.cs - FormatException leaves unbalanced brackets on truncation (#1959)
* fix(core): RotatingStreamWriter.cs - EnforceMaxRotations orders by local time, ignoring useLocalTimeForRotation (#1960)
* fix(core): RotatingStreamWriter.cs - _consecutiveDeletionFailures incremented/reset outside the lock (#1961)
* fix(core): SecureData.cs - HKDF info parameters allocated per constructor call (#1965)
* fix(core): ProtectedKeyProvider.cs - GenerateRandomBytes can use static RandomNumberGenerator.Fill (#1966)
* fix(core): EscapedTokenizer.cs - O(n^2) backward scan on every delimiter check (#1970)
* fix(core): StringHelper.NormalizeString - round-trip data loss for env-var values ending in backslash or containing newlines (#1972)
* fix(core): ImportGuard.ValidatePathSecurity - TOCTOU between validation handle-open and caller's File.ReadAllTextAsync (#1976)
* fix(core): Helper.WriteFileAtomic - synchronous retry path uses Thread.Sleep that ignores the CancellationToken (#1980)
* fix(core): AppConfig.cs - misleading remarks claim 'static readonly' but fields are 'const'; runtime invariant check is non-existent (#1981)
* fix(core): Helper.cs - Canonicalise and NormalizePath diverge on drive-root semantics, risking comparison bugs (#1983)
* fix(core): ProcessKiller.cs - '.exe' suffix stripping is duplicated in three places (#1984)
* fix(core): ServiceManager.cs - GetServiceDescription and GetServiceUser silently return null on Win32 errors other than ERROR_INSUFFICIENT_BUFFER (#1985)
* fix(core): RotatingStreamWriter.cs - Monitor.Wait inside WriteInternal has no timeout; a stuck rotation hangs all writers indefinitely (#1988)
* fix(core): Magic Win32 error codes 31, 233, 1326 used inline instead of Errors.cs constants (#1990)
* fix(core): Logger.cs - FormatException sb.Length truncation can split UTF-16 surrogate pairs and corrupt log output (#1993)
* fix(core): Logger.cs - second Initialize() overload silently drops settings if called after Shutdown() (#1999)
* fix(core): EventLogLogger.cs - nested CreateScoped produces double-bracketed prefix (e.g. '[[A] [B]] message') (#2000)
* fix(core): ImportGuard.ValidatePathSecurity - Reserved-device-name check rejects valid filenames where 'CON'/'NUL'/etc. appears as a non-leading segment (e.g. 'prefix.NUL.json') (#2006)
* fix(core): Helper.cs - WriteFileAtomicAsync never propagates the CancellationToken into the writer delegate (#2011)
* fix(core): SecurityHelper.ApplySecurityRules - PurgeAccessRules also removes Deny rules for Users/Authenticated Users/Everyone (#2012)
* fix(core): ProcessKiller.cs - PID-reuse temporal check is silently bypassed when StartTime cannot be queried (#2013)
* fix(core): ConfigParser.ParseEnum - Enum.IsDefined rejects valid combined values, silently breaking any future [Flags] enum (#2014)
* fix(core): ServiceManager.InstallServiceAsync - existing-service update path returns Failure on EnablePreShutdown but the description, start-type, and delayed-auto-start have already been mutated (#2054)
* fix(core): Logger - RotatingStreamWriter - re-entrant rotation deadlock: Logger.Warn inside PerformPhysicalRotation re-enters the same writer and blocks forever on Monitor.Wait (#2055)
* fix(core): AppFoldersHelper.EnsureFolders - XML doc lists 'logs' subfolder but code secures 'recovery' instead (#2060)
* fix(core): ProcessHelper.GetProcessTree - strict child-start-time check has no PidReuseToleranceSeconds, inconsistent with ProcessKiller/ProcessExtensions (#2065)
* fix(core): Helper.WriteFileAtomic / WriteFileAtomicCore - Flush() does not force a physical disk write, comment overstates the durability guarantee (#2066)
* fix(core): ServiceManager.InstallServiceAsync - OperationCanceledException logged as Error, inconsistent with Uninstall/Start/Stop which log it as Info (#2071)
* fix(core): ServiceManager.GetAllServices - LogOnAs defaults to LocalSystem before PopulateNativeDetails runs, so timed-out / faulted queries silently report the wrong account (#2072)
* fix(core): Helper.WriteFileAtomic / WriteFileAtomicCore - PrepareDestinationForMove runs outside the retry loop, so AV/EDR-induced AccessDenied on the destination file bypasses the documented retry policy (#2073)
* fix(core): HandleHelper.GetProcessesUsingFile - RegexMatchTimeoutException escapes the try/catch because MatchCollection enumerates lazily (#2079)
* fix(core): ProcessHelper.ResolvePath - legitimate paths containing literal '%X%' segments are rejected as 'unexpanded variable' when the file does not yet exist on disk (#2082)
* fix(core): NativeMethodsHelpers.ValidateCredentials - username regex allows newline / tab / NBSP via \s, producing misleading downstream errors (#2089)
* fix(core): ServiceHelper.CalculateStopTimeout - uncapped previousStopTimeout lets one abnormal stop poison every subsequent stop (#2091)
* fix(core): Helper.IsValidPath - uses Path.GetInvalidPathChars(), accepting filename-invalid chars like '<', '>', '|', '*', '?' that cause downstream open failures (#2106)
* fix(core): ServiceHelper.StopServices - no InvalidOperationException fallback like StartServices, so a benign race (service already stopped by another caller) is reported as an error (#2111)
* fix(core): ServiceManager.UninstallServiceAsync - pre-uninstall ChangeServiceConfig(DEMAND_START) is not rolled back when stop/delete fails, leaving the service silently switched to Manual (#2115)
* fix(core): ServiceManager.InstallServiceAsync - CREATE path applies PreShutdown then DelayedStart; UPDATE path applies them in opposite order (#2121)
* fix(core): NativeMethodsHelpers.GetFileIdentity - PrefixDigest never incorporates fs.Length, contradicting the inline comment; two rotated logs with identical 4096-byte prefixes hash to the same digest and rotation is missed (#2130)
* fix(core): EventLogService.SearchAsync - startDate/endDate with DateTimeKind.Unspecified silently shifts the filter window by the local UTC offset (#2131)
* fix(core): Logger.cs Log - sanitized message keeps '[' and ']', allowing log-line forgery via service name / process output (CWE-117) (#2132)
* fix(core): ImportGuard / ExportServiceCommand - reserved-device check misses trailing-space variants (sibling of #2069) (#2141)
* fix(core): ProtectedKeyProvider.SaveProtected - File.Move lacks AV/EDR retry that Helper.WriteFileAtomic has (#2152)
* fix(core): ServiceControllerWrapper.BuildDependencyTree - currentPath cycle check is O(n) per node → O(n^2) for deep dependency chains (#2163)
* fix(core): EventLogReader.MapToDto - ArgumentOutOfRangeException from 'new DateTimeOffset(evt.TimeCreated.Value)' is not caught; the in-code comment claims it is, but the fallback only fires when TimeCreated has NO value (#2170)
* fix(core): Helper.IsServiceNameValid - char.IsControl misses Unicode format category (ZWSP, RLO, LRM), allowing invisible/bidi chars in service names (#2171)
* fix(core): Logger.Log - single-line sanitization does not strip Unicode line separators (U+2028, U+2029), partially defeating the scannability guarantee (#2172)
* fix(core): IServiceManager - IsServiceInstalled and GetDependencies lack CancellationToken, asymmetric with sibling interface methods (#2176)
* fix(core): ScopedEventLogLogger.SetIsEventLogEnabled(true) silently no-ops if parent's _eventLog was never initialized (#2182)
* fix(core): Logger.FormatException - only walks AggregateException.InnerException (first); siblings via InnerExceptions are silently dropped (#2183)
* fix(core): ServiceDtoHelper.ApplyDefaultsAndResetIdentity silently discards UserAccount/Password from XML/JSON imports with no operator-visible warning (#2184)
* fix(core): ProcessKiller.CriticalSystemProcesses - missing Windows 10+ pseudo-system processes (Registry, MemCompression) (#2187)
* fix(core): SecureData - v1 legacy keying material (_v1MasterKey, _v1StaticIv) is loaded, cloned, and zeroed on every instance even though AllowLegacyV1Decryption is hard-coded false (#2193)
* fix(core): ImportGuard.ValidatePathSecurity - handle-resolution validation block is silently skipped when GetFinalPathNameByHandle returns 0, bypassing the UNC re-check (#2196)
* fix(core): LogonAsServiceGrant.GrantLogonAsService - inconsistent handling of LsaClose return value vs HasLogonAsService (#2020)
* fix(core): ServiceHelper.StartServices - StopPending/PausePending services skip Start()/Continue() and then time out polling for Running (#2025)
* fix(core): WindowsServiceInfo.cs - XML doc cref references non-existent IWindowsServiceProvider; should be IWindowsServiceApi (#2030)
* fix(core): HandleHelper.GetProcessesUsingFile - timeout path's TimeoutException reports possibly-truncated stderr because async readers are not drained before throwing (#2043)
* fix(core): ServiceManager.MapStartupType - log message says 'Falling back to Manual' but the code returns ServiceStartType.Unknown (#2050)
* fix(core): AppConfig.cs - FindRepoRoot XML doc says 'only available in DEBUG builds' but the method is compiled and called in Release tests (#2084)
* fix(core): AppFoldersHelper.EnsureFolders - XML doc promises InvalidOperationException for malformed connection strings, but DbConnectionStringBuilder throws ArgumentException (#2090)
* fix(core): ServiceManager.RestartServiceAsync - Stop failure reason discarded; caller sees generic 'Failed to restart' instead of the real cause (#2122)
* fix(core): ResourceHelper.CopyEmbeddedResource - restart failure after successful copy returns false, so caller logs 'failed to extract embedded resource' for a copy that actually succeeded (#2124)
* fix(core): InstallServiceOptions - five nullable int?/bool? fields are asymmetric with non-nullable siblings; null leaks downstream because two of three call sites forget to apply '?? Default' (#2126)
* fix(core): ServiceHelper.cs StartServices - polling loop ignores Stopped state, mis-reports crashed-during-start as 'timed out waiting' (#2133)
* fix(core): ProcessHelper.GetProcessTree - inline parentToChildren snapshot duplicates Toolhelp32Snapshot.BuildSnapshotAndChildMap (#2146)
* fix(core): ServiceAccounts / GetLogOnAsDisplayName - LocalSystem has a 4-alias set but LocalService and NetworkService only match the canonical 'NT AUTHORITY\…' form (#2147)
* fix(core): ProcessKiller.KillProcessesUsingFile - invokes KillProcessTreeAndParents with default killParents=true, terminating unrelated parent processes that are not holding the file lock (#2048)
* fix(core): ServiceManager.InstallServiceAsync - cancellation between CreateService and the try/catch rollback block leaves an orphan SCM entry with no DB record (#2049)
* fix(core): EventLogReader.MapToDto - only FormatDescription is guarded; Id/Level/ProviderName/TimeCreated can throw EventLogException and abort the entire enumeration (#2061)
* fix(core): EventLogReader.ReadEvents - for-loop fetches one extra EventRecord past maxReadCount; a throw on that read aborts the whole batch the caller had already received (#2139)
* fix(core): StringHelper.FormatServiceDependencies - XML doc and nullable return type both promise null, but method never returns null (#2157)
* fix(core): StringHelper.Escape / EscapedTokenizer.Unescape - round-trip is broken for \r and \n in env-var values (#2158)
* fix(core): EnvironmentVariableParser.Parse - value trim-then-unescape is asymmetric with key unescape-then-trim, drops escaped trailing whitespace in values (#2159)
* fix(core): EventLogService.SearchAsync - IndexOf bracket check uses StringComparison.OrdinalIgnoreCase which is meaningless for '[' and ']' (#2160)
* fix(core): EventLogService.SearchAsync - comment claims 'records is a fully-materialized DTO sequence' but ReadEvents is a lazy yield-based iterator (#2161)
* fix(core): ConfigParser.ParseBool - only accepts 'True'/'False', rejects common config-file boolean variants ('1', '0', 'yes', 'no', 'on', 'off') (#2162)
* fix(core): EnvironmentVariablesValidator.Validate - short-circuits on first error, asymmetric with sibling ServiceDependenciesValidator which collects all errors (#2164)
* fix(core): ProcessHelper.cs - UnexpandedEnvVarRegex static field declared but never referenced (dead code) (#2165)
* fix(core): EventLogLogger.ScopedEventLogLogger.CreateScoped - nested-prefix bracket-balancing trick ("{Prefix}] [{prefix}") silently breaks when a prefix contains '[' or ']' (#2166)
* fix(core): Domain/Service.cs - XML doc \<returns\> on Start/Stop/Restart/Install/Uninstall describe a bool result but methods return OperationResult (#2168)
* fix(core): Logger.FormatException - truncation path emits one unclosed '[' bracket when the size limit triggers on inner exception N (off-by-one) (#2169)
* fix(core): Domain/Service.cs - IsInstalled() and GetServiceStartupType() do not accept CancellationToken, breaking propagation from callers (#2177)
* fix(core): Logger.cs - now/tzMarker timestamp formatting duplicated across three sites (DRY) (#2185)
* fix(core): NativeMethods.PROCESS_BASIC_INFORMATION has 3 Reserved2_* fields where Win32 defines only Reserved2[2]; layout is 1 IntPtr larger than the OS struct, so UniqueProcessId would read garbage if NtQueryInformationProcess is ever wired up (#2198)
* fix(core): ServiceStartType.cs - XML doc cref references nonexistent 'AutoStart' member (should be 'Automatic') (#2200)
* fix(core): InstallServiceOptions.cs - XML doc / HelpText for Pre-Stop / Post-Launch / Post-Stop StartupDir contradict the actual fallback in Service.cs (#2208)
* fix(core): ServiceHelper.CalculateStartTimeout - does not account for PreLaunchRetryAttempts, causing 'Timed out waiting to start' for services with configured pre-launch retries (#2211)
* fix(core): ProtectedKeyProvider.SaveProtected - crash between WriteAllBytes and File.Move leaves encrypted .tmp files orphaned with elevated ACLs; subsequent runs never clean them up (#2213)
* fix(core): ProcessKiller.KillParentProcesses - recursive call passes stale parentStartTime (possibly MinValue) instead of verified exactStartTime, silently truncating the upward walk one level (#2214)
* fix(core): ImportGuard.ValidatePathSecurity - ReadToEnd has no size guard and runs before every caller's size check, so a giant import file OOMs the process before MaxConfigFileSizeMB rejects it (#2220)
* fix(core): SecurityHelper.CreateSecureDirectory - race-window comment is misleading; ACE purge does not mitigate handle-retention or squat attacks during the TOCTOU window (#2224)
* fix(core): XmlServiceSerializer vs ServiceExporter - divergent XmlSerializer caching and BOM encoding for identical ServiceDto XML pipeline (#2227)
* fix(core): ServiceDto.EnableDebugLogs XML doc claims data goes to Windows Event Log; actual destination is the local Servy.Service.log file (#2228)
* fix(core): DateRotationType.cs - XML doc claims 'per calendar day/week/month (local)' but RotatingStreamWriter defaults to UTC (useLocalTimeForRotation=false) (#2231)
* fix(core): SecurityHelper.ApplySecurityRules - DACL purge only removes Allow ACEs for Users/AuthenticatedUsers/Everyone; pre-squatted directory keeps attacker-added explicit Allow ACE (local privilege escalation) (#2235)
* fix(core): EnvironmentVariablesValidator.Validate accepts env-var values that EnvironmentVariableParser.Parse later rejects with FormatException (missing newline-validation parity) (#2238)
* fix(core): ReservedNames.cs - COM0/LPT0 are not Windows reserved device names; over-restriction rejects valid names and XML doc 'ports (0-9)' is wrong (#2240)
* fix(core): ServiceControllerWrapper.BuildDependencyTree - fullyExpanded memoization reuses path-dependent cycle placeholders, mislabeling shared/diamond dependencies as cyclic (#2241)
* fix(core): SecureData.cs DecryptV2 - corrupted v2 Base64 throws FormatException, not the documented SecureDataIntegrityException (#2242)
* fix(core): EventLogLevel.Verbose is preserved by ParseLevel but excluded from the Logs filter - asymmetric with Critical (folded into Error) (#2246)
* fix(core): ServiceDependenciesParser.Parse - nullable return type string? but the method never returns null (#2254)
* fix(core): SecurityHelper.CreateSecureDirectory - redundant SetAccessRuleProtection(true, false) call; ApplySecurityRules already sets protection unconditionally (#2256)
* fix(core): ImportGuard.ValidatePathSecurityAndSize - 'content' out-param XML doc claims it outputs the validated path, but it returns the file contents (#2258)
* fix(core): EventLogReader.ParseLevel - XML doc says 'Verbose is preserved' but Verbose (level 5) is folded into Information (#2259)
* fix(core): NativeMethodsHelpers.GetFileIdentity - comment says '4-byte-len' but BitConverter.GetBytes(fs.Length) emits an 8-byte long (#2261)
* fix(core): RotatingStreamWriter.WriteInternal - lock-timeout log says 'drop current line' but the line is actually written (#2269)
* fix(core): ProtectedKeyProvider.GetCachedOrGenerate - XML doc promises 'a clone' but the generate path returns the original array (only the fast path clones) (#2270)
* fix(core): SecurityHelper.ApplySecurityRules - XML doc claims current user is skipped when in 'System or Admin groups' but code only excludes LocalSystem (#2271)
* fix(core): ServiceManager.GetServiceStartupType - inlines delayed-auto-start query that IsDelayedStart already encapsulates (DRY) (#2275)
* fix(core): ProtectedKeyProvider.SaveProtected - fixed staging file assumes mutex protection, but the v7.8 migration re-save runs outside the mutex (#2276)
* fix(core): ProcessKiller.cs - reserved system-PID threshold '4' hardcoded inline at four guard sites instead of a named constant (#2277)
* fix(core): Servy.Core ServiceHelper.CalculateStartTimeout - preLaunchRetryAttempts parameter is undocumented (missing \<param\> tag) (#2281)
* fix(core): ConfigParser.ParseEnum(string) - Flags parity check rejects valid canonical comma-separated combinations (asymmetric with int overload) (#2282)
* fix(core): ServiceManager.cs - AutomaticDelayedStart→Automatic start-type coercion duplicated in CreateService and UpdateServiceConfig (#2288)
* fix(core): EventLogService.cs - SearchAsync truncates to MaxResults before ordering; with default oldest-first reads the most recent events are never returned (#2295)
* fix(core): ResourceHelper.ShouldCopyResource - 'embeddedResourceTime' variable and debug log actually report the host executable's timestamp, not the embedded resource's (#2301)
* fix(core): Logger.cs - FormatException emits an unmatched trailing ']' for every formatted exception (off-by-one in structural-bracket balancing) (#2307)
* fix(core): EventLogReader.ReadEvents - the (maxReadCount+1)th EventRecord is read by the for-loop increment but never disposed, leaking a native handle (#2310)
* fix(core): ServiceDependenciesValidator.cs - XML doc summary omits the dollar sign '$' that the regex and inline comment allow (#2317)
* fix(core): IServiceManager.cs - GetDependencies XML doc claims reverse dependencies are returned, but implementation only resolves ServicesDependedOn (#2327)
* fix(core): IServiceManager.cs / ServiceManager.cs - InstallServiceAsync documents ArgumentNullException but actually throws ArgumentException for missing names/paths (#2328)
* fix(core): InstallServiceOptions.cs - EnableDateRotation doc uses \<paramref name="dateRotationType"\> referencing a nonexistent parameter (#2329)
* fix(core): ServiceManager.cs - StartServiceAsync/StopServiceAsync repository-null guard throws a misleading "Cannot install service" message (copy-paste) (#2330)
* fix(core): ServiceManager.cs - IsServiceInstalled/GetServiceStartupType throw ArgumentNullException for non-null whitespace names (inconsistent with sibling methods) (#2331)
* fix(core): XmlServiceSerializer.cs / XmlServiceValidator.cs - duplicated XXE-hardening XmlReaderSettings can drift between the two XML entry points (#2334)
* fix(core,service): PID-reuse start-time tolerance differs: ProcessKiller uses AddSeconds(-2), ProcessExtensions uses AddSeconds(-1) (#1571)
* fix(core,service): ProcessExtensions.BuildParentChildMapNative / ProcessKiller.BuildSnapshotAndChildMapNative - Toolhelp32 process-map building duplicated across Servy.Service and Servy.Core (#1641)
* fix(core,service): EnableDebugLogs XML doc (Domain/Service.cs, StartOptions.cs) wrongly claims env vars/params go to the Windows Event Log - they go to the local log file only (#2272)
* fix(infra): ServiceRepository.PatchRuntimeStateAsync/PatchRuntimeState - sync and async siblings duplicated verbatim (drift risk) (#1608)
* fix(infra): ServiceRepository.DecryptDto - mid-loop decryption failure leaves DTO half-decrypted, mixed plaintext + ciphertext returned to caller (#1609)
* fix(infra): ServiceRepository.UpsertBatchAsync - encrypted upsert + plaintext ID-resolution SELECT not wrapped in transaction; concurrent inserts/deletes can yield mismatched/missing IDs (#1610)
* fix(infra): SQLiteDbInitializer ApplyVersion2/3/5 - 'add column if missing' migration boilerplate duplicated three times with copy-paste try/catch/log (#1611)
* fix(infra): SQLiteDbInitializer.ReconcileSchema - 'self-healing' only adds missing columns; cannot detect renamed/removed/type-changed columns, silently masking real drift (#1612)
* fix(infra): DapperExecutor.CalculateBackoff - maxBackoffMs default 5000 is an inline magic number; sibling DB tuning lives in AppConfig (same family as #1556) (#1654)
* fix(infra): SQLiteDbInitializer.ReconcileSchema - XML doc summary and \<param\> blocks duplicated verbatim (two identical doc blocks above one method) (#1661)
* fix(infra): DapperExecutor.cs - WrappedDbTransaction.Dispose leaks Connection if Transaction.Dispose throws (#1687)
* fix(infra): SQLiteDbInitializer.cs - ApplyVersion4 silently drops orphan columns, masking missed rename migrations (#1708)
* fix(infra): ServiceRepository.cs - UpsertBatchAsync ID sync uses C# ToLowerInvariant against SQLite ASCII LOWER, missing non-ASCII service names (#1714)
* fix(infra): ServiceRepository.cs - ApplyRuntimeState preserves only 3 fields; importing a config silently wipes Password/UserAccount/RunAsLocalSystem/PreviousStopTimeout (#1765)
* fix(infra): SQLiteDbInitializer.cs - first-init schema migration is not atomic across processes; second Servy starter crashes with 'table Services already exists' (#1788)
* fix(infra): SQLiteDbInitializer.cs - AddColumnIfMissing/RenameColumnIfExists logs 'successfully migrated' even when no schema change occurred (#1797)
* fix(infra): DapperExecutor.cs - BeginTransaction leaks the connection if Open() or BeginTransaction() throws (#1805)
* fix(infra): SQLiteDbInitializer.cs - ReconcileSchema type-mismatch check assumes [SqlColumn] never contains anything other than 'TYPE NOT NULL', causing false positives if a DEFAULT/CHECK/COLLATE clause is ever added (#1810)
* fix(infra): SQLiteDbInitializer.cs - ApplyVersion3/5 hardcode column SQL types, decoupling migration path from [SqlColumn] SSoT on ServiceDto (#1835)
* fix(infra): DapperExecutor.cs - QueryFirstOrDefaultAsync is the only async query without a CommandDefinition overload; duplicates retry/rebind logic (#1907)
* fix(infra): SQLiteDbInitializer.cs - UpgradeLegacyDatabaseToVersion1 creates UNIQUE index without dedup, breaks migration if legacy DB has duplicate LOWER(Name) rows (#1944)
* fix(infra): SQLiteDbInitializer.cs - DELETE uses string interpolation for ID list instead of parameters (#1964)
* fix(infra): SQLiteDbInitializer.cs - UpgradeLegacyDatabaseToVersion1 relies on non-deterministic GROUP_CONCAT order to pick which duplicate to keep (#1973)
* fix(infra): ServiceRepository.cs - One corrupt service breaks GetAllAsync/SearchAsync for every other service (#1975)
* fix(infra): SQLiteDbInitializer.cs - ApplyVersion4 only logs orphan columns before dropping the table, silently losing their data (#1979)
* fix(infra): DapperExecutor.cs - Duplicate 'Retry loop exited' guard with identical message in sync and async paths (#2010)
* fix(infra): ServiceRepository.UpsertBatchAsync - does not preserve runtime state, clobbers Pid/ActiveStdoutPath/ActiveStderrPath/Password on batch import (#2051)
* fix(infra): DapperExecutor - no BeginTransactionAsync; ServiceRepository.UpsertBatchAsync blocks on synchronous connection.Open inside an async path (#2125)
* fix(infra): IServiceRepository.UpsertAsync - return-value contract says 'affected records' but impl returns service ID, making consumer 'affected \<= 0' checks dead code (#2154)
* fix(infra): SQLiteDbInitializer.ReconcileSchema - detects type/nullability mismatches but only warns; 'Self-Healing' claim only covers missing columns (#2180)
* fix(infra): SQLiteDbInitializer.ApplyVersion4 - table rebuild silently loses every index/trigger/view on Services except idx_services_name_lower (#2181)
* fix(infra): DapperExecutor - sync methods recompute Unwrap(transaction) inside the retry lambda; async methods correctly hoist it outside (#2233)
* fix(infra): ServiceRepository.HandleCorruptServiceDecryption - duplicated word 'payload payload' in user-facing description text (#2244)
* fix(infra): ServiceRepository - GetByIdAsync/GetByNameAsync/GetByName decrypt without the HandleCorruptServiceDecryption guard used by GetAllAsync/SearchAsync (#2245)
* fix(infra): ServiceRepository.UpsertBatchAsync - PatchRuntimeState reads run outside the batch transaction (separate connection), breaking the documented snapshot isolation (#2257)
* fix(infra): ServiceRepository.cs - decrypt-then-handle-corruption block duplicated across 5 read methods (DRY) (#2293)
* fix(infra): SQLiteDbInitializer.cs - AddColumnIfMissing / UpgradeLegacyDatabaseToVersion1 emit ALTER ADD COLUMN without the NOT-NULL/DEFAULT guard that ReconcileSchema already has (#2297)
* fix(infra): ServiceRepository.cs - UpsertBatchAsync ID-sync chunk size (900) is a hardcoded magic number; SQLite parameter cap lives in AppConfig elsewhere (#2324)
* fix(service): ServySecurity.ps1 / Servy.Service ServiceHelper.cs - SensitiveKeyWords list duplicated across PowerShell and C# (must be hand-synced) (#1396)
* fix(service): ProcessLauncher.cs - ApplyLanguageFixes .jar branch is dead; UseShellExecute=false cannot directly launch .jar (#1444)
* fix(service): Service.cs - LogIssue local functions drop Exception parameter when failures are ignored (Pre-Launch and Pre-Stop) (#1484)
* fix(service): Service.cs OnCustomCommand fallback - logs 'Pre-Shutdown handling complete' BEFORE ExecuteTeardown actually runs (#1510)
* fix(service): Service.cs HandleStopResult - XML doc and 'canceled' wording mismatch the underlying TryStopGracefullyOrKill semantics (#1514)
* fix(service): ConsoleAppDetector.cs - generic 'catch { return false }' silently swallows IO/Access errors with no telemetry (#1519)
* fix(service): Service.cs - dead health check timer disposal in Cleanup() finally block (already disposed in ExecuteTeardown) (#1523)
* fix(service): ProcessLauncher.Start - subscribes to UnderlyingProcess events directly, bypassing IProcessWrapper abstraction (#1530)
* fix(service): ProcessLauncher.Start - drain timeout branch is unreachable; warning at line 271 is misleading dead code (#1539)
* fix(service): ServiceHelper.RestartService - magic numbers '60_000' and '1000' inline for ms->minutes/seconds display conversion (#1549)
* fix(service): Service.cs ConditionalResetRestartAttemptsAsync - try/catch around Environment.TickCount64 arithmetic is dead error-handling (#1598)
* fix(service): ServiceHelper.LogStartupArguments - inconsistent 'InSeconds' suffix for timeout fields (#1602)
* fix(service): Service.cs _cancellationSource may leak if Cancel() throws an exception other than ObjectDisposedException (#1672)
* fix(service): Service.cs - post-launch Task.Run captures _childProcess by closure; NullReferenceException if Cleanup nulls it during the wait (#1679)
* fix(service): Service.cs - RunSynchronousPreLaunch leaks IProcessWrapper on every retry (#1680)
* fix(service): Service.cs - background ConditionalReset task uses CancellationToken.None, can race with semaphore disposal at teardown (#1681)
* fix(service): Service.cs - SafeKillProcess timeout path logs misleading 'already exited' message (#1684)
* fix(service): ServiceHelper.cs - RestartProcess skips startProcess if stop throws, silently aborting recovery (#1702)
* fix(service): Service.cs - SafeKillProcess IsFaulted/IsCanceled branches are unreachable; faults propagate through Wait() and reach outer catch instead (#1704)
* fix(service): Service.cs - OnCustomCommand IsFaulted branch unreachable; AggregateException from Wait() escapes the SCM handler (#1713)
* fix(service): ProcessWrapper.cs - WaitAndCheckStillRunningAsync uses DateTime.UtcNow for timeout, vulnerable to clock changes (#1718)
* fix(service): Service.cs - HandleStopResult XML doc contradicts implementation for true/false/null cases (#1722)
* fix(service): ServiceHelper.cs - RestartProcess never disposes the old IProcessWrapper; every RestartProcess recovery leaks a Process handle (#1725)
* fix(service): ProcessLauncher.cs - ApplyLanguageFixes Java branch misses .jar despite docs promising it (#1740)
* fix(service): Service.cs - OnShutdown / OnCustomCommand reboot bypass skips FlushAndShutdownLogger, losing recent logs (#1741)
* fix(service): Service.cs - ConditionalReset background task reads _preLaunchEnabled before StartPreLaunchProcess sets it (#1743)
* fix(service): ServiceHelper.cs - RestartProcess skips descendant cleanup when parent has already exited (the common case) (#1746)
* fix(service): ProcessLauncher.cs - ApplyLanguageFixes misses py.exe (Python launcher) and python2; services lose UTF-8 fixes (#1747)
* fix(service): ProcessLauncher.cs - Helper.EnsureDirectoryExists is outside the lazy-init try/catch; persistent directory failures cause unbounded log spam (#1769)
* fix(service): StartOptionsParser.cs - EnvironmentVariableParser.Parse FormatException aborts every service start when stored env vars are malformed; no graceful fallback (#1782)
* fix(service): ServiceHelper.cs / IServiceHelper.cs - LogStartupArguments 'string[] args' parameter is dead; never referenced in the body (#1792)
* fix(service): EnvironmentVariableHelper.cs - ProtectedVariables list omits APPDATA/LOCALAPPDATA/HOMEPATH and other profile-redirection vectors (#1802)
* fix(service): Service.cs - OnOutputDataReceived/OnErrorDataReceived have no try/catch; writer exceptions can crash the service (#1807)
* fix(service): ProcessLauncher.cs - ApplyLanguageFixes lets RegexMatchTimeoutException propagate, crashing every Java service start when input regex times out (#1809)
* fix(service): ProcessLauncher.cs - if stdoutWriter.Dispose() throws in finally, orphaned child process is never killed (skips the !returnedOwnership cleanup branch) (#1816)
* fix(service): Service.cs - HandleLogWriters compares StdOutPath/StdErrPath with raw OrdinalIgnoreCase, missing same-file detection for normalised variants (#1833)
* fix(service): Service.cs - OnOutputDataReceived/OnErrorDataReceived race with Cleanup can call WriteLine on disposed RotatingStreamWriter (#1834)
* fix(service): EnvironmentVariableHelper.cs - ProtectedVariables omits PROGRAMFILES / PROGRAMFILES(x86) / COMMONPROGRAMFILES; user-supplied env vars can redirect %ProgramFiles% to a malicious path (#1843)
* fix(service): ProcessLauncher.cs - ApplyLanguageFixes Python detection uses StartsWith and matches third-party tools (pythonista, python_wrapper, etc.) (#1844)
* fix(service): Service.cs - OnErrorDataReceived xmldoc says 'logs errors' but body only writes to stderr writer (#1847)
* fix(service): Service.cs - CleanupTrackedHooks re-acquires _trackedHooks lock its only caller is already holding (#1848)
* fix(service): ProcessWrapper.cs - CloseMainWindow Win32Exception escapes TryStopGracefullyOrKill catch, crashing graceful-stop attempts (#1852)
* fix(service): Service.cs - _isRebooting flag is never reset on RestartComputer failure, leaving the service permanently deaf to health checks and exits (#1863)
* fix(service): Service.cs - StartProcess briefly nulls _cancellationSource between Interlocked.Exchange and reassignment, breaking shutdown cancellation for concurrent readers (#1878)
* fix(service): Service.cs - three 'if (process == null)' branches after ProcessLauncher.Start are unreachable; Start always returns non-null or throws (#1883)
* fix(service): EnvironmentVariableHelper.cs - inline-expansion overflow warning logs first 40 chars of raw env-var value, potentially leaking secrets to disk (#1884)
* fix(service): Service.cs - PersistProcessState calls GetByName with default decrypt:true but only mutates runtime-state fields (#1885)
* fix(service): IServiceHelper.cs - ValidateAndLog and EnsureValidWorkingDirectory xmldocs are out of sync with the actual signatures (#1895)
* fix(service): ProcessExtensions.cs - GetChildren duplicates the Toolhelp32 snapshot walk that GetAllDescendants already centralizes via Toolhelp32Snapshot.BuildSnapshotAndChildMap (#1911)
* fix(service): Servy.Service/Service.cs - ConditionalResetRestartAttemptsAsync adds PreLaunchTimeoutInSeconds AFTER the 1-hour cap, silently breaking the stated ceiling (#1916)
* fix(service): Servy.Service/Service.cs - OnStart's background restart-attempts reset task captures CancellationToken.None because _cancellationSource is still null at that point (#1917)
* fix(service): Servy.Service/Service.cs - production constructor xmldoc is missing \<param\> entries for processHelper and processKiller (#1918)
* fix(service): Service.cs - SafeKillProcess's totalTimeoutMs underestimates actual stop budget; each ProcessWrapper.Stop can consume up to 2*timeoutMs (graceful wait + post-kill wait) (#1919)
* fix(service): Service.cs - RunSynchronousPreLaunch retries with no delay/backoff between attempts (#1921)
* fix(service): Service.cs - FlushAndShutdownLogger leaves an orphan Task that mutates _logger after the 1.5s timeout returns (#1922)
* fix(service): Service.cs - StartProcess logs unexpanded placeholders in args twice (ExpandAndAudit + explicit call) (#1930)
* fix(service): Service.cs - RunSynchronousPreLaunch hardcodes waitChunkMs=250, ignoring the configurable _waitChunkMs field (#1936)
* fix(service): Service.cs - ConditionalResetRestartAttemptsAsync hardcodes 3600s cap instead of an AppConfig constant (#1937)
* fix(service): Service.cs - SafeKillProcess reports already-exited child as 'stopped gracefully' instead of 'already exited' (mainExitedGracefully default is true, not null) (#1947)
* fix(service): Service.cs - StartPreLaunchProcess asymmetric fallback: args expanded with main env vars, but process gets none (#1952)
* fix(service): Service.cs - RunFailureProgram's ExpandAndAudit call omits the context prefix used by every sibling hook (#1954)
* fix(service): EnvironmentVariableHelper.cs - ExpandWithDictionary uses both 'IndexOf > -1' and 'IndexOf >= 0' six lines apart (#1958)
* fix(service): Service.cs - Unnecessary (Func\<Task?\>) cast on Task.Run lambda (#1962)
* fix(service): Service.cs - Dead null-conditional on readonly semaphore fields (#1963)
* fix(service): ProcessLauncher.cs - Finally block calls process.HasExited even when Start() never succeeded (#1968)
* fix(service): ProcessWrapper.cs - Stop(timeoutMs) uses the same value for graceful timeout and post-kill wait (#1971)
* fix(service): ProcessLauncher.cs - Unused 'extension' local in ApplyLanguageFixes (#1974)
* fix(service): Service.cs - Dead File.Exists check in ConditionalResetRestartAttemptsAsync (#1982)
* fix(service): EnvironmentVariableHelper - self-referential custom variables silently lose their declared value (#1987)
* fix(service): ProcessLauncher.ApplyLanguageFixes - Inconsistent regex-timeout handling between Python (silent) and Java (logged) (#2015)
* fix(service): ServiceHelper.RestartComputer - relies on PATH resolution for 'shutdown' executable (#2016)
* fix(service): Environment-Variables.md - direct circular reference (A=%B%, B=%A%) is silently kept, not detected or logged (#2024)
* fix(service): Service.cs RunSynchronousPreLaunch - retry back-off Thread.Sleep loop ignores teardown/cancellation, blocking SCM Stop during pre-launch (#2035)
* fix(service): EnvironmentVariableHelper.ProtectedVariables - missing DOTNET_DiagnosticPorts and other CLR/.NET diagnostic injection vectors (#2037)
* fix(service): Service.cs HandleStopResult - XML doc claims null means 'timed out' but timeout no longer routes through HandleStopResult (#2046)
* fix(service): Service.cs StartProcess - assigns caller-supplied environmentVariables to _environmentVariables field without null guard, can NRE on RestartProcess (#2047)
* fix(service): Service.cs OnCustomCommand - fallback path calls Environment.Exit without flushing the logger, losing the diagnostic messages it just wrote (#2052)
* fix(service): Service.cs hook framework - only Pre-Launch supports dedicated environment variables; Pre-Stop / Post-Launch / Post-Stop / Failure Program reuse the main service envs (#2053)
* fix(service): Service.cs HandleLogWriters - stderr path is passed to Helper.Canonicalise before _pathValidator.IsValidPath runs, so a malformed StdErrPath throws and crashes OnStart (#2068)
* fix(service): Service.cs MakeFilenameSafe - does not strip trailing spaces/periods, allowing two distinct service names to collide on the same restartAttempts file (#2069)
* fix(service): Service.cs PersistProcessState - read-modify-write of full DTO with preserveExistingCredentials:false overwrites concurrent password/parameter updates from Servy.Manager (#2070)
* fix(service): ProcessLauncher.Start - return value of process.Start() is ignored, masking 'no new process started' for pre-launch / post-launch / pre-stop / post-stop / failure hooks (#2074)
* fix(service): Environment-Variables.md - Tips section warns against wrapping a literal '%' in another '%' but never documents how to actually escape a percent sign (#2075)
* fix(service): Service.cs MakeFilenameSafe - multi-extension reserved-device names (e.g. CON.log.gz) bypass the guard and collide with the actual DOS device (#2080)
* fix(service): Service.cs InitiateRecoveryAsync - _healthCheckSemaphore.WaitAsync uses no CancellationToken, throws ObjectDisposedException if teardown disposes the semaphore mid-wait (#2097)
* fix(service): Service.cs CleanupTrackedHooks - single try/catch wraps the whole foreach, so one hook.Dispose() throw leaks every remaining hook (#2098)
* fix(service): Service.cs ExecuteRecoveryAction - XML doc summary describes InitiateRecoveryAsync's responsibilities, not its own (#2099)
* fix(service): Service.cs StartPreLaunchProcess - XML doc references unresolved cref MinPreLaunchTimeoutSeconds (#2100)
* fix(service): IServiceHelper / ServiceHelper.ValidateAndLog - fullArgs parameter declared on interface and implementation but never used (#2101)
* fix(service): IServiceHelper.RestartProcess - XML doc references nonexistent terminateJobObject parameter; doc step 2 claims behavior that no longer exists (#2102)
* fix(service): Service.cs Cleanup - stdout/stderr writer Dispose exception leaks the other writer and leaves fields non-null (#2104)
* fix(service): Service.cs OnProcessExited - unconditional Warn 'Child process exit detected' fires even on configured clean exits (#2105)
* fix(service): Service.cs MakeFilenameSafe - reserved-name '_' prefix causes collision with user-supplied '_\<NAME\>' service (#2118)
* fix(service): Service.cs ConditionalResetRestartAttemptsAsync - Math.Max/Min clamp silently bypasses the 1-hour cap when detection window exceeds it (#2119)
* fix(service): Service.cs OnCustomCommand - ExecuteTeardown return value discarded; SERVICE_STOPPED reported to SCM even when cleanup actually failed (#2120)
* fix(service): ProcessWrapper.TryStopGracefullyOrKill - CloseMainWindow exception returns null (interpreted as 'already exited'), skipping the force-kill path even when the process is still running (#2129)
* fix(service): EnvironmentVariableHelper.ProtectedVariables - missing Windows AppCompat / debugger injection vectors (__COMPAT_LAYER, SHIM_FILE_LOG, _NT_SYMBOL_PATH, …) (#2134)
* fix(service): EnvironmentVariableHelper.ProtectedVariables - missing PowerShell language-mode / execution-policy bypass vectors (__PSLockDownPolicy, PSExecutionPolicyPreference) (#2135)
* fix(service): Service.cs OnProcessExited / CheckHealth - _healthCheckSemaphore.WaitAsync uses no CancellationToken (siblings of #2097) (#2140)
* fix(service): ServiceHelper.RestartComputer - Process.Start null return is silently swallowed; failed reboot leaves no log entry (#2148)
* fix(service): Service.cs ExecuteTeardown - finally-block disposal cascade is not exception-safe (sibling of #2109/#2136) (#2151)
* fix(service): ProcessLauncher.ApplyLanguageFixes - Windows Python Launcher (py.exe / pyw.exe) not detected, UTF-8 / unbuffered env vars are not applied (#2153)
* fix(service): EnvironmentVariableHelper.ProtectedVariables - missing JAVA_OPTS / MAVEN_OPTS / CATALINA_OPTS and other JVM-launcher injection vectors (#2174)
* fix(service): Service.cs MakeFilenameSafe - XML doc block is duplicated (two identical /// summary/param/returns blocks back-to-back) (#2179)
* fix(service): StartOptionsParser.SafeResolvePath - only catches InvalidOperationException/ArgumentException; SecurityException, NotSupportedException, PathTooLongException from Path.GetFullPath propagate and crash OnStart (#2188)
* fix(service): Service.cs MakeFilenameSafe - Contains(seg, StringComparer.OrdinalIgnoreCase) degrades ImmutableHashSet O(1) lookup to O(N) LINQ scan (#2190)
* fix(service): Service.cs hook launchers - ExpandAndAudit args/env then ProcessLauncher.Start expands them a second time (double expansion, env audit work wasted) (#2191)
* fix(service): Service.cs InitiateRecoveryAsync - gate stays closed forever if RestartService/RestartComputer throws, silently dropping all subsequent recovery (#2062)
* fix(service): Service.cs ScheduleRecoveryAsync - SAFETY RESET writes _isRecovering outside _healthCheckSemaphore, racing with health-check evaluations (#2067)
* fix(service): ProcessWrapper.SendCtrlC - GenerateConsoleCtrlEvent return value discarded; method reports success on signal failure (#2212)
* fix(service): Service.cs StartProcess - Task.Run lambda reads capturedCts.Token after Interlocked.Exchange disposes it on rapid recovery cycles (#2222)
* fix(service): ProcessExtensions.Format - asymmetric fallback strings between InvalidOperationException and Win32Exception catches (#2230)
* fix(service): EnvironmentVariableHelper.cs - %% escape token decoded too early; literal %VAR% in custom values gets OS-re-expanded by the string overload (#2239)
* fix(service): ServySecurity.ps1 vs ServiceHelper.cs - MaskingRegex Branch B diverges (multi-word in PS vs single-word in C#), breaking the 'strict parity' contract (#2218)
* fix(service): EnvironmentVariableHelper.cs - memory-guard Substring truncation can split the PercentEscapeToken, leaking _SERVY_ESC_PERCENT_ fragments into the final env-var value (#2255)
* fix(service): Service.cs - Redundant nested 'if (!recoveryTriggered)' in ScheduleRecoveryAsync (dead guard) (#2263)
* fix(service): Service.cs - ExecuteRecoveryAction swallows all exceptions, making InitiateRecoveryAsync's failure handling dead code (recovery gate never reopens on failed terminal action) (#2265)
* fix(service): Service.cs OnStart - health-monitoring fields (_maxFailedChecks, _recoveryAction, _heartbeatIntervalSeconds) are initialized in SetupHealthMonitoring AFTER the child process and its Exited handler are wired up, creating a startup race (#2266)
* fix(service): EnvironmentVariableHelper.ExpandWithDictionary - inline length-guard truncation can split a PercentEscapeToken, leaving marker fragments in the final expanded value (#2267)
* fix(service): EnvironmentVariableHelper.ExpandEnvironmentVariables - outer truncation guard corrupts an INTACT PercentEscapeToken at the boundary (distinct from #2267) (#2273)
* fix(service): Service.cs ExecuteRecoveryAction - attempt counter logged as '(0/unlimited)' on every recovery in unlimited mode (#2274)
* fix(service): ProcessLauncher.Start - process wrapper not disposed when process.Start() throws/returns false (dispose gated on processStarted) (#2278)
* fix(service): Service.cs RunFailureProgram - XML doc claims it runs 'when the main child process fails to start', but start failures never invoke it (#2280)
* fix(service): Service.cs - health-monitoring enable predicate duplicated in OnStart (_recoveryActionEnabled) and SetupHealthMonitoring (#2287)
* fix(service): StartOptionsParser.cs - SafeResolvePath XML summary claims it falls back to 'empty values' but actually returns the original raw path (#2299)
* fix(service): EnvironmentVariableHelper.cs - dictionary-builder OS expansion lacks the injected-% protection the string overload uses, re-expanding literal percent content (#2300)
* fix(service): Service.cs - RunFailureProgram has a truncated comment "// 1. Prepare Environment and" (#2302)
* fix(service): Service.cs - PRESHUTDOWN failure path sets ExitCode=1066 but UpdateServiceStatus hardcodes dwWin32ExitCode/dwServiceSpecificExitCode to 0, so SCM records a clean stop (#2305)
* fix(service): Service.cs - Dispose(bool) has two '// 2.' numbered comment steps (base-class call should be '// 3.') (#2306)
* fix(service): IServiceHelper.cs - RequestAdditionalTime XML doc uses unresolvable \<see cref\> to OnStart/OnStop/OnPause/OnContinue (#2340)
* fix(service): Service.cs - StartPostLaunchProcess / RunFailureProgram / StartPostStopProcess are near-duplicate fire-and-forget hook launchers (DRY) (#2341)
* fix(service): IServiceHelper.cs - RestartService XML doc omits the 'serviceName' parameter (#2349)
* fix(service): IProcessWrapper.cs - Format() has an empty \<returns\>\</returns\> doc tag (#2350)
* fix(service): IStreamWriter.cs - Write(string text) is missing its \<param\> doc (#2351)
* fix(service): StreamWriterFactory.cs - Create return type drops the nullable annotation declared on IStreamWriterFactory (#2352)
* fix(service): Service.cs - OnCustomCommand hardcodes pre-shutdown pulse interval (2000) instead of an AppConfig constant (#2359)
* fix(restarter): Program.Main - 'reloadOnChange: true' is wasted on a one-shot console process; spins up a FileSystemWatcher that never reloads (#1565)
* fix(restarter): Program.Main - resource disposal order does not match reverse-of-construction (dbContext disposed AFTER scopedLogger/rootLogger) - same family as #1498 (#1589)
* fix(restarter): Program.cs - DefaultRestartTimeoutSeconds (120) defined as public const in Program.cs instead of AppConfig (#1567)
* fix(restarter): Program.cs - early returns skip Logger.Shutdown() and may lose recent log entries (#1750)
* fix(restarter): ServiceRestarter.cs - HandleTransitionalError can sleep past the budget; remaining-time check happens before WaitForStatus but not before Thread.Sleep (#1822)
* fix(restarter): Program.cs - GetByName decrypts 8 sensitive fields just to check service existence (#1836)
* fix(restarter): Servy.Restarter/Program.cs - duplicates EnableEventLog parsing + SetIsEventLogEnabled that LoggerConfigurator already performed three lines above (#1915)
* fix(restarter): ServiceRestarter.cs - RestartService's pending-state settle loop also sleeps past the budget (follow-up to #1822) (#1942)
* fix(restarter): ServiceRestarter.RestartService - throws System.TimeoutException internally but lets System.ServiceProcess.TimeoutException propagate from WaitForStatus, two unrelated exception types for the same logical timeout (#2083)
* fix(restarter): Program.cs Main - finally block disposal cascade is not exception-safe; one Dispose() throw skips Logger.Shutdown() and remaining cleanup (#2109)
* fix(restarter): ServiceRestarter.RestartService - pending-state settle loop is not protected against InvalidOperationException/Win32Exception from a deleted-mid-flight service, inconsistent with Stop/Start phases (#2110)
* fix(restarter): ServiceRestarter.RestartService - start-phase controller.Status read (line 90) is unguarded, unlike the settle phase, so a service uninstalled between stop and start throws an unhandled exception (#2298)
* fix(restarter): Program.cs - step '3. Configure the GLOBAL logging' comment sits above the restart-timeout parse, not the logging setup (#2347)
* fix(restarter): IServiceRestarter.cs - RestartService XML doc omits the 'timeout' parameter (impl uses inheritdoc, so the gap propagates) (#2348)
* fix(restarter): Servy.Restarter/publish.ps1 - comment-based help documents a -Version parameter that the param() block does not declare (#2358)
* fix(ui): AppBootstrapper.cs - resource disposal order does not match reverse-of-construction (same family as #1202) (#1498)
* fix(ui): AppBootstrapper.OnExit - 'TryDispose' helper is misused for a Cancel() call (misleading name) (#1505)
* fix(ui): AppBootstrapper.InitializeAppAsync - splash visibility threshold (1000ms) and minimum-display delay (500ms) are inline magic numbers (#1562)
* fix(ui): BulkObservableCollection - duplicated reset-notification block in AddRange and TrimToSize (#1568)
* fix(ui): AppBootstrapper.InitializeAppAsync - bool.TryParse(out showSplash) resets default 'true' to 'false' on malformed first arg (#1573)
* fix(ui): AppBootstrapper.OnStartup - 'FATAL: AppDomain Unhandled Exception.Process is terminating' missing space between sentences (#1574)
* fix(ui): Servy.UI HelpService - duplicated Process.Start+dispose 'open external URL' block in OpenDocumentation and CheckUpdates (#1585)
* fix(ui): WpfUiDispatcher.InvokeAsync(Action, DispatcherPriority) - 'if (_dispatcher == null) return;' is dead code; field is set in ctor via 'Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher' (#1588)
* fix(ui): ICursorService.SetWaitCursor returns IDisposable that two callers discard, then manually call ResetCursor in finally (API misuse / contract drift) (#1593)
* fix(ui): AppBootstrapper.cs - direct CLI invocation 'Servy.exe MyService' silently drops the service name when first positional arg isn't 'true'/'false' (#1719)
* fix(ui): App.xaml.cs - ServiceProvider singletons never disposed on OnExit (#1749)
* fix(ui): AppBootstrapper.cs - DispatcherUnhandledException handler shows MessageBox unconditionally; recurring background-tick faults cause modal-dialog spam (#1762)
* fix(ui): ServiceConfigurationValidator.cs (Servy & Servy.Manager) - XML doc references warnings, but ValidationResult has no Warnings and the code only shows errors (#1775)
* fix(ui): AppBootstrapper.cs - InitializeAppAsync catch block calls app.Shutdown() with no exit code; critical startup failures exit 0 and look green to CI/service wrappers (#1787)
* fix(ui): ImportGuard.cs - ValidateFileSizeAsync silently returns false when Path.GetFullPath throws, leaving the user with no feedback (#1803)
* fix(ui): AppBootstrapper.cs - FileSystemWatcher.Error handler logs a warning without capturing the underlying exception (#1841)
* fix(ui): AppBootstrapper.cs - InitializeAppAsync discards CopyEmbeddedResource's success bool; UI starts normally even when Servy.Service.exe / handle.exe extraction failed (#1858)
* fix(ui): ServiceCommands.cs - GUI ImportConfigAsync lacks UNC/reparse/protected-folder guards that CLI ImportServiceCommand enforces (#1861)
* fix(ui): AppBootstrapper.cs - hardcoded English MessageBox for missing handle.exe, while sibling failures use Strings.resx (#1923)
* fix(ui,core): App.xaml.cs (Servy, Servy.Manager) and ProcessHelper.cs - three more sites use Path.IsPathRooted as an 'is absolute' check (follow-up to #1849) (#1866)
* fix(ui): ImportGuard.cs and ExportServiceCommand.cs - same Contains("\UNC\") false-positive as #1875, but in two more files (#1879)
* fix(ui): AppBootstrapper.cs - OnExit calls CleanupAvailabilityWatcher() outside TryRun, breaking deterministic cleanup if Dispose throws (#1886)
* fix(ui): AppBootstrapper.cs - OnStartup re-checks _options for null even though the readonly field cannot be null after construction (#1943)
* fix(ui): ImportGuard.cs - reserved-device-name guard only checks first filename segment (mirror of #1939 in the UI security pipeline) (#1951)
* fix(ui): ServiceCommands.cs - Synchronous IsServiceInstalled and GetServiceStartupType run on the UI thread inside async methods (#1978)
* fix(ui): AppBootstrapper.cs - Dead null-conditional on readonly _appLifetimeCts field (#2007)
* fix(ui): AppBootstrapper.cs - Stale comment claims 'async void monitor' but method is async Task (#2008)
* fix(ui): AppBootstrapper.cs - FileSystemWatcher.Error handler is anonymous and never detached on cleanup (#2009)
* fix(ui): MainWindow.OnClosed calls Logger.Shutdown() before App.OnExit, silently dropping disposal warnings (#2027)
* fix(ui): AppBootstrapper.cs - FileSystemWatcher.Error in availability monitor only logs; does not refresh state, leaving UI stale after a buffer overflow (#2036)
* fix(ui): HelpService.CheckUpdates - HttpResponseMessage from GetAsync is never disposed, leaking the response object and pinning pooled connections longer than necessary (#2045)
* fix(ui): DesignTimeMocks.cs - DesignTimeServiceRepository declares duplicate GetByName overload that isn't on IServiceRepository (#2085)
* fix(ui): AsyncCommand.Execute - OperationCanceledException logged as Error, inconsistent with ServiceManager and noisy on user cancel (#2094)
* fix(ui): BulkObservableCollection.AddRange - partial mutation when source enumeration throws midway, leaves UI bindings out of sync (#2095)
* fix(ui): HelpService.CheckUpdates - non-numeric latest tag (e.g. 'v1.0.0-rc.1') silently parses to 0.0.0.0 and tells users 'no updates available' (#2128)
* fix(ui): DesignTimeMocks.cs DesignTimeHelpService - three orphan method overloads not on IHelpService (sibling of #2085) (#2145)
* fix(ui): InverseBooleanConverter.cs - ConvertBack XML doc claims 'otherwise true' but the method returns Binding.DoNothing (#2236)
* fix(ui): IHelpService.cs - OpenDocumentation 'caption' param doc copy-pasted from CheckUpdates (says 'during the update check') (#2342)
* fix(ui): BulkObservableCollection.cs - TrimToSize XML doc references ".NET Framework 4.8" but the project targets net10.0-windows (#2251)
* fix(ui): DesignTimeMocks.cs (Servy.UI) - DesignTimeCursorService.SetWaitCursor doc says 'Returns a dummy disposable' but the method returns void (#2354)
* fix(ui): MessageBoxService.cs - Application.Current.Dispatcher dereferenced without null guard (sibling WpfUiDispatcher guards it) (#2361)
* fix(desktop,manager): SplashWindow.xaml.cs (Servy + Servy.Manager) - leftover French XML doc comment 'Logique d'interaction pour…' inconsistent with English docs (#2339)
* fix(desktop): ServiceCommands.cs - rotationSizeValue ternary has dead null-coalescing branch (dto.RotationSize already non-null when > 0 is true) (#1478)
* fix(desktop): ServiceCommands.cs - XmlServiceSerializer/JsonServiceSerializer instantiated per-call instead of injected (#1491)
* fix(desktop): MainViewModel.cs - StopTimeout XML doc says 'start timeout' (copy-paste error from StartTimeout) (#1493)
* fix(desktop): MainViewModel.cs - BrowseFailureProgramPath XML doc references nonexistent property 'FailureProgramExecutablePath' (#1494)
* fix(desktop): MainViewModel.cs - inconsistent IsBusy reset (ResetIsBusy() helper vs. inline 'IsBusy = false') (#1495)
* fix(desktop): MainViewModel.cs - ResetToDefaults hardcodes RunAsLocalSystem/PreStopLogAsError instead of using AppConfig.Default* constants (#1709)
* fix(desktop): ServiceCommands.cs - Start/Stop/RestartService show generic 'Unexpected error' on UnauthorizedAccessException, unlike Install/Uninstall which show 'Admin rights required' (#1772)
* fix(desktop): ServiceCommands.cs - OperationResult.ErrorMessage is discarded on failure; users always see generic 'Unexpected error' even when the SCM returned a specific reason (#1815)
* fix(desktop): MainViewModel.cs - 50 property setters fire PropertyChanged unconditionally; only ServiceName/ServiceDisplayName check for actual change (#1950)
* fix(desktop): MainViewModel.cs - Two identical '#region Public Methods' regions in same class (#1995)
* fix(desktop): ServiceCommands.cs - same synchronous IsServiceInstalled/GetServiceStartupType freeze as #1978, this time in the desktop app (#1996)
* fix(desktop): ServiceCommands.cs - OpenManager swallows Process.Start exceptions and gives the user no feedback on failure (#1997)
* fix(desktop): ServiceConfigurationValidator depends on concrete ServiceValidationRules while Servy.Manager/Validators uses IServiceValidationRules - inconsistent coupling (#2044)
* fix(desktop): DateRotationTypeItem.cs - class summary copy-pasted from StartupTypeItem (says 'startup type' instead of date rotation type) (#2355)
* fix(desktop): MainViewModel.cs - SelectedDateRotationType / DateRotationTypes XML docs say 'startup type' (copy-pasted from startup-type members) (#2356)
* fix(desktop): ServiceCommands.cs - InstallService/UninstallService call IsServiceInstalled outside try/catch (asymmetric with Start/Stop/Restart) (#2360)
* fix(desktop): MainViewModel.cs - ServiceName XML doc claims it updates a 'ServiceControllerWrapper' instance that does not exist (#2363)
* fix(manager): ConsoleViewModel.cs - unused 'using Newtonsoft.Json.Linq' import (#1472)
* fix(manager): PerformanceViewModel.cs - garbled XML doc: 'buffdouble stepX ers' (corrupted 'buffers') (#1482)
* fix(manager): ConsoleViewModel.cs - 'SECURITY CHECK' label on session-id race guard is misleading (#1500)
* fix(manager): Mappers/ServiceMapper.cs - namespace 'Servy.Manager' doesn't match folder, inconsistent with Servy.Core.Mappers convention (#1537)
* fix(manager): LogTailer.RunFromPosition - GetFileIdentity called without IServyLogger; rotation/probe failures are silently swallowed (#1542)
* fix(manager): CopyPidCommand declared as { get; set; } in three ViewModels; all other IAsyncCommand properties (incl. ServiceRowViewModel.CopyPidCommand) use { get; } (#1543)
* fix(manager): PerformanceViewModel - CopyPidCommand uses nameof(CopyPidAsync) (method) for AsyncCommand name; sibling ViewModels use nameof(CopyPidCommand) (property) (#1544)
* fix(manager): App.xaml.cs - Min/Max bounds for config values hardcoded as magic numbers; AppConfig defines Default* but no Min*/Max* siblings (#1545)
* fix(manager): DependenciesViewModel.LoadDependencyTreeAsync - redundant OnPropertyChanged(nameof(DependencyTree)) after ObservableCollection mutation (#1550)
* fix(manager): ServiceCommands.CopyPid - 'maxRetries = 5' hardcoded as local const while the matching delay lives in AppConfig.ClipboardComRetryDelayMs (#1552)
* fix(manager): MainWindow.xaml.cs - inconsistent parameter casing across HandleXxxTabSelected helpers ('consoleVM' / 'dependenciesVM' vs 'perfVm' / 'logsVm') (#1561)
* fix(manager): MainViewModel.cs - 'if (ServiceCommands == null) throw' guard duplicated across 6 command handlers; ServiceCommands is already null-guarded in ctor (#1576)
* fix(manager): MainViewModel.StopRefreshTimer - dead 'if (_appConfig != null)' check; _appConfig is set via constructor null-throw (#1577)
* fix(manager): App.xaml.cs - malformed LogLevel config value falls back silently; inconsistent with GetConfigInt which logs a warning (#1578)
* fix(manager): PerformanceViewModel.OnTickAsync - clears 'SelectedService.Pid' instead of snapshotted 'currentSelection.Pid'; can wipe PID of a different service if user changes selection mid-tick (#1579)
* fix(manager): PerformanceViewModel.CopyPidAsync - dead 'ServiceCommands == null' guard; field is set in ctor via '?? throw' (#1580)
* fix(manager): LogsViewModel.Cleanup - aliased to Dispose() makes the VM single-use; subsequent tab-switches leak CancellationTokenSource instances (#1581)
* fix(manager): DependenciesViewModel.OnTickAsync - same stale-selection PID bug as PerformanceViewModel (#1579) (#1582)
* fix(manager): CpuUsageConverter.Convert - XML doc says \<param\>The PID.\</param\> but the parameter is a double CPU usage value (#1584)
* fix(manager): Servy.Manager Service.CpuUsage - XML doc says 'Values can exceed 100.0 if the tree utilizes multiple cores' but producer ProcessHelper.GetProcessTreeMetrics clamps to 100.0 (#1587)
* fix(manager): MonitoringViewModelBase.OnTick - 'Interlocked.CompareExchange(ref _isMonitoringFlag, 1, 1)' used purely as a read; should be Volatile.Read (#1590)
* fix(manager): Servy.Manager LogEntryModel.LevelIcon - stale '// LOG: ... using .NET 4.8 switch syntax' comment; project targets modern .NET (#1591)
* fix(manager): ServiceSearchViewModelBase ctor - missing null checks for cursorService and uiDispatcher; inconsistent with rest of codebase (#1594)
* fix(manager): LogTailer.Dispose - non-atomic _isDisposed bool check; concurrent Dispose calls can double-cancel and double-dispose _disposeCts (#1614)
* fix(manager): MainViewModel.cs - Dispose leaks PerformanceVM/ConsoleVM/DependenciesVM and disposes ServiceCommands while child VMs still reference it (#1711)
* fix(manager): LogTailer.cs - batch.Clear() races with async consumer; high-volume batches arrive empty to UI (#1721)
* fix(manager): MainWindow.xaml.cs - RunAsync xmldoc claims async void but method is async Task (#1724)
* fix(manager): ServiceCommands.cs - ImportConfigAsync bypasses ExecuteLockedAsync, can race with Start/Stop/Install/Uninstall/Remove on the same service (#1727)
* fix(manager): LogsViewModel.cs - uses ObservableCollection.Add in a loop; should use BulkObservableCollection for large result sets (#1730)
* fix(manager): LogTailer.cs - unhandled exceptions trigger 1-second retry loop without circuit-breaker, spamming Logger.Error indefinitely (#1731)
* fix(manager): CpuUsageConverter.cs / RamUsageConverter.cs - design-mode check 'GetIsInDesignMode(new DependencyObject())' never returns true; designer crashes when opening MainWindow.xaml (#1733)
* fix(manager): ViewModels - OnTickAsync error logging is inconsistent across Console/Performance/Dependencies VMs (#1735)
* fix(manager): DependenciesViewModel.cs / ConsoleViewModel.cs - copy-pasted 'so we don't clear the zeros we just added' comment refers to graph zeros that don't exist here (#1761)
* fix(manager): ServiceCommands.cs - CopyPid silently fails after retries; user sees confirmation on success but nothing on failure (#1764)
* fix(manager): ViewModels/ServiceSearchViewModelBase.cs - Services collection uses plain ObservableCollection.Add in a loop; should use BulkObservableCollection like MainViewModel (#1776)
* fix(manager): MainViewModel.cs - Dispose doesn't drain _services row VMs; final snapshot leaks N ServiceRowViewModels with attached PropertyChanged handlers (#1777)
* fix(manager): LogEntryModel.cs - LevelIcon switch has no case for EventLogLevel.Critical (or Verbose); Critical events get the Info icon in LogsView (#1793)
* fix(manager): ServiceSearchViewModelBase.cs - SearchServicesAsync mutates Services without re-checking the token after await; an older search can overwrite a newer one's results (#1796)
* fix(manager): ConsoleView.xaml.cs - CopyMenuItem_Click uses raw Clipboard.SetText with no retry or COMException handling; transient clipboard locks crash the Manager UI (#1804)
* fix(manager): ServiceMapper.cs - GetLogOnAsDisplayName only handles LocalSystem; LocalService and NetworkService leak raw 'NT AUTHORITY\…' strings into the UI (#1825)
* fix(manager): ServiceCommands.cs - Install/Uninstall/Start/Stop discard res.ErrorMessage, always show generic Msg_UnexpectedError (#1832)
* fix(manager): ConsoleViewModel.cs - OnTickAsync mutates stale 'currentSelection' after await, can update the previous service when SelectedService changes during the DB call (#1856)
* fix(manager): PerformanceViewModel.cs - OnTickAsync graph data from previous service leaks into current view when selection changes during await (#1857)
* fix(manager): MainViewModel.cs - ExecuteBulkOperationAsync does not await the MessageBox; IsBusy/cursor reset before the user closes the dialog (#1864)
* fix(manager): LogTailer.cs - LoadHistory inline comment says '1 tick less' but code spaces synthetic timestamps by 1 millisecond (#1871)
* fix(manager): DependenciesViewModel.cs - OnTickAsync mutates stale 'currentSelection' after GetServicePidAsync; previous service's PID can overwrite the current view (#1892)
* fix(manager): LogLine.cs - Timestamp property xmldoc claims 'local time' but the value is always stored in UTC (#1898)
* fix(manager): LogTailer.cs - RunFromPosition's metadata-fallback rotation branch is dead code (covered by outer condition) (#1906)
* fix(manager): LogsViewModel.cs - FromDate/ToDate setters fire PropertyChanged twice for ToDateMinDate/FromDateMaxDate (#1908)
* fix(manager): LogsViewModel.cs - GetLogLevels excludes Critical/Verbose but xmldoc claims 'all available log levels' (#1909)
* fix(manager): MonitoringViewModelBase.cs - StartMonitoring is virtual but StopMonitoring is sealed; asymmetric override surface (mirror of #1818) (#1910)
* fix(manager): ConsoleViewModel.cs - ResetConsole's 'resetLabels' parameter is dead; every caller passes true (#1948)
* fix(manager): ServiceCommands.cs - Accidental unused 'using static System.Windows.Forms.VisualStyles.VisualStyleElement.Window' (#1969)
* fix(manager): ServiceCommands.cs - SemaphoreSlim leak when ConcurrentDictionary.GetOrAdd factory races (#1989)
* fix(manager): MainViewModel.cs - DTO startup type clobbers freshly-fetched OS value on first refresh (#1994)
* fix(manager): ConsoleViewModel.cs - RequestScroll and RequestStatePreservation event delegates never unsubscribed on Dispose, retaining the View (#1998)
* fix(manager): ConsoleViewModel.cs - RequestStatePreservation event raised but never subscribed by any view; the 'preserve UI selection during log updates' contract is silently broken (#2001)
* fix(manager): ServiceMapper.cs - Stale 'future-proofing' comment promises checks for LocalService/NetworkService that are already implemented two lines above (#2004)
* fix(manager): ServiceCommands.RemoveServiceAsync - wraps async DeleteAsync in Task.Run, dropping the outer CancellationToken (#2017)
* fix(manager): ServiceCommands.Dispose - disposes SemaphoreSlim instances without guarding against concurrent in-flight operations (#2018)
* fix(manager): ServiceCommands.GetServiceDomain - drops CancellationToken on the repository fetch, blocking cancel during DB I/O (#2028)
* fix(manager): LogTailer.cs - Comment claims 'EXPONENTIAL BACKOFF' but the formula is linear (baseDelay * attempts) (#2029)
* fix(manager): IServiceCommands.cs - \<param name="showMessageBox""\> has a stray double-quote in three places (#2034)
* fix(manager): DependenciesViewModel.LoadDependencyTreeAsync - DependencyTree.Clear() runs before SelectedService null-check, causing UI flash when no service is selected (#2041)
* fix(manager): MainViewModel / LogsViewModel / DependenciesViewModel - Interlocked CTS-swap pattern races between Dispose and newCts.Token read, can throw ObjectDisposedException (#2042)
* fix(manager): LogTailer.RunFromPosition - position tracker uses reader.CurrentEncoding.GetByteCount, mis-counts on non-UTF8 BOM-less files and can drop bytes on transient error (#2064)
* fix(manager): PerformanceViewModel.cs - Task.Run drops CancellationToken in OnTickAsync, asymmetric with Servy.Manager ServiceMapper.ToModelAsync (#2081)
* fix(manager): ServiceMapper.GetLogOnAsDisplayName - does not recognize NT AUTHORITY\SYSTEM / .\LocalSystem aliases for the LocalSystem account, leaks raw SCM string into the UI (#2087)
* fix(manager): MainWindow.xaml.cs RunAsync / MainTabControl_SelectionChangedAsync - OperationCanceledException logged as Error on every tab switch / window close (#2096)
* fix(manager): LogsViewModel.Search - oldCts.Cancel() / Dispose() lack try/catch and finally; inconsistent with Cleanup() and leaks the CTS if Cancel throws (#2103)
* fix(manager): MonitoringViewModelBase / PerformanceViewModel / ConsoleViewModel - same Interlocked CTS-swap race as #2042 in shared base + two un-listed ViewModels (#2114)
* fix(manager): ServiceManager.GetAllServices - silent partial results when cancellation fires mid-Parallel.ForEach (#2123)
* fix(manager): ServiceSearchViewModelBase - same Interlocked CTS-swap race as #2042/#2114; concurrent SearchCommand vs. Dispose leaks the new CTS (#2127)
* fix(manager): oldCts.Cancel()/Dispose() lack try/catch in 11 additional ViewModel sites (sibling of #2103) (#2137)
* fix(manager): ServiceRowViewModel - StartCommand is enabled in StartPending/StopPending/Paused/None states, causing SCM errors on click (#2138)
* fix(manager): ConsoleViewModel.SwitchServiceAsync - List.Sort by Timestamp is unstable, so stdout/stderr lines with tied synthetic timestamps interleave non-deterministically in history (#2143)
* fix(manager): CpuUsageConverter and RamUsageConverter - near-identical scaffolding can be extracted into a shared base or generic (#2178)
* fix(manager): LogTailer.Dispose - _disposeCts.Cancel() / Dispose() lack try/catch; CTS leaks if Cancel throws (sibling of #2103 / #2137) (#2205)
* fix(manager): ConsoleView.xaml.cs CopyMenuItem_Click - Thread.Sleep retry loop runs on the WPF UI thread; freezes UI on clipboard contention (asymmetric with ServiceCommands.CopyPid which uses async Task.Delay) (#2229)
* fix(manager): ServiceSearchViewModelBase.SearchServicesAsync - stale superseded search clobbers the newer search's IsBusy/cursor/button state in finally (#2247)
* fix(manager): DependenciesViewModel.LoadDependencyTreeAsync - superseded load's finally resets IsBusy while a newer load is still running (#2248)
* fix(manager): LogsViewModel.Search - superseded search's finally resets IsBusy/cursor/SearchButtonText while a newer search is still running (#2249)
* fix(manager): LogsViewModel.cs - ToDate setter raises redundant/spurious OnPropertyChanged(nameof(FromDateMaxDate)) (#2264)
* fix(manager): LogTailer.RunFromPosition - per-line byte-offset estimation (incl. unused 'charCount' and per-line GetByteCount) is dead; lastPosition is always overwritten by fs.Position at EOF (#2283)
* fix(manager): DesignTimeAppConfig.cs - SearchDebounceDelayMs hardcodes literal 300 instead of referencing AppConfig.DefaultSearchDebounceDelayMs (#2325)
* fix(manager): App.xaml.cs (Manager) - LogLevel uses \<inheritdoc/\> but IAppConfiguration has no LogLevel member, so docs resolve to nothing (#2333)
* fix(manager): DesignTimeAppConfig.cs - MaxBulkOperationParallelism declared public while all other IAppConfiguration members use explicit interface implementation (#2335)
* fix(manager): IServiceCommands.cs / ServiceCommands.cs - ExportServiceToXml/JsonAsync lack CancellationToken (asymmetric with Import and every other async command) (#2336)
* fix(manager): LogsViewModel.cs - Search() XML doc references nonexistent \<see cref="Logs"/\> member (#2337)
* fix(manager): MainViewModel.cs - SearchServicesAsync finally resets IsBusy/cursor/button even when superseded by a newer search (#2338)
* fix(manager): IServiceCommands.cs / ServiceCommands.cs - CopyPid returns Task but lacks the Async suffix (inconsistent with every other async member) (#2343)
* fix(manager): IServiceCommands.cs - CopyPid \<param\> doc says 'The service to configure' (copy-pasted from ConfigureServiceAsync) (#2344)
* fix(manager): IServiceConfigurationValidator.cs - Validate returns Task\<bool\> but lacks the Async suffix (#2345)
* fix(manager): DependenciesView.xaml.cs - class summary copy-pasted from ConsoleView (says 'live-monitoring stdout/stderr') (#2346)
* fix(manager): MainWindow.xaml.cs - HandleMainTabSelected XML doc omits the consoleVm parameter (#2357)
* fix(manager): Cannot remove service with status "Not Installed" - Uninstall button greyed out (#2904)
* fix(manager,core): ServiceMapper.cs / ServiceAccounts.cs - XML doc/comment claims service-account strings come from WMI, but Servy uses no WMI (#2294)
* fix(cli): BaseCommand.ExecuteWithHandling - sync path missing OperationCanceledException catch present in async sibling (#1473)
* fix(cli): ImportServiceCommand.ProcessImportInternalAsync - same content is deserialized twice (once for validation, again inside repoImporter) (#1617)
* fix(cli): Program.cs - 'using System.Diagnostics' under #if !DEBUG is dead; nothing in the file references the namespace in Release (#1649)
* fix(cli): InstallServiceOptions.cs - XML doc 'Possible values' lists out of sync with [Option] HelpText (missing AutomaticDelayedStart, missing None) (#1656)
* fix(cli): Servy.CLI/Program.cs - Run() extracts embedded resources on every invocation, including --help and --version (#1760)
* fix(cli): ImportServiceCommand -> ServiceValidationRules - validator calls NativeMethods.ValidateCredentials (LogonUser) on imported user/password, but the deserializer immediately resets them to LocalSystem; failed imports can lock out the target account for nothing (#1781)
* fix(cli): ImportServiceCommand.cs - input path lacks the UNC block and junction/symlink resolution that ExportServiceCommand applies; admin imports can silently pull from \attacker\share via a junction (#1783)
* fix(cli): ImportServiceCommand.cs / ExportServiceCommand.cs - UNC infiltration/exfiltration guard bypassed via NTFS junction; check runs on un-resolved path only (#1786)
* fix(cli): ImportServiceCommand.cs / ExportServiceCommand.cs - file-level symlink bypasses UNC infiltration/exfiltration guard added in #1786; only directory junctions are resolved (#1790)
* fix(cli): ImportServiceCommand.cs - repoImporter return value discarded; CLI import reports success even when UpsertAsync persists 0 rows (#1794)
* fix(cli): ImportServiceCommand.cs - Reparse-point guard only inspects immediate parent directory; intermediate ancestor junctions bypass the check (#1795)
* fix(cli): Import/ExportServiceCommand - duplicate ConfigFileType parsing logic (TryParseFileType vs inline parse) (#1800)
* fix(cli): ExportServiceCommand.cs - typeLabel uses culture-dependent ToUpper() instead of ToUpperInvariant() (#1801)
* fix(cli): InstallServiceOptions.cs - broken XML doc cref 'Constants.DefaultUseLocalTimeForRotation' (no such symbol); actual default lives on AppConfig (#1814)
* fix(cli): BaseCommand.cs - HandleException builds error messages with hardcoded English ('Failed to {action}', 'Suggestion:'), while other failure paths localize via Strings.resx (#1827)
* fix(cli): Program.cs - EnsureEventSourceExists runs before argument parsing, forcing admin rights for --help / --version on first run (#1830)
* fix(cli): ImportServiceCommand.cs - UNC import guard bypassed by mapped network drive (DriveType.Network not checked) (#1831)
* fix(cli): InstallServiceCommand.cs - duplicate ParseEnumOption shadows ConfigParser.ParseEnum and silently swallows invalid enum values (#1845)
* fix(cli): ImportServiceCommand.cs - UNC normalization check uses Contains("\UNC\"), false-positives on local paths with a folder literally named UNC (#1875)
* fix(cli): ExportServiceCommand.cs - SaveFile writes content BEFORE the GetFinalPathNameByHandle UNC verification; data leaves the box before the security check fires (#1876)
* fix(cli): ExportServiceCommand.cs - SaveFile's outer catch re-wraps the deliberate UNC SecurityException, hiding the specific reason (#1887)
* fix(cli): ImportServiceCommand.cs - reserved-device-name guard only checks the FIRST filename segment; siblings (e.g. service.CON.json) slip through (#1939)
* fix(cli): ImportServiceCommand.cs - fileInfo.Length size check uses cached state from before the security probes, allowing files that grow past MaxConfigFileSizeBytes to be loaded fully into memory (#1946)
* fix(cli): ExportServiceCommand.SaveFile - OpenOrCreate without SetLength leaves trailing bytes from previous export when overwriting a longer file (#2019)
* fix(cli): ImportServiceCommand - Inlines existence and size check instead of using ImportGuard.ValidatePathAndSize (#2022)
* fix(cli): ExportServiceCommand.SaveFile - reserved-device-name check rejects valid filenames where 'CON'/'NUL'/etc. appears as a non-leading segment (#2038)
* fix(cli): ExportServiceCommand.SaveFile - generic catch-block File.Delete can erase pre-existing user data on transient I/O failure (#2039)
* fix(cli): ServiceInstallValidator.MapEnum - Enum.IsDefined rejects valid combined values, silently breaking any future [Flags] enum (same root cause as #2014) (#2040)
* fix(cli): RestartServiceCommand.cs - GetServiceStartupType drops CancellationToken, inconsistent with StartServiceCommand (#2076)
* fix(cli): UninstallServiceCommand.cs - repository DeleteAsync drops CancellationToken after SCM uninstall succeeds (#2077)
* fix(cli): ExportServiceCommand.SaveFile - protected-folder check evaluates input path, not resolved path; symlink can redirect write into a system directory (#2113)
* fix(cli): Program.cs Main - finally-block disposal cascade is not exception-safe (same pattern as #2109) (#2136)
* fix(cli): Program.cs Run - embedded ServyServiceCLI.exe copy failure only prints to Console; CLI continues with degraded/missing service binary while Servy.UI throws on the same failure (#2149)
* fix(cli): ServiceInstallValidator.MapInt - culture-sensitive int.TryParse diverges from ConfigParser.ParseInt (InvariantCulture) (#2156)
* fix(cli): ExportServiceCommand.SaveFile - SecurityException catch does not delete the stub file created by FileStream.OpenOrCreate, leaving 0-byte artifacts on disk (#2167)
* fix(cli): ExportServiceCommand.SaveFile - handle-resolution validation block is silently skipped when GetFinalPathNameByHandle returns 0, bypassing UNC and protected-folder re-checks (#2195)
* fix(cli): ExportServiceCommand.SaveFile - generic catch reports ordinary write failures (disk full, sharing violation, ACL denial) as 'Security Guard Failure: Target file handle validation rejected' (#2237)
* fix(cli): service-control commands - Start/Stop/Restart/Uninstall share a near-identical Execute skeleton (#2532)
* fix(psm1): Servy.psm1 - Format-SecureLogMessage hardcodes sensitive field list, decoupled from CLI options (#722)
* fix(psm1): misleading 'CLI moved or deleted' message also fires when CLI was never present at module load (#1496)
* fix(psm1): Invoke-ServyCli - 'null check' on $exitCode is dead (Process.ExitCode is non-nullable int) (#1497)
* fix(psm1): Marshal.PtrToStringAuto used with BSTR; PtrToStringBSTR is the canonical pair to SecureStringToBSTR (#1504)
* fix(psm1): PreLaunchTimeout PS ValidateRange (0..86400) does not match C# Max (0..1000) (#1516)
* fix(psm1): Install-ServyService - session-level $env:SERVY_PASSWORD is unconditionally Remove-Item'd in finally, breaking batch use (#1632)
* fix(psm1): Invoke-ServyCli - magic numbers 50ms (poll interval) and 5000ms (kill timeout) repeated three times inline (#1633)
* fix(psm1): Set-ServyConfig accepts zero or negative MaxBufferChars/TimeoutSeconds without validation (#1670)
* fix(psm1): -Deps ValidatePattern rejects valid service names containing dots (#1694)
* fix(psm1): -User ValidatePattern rejects gMSA accounts and UPN-style usernames (#1707)
* fix(psm1): Invoke-ServyCli omits StandardOutputEncoding/StandardErrorEncoding, mangles non-ASCII CLI output (#1715)
* fix(psm1): PreLaunchTimeout ValidateRange caps at 1000s while siblings allow 86400s (#1742)
* fix(psm1): Format-SecureLogMessage regex breaks on values containing escaped quotes, leaking the tail of sensitive arguments (#1860)
* fix(psm1): Format-SecureLogMessage uses [regex]::Replace with a script block, but PowerShell 2.0 cannot auto-convert script blocks to MatchEvaluator delegates (#1873)
* fix(psm1): Assert-Administrator calls $identity.Dispose() but WindowsIdentity does not implement IDisposable until .NET 4.5; throws on PS 2.0 / .NET 3.5 (#1924)
* fix(psm1): Install-ServyService silently drops password when PtrToStringBSTR yields empty string (#1967)
* fix(psm1): Invoke-ServyCli timeout calls Process.Kill() which orphans CLI child processes (#1977)
* fix(psm1): --envVars and --params values are exposed on the CLI process command line, defeating the log-scrubbing in Format-SecureLogMessage (#1986)
* fix(psm1): Format-SecureLogMessage unquoted-value pattern only masks first whitespace-delimited token, leaving multi-word values exposed (#1992)
* fix(psm1): Install-ServyService docstring EXAMPLE uses the deprecated -EnableRotation switch that the same module warns about at runtime (#2005)
* fix(psm1): Install-ServyService - DEVELOPER NOTE describes auto-derived 1:1 param mapping, but code uses an explicit $paramMapping hashtable (#2260)
* fix(psm1): Stdout/Stderr/PreLaunch* path validators reject bare relative filenames (empty-parent), inconsistent with Export Path validator (#2289)
* fix(psm1): stale comment: EnvVars 28,000-char cap is justified by 'CLI argument' limit, but EnvVars is now passed via environment variable, not the command line (#2303)
* fix(psm1): Install-ServyService -Deps ValidatePattern rejects '$', blocking dependencies on SQL Server named-instance services (MSSQL$INSTANCE) (#2312)
* fix(psm1): Params/PreLaunchParams/PostLaunchParams/PreStopParams/PostStopParams/FailureProgramParams lack the [ValidateLength] cap that EnvVars/PreLaunchEnv have, despite all being injected via environment variables (#2322)
* test(tests): tests/test.ps1 - Second '--' separator before Exclude filter makes the XAML/g.cs runsettings exclusion never reach vstest (#2023)
* fix(notifications): ServySecurity.ps1 Protect-SensitiveString - declares ValueFromPipeline=$true but has no process { } block, so pipeline input only processes the last value (#1513)
* fix(notifications): ServyFailureEmail.ps1 - ConvertTo-HtmlSafe doc claims 'PowerShell 2.0' compatibility, but script #Requires -Version 3.0 (#1503)
* fix(notifications): Servy-Watermark.psm1 - Update-Watermark failures create a feedback loop in the notification pipeline (no '^Failed to update timestamp file' filter) (#1533)
* fix(notifications): ServyFailureNotification.ps1 - stale comment references nonexistent EventIds.cs constant 'ScriptDependencyMissing' (#1536)
* fix(notifications): ServyFailureNotification.ps1 / EventIds.cs - event ID 3104 duplicated between PowerShell ('EVENT_ID_DEPENDENCY_ERROR') and C# ('ScheduledTaskScriptDependencyError') (same family as #1396) (#1618)
* fix(notifications): Write-ServyLog.ps1 - rotated log files never deleted; unbounded disk growth over time (#1621)
* fix(notifications): Write-ServyLog.ps1 - same-second rotation overwrites previously rotated log with Rename-Item -Force (#1622)
* fix(notifications): ServyFailureEmail.ps1 Send-NotificationEmail - ValueFromPipeline=$true without a process { } block (same family as #1513) (#1623)
* fix(notifications): Servy-Watermark.psm1 Write-FallbackError - Write-Host with -ForegroundColor produces nothing in Task Scheduler context (#1624)
* fix(notifications): ServyFailureNotification.ps1 - magic numbers for toast tag length (64), expiration (5 min) and inter-toast delay (500ms) (#1625)
* fix(notifications): ServyFailureEmail.ps1 - Port reader missing whitespace tolerance that UseSsl / TimeoutMs readers have (#1626)
* fix(notifications): ServyFailureEmail.ps1 - smtpServer/From/To validated with IsNullOrEmpty; whitespace-only values pass the gate (#1627)
* fix(notifications): Get-ServyLastErrors.ps1 - broken indentation around fallback dependency check (lines 87-101) (#1628)
* fix(notifications): Write-ServyLog.ps1 - rotation cleanup pattern resolves to '*.log' because $baseName_ is parsed as one variable (#1674)
* fix(notifications): Servy-Watermark.psm1 - Update-Watermark has a TOCTOU lost-update race between concurrent script instances (#1676)
* fix(notifications): Write-ServyLog.ps1 - collision-suffix rotation produces files ending in '.N' that the cleanup glob never matches (#1682)
* fix(notifications): Servy-Watermark.psm1 - Update-Watermark leaks StreamReader/StreamWriter and writes a UTF-8 BOM on every truncate (#1748)
* fix(notifications): Servy-Watermark.psm1 - ConvertFrom-ServyEventMessage regex fails on multiline event messages; service name shows as 'Unknown Service' whenever an exception is logged (#1774)
* fix(notifications): ServyFailureEmail.ps1 - Protect-SensitiveString regex timeout crashes the script with the watermark un-advanced, producing an infinite restart loop on the same event (#1780)
* fix(notifications): ServyFailureNotification.ps1 - Protect-SensitiveString regex timeout in Show-Notification halts the queue and never advances the watermark, producing an infinite retry loop on the poison event (#1811)
* fix(notifications): Write-ServyLog.ps1 - collision-retry loop's 'while (Test-Path $target -and $attempt -lt 100)' is parsed as a Test-Path command and throws ParameterBindingException (#1899)
* fix(notifications): ServyFailureNotification.ps1 - Show-Notification returns $true immediately after notifier.Show() (async); watermark advances even when the Failed event later signals delivery failure (#1925)
* fix(notifications): Servy-Watermark.psm1 - AddTicks(1) + strict \> filter can silently drop events whose TimeCreated equals prev+1 tick (#2003)
* fix(notifications): ServySecurity.ps1 - 'keep in sync' comment incorrectly lists Servy.psm1's Format-SecureLogMessage (#2026)
* fix(notifications): ServyFailureNotification.ps1 - $ServiceName not masked in toast title, leaks raw event data (#2032)
* fix(notifications): ServySecurity.ps1 Protect-SensitiveString - space-separator branch only masks first token, leaking multi-word values (same root cause as #1992 but in this PS1 script) (#2056)
* fix(notifications): Write-ServyLog.ps1 - comment says 'no BOM' but Encoding.UTF8 emits a BOM; first write to a new log file is prefixed with U+FEFF bytes (#2057)
* fix(notifications): ServyFailureEmail.ps1 - ServicePointManager.SecurityProtocol not pinned, EnableSsl can negotiate down to SSL3/TLS1.0 on older Windows Server hosts (#2078)
* fix(notifications): Write-ServyLog.ps1 - rotation TOCTOU and unlocked AppendAllText race when multiple processes share a log file (#2088)
* fix(notifications): ServyFailureEmail.ps1 Send-NotificationEmail - generic catch classifies permanent errors (e.g. CRLF in Subject, MailMessage validation) as TransientFailure, freezing the email queue forever (#2093)
* fix(notifications): ServyFailureEmail.ps1 - 'To' validation regex rejects multi-recipient configurations even though MailMessage.To.Add supports them (#2107)
* fix(notifications): ServyFailureNotification.ps1 Show-Notification - 750ms add_Failed wait misses async toast delivery failures (Focus Assist, disabled notifications, OS suppression); watermark advances and error is lost forever (#2108)
* fix(notifications): Servy-Watermark.psm1 Update-Watermark - duplicate notifications when lock contention exceeds 1s budget (#2194)
* fix(notifications): ServyFailureEmail.xml - RunOnlyIfNetworkAvailable is false, so the task fires on every Servy error event even when no network is reachable (#2209)
* fix(notifications): ServyFailureEmail.vbs / ServyFailureNotification.vbs - shell.Run exit code discarded, so Task Scheduler always records 0x0 even when the PowerShell child fails (#2210)
* fix(notifications): ServyFailureEmail.ps1 Send-NotificationEmail - '-bor Tls12/Tls13' does not pin TLS; SSL3/TLS 1.0 stay enabled where the runtime default included them (#2225)
* fix(notifications): setup/taskschd/ServyFailureNotification.xml + ServyFailureEmail.xml - DisallowStartIfOnBatteries=true combined with StartWhenAvailable=false silently drops failure alerts on battery-powered hosts (#2234)
* fix(notifications): Write-ServyLog.ps1 - SHA256 instance created per call is never disposed (handle/memory churn under frequent logging) (#2252)
* fix(notifications): Write-ServyLog.ps1 - AbandonedMutexException silently drops the log line and re-abandons the mutex, permanently disabling file logging until process restart (#2253)
* fix(notifications): ServyFailureEmail.ps1 / ServyFailureNotification.ps1 - dangling, nonsensical comment inside the dependency-missing Write-EventLog block (#2284)
* fix(notifications): ServyFailureNotification.ps1 - if CreateToastNotifier throws, $notifier stays null and $notifier.Show() NPEs; the 'fall back gracefully to standard delivery' comment is not implemented (#2285)
* fix(notifications): ServySecurity.ps1 - header says masker parity is with 'Servy.Core' but the inline sync comment correctly points to Servy.Service/Helpers/ServiceHelper.cs (#2290)
* fix(notifications): ServyFailureEmail.ps1 - multi-recipient validation block (lines 209-224) is dedented to column 0, breaking Send-NotificationEmail indentation (#2291)
* fix(notifications): ServyFailureNotification.ps1 - no 'permanent failure advances watermark' path (asymmetric with ServyFailureEmail.ps1); a permanently-undeliverable toast stalls the queue forever (#2292)
* fix(notifications): ServyFailureNotification.ps1 - no-op 'continue' in delivery-status switch with a nonsensical comment; loop break is actually handled by the if below (#2296)
* fix(notifications): Servy-Watermark.psm1 - Read-Watermark does not Trim() file content before ParseExact, asymmetric with Update-Watermark which does (#2308)
* fix(notifications): ServyFailureNotification.ps1 - Show-Notification's add_Failed handler calls Write-FallbackError from a WinRT callback thread that has no PowerShell runspace (#2309)
* fix(notifications): ServyFailureNotification.ps1 - notification-suppressed branch logs "Skipping watermark advance" but returns 'PermanentFailure', which advances the watermark and permanently drops those failures (#2311)
* fix(notifications): Write-ServyLog.ps1 - Global\ mutex creation fails for non-elevated standard users, silently dropping all fallback file logging (#2314)
* fix(notifications): Get-ServyLastErrors.ps1 - first-run query is unbounded (no -MaxEvents), loads every historical Servy error just to use the most recent one (#2315)
* fix(notifications): ServyFailureNotification.ps1 - Notification-suppression probe returns 'TransientFailure' but both comments say permanent / 'save the watermark', causing head-of-line blocking (#2316)
* fix(notifications): ServyFailureEmail.ps1 - SmtpException classification treats GeneralFailure (-1) as transient, stalling the queue forever on permanent auth/config errors (#2318)
* fix(notifications): ServyFailureNotification.ps1 - Unreachable catch [RegexMatchTimeoutException] around Protect-SensitiveString (#2320)
* fix(notifications): Get-ServyLastErrors.ps1 - first-run -MaxEvents 1 defeats the feedback-loop pre-filter, masking a genuine crash (#2321)
* fix(bump-runtime): per-file try/catch is broken by ErrorActionPreference=Stop; one bad file aborts the whole runtime bump (#1657)
* fix(bump-runtime): doesn't update global.json SDK version; CI breaks after runtime bump (#1698)
* fix(bump-runtime): global.json version regex only updates major.minor, leaves stale build number that may not exist as an SDK (#2063)
* fix(bump-runtime): Get-FileEncoding.ps1 - UTF-32 Big Endian BOM (00 00 FE FF) is not detected; UTF-32 BE files are misclassified as UTF-8 (#2201)
* fix(bump-version): Update-FileContent - Write-Error + ErrorActionPreference='Stop' makes 'return' dead code; one missing pattern aborts whole bump mid-flight (#1521)
* fix(bump-version): no per-file isolation; one bad file aborts the entire version bump (related to #1657) (#1658)
* fix(bump-version): DESCRIPTION lists publish.ps1/publish-sc.ps1/publish-fd.ps1 as updated targets, but the script never touches them (#1756)
* fix(bump-version): Update-FileContent silently returns and exits 0 when regex pattern stops matching, allowing stale versions to ship (#1789)
* fix(bump-version): version-tag regex does not support \<Tag Condition="..."\> form, silently skipping conditional version metadata (#2086)
* fix(publish): publish.ps1 / publish-sc.ps1 / publish-fd.ps1 - Tfm + Version defaults duplicated across three scripts (drift risk on bumps) (#1570)
* fix(publish): tools-config.ps1 - Resolve-Tool reads undefined $envPath; SERVY_TOOL_* env var lookup is dead code (#1620)
* fix(publish): signpath.ps1 - 'Write-Error … return' pattern at six sites swallows fatal errors when called inside try/catch (#1629)
* fix(publish): publish-common.ps1 Build-Installer - magic numbers maxRetry=3 and Start-Sleep -Seconds 2 should be parameters/constants (#1630)
* fix(publish): signpath.ps1 - inline comments treated as part of config value, breaking SIGN flag check (#1688)
* fix(publish): signpath.ps1 - BuildData.Url constructed with no validation that GitHub env vars are set (#1689)
* fix(publish): publish-common.ps1 - Build-Installer retry loop catches all exceptions, wasting time on non-transient errors (#1692)
* fix(publish): publish.ps1 - $LASTEXITCODE check after PowerShell child scripts is unreliable (#1700)
* fix(publish): publish-sc.ps1 - Step 3 packaging catch block writes an error but never sets a non-zero exit code; failure leaves the workflow green (#1757)
* fix(publish): publish.ps1 - outer catch swallows failures and never sets a non-zero exit code; CI sees green on red builds (#1768)
* fix(publish): tools-config.ps1 - Resolve-Tool's Get-Command lookup omits -CommandType Application; an alias/function/script with the tool's name shadows the real executable (#1779)
* fix(publish): publish-res.ps1 - local Assert-LastExitCode duplicates common-helpers.ps1 but is missing the 'exit $LASTEXITCODE' line (#1791)
* fix(publish): publish-common.ps1 - New-PortablePackage passes paths via Start-Process -ArgumentList; breaks the 7z command if the package path contains a space (#1926)
* fix(publish): publish-common.ps1 Build-Installer - AV-lock retry regex never matches; only retries on the rare LASTEXITCODE=-1 (#2033)
* fix(publish): signpath.ps1 - failed signing leaves orphan $Path.signed on disk; a later run silently moves the stale artifact over the real binary (#2092)
* fix(publish): publish-res-{debug,release}.ps1 (×8 files) - builds a self-referential path '..\\<SelfDir\>\Resources' instead of 'Resources' (#2186)
* fix(publish): signpath.ps1 - inline-comment regex strips '\s+#.*' from inside quoted values, dropping the closing quote and corrupting the value (#2199)
* fix(publish): signpath.ps1 - 'elif' is not a PowerShell keyword; single-quoted and unquoted config values are never parsed (signing silently mis-skipped) (#2313)
* fix(publish): publish-res.ps1 - two large commented-out artifact-copy blocks left in the script (#2530)
* fix(publish): setup/publish.ps1 - comment-based help still documents a framework-dependent build and a -IncludeFrameworkDependent switch the script no longer implements (#2563)
* ci: Multiple workflows (sonar/scoop/choco/changelog/bump-version/dotnet-reflection/build/sbom/wiki/release) - Third-party actions pinned to mutable tags (same family as #607, #1304, #1309, #1342) (#1360)
* ci(dotnet): .github/actions/setup-dotnet/action.yml - Authenticode SignerCertificate.Subject regex check uses unanchored substring match, allowing any cert whose O= field contains 'Microsoft Corporation' as a substring (#2204)
* ci(dotnet): setup-dotnet/action.yml - comment claims 'Using -Version instead of -Channel' but the script passes -JsonFile (#2560)
* ci(build): build.yml - dotnet restore loop ignores $LASTEXITCODE; later --no-restore builds fail with misleading error (#1734)
* ci(test.yml): Third-party actions pinned to mutable tags, supply chain risk (same as #607, different workflow) (#1304)
* ci(test.yml): $args shadowed in test loop; PowerShell automatic variable should not be reassigned (#1699)
* ci(test.yml): 'dotnet tool install dotnet-reportgenerator-globaltool --version 5.*' uses a floating major version, breaking build reproducibility (#1940)
* ci(security): security.yml - Third-party actions pinned to mutable tags, supply chain risk in the security-audit workflow itself (same as #607, #1304) (#1309)
* ci(sonar): sonar.yml SONAR_TOKEN secret interpolated directly into shell command instead of using env var (#1673)
* ci(publish): publish.yml - Third-party actions pinned to mutable tags, supply chain risk (#607)
* ci(publish.ps1): version extraction reads stale parameter default from publish.ps1, always yields empty string (#1690)
* ci(publish): publish.yml - section comment says 'Extract Version from setup/publish.ps1' but the step reads setup/build-config.ps1 (#2559)
* ci(bump-version): minor-version rollover at 9 prevents 10+ minor versions; never publishes 8.10, 9.11, etc. (#1648)
* ci(bump-version): leftover commented-out tag-resolution block in 'Set version vars' step (#1669)
* ci(bump-version): unchecked 'git push' calls on main and net48 branches; same failure mode as #1729 and #1869 (#1881)
* ci(bump-version.ps1): ./bump-version.ps1 invoked without Invoke-Git/exit-code check; script failure is silently treated as 'no changes to commit' (#2203)
* ci(winget): winget.yml - winget-releaser action pinned by SHA with no version comment, unlike every other pinned action in the repo (#2529)
* ci(choco,scoop,bump-version): choco.yml, scoop.yml & bump-version.yml - identical 'Set version vars' tag-resolution block repeated in three workflows (#2527)
* ci(choco): chocolateyuninstall.ps1 - Test-Path fails on UninstallString with quoted path or embedded args, silently skips uninstall (#1691)
* ci(choco): choco.yml - choco pack / choco push native exit codes are not checked; a failed pack still triggers a push that can upload a stale nupkg or report green on a broken package (#1812)
* ci(choco): chocolateyuninstall.ps1 - $extraArgs is parsed from the registry UninstallString but then silently discarded; any registered uninstall flags are ignored (#2197)
* ci(choco): choco.yml - retry loop never aborts a paused rebase; one git pull conflict deadlocks all 5 attempts (#2216)
* ci(choco): choco.yml - 'nothing to commit' check uses '$(git status --porcelain) -eq $null', deviating from the '-ne '''' idiom in scoop.yml/bump-version.yml (#2561)
* ci(scoop): scoop.yml - Extras PR step uses 'git push --force' instead of '--force-with-lease', risking overwrite of concurrent updates (#1693)
* ci(scoop): scoop.yml - 'if (git show-ref --verify --quiet ...)' always evaluates to false in PowerShell (#1683)
* ci(scoop): scoop.yml - Write-ScoopManifest doubles every leading-space block, producing 8-space JSON indentation under pwsh 7 (#1697)
* ci(scoop): multiple unchecked 'git pull' and 'git push' calls in the manifest-update job; same failure mode as #1729 in a different file (#1869)
* ci(sonar): 'dotnet build' failure is masked by the trailing 'dotnet-sonarscanner end' step exit code; Sonar workflow reports green on broken builds (#1771)
* ci(sonar): 'dotnet tool install dotnet-sonarscanner' has no version pin, compromising build reproducibility (#1941)
* ci(sonar): sonar.yml - SonarCloud scanner cache key omits SONAR_SCANNER_VERSION, so bumping the version constant has no effect after the first cache hit (#2202)
* ci(security): vulnerable-package detection uses fragile English string match on dotnet list output; non-en locale or SDK rewording silently passes (#1913)
* ci(sbom): sbom.yml - adds entire $env:USERPROFILE to PATH and skips integrity pinning for dotnet-CycloneDX tool (#1728)
* ci(sbom): sbom.yml - 'dotnet tool install --add-source' does not restrict the install to the SHA256-verified local nupkg; nuget.org can still satisfy the request (#1912)
* ci(sbom): sbom.yml - '--ignore-failed-sources' on CycloneDX tool install silently bypasses the SHA-256 pinning when the local source fails (#2217)
* ci(sbom): sbom.yml - SHA256 pinning only covers the CycloneDX top-level .nupkg; transitive dependencies are fetched unverified from NuGet.org (#2226)
* ci(release): release.yml - workflow list ['winget','choco','scoop','bump-version','changelog'] hard-coded twice (trigger + script) (#1647)
* ci(loc): loc.yml - peaceiris/actions-gh-pages@v3 pinned to mutable tag, supply chain risk (same family as #607, #1304, #1309) (#1342)
* ci(loc): loc.yml - GHA-LoC-Badge action pinned by SHA with no version comment, unlike other pinned actions (#2558)
* ci(changelog): git pull --rebase failure is not checked; git push runs regardless and can fail or push stale data (#1729)
* ci(changelog): 'gh api releases' failure (rate limit / 5xx) is unchecked; workflow reports 'No releases found' and exits 0, silently skipping the changelog update (#1868)
* ci(changelog): changelog.yml - Duplicate dead-code empty-releases check; second if block is unreachable (#2206)
* chore(deps): update dependencies
* chore: various robustness, security, inconsistency and code quality fixes

</details>

### Downloads
* [servy-8.5-arm64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-arm64-installer.exe) - 76.04 MB
* [servy-8.5-arm64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-arm64-portable.7z) - 77.43 MB
* [servy-8.5-net48-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-net48-sbom.xml) - 0.03 MB
* [servy-8.5-net48-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-net48-x64-installer.exe) - 4.29 MB
* [servy-8.5-net48-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-net48-x64-portable.7z) - 2.03 MB
* [servy-8.5-sbom.xml](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-sbom.xml) - 0.04 MB
* [servy-8.5-x64-installer.exe](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-x64-installer.exe) - 81.96 MB
* [servy-8.5-x64-portable.7z](https://github.com/aelassas/servy/releases/download/v8.5/servy-8.5-x64-portable.7z) - 79.84 MB
* [Source code (zip)](https://github.com/aelassas/servy/archive/refs/tags/v8.5.zip)
* [Source code (tar.gz)](https://github.com/aelassas/servy/archive/refs/tags/v8.5.tar.gz)

Compare changes: https://github.com/aelassas/servy/compare/v8.4...v8.5

---

Looking for older releases? See: [CHANGELOG-v1.0-v8.4.md](./CHANGELOG-v1.0-v8.4.md)
