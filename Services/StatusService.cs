using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>One line of the home screen status: what it is, what state it's in, and whether that's good.</summary>
    public sealed class StatusLine
    {
        public StatusLine(string label, string text, StatusKind kind)
        {
            Label = label;
            Text = text;
            Kind = kind;
        }

        public string Label { get; }
        public string Text { get; }
        public StatusKind Kind { get; }
    }

    public enum StatusKind
    {
        Neutral,
        Good,
        Attention,
    }

    /// <summary>The quick check on the home screen: installed versions, what's running, and newer builds.</summary>
    public static class StatusService
    {
        public static List<StatusLine> Check(AppSettings settings)
        {
            var general = settings.General;
            var lines = new List<StatusLine>();

            var arch = MsiService.FindInstalled(general.ArchProductName);
            var archRunning = general.ArchProcesses().Any(ProcessControl.IsRunning);
            lines.Add(new StatusLine("Arch",
                arch.Count == 0 ? "not installed"
                    : string.Join(", ", arch.Select(a => a.DisplayVersion)) + (archRunning ? ", running" : ", not running"),
                arch.Count == 0 ? StatusKind.Attention : StatusKind.Neutral));

            var scInstalled = MsiService.FindInstalled(general.ServiceControllerProductName);
            var sc = ProcessControl.FindServiceController(general);
            var consoleRunning = sc.Status != ServiceControllerStatus.Running &&
                                 general.ServiceControllerProcesses().Concat(new[] { Path.GetFileNameWithoutExtension(sc.ConsoleExePath ?? "") })
                                        .Where(n => n.Length > 0).Any(ProcessControl.IsRunning);
            var scState = sc.Status == ServiceControllerStatus.Running ? "running as a service"
                : consoleRunning ? "running as a console"
                : sc.ServiceName.Length == 0 ? "no Windows service found"
                : "not running";
            lines.Add(new StatusLine("Service controller",
                (scInstalled.Count == 0 ? "not installed" : string.Join(", ", scInstalled.Select(a => a.DisplayVersion))) + ", " + scState,
                scInstalled.Count == 0 ? StatusKind.Attention : sc.Status == ServiceControllerStatus.Running || consoleRunning ? StatusKind.Good : StatusKind.Neutral));

            // Other apps of the products (PLU tool, Stacker), when installed.
            foreach (var app in settings.Products.SelectMany(p => p.Apps)
                         .Where(a => !AppSettings.Same(a.Name, AppInstaller.Arch) && !AppSettings.Same(a.Name, AppInstaller.ServiceController)))
            {
                var found = MsiService.FindInstalled(app.InstalledNames);
                if (found.Count > 0)
                    lines.Add(new StatusLine(app.Name, string.Join(", ", found.Select(a => a.DisplayVersion)), StatusKind.Neutral));
            }

            // The TransactionBridge DLLs in the install folders: the base DLLs (TransactionBridge*.dll without an
            // underscore, plus TransactionBridge_Common.dll) and each implementation's TransactionBridge_<name>.dll.
            var archDlls = BridgeDllVersions(Switcher.ArchFolder(general));
            var scDlls = BridgeDllVersions(sc.Folder);
            var copiedFrom = settings.Installed.Select(i => i.Bridge).FirstOrDefault(b => !string.IsNullOrWhiteSpace(b)) ?? "";
            var names = archDlls.Keys.Concat(scDlls.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            List<string> Describe(IEnumerable<string> dlls) => dlls.Select(name =>
            {
                archDlls.TryGetValue(name, out var a);
                scDlls.TryGetValue(name, out var c);
                var label = Path.GetFileNameWithoutExtension(name);
                if (label.StartsWith("TransactionBridge_", StringComparison.OrdinalIgnoreCase) && !IsBase(name))
                    label = label.Substring("TransactionBridge_".Length);
                if (a == null || c == null || a == c)
                    return label + " " + (a ?? c) + (a == null && archDlls.Count > 0 ? " (service controller only)" : c == null && scDlls.Count > 0 ? " (Arch only)" : "");
                return label + " " + a + " (service controller " + c + ")";
            }).ToList();
            var baseDlls = names.Where(IsBase).ToList();
            var implementationDlls = names.Where(n => !IsBase(n)).ToList();
            // One DLL per line: the label only on the first.
            void AddList(string label, List<string> items)
            {
                for (var i = 0; i < items.Count; i++)
                    lines.Add(new StatusLine(i == 0 ? label : "", items[i], items[i].Contains("(service controller ") ? StatusKind.Attention : StatusKind.Neutral));
            }
            if (names.Count == 0)
                lines.Add(new StatusLine("TransactionBridge", "no TransactionBridge DLLs found", StatusKind.Neutral));
            else
                AddList("TransactionBridge", baseDlls.Count == 0 ? new List<string> { "no base DLLs found" } : Describe(baseDlls));
            if (copiedFrom.Length > 0 && names.Count > 0)
                lines.Add(new StatusLine("", "copied from " + copiedFrom, StatusKind.Neutral));
            AddList("Implementations", Describe(implementationDlls));

            var state = settings.Installed.FirstOrDefault(s => !string.IsNullOrEmpty(s.Build));
            if (state != null)
                lines.Add(new StatusLine("Last switch",
                    state.Product + " " + state.Build + (string.IsNullOrEmpty(state.Implementation) ? "" : " with " + state.Implementation) +
                    " on " + state.When.ToString("yyyy-MM-dd HH:mm"), StatusKind.Neutral));

            lines.Add(new StatusLine("Database", IniService.Describe(general.ArchIniPath), StatusKind.Neutral));

            foreach (var product in settings.Products)
            {
                var builds = BuildCatalog.Cached(product);
                if (builds.Count == 0)
                    continue;

                var installedVersion = arch.Select(a => a.DisplayVersion).FirstOrDefault(v => Version.TryParse(v, out _));
                if (installedVersion != null)
                {
                    var parsed = Version.Parse(installedVersion);
                    var version = BuildCatalog.VersionOf(parsed);
                    var latest = builds.LastOrDefault(b => b.Version == version);
                    if (latest != null)
                    {
                        var upToDate = MsiService.VersionMatches(installedVersion, latest.Build) ||
                                       (parsed.Build >= latest.Parsed.Build && parsed.Major == latest.Parsed.Major && parsed.Minor == latest.Parsed.Minor);
                        lines.Add(new StatusLine("Latest " + version,
                            upToDate ? latest.Build + ", you have it" : latest.Build + " is available (" + latest.Modified.ToString("yyyy-MM-dd") + ")",
                            upToDate ? StatusKind.Good : StatusKind.Attention));
                    }
                }

                var newest = builds.Last();
                lines.Add(new StatusLine("Newest " + product.Name, newest.Build + " (" + newest.Modified.ToString("yyyy-MM-dd") + ")", StatusKind.Neutral));
            }

            return lines;
        }

        /// <summary>The base TransactionBridge DLLs: TransactionBridge*.dll without an underscore, and TransactionBridge_Common.dll.</summary>
        private static bool IsBase(string fileName) =>
            !fileName.StartsWith("TransactionBridge_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, "TransactionBridge_Common.dll", StringComparison.OrdinalIgnoreCase);

        /// <summary>TransactionBridge*.dll in an install folder, by file name, with their file versions.</summary>
        public static Dictionary<string, string> BridgeDllVersions(string folder)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                    return result;
                foreach (var file in Directory.GetFiles(folder, "TransactionBridge*.dll"))
                {
                    var version = (System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileVersion ?? "").Trim();
                    result[Path.GetFileName(file)] = version.Length > 0 ? version : File.GetLastWriteTime(file).ToString("yyyy-MM-dd HH:mm");
                }
            }
            catch (Exception)
            {
                // Only for show.
            }
            return result;
        }
    }
}
