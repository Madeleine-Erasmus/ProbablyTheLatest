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
            var builds = new List<BuildInfo>();
            foreach (var folder in Directory.GetDirectories(product.BuildShareFolder))
            {
                var match = pattern.Match(Path.GetFileName(folder));
                var build = match.Success ? match.Groups["build"].Value : null;
                if (string.IsNullOrEmpty(build) || !System.Version.TryParse(build, out var parsed))
                    continue;
                builds.Add(new BuildInfo
                {
                    Build = build,
                    Parsed = parsed,
                    Version = parsed.Major + "." + parsed.Minor.ToString("00"),
                    Folder = folder,
                    Modified = Directory.GetLastWriteTime(folder),
                });
            }

            builds = builds.OrderBy(b => b.Parsed).ToList();
            Cache[product.Name] = builds;
            return builds;
        }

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
        public static List<string> FindMsis(Product product, BuildInfo build)
        {
            var patterns = GeneralSettings.SplitList(product.MsiPattern).DefaultIfEmpty("*.msi").ToList();
            var result = new List<string>();
            foreach (var option in new[] { SearchOption.TopDirectoryOnly, SearchOption.AllDirectories })
            {
                foreach (var pattern in patterns)
                    result.AddRange(Directory.GetFiles(build.Folder, pattern, option)
                                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                                             .Where(f => !result.Contains(f, StringComparer.OrdinalIgnoreCase)));
                if (result.Count > 0)
                    break;
            }

            if (result.Count == 0)
                throw new FileNotFoundException("No MSI matching " + product.MsiPattern + " in " + build.Folder + ".");
            return result;
        }
    }
}
