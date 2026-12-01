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
        public string ArchProductName { get; set; } = "Arch";

        [Category("1. Arch"), DisplayName("Arch install folder"),
         Description("Implementation DLLs for Arch are copied here. Leave empty to use the folder the installer used."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ArchInstallFolder { get; set; } = "";

        [Category("1. Arch"), DisplayName("Arch bridge config folder"),
         Description("Where Arch's TransactionBridge reads TransactionBridgeConfig.xml."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ArchConfigFolder { get; set; } = @"C:\ProgramData\Spinnaker Software\Arch Retail System\Default";

        [Category("1. Arch"), DisplayName("Arch process names"),
         Description("Closed before a switch, comma separated.")]
        public string ArchProcessNames { get; set; } = "Arch";

        [Category("2. Service controller"), DisplayName("Service controller installed name"),
         Description("The service controller's name in Apps and features (* wildcards allowed).")]
        public string ServiceControllerProductName { get; set; } = "ArchG1 Service*Controller*";

        [Category("2. Service controller"), DisplayName("Service controller install folder"),
         Description("Implementation DLLs for the service controller are copied here. Leave empty to use the folder the installer used."),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ServiceControllerInstallFolder { get; set; } = "";

        [Category("2. Service controller"), DisplayName("Service controller bridge config folder"),
         Editor(typeof(FolderNameEditor), typeof(UITypeEditor))]
        public string ServiceControllerConfigFolder { get; set; } = @"C:\ProgramData\Spinnaker Software\Arch Retail Service Controller\Default";

        [Category("2. Service controller"), DisplayName("Windows service name"),
         Description("Leave empty to find it: the service whose program is in the service controller install folder, " +
                     "or whose name contains 'Service Controller'.")]
        public string ServiceName { get; set; } = "";

        [Category("2. Service controller"), DisplayName("Service controller exe"),
         Description("Full path of the program started in console mode. Leave empty to use the Windows service's program.")]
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
         Description("Copies the build folder's MSIs to the local cache before installing. Installing straight from the share is slower and fails if the network drops.")]
        public bool CacheMsis { get; set; } = true;

        [Category("3. Installers"), DisplayName("Builds kept in the local cache")]
        public int CachedBuildsToKeep { get; set; } = 3;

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
        public string InstalledProductNames { get; set; } = "Arch, ArchG1 Service*Controller*";

        [Category("Install"), DisplayName("Extra MSI properties"),
         Description("Added to the msiexec install command, for example INSTALLDIR=\"C:\\Arch\".")]
        public string InstallProperties { get; set; } = "";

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

        [Category("3. Bridge config"), DisplayName("Implementation type"), TypeConverter(typeof(ImplementationTypeConverter)),
         Description("Which <...Implementation> setting in TransactionBridgeConfig.xml to set: Fiscal, EFT, Loyalty and so on.")]
        public string BridgeImplementationType { get; set; } = "Fiscal";

        [Category("3. Bridge config"), DisplayName("Set implementation to"),
         Description("Written to that setting for Arch and the service controller. Empty leaves TransactionBridgeConfig.xml alone.")]
        public string BridgeImplementationValue { get; set; } = "";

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

        [Category("1. Environment"), TypeConverter(typeof(ImplementationNameConverter))]
        public string Implementation { get; set; } = "";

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
        public DateTime When { get; set; }
        public List<CopiedFile> CopiedFiles { get; set; } = new List<CopiedFile>();
    }
}
