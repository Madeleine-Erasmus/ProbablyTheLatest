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

        public static string Resolve(Product product, string version, GeneralSettings general, Log log, bool dryRun) =>
            Resolve(product, version, "", general, log, dryRun);

        /// <summary>
        /// The folder with the TransactionBridge DLLs for the version. When the TransactionBridge folder holds build
        /// folders (TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3), the pinned build or the newest is used.
        /// </summary>
        public static string Resolve(Product product, string version, string bridgeBuild, GeneralSettings general, Log log, bool dryRun)
        {
            var bridge = BuildCatalog.BridgeFolder(product, version);
            if (!Directory.Exists(bridge))
                throw new DirectoryNotFoundException("TransactionBridge folder for " + version + " not found: " + bridge +
                                                     ". Add an override on Options > Products, for example " + version + "=27.19.");

            var label = "";
            var builds = BuildCatalog.BridgeBuilds(product, version);
            if (builds.Count > 0)
            {
                var chosen = string.IsNullOrWhiteSpace(bridgeBuild) ? builds.Last()
                    : builds.FirstOrDefault(b => b.Build == bridgeBuild.Trim())
                      ?? throw new DirectoryNotFoundException("TransactionBridge build " + bridgeBuild + " isn't in " + bridge + ".");
                log.Info("TransactionBridge build " + chosen.Build + (string.IsNullOrWhiteSpace(bridgeBuild) ? " (latest)" : "") + ": " + chosen.Folder);
                bridge = chosen.Folder;
                label = chosen.Build;
            }

            var withDlls = FolderWithImplementations(bridge, builds.Count > 0 ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
            if (withDlls != null)
                return withDlls;

            // The folder can hold more than one installer (the TransactionBridge Wrapper as well as the Bridge itself):
            // unpack each once and use the one with the most implementations.
            var msis = Directory.GetFiles(bridge, "*.msi", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            if (msis.Count == 0)
                throw new FileNotFoundException("No TransactionBridge DLLs or installer in " + bridge + ".");

            string best = null;
            var bestCount = 0;
            foreach (var msi in msis)
            {
                // One folder per installer file and date, so a new Bridge build is unpacked again.
                var stamp = File.GetLastWriteTimeUtc(msi).ToString("yyyyMMddHHmmss");
                var target = Path.Combine(ExtractRoot, version, (label.Length > 0 ? label + "\\" : "") + Path.GetFileNameWithoutExtension(msi) + "_" + stamp);
                if (!Directory.Exists(target))
                {
                    if (dryRun)
                    {
                        log.Info("Would unpack " + msi + " to " + target);
                        best = best ?? target;
                        continue;
                    }
                    var local = Path.Combine(ExtractRoot, "_download", Path.GetFileName(msi));
                    Directory.CreateDirectory(Path.GetDirectoryName(local));
                    File.Copy(msi, local, overwrite: true);
                    MsiService.Extract(local, target, general.MsiTimeoutMinutes, log);
                    File.Delete(local);
                }

                var folder = FolderWithImplementations(target, SearchOption.AllDirectories);
                var count = folder == null ? 0 : Directory.GetFiles(folder, "TransactionBridge_*.dll").Length;
                if (count > bestCount)
                {
                    best = folder;
                    bestCount = count;
                }
            }

            if (best == null)
                throw new FileNotFoundException("Unpacked the installers in " + bridge + " but found no TransactionBridge_*.dll.");
            log.Info("TransactionBridge files: " + best + (bestCount > 0 ? " (" + bestCount + " TransactionBridge DLLs)" : ""));
            return best;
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
