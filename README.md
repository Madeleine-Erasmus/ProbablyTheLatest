# ProbablyTheLatest

**Download the newest setup:** https://github.com/Madeleine-Erasmus/ProbablyTheLatest-releases/releases/latest/download/ProbablyTheLatest.msi
(all versions: https://github.com/Madeleine-Erasmus/ProbablyTheLatest-releases/releases)

Switches a QA PC between Arch environments, for example Zimra 27.20 and AGT 27.20, without the
interactive Bridge install:

1. Finds the build on the build share (`\\archsvr1\Apps\Arch\Update\ArchV.27.20\ArchG1 (Ver 27.20.26261.1) - 27.20.26261.1`). It uses the latest build of the version, or a specific older build.
2. Closes Arch and the service controller, and stops its Windows service if one is set.
3. For each app the environment installs (Arch, Service controller, PLU tool, Stacker), uninstalls the installed one and
   silently installs the build's MSI (`msiexec /qn`, with a log per install). Only those MSIs are copied and installed.
   An app that already has that build is skipped, so switching implementation or database takes seconds. The apps and
   their MSI file patterns are on Options > Products > Apps; an environment can install just the PLU tool or the Stacker.
4. Copies the DLLs of every implementation the environment uses (one per type: Fiscal, EFT, Airtime and so on), plus the
   Bridge common files, from the version's TransactionBridge files into the Arch and service controller install folders.
   Files it replaces are backed up and put back on the next switch.
5. Sets `<FiscalImplementation>`, `<EFTImplementation>` and so on in `TransactionBridgeConfig.xml` for Arch and the service
   controller, creating the file if it isn't there. Each implementation's own config file (`TransactionBridge_ZimraConfig.xml`)
   is put in place: the environment's saved copy if there is one, otherwise copied between Arch and the service controller.
6. Writes the environment's database into `C:\Arch\Arch.ini`. Only the database settings change, and the password is encrypted the way Arch does it.
7. Starts the service controller again, either as a console (the Windows service is stopped first) or as the Windows service, and
   puts a "Service Controller (console)" shortcut on the desktop.

**Preview** runs the same steps and only logs what would happen.

Build: open `ProbablyTheLatest.csproj` in Visual Studio (or run `dotnet build`). It targets .NET Framework 4.8 and runs as administrator, which MSI installs need.

## Setting up an environment

**Help me set up an environment** on the Switch tab opens a window with the steps one under the other: name and build,
Bridge implementations (one per type), database (a saved one or a new one, with Test connection), what happens when
switching, and a check before saving. **Edit** opens the same window filled in. The Switch tab itself only shows the
details that are filled in.

## Sharing an environment

**Export...** on the Switch tab writes the environment to one `.ptlenv` file: its build, apps, Bridge implementations,
TransactionBridge source, switch options, its database (server, database, login, branch and workstation, but not the SQL
password) and its saved config files. **Import...** opens that file in the setup window: give it any name, type the SQL
password if it uses SQL login, and Save. Its config files are then saved for the new environment on this PC.

## Bridge config files

**Configure bridge...** opens `TransactionBridge_Configuration.exe` from the Arch folder (it is one of the Bridge common
files, so it is there after a switch). Pick the implementation, keep the folder on
`C:\ProgramData\Spinnaker Software\Arch Retail System\Default` and click Configure. When it closes, the app offers to
keep those config files as the environment's own: they are copied to the service controller and put back on every switch
to that environment. **Save config for this environment** does the same without opening the configurator. Saved copies are
in `%LOCALAPPDATA%\ProbablyTheLatest\Environments\<environment>`.

Step 2 of the setup window lists the config file of each implementation picked, and whether the environment has it saved.
**Use Arch's current** takes the one in Arch's config folder, **Pick a file...** takes any file, and **Configure bridge...**
runs the configurator and takes what it wrote. They are saved when you click Save, and a copied environment gets its own
copy. **Open config folder** on the Switch tab opens Arch's, the service controller's or the environment's saved files.

## Setup package

Every push to GitHub builds `ProbablyTheLatest-1.0.<run>.msi` (`.github/workflows/build.yml`). Open the run under the
repo's **Actions** tab and download it from **Artifacts**.

To make a GitHub release with the MSI: run the workflow by hand (**Actions > Build setup package > Run workflow**, tick
"Create a release"), push a tag such as `v1.1`, or push a commit to main with `[release]` in its message.

Each release is also published to the public repo `Madeleine-Erasmus/ProbablyTheLatest-releases`, so anyone can download it
without a GitHub account: https://github.com/Madeleine-Erasmus/ProbablyTheLatest-releases/releases/latest/download/ProbablyTheLatest.msi
is always the newest. That needs the `RELEASES_TOKEN` secret on this repo: a fine-grained token with "Contents: Read and
write" on the public repo only.

The MSI installs to `C:\Program Files\ProbablyTheLatest` with a Start menu shortcut. Installing a newer MSI upgrades the
installed one in place: no uninstall first, and settings, environments, saved config files and local builds (all in
`%LOCALAPPDATA%\ProbablyTheLatest`) stay as they are. Close the app before upgrading. To build it yourself on Windows: build the app in Release, then
`dotnet build Setup\ProbablyTheLatest.Setup.wixproj -c Release`.

## Local builds

Builds and TransactionBridge builds are copied to this PC the first time an environment needs them, and a switch uses the
copy on this PC before going to the build share. They stay until you delete them on the **Local builds** tab, so the same
build is reused for as long as QA tests it. When the build share can't be reached, the newest copy on this PC is used.
In a TransactionBridge build folder only the TransactionBridge installer is used, not the Wrapper or the prerequisites
(Options > Products > TransactionBridge installer).

## Upgrade

The **Upgrade** tab changes what is installed now without picking another environment:

- **Upgrade Arch** reinstalls the apps that are installed (Arch, service controller, PLU tool, Stacker) with the latest build
  of a version, or a build you pick, and copies the environment's Bridge DLLs back. Arch.ini is left alone.
- **Upgrade TransactionBridge** only replaces the Bridge DLLs of the environment's implementations, from a released build or
  from a build still in testing. Arch isn't reinstalled.

Tick "Also save what I pick here in the environment" to make the next switch use the same build.

## TransactionBridge builds in testing

Bridge builds that aren't released yet are in `\\devsvr4\Releases\Testing\TransactionBridge_Imp`, one folder per branch
(Trunk, Trunk.DNF, Trunk.V002.021...). Step 2 of the setup window and the Upgrade tab can take the Bridge from a branch
instead of the released builds. A branch with build folders works like the released ones. A branch that holds the files
themselves is named by the time of its newest DLL, so a new drop in the same folder is copied again. The folder can be
changed on Options > Paths > "TransactionBridge testing folder".

## Tabs

| Tab | What |
| --- | --- |
| My PC | What's installed and running on this PC: Arch, the service controller, PLU tool, Stacker, the TransactionBridge DLLs and implementations with their versions, the database, and whether a newer build is out. Start the service controller as a console or a service, or stop it. |
| Switch environment | Pick an environment, see its details, and Switch or Preview. Help me set up an environment, Edit, Copy and Delete. Configure the Bridge. |
| Upgrade | Upgrade the installed Arch to the latest build, or only the TransactionBridge, from a released or testing build. |
| Implementations | Every Bridge implementation: its files, its types, its name in TransactionBridgeConfig.xml and its own config file. **Check files** shows which are found for the current environment's version. |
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
  It also reads each implementation's project next to the Setup folder for its types (`[Export(typeof(IFiscalImplementation))]`),
  its name in TransactionBridgeConfig.xml (`EnumImplementations.Zimra`) and its config file (`ConstConfigFileName`).
- Options > Implementations file can point at a shared file so the whole QA team uses one list.
- `TransactionBridge_*` files are always copied. Other DLLs (Newtonsoft.Json and so on) are only copied when the folder
  doesn't have them yet, so Arch keeps its own version. Options > "Replace DLLs that are already there" changes that.

The files come from `{bridgefiles}`: the version's `_TransactionBridge` folder on the share. If that folder holds installers
rather than the DLLs, each is unpacked once and the one with the most TransactionBridge DLLs is used (so the TransactionBridge
Wrapper installer is passed over). Unpacking is with an administrative install (`msiexec /a`), which shows no device screens and installs
nothing, into `%LOCALAPPDATA%\ProbablyTheLatest\BridgeFiles`.

## TransactionBridge folder

The TransactionBridge folder holds a build folder per Bridge build, such as
`TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3`. A switch uses the newest one, or the build pinned in step 2 of the
setup window. Its DLLs are used as they are, or its installer is unpacked once if it only holds an MSI.

Each version folder on the share has a `_TransactionBridge` folder (`ArchV.27.19\_TransactionBridge`). A version that doesn't
have one yet can borrow another's: Options > Products > "TransactionBridge folder overrides" holds lines like `27.20=27.19`
(the default), or `27.20=\\server\some\folder`.

## Where things are saved

Everything personal lives in `%LOCALAPPDATA%\ProbablyTheLatest`, never in the repo:

| Path | What |
| --- | --- |
| `settings.xml` | Products, implementations, databases, environments and what was last installed. DB passwords are DPAPI encrypted for your Windows login. |
| `Implementations.xml` | Your editable implementations list. |
| `BridgeFiles\<bridge build>` | TransactionBridge builds copied (or their TransactionBridge installer unpacked) to this PC. |
| `BridgeFiles\Testing\<branch>\<build>` | TransactionBridge builds in testing copied to this PC. |
| `MsiCache\<build>` | Arch builds' MSIs copied to this PC. |
| `Logs\` | msiexec logs, one per install, uninstall or extract. |
| `Environments\` | Each environment's saved Bridge config files. |
| `Backups\` | Arch.ini, bridge configs and DLLs as they were before the tool replaced them. |
