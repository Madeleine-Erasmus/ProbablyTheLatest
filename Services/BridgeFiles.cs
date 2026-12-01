using System;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// The TransactionBridge files for a version, for {bridgefiles}. When the version's
    /// _TransactionBridge folder holds the installer rather than the files, the installer is
    /// unpacked once (administrative install: no device screens, nothing installed) and reused.
    /// </summary>
    public static class BridgeFiles
    {
        public static string ExtractRoot => Path.Combine(SettingsStore.DataFolder, "BridgeFiles");

        public static string Resolve(Product product, string version, GeneralSettings general, Log log, bool dryRun)
        {
            var bridge = BuildCatalog.BridgeFolder(product, version);
            if (!Directory.Exists(bridge))
                throw new DirectoryNotFoundException("TransactionBridge folder for " + version + " not found: " + bridge +
                                                     ". Add an override on Options > Products, for example " + version + "=27.19.");

            var withDlls = FolderWithImplementations(bridge, SearchOption.TopDirectoryOnly);
            if (withDlls != null)
                return withDlls;

            var msi = Directory.GetFiles(bridge, "*.msi", SearchOption.AllDirectories)
                               .OrderByDescending(File.GetLastWriteTimeUtc)
                               .FirstOrDefault()
                      ?? throw new FileNotFoundException("No TransactionBridge DLLs or installer in " + bridge + ".");

            // One folder per installer file and date, so a new Bridge build is unpacked again.
            var stamp = File.GetLastWriteTimeUtc(msi).ToString("yyyyMMddHHmmss");
            var target = Path.Combine(ExtractRoot, version, Path.GetFileNameWithoutExtension(msi) + "_" + stamp);
            var extracted = Directory.Exists(target) ? FolderWithImplementations(target, SearchOption.AllDirectories) : null;
            if (extracted != null)
            {
                log.Info("TransactionBridge files: " + extracted);
                return extracted;
            }

            if (dryRun)
            {
                log.Info("Would unpack " + msi + " to " + target);
                return target;
            }

            var local = Path.Combine(ExtractRoot, "_download", Path.GetFileName(msi));
            Directory.CreateDirectory(Path.GetDirectoryName(local));
            File.Copy(msi, local, overwrite: true);
            MsiService.Extract(local, target, general.MsiTimeoutMinutes, log);
            File.Delete(local);

            return FolderWithImplementations(target, SearchOption.AllDirectories)
                   ?? throw new FileNotFoundException("Unpacked " + msi + " but found no TransactionBridge_*.dll in " + target + ".");
        }

        /// <summary>The folder holding the most TransactionBridge_*.dll files, or null.</summary>
        private static string FolderWithImplementations(string root, SearchOption option) =>
            Directory.GetFiles(root, "TransactionBridge_*.dll", option)
                     .GroupBy(Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(g => g.Count())
                     .Select(g => g.Key)
                     .FirstOrDefault();
    }
}
