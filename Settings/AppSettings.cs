using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using System.Windows.Forms.Design;
using System.Xml.Serialization;

namespace ProbablyTheLatest.Settings
{
    /// <summary>
    /// Everything the tool remembers. Saved per Windows user under %LOCALAPPDATA%\ProbablyTheLatest,
    /// so it is never part of the source folder.
    /// </summary>
    public class AppSettings
    {
        public GeneralSettings General { get; set; } = new GeneralSettings();
        public List<Product> Products { get; set; } = new List<Product>();
        /// <summary>Kept in their own file (see ImplementationStore), not in settings.xml.</summary>
        [XmlIgnore]
        public List<Implementation> Implementations { get; set; } = new List<Implementation>();
        public List<DbProfile> DbProfiles { get; set; } = new List<DbProfile>();
        public List<QaEnvironment> Environments { get; set; } = new List<QaEnvironment>();
        public string LastEnvironment { get; set; }

        /// <summary>What the tool last installed and copied, per product, so it can skip a reinstall and undo DLL copies.</summary>
        public List<InstalledState> Installed { get; set; } = new List<InstalledState>();

        public Product FindProduct(string name) => Products.FirstOrDefault(p => Same(p.Name, name));
        public Implementation FindImplementation(string name) => Implementations.FirstOrDefault(i => Same(i.Name, name));
        public DbProfile FindDb(string name) => DbProfiles.FirstOrDefault(d => Same(d.Name, name));
        public QaEnvironment FindEnvironment(string name) => Environments.FirstOrDefault(e => Same(e.Name, name));

        public InstalledState InstalledFor(string product)
        {
            var state = Installed.FirstOrDefault(s => Same(s.Product, product));
            if (state == null)
            {
                state = new InstalledState { Product = product };
                Installed.Add(state);
            }
            return state;
        }

        internal static bool Same(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public class GeneralSettings
    {
        [Category("1. Arch"), DisplayName("Arch.ini path"),
         Description("The Arch.ini that Arch reads. Arch has C:\\Arch\\Arch.ini hard coded."),
         Editor(typeof(FileNameEditor), typeof(UITypeEditor))]
        public string ArchIniPath { get; set; } = @"C:\Arch\Arch.ini";

        [Category("1. Arch"), DisplayName("Arch installed name"),
         Description("Arch's name in Apps and features. Used to find its version and install folder.")]
        public string ArchProductName { get; set; } = "ArchG1";

        [Category("1. Arch"), DisplayName("Arch install folder"),
         Description("Implementation DLLs for Arch are copied here. When this folder doesn't exist, the folder the installer " +
                     "recorded is used. Empty: always the installer's folder."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ArchInstallFolder { get; set; } = DefaultArchInstallFolder;

        public const string DefaultArchInstallFolder = @"C:\Program Files (x86)\Spinnaker Software\ArchG1\";

        [Category("1. Arch"), DisplayName("Arch bridge config folder"),
         Description("Where Arch's TransactionBridge reads TransactionBridgeConfig.xml."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ArchConfigFolder { get; set; } = @"C:\ProgramData\Spinnaker Software\Arch Retail System\Default";

        [Category("1. Arch"), DisplayName("Arch process names"),
         Description("Closed before a switch, comma separated.")]
        public string ArchProcessNames { get; set; } = "Arch, ArchG1";

        [Category("2. Service controller"), DisplayName("Service controller installed name"),
         Description("The service controller's name in Apps and features (* wildcards allowed).")]
        public string ServiceControllerProductName { get; set; } = "ArchG1 Service*Controller*";

        [Category("2. Service controller"), DisplayName("Service controller install folder"),
         Description("Implementation DLLs for the service controller are copied here, and its program is started from here. " +
                     "When this folder doesn't exist, the folder the installer or the Windows service uses is taken."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ServiceControllerInstallFolder { get; set; } = DefaultServiceControllerInstallFolder;

        public const string DefaultServiceControllerInstallFolder = @"C:\Program Files (x86)\Spinnaker Software\ArchG1 Service Controller\";

        [Category("2. Service controller"), DisplayName("Service controller bridge config folder"),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ServiceControllerConfigFolder { get; set; } = @"C:\ProgramData\Spinnaker Software\Arch Retail Service Controller\Default";

        [Category("2. Service controller"), DisplayName("Windows service name"),
         Description("Leave empty to find it: the service whose program is in the service controller install folder, " +
                     "or whose name contains 'Service Controller'.")]
        public string ServiceName { get; set; } = "";

        [Category("2. Service controller"), DisplayName("Service controller exe"),
         Description("Full path of the program started in console mode. Leave empty to use the Windows service's program, " +
                     "or the service controller exe in its install folder.")]
        public string ServiceControllerExe { get; set; } = "";

        [Category("2. Service controller"), DisplayName("Console mode arguments"),
         Description("Added when the service controller is started as a console, if it needs any.")]
        public string ConsoleArguments { get; set; } = "";

        [Category("2. Service controller"), DisplayName("Other service controller process names"),
         Description("Closed before a switch, comma separated. The exe found above is always closed too.")]
        public string ServiceControllerProcessNames { get; set; } = "ArchG1UIServiceController";

        [Category("2. Service controller"), DisplayName("Create desktop shortcut"),
         Description("After a switch, put a 'Service Controller (console)' shortcut on the desktop that starts the installed service controller as a console.")]
        public bool CreateDesktopShortcut { get; set; } = true;

        [Category("3. Installers"), DisplayName("Copy MSIs locally first"),
         Description("Keeps the MSIs on this PC and installs from there. A build already on this PC isn't copied from the share again. " +
                     "Installing straight from the share is slower and fails if the network drops.")]
        public bool CacheMsis { get; set; } = true;

        [Category("3. Installers"), DisplayName("Builds kept on this PC"),
         Description("0 keeps every build until you delete it on the 'Local builds' tab. Otherwise the oldest are removed after a switch.")]
        public int CachedBuildsToKeep { get; set; }

        [Category("3. Installers"), DisplayName("Install timeout (minutes)")]
        public int MsiTimeoutMinutes { get; set; } = 30;

        [Category("4. Implementations"), DisplayName("Implementations file"),
         Description("The editable list of implementations and their files. Empty: %LOCALAPPDATA%\\ProbablyTheLatest\\Implementations.xml, " +
                     "started from the Implementations.xml that ships with the app. Point it at a shared file to share edits with the team."),
         Editor(typeof(FileNameEditor), typeof(UITypeEditor))]
        public string ImplementationsFile { get; set; } = "";

        [Category("4. Implementations"), DisplayName("Replace DLLs that are already there"),
         Description("Off: third-party DLLs (Newtonsoft.Json and so on) are only copied when the folder doesn't have them yet, because Arch may need its own version. " +
                     "TransactionBridge_* files are always copied.")]
        public bool ReplaceExistingDependencies { get; set; }

        [Category("4. Implementations"), DisplayName("Implementation library folder"),
         Description("Root of the implementation DLL library. An implementation's source folder can use {library}, {version}, {build} and {bridge}."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ImplementationLibraryFolder { get; set; } = Path.Combine(SettingsStore.DataFolder, "Implementations");

        [Category("4. Implementations"), DisplayName("Bridge common files"),
         Description("Copied with every implementation, like the hidden common feature of the Bridge installer. " +
                     "Includes TransactionBridge_Configuration.exe, which edits the implementations' config files."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string BridgeCommonFiles { get; set; } = DefaultCommonFiles;

        [Category("4. Implementations"), DisplayName("TransactionBridge testing folder"),
         Description("TransactionBridge builds still in testing: one folder per branch, such as Trunk.DNF or Trunk.V002.021. " +
                     "Environments and the Upgrade tab can take the Bridge from here instead of the released builds."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string BridgeTestingFolder { get; set; } = DefaultBridgeTestingFolder;

        public const string DefaultBridgeTestingFolder = @"\\devsvr4\Releases\Testing\TransactionBridge_Imp";

        /// <summary>The service controller folder last found, for installs that record none (see ProcessControl).</summary>
        [Browsable(false)]
        public string KnownServiceControllerFolder { get; set; } = "";

        public const string DefaultCommonFiles =
            "TransactionBridge_Common.dll\r\nTransactionBridge_Configuration.exe\r\nzxing.dll\r\nAMHClientDNF.dll\r\nBouncyCastle.Crypto.dll";

        public IEnumerable<string> ArchProcesses() => SplitList(ArchProcessNames);
        public IEnumerable<string> ServiceControllerProcesses() => SplitList(ServiceControllerProcessNames);

        internal static IEnumerable<string> SplitList(string value) =>
            (value ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0);
    }

    /// <summary>Something QA installs from a build share, for example Arch.</summary>
    public class Product
    {
        [Category("Product"), Description("For example Arch.")]
        public string Name { get; set; } = "New product";

        [Category("Builds"), DisplayName("Build share"),
         Description("Folder holding one sub folder per build, for example \\\\archsvr1\\Apps\\Arch\\Update."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string BuildShareFolder { get; set; } = "";

        [Category("Builds"), DisplayName("Version folder pattern"),
         Description("Regular expression for the per-version folders in the build share, for example ArchV.27.20. " +
                     "Builds are looked for inside them. Empty: builds sit straight in the share.")]
        public string VersionFolderPattern { get; set; } = @"^ArchV\.\d+\.\d+$";

        [Category("Builds"), DisplayName("Version folder name"),
         Description("Name of a version's folder, with {version}. Used to find the TransactionBridge folder.")]
        public string VersionFolderName { get; set; } = "ArchV.{version}";

        [Category("Bridge"), DisplayName("TransactionBridge folder name"),
         Description("Folder inside the version folder holding the TransactionBridge, for example _TransactionBridge.")]
        public string BridgeFolderName { get; set; } = "_TransactionBridge";

        [Category("Bridge"), DisplayName("TransactionBridge installer"),
         Description("Which MSI in a TransactionBridge build folder holds the Bridge, separated by ; with ! to leave one out. " +
                     "The Wrapper and the prerequisites are not needed.")]
        public string BridgeMsiFiles { get; set; } = DefaultBridgeMsiFiles;

        public const string DefaultBridgeMsiFiles = "*.msi; !*Wrapper*; !*Prereq*";

        [Category("Bridge"), DisplayName("TransactionBridge folder overrides"),
         Description("One per line: version=other version (27.20=27.19 uses 27.19's TransactionBridge) or version=full folder path. " +
                     "For versions that don't have their own TransactionBridge folder yet."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string BridgeFolderOverrides { get; set; } = "27.20=27.19";

        [Category("Builds"), DisplayName("Build folder pattern"),
         Description("Regular expression that finds the build number in a build folder name. It must have a group named build, " +
                     "for example 27.20.26261.1. The version (27.20) is the first two parts of it.")]
        public string BuildFolderPattern { get; set; } = @"(?<build>\d+\.\d+\.\d+\.\d+)\s*$";

        [Category("Builds"), DisplayName("MSI files"),
         Description("File patterns of the MSIs to install from a build folder, in order, separated by ; . Sub folders are searched when the top folder has none.")]
        public string MsiPattern { get; set; } = "*.msi";

        [Category("Install"), DisplayName("Installed product names"),
         Description("Names as they appear in Apps and features (comma separated, * wildcards allowed). Every installed product that matches is uninstalled first.")]
        public string InstalledProductNames { get; set; } = "ArchG1, ArchG1 Service Controller";

        [Category("Install"), DisplayName("Extra MSI properties"),
         Description("Added to the msiexec install command, for example INSTALLDIR=\"C:\\Arch\".")]
        public string InstallProperties { get; set; } = "";

        [Category("Install"), DisplayName("Apps"),
         Description("The installers in a build folder, for example Arch, Service controller, PLU tool and Stacker. Each environment " +
                     "ticks the ones it installs, so only those MSIs are copied, uninstalled and installed. When empty, " +
                     "'MSI files' and 'Installed product names' above are used as one app.")]
        public List<AppInstaller> Apps { get; set; } = new List<AppInstaller>();

        /// <summary>The apps, or the old single MSI pattern as one app when none are set up.</summary>
        public List<AppInstaller> EffectiveApps() =>
            Apps.Count > 0 ? Apps
                : new List<AppInstaller> { new AppInstaller { Name = Name, MsiFiles = MsiPattern, InstalledNames = InstalledProductNames, InstallProperties = InstallProperties, InstallByDefault = true } };

        /// <summary>Only context 1 of the service controller is installed; other contexts are removed.</summary>
        public const string DefaultServiceControllerMsis = "*Service*Controller*.msi; !*Context2*; !*Context3*; !*Context4*";
        public const string DefaultServiceControllerRemove = "ArchG1 Service Controller*Context2*, ArchG1 Service Controller*Context3*, ArchG1 Service Controller*Context4*";

        public static List<AppInstaller> DefaultApps() => new List<AppInstaller>
        {
            new AppInstaller { Name = AppInstaller.Arch, MsiFiles = "*.msi; !*PLU*; !*Stacker*; !*Service*Controller*", InstalledNames = "ArchG1", InstallByDefault = true },
            new AppInstaller
            {
                Name = AppInstaller.ServiceController, MsiFiles = DefaultServiceControllerMsis, InstalledNames = "ArchG1 Service Controller",
                AlsoUninstall = DefaultServiceControllerRemove, InstallByDefault = true,
            },
            new AppInstaller { Name = "PLU tool", MsiFiles = "*PLU*.msi", InstalledNames = "ArchG1*Plu*" },
            new AppInstaller { Name = "Stacker", MsiFiles = "*Stacker*.msi", InstalledNames = "ArchG1*Stacker*" },
        };

        public override string ToString() => Name;
    }

    /// <summary>One installer in a build folder, for example Arch or the PLU tool.</summary>
    public class AppInstaller
    {
        public const string Arch = "Arch";
        public const string ServiceController = "Service controller";

        [Category("App"), Description("For example Arch, Service controller, PLU tool or Stacker. " +
                                      "\"Arch\" and \"Service controller\" get the Bridge implementations.")]
        public string Name { get; set; } = "New app";

        [Category("App"), DisplayName("MSI files"),
         Description("File patterns of its MSIs in the build folder, separated by ; . A pattern starting with ! leaves files out, " +
                     "for example *.msi; !*PLU* is every MSI except the PLU tool.")]
        public string MsiFiles { get; set; } = "";

        [Category("App"), DisplayName("Installed names"),
         Description("Its name in Apps and features (comma separated, * wildcards allowed). What matches is uninstalled before installing.")]
        public string InstalledNames { get; set; } = "";

        [Category("App"), DisplayName("Also uninstall"),
         Description("Other installed products (comma separated, * wildcards) removed whenever this app is part of the environment, " +
                     "for example the service controller's other contexts: only context 1 should be installed.")]
        public string AlsoUninstall { get; set; } = "";

        [Category("App"), DisplayName("Extra MSI properties")]
        public string InstallProperties { get; set; } = "";

        [Category("App"), DisplayName("Ticked for new environments")]
        public bool InstallByDefault { get; set; }

        public override string ToString() => Name;
    }

    /// <summary>
    /// A bridge implementation, for example AGT or Zimra: which DLLs to copy into the Arch and
    /// service controller folders, instead of running the interactive Bridge installer.
    /// </summary>
    public class Implementation
    {
        [Category("1. Implementation"), Description("For example AGT or Zimra. Matches the feature name in the Bridge installer.")]
        public string Name { get; set; } = "New implementation";

        [Category("1. Implementation")]
        public string Description { get; set; } = "";

        [Category("1. Implementation"), DisplayName("Source folder"),
         Description("Where the files are. {bridgefiles} is the unpacked TransactionBridge installer for the version (it is unpacked " +
                     "automatically from the version's _TransactionBridge folder). Can also use {bridge} (that folder itself), " +
                     "{library}, {version} (27.20) and {build} (27.20.26261.1).")]
        public string SourceFolder { get; set; } = "{bridgefiles}";

        [Category("2. Files"), DisplayName("Files"),
         Description("One file name or pattern per line, relative to the source folder. Taken from the Bridge installer's feature for this implementation. " +
                     "Add a line here when a file is missing. Lines starting with # are ignored."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Files { get; set; } = "";

        [Category("2. Files"), DisplayName("Copy to Arch")]
        public bool CopyToArch { get; set; } = true;

        [Category("2. Files"), DisplayName("Copy to service controller")]
        public bool CopyToServiceController { get; set; } = true;

        [Category("3. Bridge config"), DisplayName("Types"), TypeConverter(typeof(ImplementationTypeConverter)),
         Description("What it does for Arch: Fiscal, EFT, Airtime, Loyalty and so on. Several are separated by commas, " +
                     "for example \"Airtime, BillPayment\". An environment picks one implementation per type.")]
        public string Types { get; set; } = "";

        [Category("3. Bridge config"), DisplayName("Name in TransactionBridgeConfig.xml"),
         Description("Written into <TypeImplementation> for each type it is chosen for. Usually the same as the name; " +
                     "MMVas is Vas and OTT is OTTMobile.")]
        public string ConfigName { get; set; } = "";

        [Category("3. Bridge config"), DisplayName("Own config file"),
         Description("The implementation's settings file in the bridge config folder, for example TransactionBridge_ZimraConfig.xml. " +
                     "Edited with TransactionBridge_Configuration.exe. Empty when it has none.")]
        public string ConfigFileName { get; set; } = "";

        /// <summary>From older versions, which had one type per implementation. Read once and moved to Types.</summary>
        [Browsable(false)]
        public string BridgeImplementationType { get; set; }

        [Browsable(false)]
        public string BridgeImplementationValue { get; set; }

        public bool ShouldSerializeBridgeImplementationType() => false;
        public bool ShouldSerializeBridgeImplementationValue() => false;

        public IEnumerable<string> TypeList() => GeneralSettings.SplitList(Types);

        public bool HasType(string type) => TypeList().Any(t => AppSettings.Same(t, type));

        /// <summary>The value for TransactionBridgeConfig.xml.</summary>
        public string BridgeValue => string.IsNullOrWhiteSpace(ConfigName) ? Name : ConfigName.Trim();

        public bool UsesBridgeFiles => (SourceFolder ?? "").IndexOf("{bridgefiles}", StringComparison.OrdinalIgnoreCase) >= 0;

        public string ExpandSourceFolder(string library, string version, string build, string bridge, string bridgeFiles = "") =>
            (SourceFolder ?? "").Replace("{library}", library ?? "").Replace("{version}", version ?? "")
                                .Replace("{build}", build ?? "").Replace("{bridgefiles}", bridgeFiles ?? "").Replace("{bridge}", bridge ?? "");

        public static IEnumerable<string> Patterns(string lines) =>
            (lines ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#"));

        public override string ToString() => Name;
    }

    public class DbProfile
    {
        [Category("Database")]
        public string Name { get; set; } = "New database";

        [Category("Database")]
        public string Server { get; set; } = "";

        [Category("Database")]
        public string Database { get; set; } = "";

        [Category("Login"), DisplayName("Windows authentication")]
        public bool IntegratedSecurity { get; set; }

        [Category("Login"), DisplayName("SQL user")]
        public string User { get; set; } = "";

        /// <summary>DPAPI protected for the current Windows user. Never stored in plain text.</summary>
        [Browsable(false)]
        public string ProtectedPassword { get; set; } = "";

        [Category("Arch.ini"), DisplayName("Branch number"), Description("0 leaves it as it is.")]
        public int BranchNumber { get; set; } = 1;

        [Category("Arch.ini"), DisplayName("Workstation number"), Description("0 leaves it as it is.")]
        public int WorkstationNumber { get; set; }

        [XmlIgnore, Category("Login"), DisplayName("SQL password"), PasswordPropertyText(true),
         Description("Saved encrypted for your Windows login on this PC only.")]
        public string Password
        {
            get => Secret.Unprotect(ProtectedPassword);
            set => ProtectedPassword = Secret.Protect(value);
        }

        public override string ToString() => Name;
    }

    public enum ReinstallMode
    {
        [Description("When the build is different")] WhenDifferent,
        [Description("Always")] Always,
        [Description("Never (only DLLs and Arch.ini)")] Never,
    }

    public enum ServiceControllerStart
    {
        [Description("As a console")] Console,
        [Description("As the Windows service")] Service,
        [Description("Don't start it")] None,
    }

    public class QaEnvironment
    {
        [Category("1. Environment"), Description("For example Zimra 27.20.")]
        public string Name { get; set; } = "New environment";

        [Category("1. Environment"), TypeConverter(typeof(ProductNameConverter))]
        public string Product { get; set; } = "Arch";

        [Category("1. Environment"), Description("Major version, for example 27.20."), TypeConverter(typeof(VersionNameConverter))]
        public string Version { get; set; } = "";

        [Category("1. Environment"),
         Description("A specific build such as 27.20.26240.1, or empty for the latest build of the version."),
         TypeConverter(typeof(BuildNameConverter))]
        public string Build { get; set; } = "";

        /// <summary>A TransactionBridge build such as 2.22.26083.3, or empty for the newest.</summary>
        [Browsable(false)]
        public string BridgeBuild { get; set; } = "";

        /// <summary>
        /// Whose TransactionBridge to use: an Arch version such as 27.19 (its ArchV.27.19\_TransactionBridge folder).
        /// Empty: the environment's own version, with the product's overrides (27.20=27.19).
        /// </summary>
        [Browsable(false)]
        public string BridgeVersion { get; set; } = "";

        /// <summary>
        /// A branch folder in the TransactionBridge testing folder, such as Trunk.DNF, to take the Bridge from
        /// instead of the released builds. Empty: released builds.
        /// </summary>
        [Browsable(false)]
        public string BridgeTestingBranch { get; set; } = "";

        /// <summary>For example "from Arch 27.19, newest build" or "testing Trunk.DNF, build 2.22.26083.3".</summary>
        public string DescribeBridgeSource() =>
            (string.IsNullOrWhiteSpace(BridgeTestingBranch) ? "from Arch " + BridgeVersionFor(Version) : "testing " + BridgeTestingBranch.Trim()) +
            (string.IsNullOrWhiteSpace(BridgeBuild) ? ", newest build" : ", build " + BridgeBuild.Trim());

        public string BridgeVersionFor(string buildVersion) => string.IsNullOrWhiteSpace(BridgeVersion) ? buildVersion : BridgeVersion.Trim();

        /// <summary>The product's apps this environment installs. Empty: the ones ticked for new environments.</summary>
        [Browsable(false)]
        [XmlArray("Apps"), XmlArrayItem("App")]
        public List<string> Apps { get; set; } = new List<string>();

        public List<AppInstaller> AppsFor(Product product)
        {
            var all = product?.EffectiveApps() ?? new List<AppInstaller>();
            return Apps.Count == 0 ? all.Where(a => a.InstallByDefault).ToList()
                                   : all.Where(a => Apps.Any(n => AppSettings.Same(n, a.Name))).ToList();
        }

        /// <summary>One implementation per type, for example Fiscal = Zimra and EFT = Adyen.</summary>
        [Browsable(false)]
        [XmlArray("Bridge"), XmlArrayItem("Use")]
        public List<ImplementationChoice> Bridge { get; set; } = new List<ImplementationChoice>();

        /// <summary>From older versions, which had one implementation per environment. Moved to Bridge on load.</summary>
        [Browsable(false)]
        public string Implementation { get; set; }

        public bool ShouldSerializeImplementation() => false;

        public string Get(string type) => Bridge.FirstOrDefault(c => AppSettings.Same(c.Type, type))?.Implementation ?? "";

        public void Set(string type, string implementation)
        {
            Bridge.RemoveAll(c => AppSettings.Same(c.Type, type));
            if (!string.IsNullOrWhiteSpace(implementation))
                Bridge.Add(new ImplementationChoice { Type = type, Implementation = implementation.Trim() });
        }

        /// <summary>The chosen implementations in the order of BridgeConfigService.ImplementationTypes.</summary>
        public IEnumerable<ImplementationChoice> Chosen() =>
            Bridge.Where(c => !string.IsNullOrWhiteSpace(c.Implementation))
                  .OrderBy(c => Array.FindIndex(Services.BridgeConfigService.ImplementationTypes, t => AppSettings.Same(t, c.Type)) is int i && i >= 0 ? i : 99);

        public string DescribeBridge() => string.Join(", ", Chosen().Select(c => c.Type + " " + c.Implementation));

        [Category("1. Environment"), TypeConverter(typeof(DbNameConverter)),
         Description("Remembered for this environment. Written into Arch.ini on every switch.")]
        public string Database { get; set; } = "";

        [Category("2. Steps"), DisplayName("Reinstall"), TypeConverter(typeof(EnumDescriptionConverter))]
        public ReinstallMode Reinstall { get; set; } = ReinstallMode.WhenDifferent;

        [Category("2. Steps"), DisplayName("Copy implementation DLLs")]
        public bool CopyImplementation { get; set; } = true;

        [Category("2. Steps"), DisplayName("Write database into Arch.ini")]
        public bool WriteDatabase { get; set; } = true;

        [Category("2. Steps"), DisplayName("Start service controller afterwards"), TypeConverter(typeof(EnumDescriptionConverter)),
         Description("As a console (the Windows service is stopped), as the Windows service, or not at all.")]
        [XmlElement("ServiceControllerStart")] // the old StartServiceController was a true/false
        public ServiceControllerStart StartServiceController { get; set; } = ServiceControllerStart.Console;

        public override string ToString() => Name;
    }

    public class ImplementationChoice
    {
        [XmlAttribute] public string Type { get; set; } = "";
        [XmlAttribute] public string Implementation { get; set; } = "";
    }

    /// <summary>One file the tool copied over, with where the original went, so it can be put back.</summary>
    public class CopiedFile
    {
        public string Target { get; set; }

        /// <summary>Backup of the file that was there before, or empty if there was none.</summary>
        public string Backup { get; set; }
    }

    public class InstalledState
    {
        public string Product { get; set; }
        public string Build { get; set; } = "";
        public string Implementation { get; set; } = "";

        /// <summary>The TransactionBridge files copied last, such as "2.22.26083.3" or "Testing Trunk.DNF 20261201-1235".</summary>
        public string Bridge { get; set; } = "";
        public DateTime When { get; set; }
        public List<CopiedFile> CopiedFiles { get; set; } = new List<CopiedFile>();
    }
}
