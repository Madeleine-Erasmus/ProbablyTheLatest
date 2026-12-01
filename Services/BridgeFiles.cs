using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// The TransactionBridge files for {bridgefiles}, kept on this PC. A TransactionBridge build
    /// (TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3) is copied once into
    /// %LOCALAPPDATA%\ProbablyTheLatest\BridgeFiles\2.22.26083.3 and used from there until it is deleted on
    /// the "On this PC" tab. When the build holds the installer rather than the DLLs, only the TransactionBridge
    /// MSI (not the Wrapper or the prerequisites) is unpacked: an administrative install, which shows no
    /// device screens and installs nothing.
    /// </summary>
    public static class BridgeFiles
    {
        public static string ExtractRoot => Path.Combine(SettingsStore.DataFolder, "BridgeFiles");

        public static string Resolve(Product product, string version, GeneralSettings general, Log log, bool dryRun) =>
            Resolve(product, version, "", general, log, dryRun);

        public static string Resolve(Product product, string version, string bridgeBuild, GeneralSettings general, Log log, bool dryRun)
        {
            // A pinned build that is already on this PC doesn't need the share at all.
            if (!string.IsNullOrWhiteSpace(bridgeBuild))
            {
                var pinned = LocalFolder(bridgeBuild.Trim());
                if (pinned != null)
                {
                    log.Info("TransactionBridge " + bridgeBuild.Trim() + " from this PC: " + pinned);
                    return pinned;
                }
            }

            string bridge;
            List<BuildInfo> builds;
            try
            {
                bridge = BuildCatalog.BridgeFolder(product, version);
                if (!Directory.Exists(bridge))
                    throw new DirectoryNotFoundException("TransactionBridge folder for " + version + " not found: " + bridge +
                                                         ". Add an override on Options > Products, for example " + version + "=27.19.");
                builds = BuildCatalog.BridgeBuilds(product, version);
            }
            catch (IOException ex)
            {
                // Share not reachable: the newest TransactionBridge build on this PC will do.
                var newest = LocalBuilds().LastOrDefault();
                if (newest == null)
                    throw;
                log.Warn(ex.Message + " Using TransactionBridge " + newest.Build + " from this PC.");
                return newest.Folder;
            }

            if (builds.Count == 0)
                return ResolveFlatFolder(product, bridge, version, general, log, dryRun);

            var chosen = string.IsNullOrWhiteSpace(bridgeBuild) ? builds.Last()
                : builds.FirstOrDefault(b => b.Build == bridgeBuild.Trim())
                  ?? throw new DirectoryNotFoundException("TransactionBridge build " + bridgeBuild + " isn't in " + bridge + ".");

            var local = LocalFolder(chosen.Build);
            if (local != null)
            {
                log.Info("TransactionBridge " + chosen.Build + (string.IsNullOrWhiteSpace(bridgeBuild) ? " (latest)" : "") + " is already on this PC: " + local);
                return local;
            }

            var target = Path.Combine(ExtractRoot, chosen.Build);
            log.Info("TransactionBridge " + chosen.Build + (string.IsNullOrWhiteSpace(bridgeBuild) ? " (latest)" : "") + " from " + chosen.Folder);

            // The build folder may hold the DLLs themselves: copy that folder.
            var dllFolder = FolderWithImplementations(chosen.Folder, SearchOption.AllDirectories);
            if (dllFolder != null)
            {
                if (dryRun)
                {
                    log.Info("Would copy " + dllFolder + " to " + target);
                    return dllFolder;
                }
                log.Info("Copying it to this PC: " + target);
                CopyFolder(dllFolder, Path.Combine(target, "files"));
                return LocalFolder(chosen.Build) ?? throw new FileNotFoundException("Copied " + dllFolder + " but found no TransactionBridge_*.dll.");
            }

            // Otherwise unpack its TransactionBridge installer.
            var msis = Directory.GetFiles(chosen.Folder, "*.msi", SearchOption.AllDirectories)
                                .Where(f => BuildCatalog.MatchesFilePatterns(product.BridgeMsiFiles, Path.GetFileName(f)))
                                .ToList();
            if (msis.Count == 0)
                throw new FileNotFoundException("No TransactionBridge DLLs, or MSI matching " + product.BridgeMsiFiles + ", in " + chosen.Folder + ".");
            foreach (var msi in msis)
            {
                if (dryRun)
                {
                    log.Info("Would unpack " + Path.GetFileName(msi) + " to " + target);
                    continue;
                }
                Unpack(msi, Path.Combine(target, Path.GetFileNameWithoutExtension(msi)), general, log);
            }
            if (dryRun)
                return target;
            return LocalFolder(chosen.Build)
                   ?? throw new FileNotFoundException("Unpacked " + string.Join(", ", msis.Select(Path.GetFileName)) + " but found no TransactionBridge_*.dll in " + target + ".");
        }

        /// <summary>The older layout: the TransactionBridge folder holds the DLLs or installers directly.</summary>
        private static string ResolveFlatFolder(Product product, string bridge, string version, GeneralSettings general, Log log, bool dryRun)
        {
            var withDlls = FolderWithImplementations(bridge, SearchOption.TopDirectoryOnly);
            if (withDlls != null)
                return withDlls;

            var msis = Directory.GetFiles(bridge, "*.msi", SearchOption.AllDirectories)
                                .Where(f => BuildCatalog.MatchesFilePatterns(product.BridgeMsiFiles, Path.GetFileName(f)))
                                .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            if (msis.Count == 0)
                throw new FileNotFoundException("No TransactionBridge DLLs or installer in " + bridge + ".");

            var msi = msis[0];
            var target = Path.Combine(ExtractRoot, version, Path.GetFileNameWithoutExtension(msi) + "_" + File.GetLastWriteTimeUtc(msi).ToString("yyyyMMddHHmmss"));
            var extracted = Directory.Exists(target) ? FolderWithImplementations(target, SearchOption.AllDirectories) : null;
            if (extracted != null)
            {
                log.Info("TransactionBridge files on this PC: " + extracted);
                return extracted;
            }
            if (dryRun)
            {
                log.Info("Would unpack " + msi + " to " + target);
                return target;
            }
            Unpack(msi, target, general, log);
            return FolderWithImplementations(target, SearchOption.AllDirectories)
                   ?? throw new FileNotFoundException("Unpacked " + msi + " but found no TransactionBridge_*.dll in " + target + ".");
        }

        private static void Unpack(string msi, string target, GeneralSettings general, Log log)
        {
            var local = Path.Combine(ExtractRoot, "_download", Path.GetFileName(msi));
            Directory.CreateDirectory(Path.GetDirectoryName(local));
            log.Info("Unpacking " + Path.GetFileName(msi) + " (no device screens, nothing is installed)");
            File.Copy(msi, local, overwrite: true);
            var temp = target + ".part";
            try
            {
                if (Directory.Exists(temp))
                    Directory.Delete(temp, recursive: true);
                MsiService.Extract(local, temp, general.MsiTimeoutMinutes, log);
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                Directory.Move(temp, target);
            }
            finally
            {
                File.Delete(local);
            }
        }

        /// <summary>The DLL folder of a TransactionBridge build on this PC, or null.</summary>
        public static string LocalFolder(string build)
        {
            var folder = Path.Combine(ExtractRoot, build);
            return Directory.Exists(folder) ? FolderWithImplementations(folder, SearchOption.AllDirectories) : null;
        }

        /// <summary>TransactionBridge builds on this PC, oldest first, with Folder set to their DLL folder.</summary>
        public static List<BuildInfo> LocalBuilds()
        {
            if (!Directory.Exists(ExtractRoot))
                return new List<BuildInfo>();
            return Directory.GetDirectories(ExtractRoot)
                .Select(d => Version.TryParse(Path.GetFileName(d), out var parsed) && parsed.Revision >= 0
                    ? new BuildInfo { Build = Path.GetFileName(d), Parsed = parsed, Folder = LocalFolder(Path.GetFileName(d)), Modified = Directory.GetLastWriteTime(d) }
                    : null)
                .Where(b => b?.Folder != null)
                .OrderBy(b => b.Parsed)
                .ToList();
        }

        private static void CopyFolder(string source, string target)
        {
            var temp = target + ".part";
            if (Directory.Exists(temp))
                Directory.Delete(temp, recursive: true);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(temp, file.Substring(source.Length).TrimStart('\\', '/'));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(file, destination, overwrite: true);
            }
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.Move(temp, target);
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
