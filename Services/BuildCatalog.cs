using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    public sealed class BuildInfo
    {
        public string Version { get; set; }
        public string Build { get; set; }
        public Version Parsed { get; set; }
        public string Folder { get; set; }
        public DateTime Modified { get; set; }

        /// <summary>A copy saved on this PC rather than the build share.</summary>
        public bool IsLocal { get; set; }

        public override string ToString() => Build;
    }

    /// <summary>
    /// Finds builds on a product's build share. A folder such as
    /// "ArchG1 (Ver 27.20.26261.1) - 27.20.26261.1" is build 27.20.26261.1 of version 27.20.
    /// </summary>
    public static class BuildCatalog
    {
        private static readonly ConcurrentDictionary<string, List<BuildInfo>> Cache =
            new ConcurrentDictionary<string, List<BuildInfo>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Lists the share, oldest build first, and remembers the result for the drop-downs.</summary>
        public static List<BuildInfo> Scan(Product product)
        {
            if (string.IsNullOrWhiteSpace(product.BuildShareFolder))
                throw new InvalidOperationException("Set the build share for " + product.Name + " on the Options tab.");
            if (!Directory.Exists(product.BuildShareFolder))
                throw new DirectoryNotFoundException("Can't reach the build share " + product.BuildShareFolder + ".");

            var pattern = new Regex(product.BuildFolderPattern, RegexOptions.IgnoreCase);
            var versionFolder = string.IsNullOrWhiteSpace(product.VersionFolderPattern) ? null
                : new Regex(product.VersionFolderPattern, RegexOptions.IgnoreCase);
            var builds = new List<BuildInfo>();

            void Add(string folder)
            {
                var match = pattern.Match(Path.GetFileName(folder));
                var build = match.Success ? match.Groups["build"].Value : null;
                if (string.IsNullOrEmpty(build) || !System.Version.TryParse(build, out var parsed))
                    return;
                builds.Add(new BuildInfo
                {
                    Build = build,
                    Parsed = parsed,
                    Version = VersionOf(parsed),
                    Folder = folder,
                    Modified = Directory.GetLastWriteTime(folder),
                });
            }

            // Builds sit in a folder per version (ArchV.27.20\ArchG1 (Ver 27.20.26261.1) - 27.20.26261.1),
            // or straight in the share.
            foreach (var folder in Directory.GetDirectories(product.BuildShareFolder))
            {
                if (versionFolder != null && versionFolder.IsMatch(Path.GetFileName(folder)))
                {
                    try
                    {
                        foreach (var inner in Directory.GetDirectories(folder))
                            Add(inner);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // A version folder we can't read: skip it.
                    }
                }
                else
                {
                    Add(folder);
                }
            }

            builds = builds.OrderBy(b => b.Parsed).ToList();
            Cache[product.Name] = builds;
            return builds;
        }

        public static string VersionOf(Version parsed) => parsed.Major + "." + parsed.Minor.ToString("00");

        /// <summary>
        /// The TransactionBridge folder for a version: an override from the product's settings,
        /// otherwise &lt;share&gt;\&lt;version folder&gt;\&lt;bridge folder name&gt;.
        /// </summary>
        public static string BridgeFolder(Product product, string version)
        {
            version = (version ?? "").Trim();
            foreach (var line in Implementation.Patterns(product.BridgeFolderOverrides))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0 || line.Substring(0, eq).Trim() != version)
                    continue;
                var value = line.Substring(eq + 1).Trim();
                // "27.20=27.19" means use 27.19's bridge folder.
                return System.Version.TryParse(value, out _) && !value.Contains("\\")
                    ? DefaultBridgeFolder(product, value)
                    : value;
            }
            return DefaultBridgeFolder(product, version);
        }

        /// <summary>
        /// The TransactionBridge builds in the version's TransactionBridge folder, oldest first: sub folders such as
        /// "TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3". Empty when the folder holds no build folders.
        /// </summary>
        public static List<BuildInfo> BridgeBuilds(Product product, string version) =>
            BuildsIn(product, BridgeFolder(product, version));

        /// <summary>Build folders such as "TransactionBridge_Imp (Ver 2.22.26083.3) - 2.22.26083.3" in a folder, oldest first.</summary>
        public static List<BuildInfo> BuildsIn(Product product, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return new List<BuildInfo>();
            var pattern = new Regex(product.BuildFolderPattern, RegexOptions.IgnoreCase);
            var result = new List<BuildInfo>();
            foreach (var sub in Directory.GetDirectories(folder))
            {
                var match = pattern.Match(Path.GetFileName(sub));
                if (!match.Success || !System.Version.TryParse(match.Groups["build"].Value, out var parsed))
                    continue;
                result.Add(new BuildInfo
                {
                    Build = match.Groups["build"].Value, Parsed = parsed, Folder = sub, Version = parsed.Major + "." + parsed.Minor,
                    Modified = Directory.GetLastWriteTime(sub),
                });
            }
            return result.OrderBy(b => b.Parsed).ToList();
        }

        /// <summary>The branch folders in the TransactionBridge testing folder (Trunk, Trunk.DNF, Trunk.V002.021...), newest first.</summary>
        public static List<string> TestingBranches(GeneralSettings general)
        {
            var root = (general.BridgeTestingFolder ?? "").Trim();
            if (root.Length == 0 || !Directory.Exists(root))
                return new List<string>();
            return Directory.GetDirectories(root)
                            .OrderByDescending(Directory.GetLastWriteTime)
                            .Select(Path.GetFileName)
                            .ToList();
        }

        public static string TestingFolder(GeneralSettings general, string branch) =>
            Path.Combine((general.BridgeTestingFolder ?? "").Trim(), (branch ?? "").Trim());

        private static string DefaultBridgeFolder(Product product, string version) =>
            Path.Combine(product.BuildShareFolder ?? "", (product.VersionFolderName ?? "{version}").Replace("{version}", version), product.BridgeFolderName ?? "");

        public static List<BuildInfo> Cached(Product product) =>
            Cache.TryGetValue(product.Name, out var builds) ? builds : new List<BuildInfo>();

        /// <summary>The requested build, or the newest build of the version when no build is given.</summary>
        public static BuildInfo Resolve(Product product, string version, string build)
        {
            var builds = Scan(product);
            if (!string.IsNullOrWhiteSpace(build))
                return builds.FirstOrDefault(b => b.Build == build.Trim())
                       ?? throw new InvalidOperationException("Build " + build + " isn't on " + product.BuildShareFolder + ".");

            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException("Pick a version.");
            return builds.LastOrDefault(b => b.Version == version.Trim())
                   ?? throw new InvalidOperationException("No " + product.Name + " " + version + " builds on " + product.BuildShareFolder + ".");
        }

        /// <summary>The MSIs to install from a build folder, in pattern order then by name.</summary>
        /// <summary>
        /// The app's MSIs in the build folder (sub folders when the top folder has none). Patterns are
        /// separated by ; and one starting with ! leaves files out.
        /// </summary>
        public static List<string> FindMsis(AppInstaller app, BuildInfo build)
        {
            foreach (var option in new[] { SearchOption.TopDirectoryOnly, SearchOption.AllDirectories })
            {
                var result = Directory.GetFiles(build.Folder, "*.msi", option)
                                      .Where(f => MatchesFilePatterns(app.MsiFiles, Path.GetFileName(f)))
                                      .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                                      .ToList();
                if (result.Count > 0)
                    return result;
            }
            throw new FileNotFoundException("No " + app.Name + " MSI matching " + app.MsiFiles + " in " + build.Folder +
                                            ". Check the app on Options > Products.");
        }

        /// <summary>Patterns separated by ; or , where one starting with ! leaves names out. No patterns: every name.</summary>
        public static bool MatchesFilePatterns(string patterns, string fileName)
        {
            var list = GeneralSettings.SplitList(patterns).ToList();
            var include = list.Where(p => !p.StartsWith("!")).Select(Wildcard).ToList();
            var exclude = list.Where(p => p.StartsWith("!")).Select(p => Wildcard(p.Substring(1))).ToList();
            return (include.Count == 0 || include.Any(r => r.IsMatch(fileName))) && !exclude.Any(r => r.IsMatch(fileName));
        }

        private static Regex Wildcard(string pattern) =>
            new Regex("^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
    }
}
