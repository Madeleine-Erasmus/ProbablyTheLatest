using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// TransactionBridgeConfig.xml. Arch and the service controller start the bridge in PerDevice
    /// mode, so it is read from C:\ProgramData\Spinnaker Software\&lt;application&gt;\Default.
    /// </summary>
    public static class BridgeConfigService
    {
        public const string MainConfigFileName = "TransactionBridgeConfig.xml";

        /// <summary>The &lt;...Implementation&gt; settings of the bridge's ConfigReader.</summary>
        public static readonly string[] ImplementationTypes =
        {
            "Fiscal", "EFT", "Airtime", "BillPayment", "Voucher", "Loyalty", "Electricity", "Fuel", "Debtor",
            "CashHandler", "Pension", "PaymentConfirmation", "ESD", "Ticketing",
        };

        public static void SetImplementation(string targetName, string configFolder, string implementationType, string value, Log log, bool dryRun)
        {
            var element = (string.IsNullOrWhiteSpace(implementationType) ? "Fiscal" : implementationType.Trim()) + "Implementation";
            var path = Path.Combine(configFolder ?? "", MainConfigFileName);
            if (!File.Exists(path))
            {
                log.Info(targetName + ": " + (dryRun ? "would create " : "creating ") + path + " with " + element + " " + value);
                if (dryRun)
                    return;
                Directory.CreateDirectory(configFolder);
                // The bridge reads it with XmlSerializer into its ConfigReader class; anything missing gets the bridge's default.
                File.WriteAllText(path, "<?xml version=\"1.0\"?>\r\n<ConfigReader xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" " +
                                        "xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">\r\n</ConfigReader>\r\n", new UTF8Encoding(false));
            }

            var previous = XmlFiles.GetElement(path, element) ?? "(none)";
            if (previous == value)
            {
                log.Info(targetName + ": " + element + " is already " + value + ".");
                return;
            }

            log.Info(targetName + ": " + element + " " + previous + " -> " + value + (dryRun ? " (preview)" : ""));
            if (dryRun)
                return;
            Backup(path, targetName);
            XmlFiles.SetElement(path, element, value);
        }

        public const string ConfiguratorExe = "TransactionBridge_Configuration.exe";

        /// <summary>Where an environment's own copies of the implementations' config files are kept.</summary>
        public static string EnvironmentFolder(string environmentName)
        {
            var safe = string.Concat((environmentName ?? "").Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            return Path.Combine(SettingsStore.DataFolder, "Environments", safe.Length == 0 ? "_" : safe);
        }

        /// <summary>
        /// Makes sure each implementation's own config file is in the Arch and service controller config
        /// folders: the environment's saved copy wins, otherwise a missing one is copied from the other
        /// folder. Returns the files that are still missing everywhere.
        /// </summary>
        public static List<string> PrepareConfigFiles(string environmentName, IEnumerable<string> fileNames, GeneralSettings general, Log log, bool dryRun)
        {
            var missing = new List<string>();
            var saved = EnvironmentFolder(environmentName);
            var targets = new[] { Tuple.Create("Arch", general.ArchConfigFolder), Tuple.Create("Service controller", general.ServiceControllerConfigFolder) }
                .Where(t => !string.IsNullOrWhiteSpace(t.Item2)).ToList();

            foreach (var fileName in fileNames.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var savedCopy = Path.Combine(saved, fileName);
                if (File.Exists(savedCopy))
                {
                    foreach (var target in targets)
                    {
                        var path = Path.Combine(target.Item2, fileName);
                        log.Info(target.Item1 + ": " + (dryRun ? "would use " : "using ") + "this environment's " + fileName);
                        if (dryRun)
                            continue;
                        Directory.CreateDirectory(target.Item2);
                        Backup(path, target.Item1);
                        File.Copy(savedCopy, path, overwrite: true);
                    }
                    continue;
                }

                var existing = targets.Select(t => Path.Combine(t.Item2, fileName)).FirstOrDefault(File.Exists);
                if (existing == null)
                {
                    missing.Add(fileName);
                    continue;
                }
                foreach (var target in targets)
                {
                    var path = Path.Combine(target.Item2, fileName);
                    if (File.Exists(path))
                    {
                        log.Info(target.Item1 + ": " + fileName + " is there");
                        continue;
                    }
                    log.Info(target.Item1 + ": " + (dryRun ? "would copy " : "copying ") + fileName + " from " + Path.GetDirectoryName(existing));
                    if (dryRun)
                        continue;
                    Directory.CreateDirectory(target.Item2);
                    File.Copy(existing, path);
                }
            }
            return missing;
        }

        /// <summary>Keeps the Arch config folder's copies of these files as the environment's own, and copies them to the service controller.</summary>
        public static int SaveForEnvironment(string environmentName, IEnumerable<string> fileNames, GeneralSettings general, Log log)
        {
            var folder = EnvironmentFolder(environmentName);
            var count = 0;
            foreach (var fileName in fileNames.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var source = Path.Combine(general.ArchConfigFolder ?? "", fileName);
                if (!File.Exists(source))
                {
                    log.Warn(fileName + " isn't in " + general.ArchConfigFolder + " yet. Configure it first.");
                    continue;
                }
                Directory.CreateDirectory(folder);
                File.Copy(source, Path.Combine(folder, fileName), overwrite: true);
                if (!string.IsNullOrWhiteSpace(general.ServiceControllerConfigFolder))
                {
                    var sc = Path.Combine(general.ServiceControllerConfigFolder, fileName);
                    Directory.CreateDirectory(general.ServiceControllerConfigFolder);
                    Backup(sc, "Service controller");
                    File.Copy(source, sc, overwrite: true);
                }
                log.Info("Saved " + fileName + " for " + environmentName + " and copied it to the service controller.");
                count++;
            }
            return count;
        }

        /// <summary>
        /// TransactionBridge_Configuration.exe from the Arch folder, where the implementations were copied:
        /// it lists the TransactionBridge_*.dll next to it and edits their config files in the folder it shows
        /// (the Arch config folder by default).
        /// </summary>
        public static string FindConfigurator(GeneralSettings general)
        {
            var folder = Switcher.ArchFolder(general);
            var path = string.IsNullOrWhiteSpace(folder) ? "" : Path.Combine(folder, ConfiguratorExe);
            return File.Exists(path) ? path : null;
        }

        /// <summary>Runs the configurator and waits for it to close.</summary>
        public static void RunConfigurator(GeneralSettings general, Log log)
        {
            var exe = FindConfigurator(general)
                      ?? throw new FileNotFoundException(ConfiguratorExe + " isn't in the Arch folder (" + Switcher.ArchFolder(general) +
                                                         "). Switch to the environment first: it copies the Bridge common files, which include it.");
            Directory.CreateDirectory(general.ArchConfigFolder);
            log.Info("Opened " + exe + ". Pick the implementation, check the folder is " + general.ArchConfigFolder + " and click Configure. Close it when done.");
            using (var process = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true }))
                process?.WaitForExit();
        }

        internal static void Backup(string path, string targetName)
        {
            if (!File.Exists(path))
                return;
            var folder = Path.Combine(SettingsStore.DataFolder, "Backups", DateTime.Now.ToString("yyyy-MM-dd_HHmmss"), targetName);
            Directory.CreateDirectory(folder);
            File.Copy(path, Path.Combine(folder, Path.GetFileName(path)), overwrite: true);
        }
    }
}
