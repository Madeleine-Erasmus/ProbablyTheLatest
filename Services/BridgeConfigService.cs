using System;
using System.IO;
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
            "Fiscal", "EFT", "Airtime", "Pension", "Loyalty", "Electricity", "Fuel", "Debtor", "Voucher",
            "CashHandler", "Ticketing", "BillPayment", "PaymentConfirmation", "ESD",
        };

        public static void SetImplementation(string targetName, string configFolder, string implementationType, string value, Log log, bool dryRun)
        {
            var element = (string.IsNullOrWhiteSpace(implementationType) ? "Fiscal" : implementationType.Trim()) + "Implementation";
            var path = Path.Combine(configFolder ?? "", MainConfigFileName);
            if (!File.Exists(path))
            {
                log.Warn(targetName + ": " + path + " doesn't exist yet. Start " + targetName + " once so the bridge creates it, then switch again.");
                return;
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
