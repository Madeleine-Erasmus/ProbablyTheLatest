using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// The TransactionBridge files for {bridgefiles}, kept on this PC. Released builds come from the version's
    /// _TransactionBridge folder; builds still in testing from a branch of the testing folder (see ResolveTesting). A TransactionBridge build
    /// (TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3) is copied once into
    /// %LOCALAPPDATA%\ProbablyTheLatest\BridgeFiles\2.22.26083.3 and used from there until it is deleted on
    /// the "Local builds" tab. When the build holds the installer rather than the DLLs, only the TransactionBridge
    /// MSI (not the Wrapper or the prerequisites) is unpacked: an administrative install, which shows no
    /// device screens and installs nothing.
    /// </summary>
    public static class BridgeFiles
    {
        public static string ExtractRoot => Path.Combine(SettingsStore.DataFolder, "BridgeFiles");

        /// <summary>Where the environment's TransactionBridge comes from: a testing branch folder, or the version's _TransactionBridge folder.</summary>
        public static string SourceFolder(Product product, QaEnvironment env, string buildVersion, GeneralSettings general) =>
            string.IsNullOrWhiteSpace(env.BridgeTestingBranch)
                ? BuildCatalog.BridgeFolder(product, env.BridgeVersionFor(buildVersion))
                : BuildCatalog.TestingFolder(general, env.BridgeTestingBranch);

        /// <summary>The DLL folder of the environment's TransactionBridge on this PC, copied or unpacked first when needed.</summary>
        public static string Resolve(Product product, QaEnvironment env, string buildVersion, GeneralSettings general, Log log, bool dryRun) =>
            string.IsNullOrWhiteSpace(env.BridgeTestingBranch)
                ? Resolve(product, env.BridgeVersionFor(buildVersion), env.BridgeBuild, general, log, dryRun)
                : ResolveTesting(product, env.BridgeTestingBranch.Trim(), env.BridgeBuild, general, log, dryRun);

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
            return ResolveBuild(product, ExtractRoot, "TransactionBridge", builds, bridgeBuild, bridge, general, log, dryRun);
        }

        /// <summary>
        /// A TransactionBridge branch still in testing, such as \\devsvr4\Releases\Testing\TransactionBridge_Imp\Trunk.DNF.
        /// Its build folders when it has them, otherwise the branch folder itself, named by the time of its newest file
        /// so that a new drop in the same folder is copied again. Kept on this PC in BridgeFiles\Testing\&lt;branch&gt;.
        /// </summary>
        public static string ResolveTesting(Product product, string branch, string bridgeBuild, GeneralSettings general, Log log, bool dryRun)
        {
            var localRoot = TestingRoot(branch);
            var label = "TransactionBridge testing " + branch;
            if (!string.IsNullOrWhiteSpace(bridgeBuild))
            {
                var pinned = LocalFolderIn(localRoot, bridgeBuild.Trim());
                if (pinned != null)
                {
                    log.Info(label + " " + bridgeBuild.Trim() + " from this PC: " + pinned);
                    return pinned;
                }
            }

            var folder = BuildCatalog.TestingFolder(general, branch);
            List<BuildInfo> builds;
            try
            {
                if (!Directory.Exists(folder))
                    throw new DirectoryNotFoundException("TransactionBridge testing folder not found: " + folder +
                                                         ". Check it on Options > Paths, or pick another branch for the environment.");
                builds = BuildCatalog.BuildsIn(product, folder);
                if (builds.Count == 0)
                    builds = new List<BuildInfo> { FlatBuild(product, folder) };
            }
            catch (IOException ex)
            {
                var newest = LocalBuildsIn(localRoot).LastOrDefault();
                if (newest == null)
                    throw;
                log.Warn(ex.Message + " Using " + label + " " + newest.Build + " from this PC.");
                return newest.Folder;
            }
            return ResolveBuild(product, localRoot, label, builds, bridgeBuild, folder, general, log, dryRun);
        }

        /// <summary>The builds a testing branch offers: its build folders, or one build for the whole folder.</summary>
        public static List<BuildInfo> TestingBuilds(Product product, GeneralSettings general, string branch)
        {
            var folder = BuildCatalog.TestingFolder(general, branch);
            if (!Directory.Exists(folder))
                return new List<BuildInfo>();
            var builds = BuildCatalog.BuildsIn(product, folder);
            return builds.Count > 0 ? builds : new List<BuildInfo> { FlatBuild(product, folder) };
        }

        /// <summary>
        /// The testing branches to offer: the ones in the testing folder, plus ones already copied to this PC (so they
        /// can still be used when the folder can't be reached). Problem says why the folder couldn't be read, or is empty.
        /// Reads the network: call it off the UI thread.
        /// </summary>
        public static (List<string> Branches, string Problem) FindTestingBranches(GeneralSettings general)
        {
            var root = (general.BridgeTestingFolder ?? "").Trim();
            var branches = new List<string>();
            var problem = "";
            try
            {
                if (root.Length == 0)
                    problem = "No TransactionBridge testing folder is set on Options > Paths.";
                else if (!Directory.Exists(root))
                    problem = "Can't reach " + root + " from this PC.";
                else
                    branches.AddRange(BuildCatalog.TestingBranches(general));
            }
            catch (Exception ex)
            {
                problem = "Can't read " + root + ": " + ex.Message;
            }
            try
            {
                foreach (var local in LocalTestingBuilds().Select(b => b.Branch).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!branches.Contains(local, StringComparer.OrdinalIgnoreCase))
                        branches.Add(local);
            }
            catch (IOException)
            {
                // Only an extra.
            }
            return (branches, problem);
        }

        public static string TestingRoot(string branch) => Path.Combine(ExtractRoot, "Testing", branch.Trim());

        /// <summary>A branch folder without build folders, as one build named by its newest DLL or installer.</summary>
        private static BuildInfo FlatBuild(Product product, string folder)
        {
            var files = Directory.GetFiles(folder, "TransactionBridge_*.dll", SearchOption.AllDirectories)
                                 .Concat(Directory.GetFiles(folder, "*.msi", SearchOption.AllDirectories)
                                                  .Where(f => BuildCatalog.MatchesFilePatterns(product.BridgeMsiFiles, Path.GetFileName(f))))
                                 .ToList();
            if (files.Count == 0)
                throw new FileNotFoundException("No TransactionBridge DLLs or installer in " + folder + ".");
            var newest = files.Max(f => File.GetLastWriteTime(f));
            return new BuildInfo { Build = newest.ToString("yyyyMMdd-HHmm"), Folder = folder, Modified = newest, Version = "" };
        }

        /// <summary>Copies or unpacks the chosen build into localRoot\&lt;build&gt; unless it is there already.</summary>
        private static string ResolveBuild(Product product, string localRoot, string label, List<BuildInfo> builds, string bridgeBuild, string where,
                                           GeneralSettings general, Log log, bool dryRun)
        {
            var latest = string.IsNullOrWhiteSpace(bridgeBuild);
            var chosen = latest ? builds.Last()
                : builds.FirstOrDefault(b => b.Build == bridgeBuild.Trim())
                  ?? throw new DirectoryNotFoundException(label + " build " + bridgeBuild + " isn't in " + where + ".");

            var local = LocalFolderIn(localRoot, chosen.Build);
            if (local != null)
            {
                log.Info(label + " " + chosen.Build + (latest ? " (latest)" : "") + " is already on this PC: " + local);
                return local;
            }

            var target = Path.Combine(localRoot, chosen.Build);
            log.Info(label + " " + chosen.Build + (latest ? " (latest)" : "") + " from " + chosen.Folder);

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
                return LocalFolderIn(localRoot, chosen.Build) ?? throw new FileNotFoundException("Copied " + dllFolder + " but found no TransactionBridge_*.dll.");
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
            return LocalFolderIn(localRoot, chosen.Build)
                   ?? throw new FileNotFoundException("Unpacked " + string.Join(", ", msis.Select(Path.GetFileName)) + " but found no TransactionBridge_*.dll in " + target + ".");
        }

        /// <summary>A short name for a resolved TransactionBridge folder, such as "2.22.26083.3" or "testing Trunk.DNF 20261201-1235".</summary>
        public static string Describe(string folder)
        {
            var root = ExtractRoot.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return folder ?? "";
            var parts = folder.Substring(root.Length).Split('\\', '/');
            return parts[0] == "Testing" && parts.Length >= 3 ? "testing " + parts[1] + " " + parts[2] : parts[0];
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
        public static string LocalFolder(string build) => LocalFolderIn(ExtractRoot, build);

        private static string LocalFolderIn(string root, string build)
        {
            var folder = Path.Combine(root, build);
            return Directory.Exists(folder) ? FolderWithImplementations(folder, SearchOption.AllDirectories) : null;
        }

        /// <summary>The copies of a testing branch on this PC, oldest build first.</summary>
        public static List<BuildInfo> LocalBuildsIn(string root)
        {
            if (!Directory.Exists(root))
                return new List<BuildInfo>();
            return Directory.GetDirectories(root)
                .Where(d => !d.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                .Select(d => new BuildInfo { Build = Path.GetFileName(d), Folder = LocalFolderIn(root, Path.GetFileName(d)), Modified = Directory.GetCreationTime(d) })
                .Where(b => b.Folder != null)
                .OrderBy(b => Version.TryParse(b.Build, out var v) ? v : new Version(0, 0))
                .ThenBy(b => b.Build, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Testing branches copied to this PC: (branch, build) pairs.</summary>
        public static List<(string Branch, BuildInfo Build)> LocalTestingBuilds()
        {
            var root = Path.Combine(ExtractRoot, "Testing");
            if (!Directory.Exists(root))
                return new List<(string, BuildInfo)>();
            return Directory.GetDirectories(root)
                            .SelectMany(d => LocalBuildsIn(d).Select(b => (Path.GetFileName(d), b)))
                            .ToList();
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
