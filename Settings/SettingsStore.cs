using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;

namespace ProbablyTheLatest.Settings
{
    /// <summary>Loads and saves the per-user settings file in %LOCALAPPDATA%\ProbablyTheLatest.</summary>
    public static class SettingsStore
    {
        public static string DataFolder { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProbablyTheLatest");

        public static string SettingsPath => Path.Combine(DataFolder, "settings.xml");

        /// <summary>The settings in use, so the property grid drop-downs can list names.</summary>
        public static AppSettings Current { get; private set; }

        public static AppSettings Load()
        {
            AppSettings settings;
            if (File.Exists(SettingsPath))
            {
                using (var stream = File.OpenRead(SettingsPath))
                    settings = (AppSettings)new XmlSerializer(typeof(AppSettings)).Deserialize(stream);
                Upgrade(settings);
            }
            else
            {
                settings = Defaults.Create();
            }

            settings.Implementations = ImplementationStore.Load(settings.General, out _);
            MoveImplementationToBridge(settings);
            Current = settings;
            return settings;
        }

        /// <summary>Moves settings saved by an older version to the current defaults.</summary>
        private static void Upgrade(AppSettings settings)
        {
            foreach (var product in settings.Products)
            {
                if (product.InstalledProductNames == "ArchG1*")
                    product.InstalledProductNames = new Product().InstalledProductNames;
                // Before apps, every MSI in the build folder was installed (PLU tool and Stacker too).
                if (product.Apps.Count == 0 && product.Name == "Arch" && product.MsiPattern == "*.msi")
                    product.Apps = Product.DefaultApps();
                // The first app defaults guessed the installed names; Apps and features shows ArchG1, ArchG1 UI PluTool, ArchG1 UI StackerCard.
                foreach (var app in product.Apps)
                {
                    if (app.Name == AppInstaller.Arch && app.InstalledNames == "Arch")
                        app.InstalledNames = "ArchG1";
                    else if (app.Name == "PLU tool" && app.InstalledNames == "*PLU*")
                        app.InstalledNames = "ArchG1*Plu*";
                    else if (app.Name == "Stacker" && app.InstalledNames == "*Stacker*")
                        app.InstalledNames = "ArchG1*Stacker*";
                }
                if (product.InstalledProductNames == "Arch, ArchG1 Service*Controller*")
                    product.InstalledProductNames = new Product().InstalledProductNames;
                foreach (var app in product.Apps.Where(a => a.Name == AppInstaller.ServiceController && a.MsiFiles == "*Service*Controller*.msi" && a.AlsoUninstall.Length == 0))
                {
                    app.MsiFiles = Product.DefaultServiceControllerMsis;
                    app.AlsoUninstall = Product.DefaultServiceControllerRemove;
                }
            }
            if (settings.General.ArchProductName == "Arch")
                settings.General.ArchProductName = "ArchG1";
            if (settings.General.ArchProcessNames == "Arch")
                settings.General.ArchProcessNames = "Arch, ArchG1";
            // Builds used to be trimmed to 3; now they stay until deleted on the "Local builds" tab.
            if (settings.General.CachedBuildsToKeep == 3)
                settings.General.CachedBuildsToKeep = 0;
            // Saved before there was a default Arch install folder.
            if (string.IsNullOrWhiteSpace(settings.General.ArchInstallFolder))
                settings.General.ArchInstallFolder = GeneralSettings.DefaultArchInstallFolder;
            if (string.IsNullOrWhiteSpace(settings.General.ServiceControllerInstallFolder))
                settings.General.ServiceControllerInstallFolder = GeneralSettings.DefaultServiceControllerInstallFolder;
            if (settings.General.ServiceControllerExe == "ArchG1UIServiceController.exe")
                settings.General.ServiceControllerExe = "";
        }

        /// <summary>Older environments had one implementation; now there is one per type (Fiscal, EFT and so on).</summary>
        private static void MoveImplementationToBridge(AppSettings settings)
        {
            foreach (var env in settings.Environments)
            {
                if (string.IsNullOrWhiteSpace(env.Implementation))
                    continue;
                if (env.Bridge.Count == 0)
                {
                    var impl = settings.FindImplementation(env.Implementation);
                    env.Set(impl?.TypeList().FirstOrDefault() ?? "Fiscal", env.Implementation);
                }
                env.Implementation = null;
            }
        }

        public static void Use(AppSettings settings) => Current = settings;

        public static void Save(AppSettings settings)
        {
            Directory.CreateDirectory(DataFolder);
            var temp = SettingsPath + ".tmp";
            using (var stream = File.Create(temp))
                new XmlSerializer(typeof(AppSettings)).Serialize(stream, settings);

            if (File.Exists(SettingsPath))
                File.Replace(temp, SettingsPath, SettingsPath + ".bak");
            else
                File.Move(temp, SettingsPath);
            ImplementationStore.Save(settings.General, settings.Implementations);

            Current = settings;
        }
    }

    /// <summary>Windows DPAPI, tied to the current Windows user on this PC.</summary>
    public static class Secret
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ProbablyTheLatest.DbPassword");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain))
                return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public static string Unprotect(string protectedValue)
        {
            if (string.IsNullOrEmpty(protectedValue))
                return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (CryptographicException)
            {
                // Saved by another Windows user or on another PC: the password has to be typed again.
                return "";
            }
        }
    }
}
