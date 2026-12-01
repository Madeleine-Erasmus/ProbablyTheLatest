# ProbablyTheLatest

Switches a QA PC between Arch environments, for example Zimra 27.20 and AGT 27.20, without the
interactive Bridge install:

1. Finds the build on the build share (`\\archsvr1\Apps\Arch\Update\ArchV.27.20\ArchG1 (Ver 27.20.26261.1) - 27.20.26261.1`). It uses the latest build of the version, or a specific older build.
2. Closes Arch and the service controller, and stops its Windows service if one is set.
3. Uninstalls the installed Arch and silently installs the build's MSI(s) (`msiexec /qn`, with a log per install).
   This is skipped when that build is already installed, so switching implementation or database takes seconds.
4. Copies the implementation's DLLs from the version's TransactionBridge files into the Arch and service controller install folders.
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
| Implementations | Every Bridge implementation and its files. **Check files** shows which are found for the current environment's version. |
| Databases | Server, database, login, branch and workstation. Use "Test connection" to check one. |
| Options | Install folders, config folders, process and service names, and the build share and MSI pattern per product. |

## Implementations

`Implementations.xml` in this repo lists every implementation the Bridge installer offers (59 of them) and the files
each one installs. It was generated from the TransactionBridge setup project,
`Trunk.DNF\Setup\WIX Setup Package\Product.wxs`: each `<Feature>` there is a tick box in the Bridge installer, and its
components are the files it installs. For example, Zimra installs `TransactionBridge_Zimra.dll`, `TransactionBridge_Common.dll`,
`zxing.dll`, `Newtonsoft.Json.dll`, `AMHClientDNF.dll` and `BouncyCastle.Crypto.dll`.

- The app copies that file to `%LOCALAPPDATA%\ProbablyTheLatest\Implementations.xml` on first run. Edit it on the
  Implementations tab or in Notepad (**Open file**). When a DLL is missing, add a line to Files.
- To make an edit the default for everyone, copy it into this repo's `Implementations.xml` and commit. New implementations
  in the repo file are added to each user's file the next time the app starts. Their own edits are kept.
- **Update from Bridge setup...** reads `Product.wxs` again and adds new implementations and files without removing hand-added lines.
- Options > Implementations file can point at a shared file so the whole QA team uses one list.
- `TransactionBridge_*` files are always copied. Other DLLs (Newtonsoft.Json and so on) are only copied when the folder
  doesn't have them yet, so Arch keeps its own version. Options > "Replace DLLs that are already there" changes that.

The files come from `{bridgefiles}`: the version's `_TransactionBridge` folder on the share. If that folder holds the installer
rather than the DLLs, it is unpacked once with an administrative install (`msiexec /a`), which shows no device screens and installs
nothing, into `%LOCALAPPDATA%\ProbablyTheLatest\BridgeFiles`.

## TransactionBridge folder

Each version folder on the share has a `_TransactionBridge` folder (`ArchV.27.19\_TransactionBridge`). A version that doesn't
have one yet can borrow another's: Options > Products > "TransactionBridge folder overrides" holds lines like `27.20=27.19`
(the default), or `27.20=\\server\some\folder`.

## Where things are saved

Everything personal lives in `%LOCALAPPDATA%\ProbablyTheLatest`, never in the repo:

| Path | What |
| --- | --- |
| `settings.xml` | Products, implementations, databases, environments and what was last installed. DB passwords are DPAPI encrypted for your Windows login. |
| `Implementations.xml` | Your editable implementations list. |
| `BridgeFiles\` | Unpacked TransactionBridge installers, per version. |
| `MsiCache\` | Local copies of the last few builds' MSIs. |
| `Logs\` | msiexec logs, one per install, uninstall or extract. |
| `Backups\` | Arch.ini, bridge configs and DLLs as they were before the tool replaced them. |
