using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.ServiceProcess;
using Microsoft.Win32;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>The installed service controller: its Windows service and the program behind it.</summary>
    public sealed class ServiceControllerInfo
    {
        public string ServiceName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public ServiceControllerStatus? Status { get; set; }
        public string ExePath { get; set; } = "";
        public string Folder { get; set; } = "";

        public string ProcessName => string.IsNullOrEmpty(ExePath) ? "" : Path.GetFileNameWithoutExtension(ExePath);

        /// <summary>
        /// The program started in console mode: ArchG1UIServiceController.exe. Not the Windows service's own program,
        /// which refuses to run outside the service manager.
        /// </summary>
        public string ConsoleExePath { get; set; } = "";
    }

    /// <summary>
    /// Stops Arch and the service controller before a switch, and starts the service controller after
    /// it, either as the Windows service or as a console.
    /// </summary>
    public static class ProcessControl
    {
        public const string ConsoleArgument = "--service-controller-console";

        /// <summary>Finds the service controller's service and exe from the settings, the installer and the Windows services.</summary>
        public static ServiceControllerInfo FindServiceController(GeneralSettings general)
        {
            var info = new ServiceControllerInfo
            {
                Folder = !string.IsNullOrWhiteSpace(general.ServiceControllerInstallFolder) && Directory.Exists(general.ServiceControllerInstallFolder.Trim())
                    ? general.ServiceControllerInstallFolder.Trim()
                    : MsiService.InstallFolder(general.ServiceControllerProductName),
            };

            ServiceController match = null;
            var services = ServiceController.GetServices();
            try
            {
                if (!string.IsNullOrWhiteSpace(general.ServiceName))
                {
                    match = services.FirstOrDefault(s => Same(s.ServiceName, general.ServiceName) || Same(s.DisplayName, general.ServiceName));
                }
                else
                {
                    if (info.Folder.Length > 0)
                        match = services.FirstOrDefault(s => InFolder(ServiceExe(s.ServiceName), info.Folder));
                    if (match == null)
                        match = services.FirstOrDefault(s => s.DisplayName.IndexOf("Service Controller", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                                             s.DisplayName.IndexOf("Arch", StringComparison.OrdinalIgnoreCase) >= 0)
                                ?? services.FirstOrDefault(s => s.DisplayName.IndexOf("Service Controller", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                                                InFolder(ServiceExe(s.ServiceName), @"C:\Program Files"));
                }

                if (match != null)
                {
                    info.ServiceName = match.ServiceName;
                    info.DisplayName = match.DisplayName;
                    info.Status = match.Status;
                    info.ExePath = ServiceExe(match.ServiceName);
                }
            }
            finally
            {
                foreach (var service in services)
                    service.Dispose();
            }

            if (info.Folder.Length == 0 && info.ExePath.Length > 0)
                info.Folder = Path.GetDirectoryName(info.ExePath);

            // Some installs record no folder and no service: use the running service controller's own exe.
            if (info.Folder.Length == 0)
            {
                var running = RunningExe(general.ServiceControllerProcesses());
                if (running != null)
                {
                    info.Folder = Path.GetDirectoryName(running);
                    if (info.ExePath.Length == 0)
                        info.ExePath = running;
                }
            }

            // Remembered from when it was running, so it is still known after the switch closes it.
            if (info.Folder.Length > 0)
                general.KnownServiceControllerFolder = info.Folder;
            else if (!string.IsNullOrWhiteSpace(general.KnownServiceControllerFolder) && Directory.Exists(general.KnownServiceControllerFolder))
                info.Folder = general.KnownServiceControllerFolder;
            info.ConsoleExePath = ConsoleExe(general, info.Folder);
            return info;
        }

        /// <summary>
        /// The console program: 'Service controller exe' from Options, else the service controller process name
        /// (ArchG1UIServiceController.exe) in the install folder or its sub folders, else the running one.
        /// </summary>
        private static string ConsoleExe(GeneralSettings general, string folder)
        {
            if (!string.IsNullOrWhiteSpace(general.ServiceControllerExe))
                return general.ServiceControllerExe.Trim().Trim('"');

            var names = general.ServiceControllerProcesses().Select(n => Path.GetFileNameWithoutExtension(n) + ".exe").ToList();
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                foreach (var name in names)
                {
                    var found = Directory.GetFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault();
                    if (found != null)
                        return found;
                }
                var ui = Directory.GetFiles(folder, "*UI*Service*Controller*.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (ui != null)
                    return ui;
            }
            return RunningExe(general.ServiceControllerProcesses()) ?? "";
        }

        /// <summary>The exe path of the first running process with one of these names, or null.</summary>
        private static string RunningExe(IEnumerable<string> processNames)
        {
            foreach (var name in processNames)
            {
                foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
                {
                    try
                    {
                        var path = process.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path))
                            return path;
                    }
                    catch (Exception)
                    {
                        // Access denied or exited: try the next one.
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
            return null;
        }

        public static void StopAll(GeneralSettings general, Log log, bool dryRun)
        {
            var sc = FindServiceController(general);
            StopService(sc, log, dryRun);

            var names = general.ArchProcesses().Concat(general.ServiceControllerProcesses());
            if (sc.ProcessName.Length > 0)
                names = names.Concat(new[] { sc.ProcessName });
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
                CloseProcesses(name, log, dryRun);
        }

        public static void Start(ServiceControllerStart mode, GeneralSettings general, Log log, bool dryRun)
        {
            if (mode == ServiceControllerStart.None)
                return;
            var sc = FindServiceController(general);
            if (mode == ServiceControllerStart.Service)
                StartService(sc, log, dryRun);
            else
                StartConsole(sc, general, log, dryRun);
        }

        public static void StartService(ServiceControllerInfo sc, Log log, bool dryRun)
        {
            if (sc.ServiceName.Length == 0)
            {
                log.Warn("No service controller Windows service found. Set its name on the Options tab.");
                return;
            }
            CloseProcesses(sc.ProcessName, log, dryRun); // a console copy would clash with the service
            log.Info((dryRun ? "Would start " : "Starting ") + "service " + sc.DisplayName);
            if (dryRun)
                return;
            using (var service = new ServiceController(sc.ServiceName))
            {
                if (service.Status == ServiceControllerStatus.Running)
                    return;
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromMinutes(1));
            }
        }

        /// <summary>Stops the Windows service and starts the same program in its own console window.</summary>
        public static void StartConsole(ServiceControllerInfo sc, GeneralSettings general, Log log, bool dryRun)
        {
            var exe = sc.ConsoleExePath;
            if (string.IsNullOrEmpty(exe) || (!dryRun && !File.Exists(exe)))
            {
                log.Warn("Service controller console program (" + general.ServiceControllerProcessNames + ".exe) not found" +
                         (exe.Length > 0 ? " at " + exe : " in " + (sc.Folder.Length > 0 ? sc.Folder : "the install folder")) +
                         ". Set 'Service controller exe' on the Options tab.");
                return;
            }

            StopService(sc, log, dryRun);
            CloseProcesses(Path.GetFileNameWithoutExtension(exe), log, dryRun);
            log.Info((dryRun ? "Would start " : "Starting ") + exe + " as a console");
            if (dryRun)
                return;
            Process.Start(new ProcessStartInfo(exe, general.ConsoleArguments ?? "")
            {
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = true,
            });
        }

        /// <summary>
        /// A desktop shortcut that runs this tool with <see cref="ConsoleArgument"/>, which stops the
        /// service and starts the console. A plain shortcut to the exe couldn't stop the service first.
        /// </summary>
        public static void CreateDesktopShortcut(Log log)
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var path = Path.Combine(desktop, "Service Controller (console).lnk");
            var exe = Assembly.GetExecutingAssembly().Location;

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            var shell = Activator.CreateInstance(shellType);
            var shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            var type = shortcut.GetType();
            type.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
            type.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { ConsoleArgument });
            type.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exe) });
            type.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Stops the service controller service and starts it as a console" });
            type.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            log.Info("Desktop shortcut: " + path);
        }

        public static bool IsRunning(string processName)
        {
            if (string.IsNullOrEmpty(processName))
                return false;
            var processes = Process.GetProcessesByName(processName);
            foreach (var process in processes)
                process.Dispose();
            return processes.Length > 0;
        }

        private static void StopService(ServiceControllerInfo sc, Log log, bool dryRun)
        {
            if (sc.ServiceName.Length == 0 || sc.Status == null || sc.Status == ServiceControllerStatus.Stopped)
                return;
            log.Info((dryRun ? "Would stop " : "Stopping ") + "service " + sc.DisplayName);
            if (dryRun)
                return;
            using (var service = new ServiceController(sc.ServiceName))
            {
                if (service.Status == ServiceControllerStatus.Stopped)
                    return;
                if (service.Status != ServiceControllerStatus.StopPending)
                    service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromMinutes(1));
            }
            sc.Status = ServiceControllerStatus.Stopped;
        }

        private static void CloseProcesses(string name, Log log, bool dryRun)
        {
            if (string.IsNullOrEmpty(name))
                return;
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    log.Info((dryRun ? "Would close " : "Closing ") + name + " (process " + process.Id + ")");
                    if (dryRun)
                        continue;
                    try
                    {
                        if (!process.CloseMainWindow() || !process.WaitForExit(10000))
                        {
                            process.Kill();
                            process.WaitForExit(10000);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // Already exited.
                    }
                }
            }
        }

        /// <summary>The program a Windows service runs, from its ImagePath without quotes or arguments.</summary>
        private static string ServiceExe(string serviceName)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
            {
                var image = Environment.ExpandEnvironmentVariables(key?.GetValue("ImagePath") as string ?? "").Trim();
                if (image.StartsWith("\""))
                {
                    var end = image.IndexOf('"', 1);
                    return end > 0 ? image.Substring(1, end - 1) : image.Trim('"');
                }
                var exe = image.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                return exe > 0 ? image.Substring(0, exe + 4) : image;
            }
        }

        private static bool InFolder(string path, string folder) =>
            !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(folder) &&
            path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        private static bool Same(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
