# ProbablyTheLatest

Switches a QA PC between Arch environments, for example Zimra 27.20 and AGT 27.20, without the
interactive Bridge install:

1. Finds the build on the build share (`\\archsvr1\Apps\Arch\Update\ArchV.27.20\ArchG1 (Ver 27.20.26261.1) - 27.20.26261.1`). It uses the latest build of the version, or a specific older build.
2. Closes Arch and the service controller, and stops its Windows service if one is set.
3. Uninstalls the installed Arch and silently installs the build's MSI(s) (`msiexec /qn`, with a log per install).
   This is skipped when that build is already installed, so switching implementation or database takes seconds.
4. Copies the implementation's DLLs from the implementation library into the Arch and service controller install folders.
   Files it replaces are backed up and put back on the next switch.
5. Sets `<FiscalImplementation>` (or another type) in `TransactionBridgeConfig.xml` for Arch and the service controller.
6. Writes the environment's database into `C:\Arch\Arch.ini`. Only the database settings change, and the password is encrypted the way Arch does it.
7. Starts the service controller again, either as a console (the Windows service is stopped first) or as the Windows service, and
   puts a "Service Controller (console)" shortcut on the desktop.

**Preview** runs the same steps and only logs what would happen.

Build: open `ProbablyTheLatest.csproj` in Visual Studio (or run `dotnet build`). It targets .NET Framework 4.8 and runs as administrator, which MSI installs need.

## Tabs

| Tab | What |
| --- | --- |
| Switch environment | Shows what's installed and running on this PC, and whether a newer build is out. Start the service controller as a console or a service, or stop it. Pick an environment and its database (remembered per environment), then Switch or Preview. |
| Builds | Every build found on the share, newest first. Double-click one to pin the current environment to it. "Show installed" lists what Windows has installed. |
| Implementations | Per implementation: the source folder and which files go to Arch and which go to the service controller, one pattern per line. Export and Import share the list with the team. |
| Databases | Server, database, login, branch and workstation. Use "Test connection" to check one. |
| Options | Install folders, config folders, process and service names, and the build share and MSI pattern per product. |

## Implementation library

An implementation's source folder can use `{library}`, `{version}` and `{build}`. The default is
`{library}\{version}\<name>`, so one implementation definition covers every Arch version, and
27.20 DLLs are never copied onto a 27.10 install.

To fill the library without the Bridge installer's device screens, use **Extract Bridge installer...**.
It runs an administrative install (`msiexec /a`), which unpacks every file into
`<library>\<version>\_Bridge` and installs nothing. Then point each implementation at the files it needs.

## TransactionBridge folder

Each version folder on the share has a `_TransactionBridge` folder (`ArchV.27.19\_TransactionBridge`). A version that doesn't
have one yet can borrow another's: Options > Products > "TransactionBridge folder overrides" holds lines like `27.20=27.19`,
or `27.20=\\server\some\folder`. Implementations can use it as `{bridge}` in their source folder.

## Where things are saved

Everything personal lives in `%LOCALAPPDATA%\ProbablyTheLatest`, never in the repo:

| Path | What |
| --- | --- |
| `settings.xml` | Products, implementations, databases, environments and what was last installed. DB passwords are DPAPI encrypted for your Windows login. |
| `Implementations\` | Default implementation library (you can change it on Options). |
| `MsiCache\` | Local copies of the last few builds' MSIs. |
| `Logs\` | msiexec logs, one per install, uninstall or extract. |
| `Backups\` | Arch.ini, bridge configs and DLLs as they were before the tool replaced them. |
