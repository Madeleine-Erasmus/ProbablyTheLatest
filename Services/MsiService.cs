using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    public sealed class InstalledProduct
    {
        public string ProductCode { get; set; }
        public string DisplayName { get; set; }
        public string DisplayVersion { get; set; }
        public string InstallLocation { get; set; }
        public string DisplayIcon { get; set; }

        /// <summary>InstallLocation, or the folder of the product's icon when the installer didn't record one.</summary>
        public string Folder
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(InstallLocation))
                    return InstallLocation.Trim().Trim('"');
                var icon = (DisplayIcon ?? "").Split(',')[0].Trim().Trim('"');
                return icon.Length > 0 && icon.Contains("\\") && icon.IndexOf("\\Windows\\Installer\\", StringComparison.OrdinalIgnoreCase) < 0 ? System.IO.Path.GetDirectoryName(icon) : "";
            }
        }

        public override string ToString() => DisplayName + " " + DisplayVersion;
    }

    /// <summary>Silent installs and uninstalls through msiexec, with a verbose log for each one.</summary>
    public static class MsiService
    {
        public static string LogFolder => Path.Combine(SettingsStore.DataFolder, "Logs");
        public static string CacheFolder => Path.Combine(SettingsStore.DataFolder, "MsiCache");

        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <summary>Windows Installer products whose name matches one of the patterns (* wildcards).</summary>
        public static List<InstalledProduct> FindInstalled(string namePatterns)
        {
            var patterns = GeneralSettings.SplitList(namePatterns)
                .Select(p => new Regex("^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase))
                .ToList();
            var found = new List<InstalledProduct>();
            if (patterns.Count == 0)
                return found;

            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var uninstall = root.OpenSubKey(UninstallKey))
                {
                    if (uninstall == null)
                        continue;
                    foreach (var code in uninstall.GetSubKeyNames())
                    {
                        if (!code.StartsWith("{") || found.Any(f => string.Equals(f.ProductCode, code, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        using (var key = uninstall.OpenSubKey(code))
                        {
                            var name = key?.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(name) || !patterns.Any(p => p.IsMatch(name)))
                                continue;
                            found.Add(new InstalledProduct
                            {
                                ProductCode = code,
                                DisplayName = name,
                                DisplayVersion = key.GetValue("DisplayVersion") as string ?? "",
                                InstallLocation = key.GetValue("InstallLocation") as string ?? "",
                                DisplayIcon = key.GetValue("DisplayIcon") as string ?? "",
                            });
                        }
                    }
                }
            }
            return found;
        }

        /// <summary>The install folder of the first matching product with one, or empty.</summary>
        public static string InstallFolder(string namePatterns) =>
            FindInstalled(namePatterns).Select(p => p.Folder).FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)) ?? "";

        /// <summary>
        /// MSI versions only keep three parts, so 27.20.26261 matches build 27.20.26261.1.
        /// </summary>
        public static bool VersionMatches(string installedVersion, string build)
        {
            if (string.IsNullOrWhiteSpace(installedVersion) || string.IsNullOrWhiteSpace(build))
                return false;
            if (!Version.TryParse(installedVersion, out var installed) || !Version.TryParse(build, out var wanted))
                return string.Equals(installedVersion.Trim(), build.Trim(), StringComparison.OrdinalIgnoreCase);
            return installed.Major == wanted.Major && installed.Minor == wanted.Minor && installed.Build == wanted.Build &&
                   (installed.Revision < 0 || installed.Revision == wanted.Revision);
        }

        public static void Uninstall(InstalledProduct product, int timeoutMinutes, Log log)
        {
            log.Info("Uninstalling " + product + " " + product.ProductCode);
            var logFile = NewLogFile("uninstall " + product.DisplayName);
            RunMsiexec("/x " + product.ProductCode + " /qn /norestart /l*v \"" + logFile + "\"", logFile, timeoutMinutes, log, allowNotInstalled: true);
        }

        public static void Install(string msi, string properties, int timeoutMinutes, Log log)
        {
            log.Info("Installing " + msi);
            var logFile = NewLogFile("install " + Path.GetFileNameWithoutExtension(msi));
            var args = "/i \"" + msi + "\" /qn /norestart /l*v \"" + logFile + "\"";
            if (!string.IsNullOrWhiteSpace(properties))
                args += " " + properties.Trim();
            RunMsiexec(args, logFile, timeoutMinutes, log, allowNotInstalled: false);
        }

        /// <summary>
        /// Administrative install: unpacks every file in the MSI into a folder without installing
        /// anything and without the installer's dialogs. Used to fill the implementation library
        /// from the Bridge installer.
        /// </summary>
        public static void Extract(string msi, string targetFolder, int timeoutMinutes, Log log)
        {
            Directory.CreateDirectory(targetFolder);
            log.Info("Extracting " + msi + " to " + targetFolder);
            var logFile = NewLogFile("extract " + Path.GetFileNameWithoutExtension(msi));
            RunMsiexec("/a \"" + msi + "\" /qn TARGETDIR=\"" + targetFolder.TrimEnd('\\') + "\" /l*v \"" + logFile + "\"",
                       logFile, timeoutMinutes, log, allowNotInstalled: false);
        }

        /// <summary>Copies the build's MSIs (and anything next to them, such as cab files) to the local cache.</summary>
        public static List<string> CacheLocally(BuildInfo build, List<string> msis, int keep, Log log)
        {
            var target = Path.Combine(CacheFolder, build.Build);
            var result = new List<string>();
            foreach (var msi in msis)
            {
                var sourceFolder = Path.GetDirectoryName(msi);
                var relative = sourceFolder.Length > build.Folder.Length ? sourceFolder.Substring(build.Folder.Length).TrimStart('\\') : "";
                var folder = Path.Combine(target, relative);
                Directory.CreateDirectory(folder);
                // An MSI in its own sub folder may need the files next to it. One that shares the build folder
                // with other installers (PLU tool, Stacker) only brings its external cabinets, if any.
                var ownFolder = !string.Equals(sourceFolder.TrimEnd('\\'), build.Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                var files = ownFolder ? Directory.GetFiles(sourceFolder)
                    : new[] { msi }.Concat(Directory.GetFiles(sourceFolder, "*.cab")).ToArray();
                foreach (var file in files)
                {
                    var destination = Path.Combine(folder, Path.GetFileName(file));
                    if (File.Exists(destination) && new FileInfo(destination).Length == new FileInfo(file).Length &&
                        File.GetLastWriteTimeUtc(destination) == File.GetLastWriteTimeUtc(file))
                        continue;
                    log.Info("Copying " + Path.GetFileName(file) + " to the local cache");
                    File.Copy(file, destination + ".part", overwrite: true);
                    if (File.Exists(destination))
                        File.Delete(destination);
                    File.Move(destination + ".part", destination);
                    File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(file));
                }
                result.Add(Path.Combine(folder, Path.GetFileName(msi)));
            }

            if (keep > 0)
                TrimCache(build.Build, keep, log);
            return result;
        }

        /// <summary>A build saved on this PC, as a build to install from, or null.</summary>
        public static BuildInfo LocalBuild(string version, string build)
        {
            var all = LocalBuilds();
            return !string.IsNullOrWhiteSpace(build) ? all.FirstOrDefault(b => b.Build == build.Trim())
                : all.LastOrDefault(b => b.Version == (version ?? "").Trim());
        }

        /// <summary>Arch builds saved on this PC (MsiCache\&lt;build&gt;), oldest first.</summary>
        public static List<BuildInfo> LocalBuilds()
        {
            if (!Directory.Exists(CacheFolder))
                return new List<BuildInfo>();
            return Directory.GetDirectories(CacheFolder)
                .Select(d => Version.TryParse(Path.GetFileName(d), out var parsed) && parsed.Revision >= 0
                    ? new BuildInfo
                    {
                        Build = Path.GetFileName(d), Parsed = parsed, Version = BuildCatalog.VersionOf(parsed), Folder = d,
                        Modified = Directory.GetLastWriteTime(d), IsLocal = true,
                    }
                    : null)
                .Where(b => b != null && Directory.GetFiles(b.Folder, "*.msi", SearchOption.AllDirectories).Length > 0)
                .OrderBy(b => b.Parsed)
                .ToList();
        }

        /// <summary>The app's MSIs in the copy of the build on this PC, or an empty list.</summary>
        public static List<string> LocalMsis(AppInstaller app, string build)
        {
            var folder = Path.Combine(CacheFolder, build);
            if (!Directory.Exists(folder))
                return new List<string>();
            try
            {
                return BuildCatalog.FindMsis(app, new BuildInfo { Build = build, Folder = folder, IsLocal = true });
            }
            catch (FileNotFoundException)
            {
                return new List<string>();
            }
        }

        private static void TrimCache(string current, int keep, Log log)
        {
            var old = new DirectoryInfo(CacheFolder).GetDirectories()
                .Where(d => !string.Equals(d.Name, current, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.LastWriteTimeUtc)
                .Skip(Math.Max(0, keep - 1));
            foreach (var folder in old)
            {
                try
                {
                    folder.Delete(recursive: true);
                    log.Info("Removed " + folder.Name + " from the local cache");
                }
                catch (Exception ex)
                {
                    log.Warn("Couldn't remove " + folder.FullName + ": " + ex.Message);
                }
            }
        }

        private static string NewLogFile(string what)
        {
            Directory.CreateDirectory(LogFolder);
            var safe = string.Concat(what.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            return Path.Combine(LogFolder, DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + " " + safe + ".log");
        }

        private static void RunMsiexec(string arguments, string logFile, int timeoutMinutes, Log log, bool allowNotInstalled)
        {
            var info = new ProcessStartInfo("msiexec.exe", arguments) { UseShellExecute = false, CreateNoWindow = true };
            using (var process = Process.Start(info))
            {
                if (!process.WaitForExit(Math.Max(1, timeoutMinutes) * 60 * 1000))
                    throw new TimeoutException("msiexec didn't finish in " + timeoutMinutes + " minutes. Log: " + logFile);

                switch (process.ExitCode)
                {
                    case 0:
                        return;
                    case 3010:
                    case 1641:
                        log.Warn("Windows wants a restart to finish this install. Carrying on.");
                        return;
                    case 1605 when allowNotInstalled:
                        log.Info("It was already gone.");
                        return;
                    case 1618:
                        throw new InvalidOperationException("Another install is running (msiexec 1618). Wait for it to finish and switch again.");
                    case 1602:
                        throw new InvalidOperationException("The install was cancelled (msiexec 1602).");
                    case 1625:
                    case 1730:
                        throw new InvalidOperationException("Windows refused the install (msiexec " + process.ExitCode + "). Run the switcher as administrator.");
                    default:
                        throw new InvalidOperationException("msiexec failed with code " + process.ExitCode + ". Log: " + logFile);
                }
            }
        }
    }
}
