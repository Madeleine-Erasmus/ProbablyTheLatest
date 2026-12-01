using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>Stops Arch and the service controller before a switch and starts the service controller after.</summary>
    public static class ProcessControl
    {
        public static void StopAll(GeneralSettings general, Log log, bool dryRun)
        {
            if (!string.IsNullOrWhiteSpace(general.ServiceName))
                StopService(general.ServiceName.Trim(), log, dryRun);

            foreach (var name in general.ArchProcesses().Concat(general.ServiceControllerProcesses()))
            {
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
        }

        public static void StartServiceController(GeneralSettings general, string installFolder, Log log, bool dryRun)
        {
            if (!string.IsNullOrWhiteSpace(general.ServiceName))
            {
                using (var service = Find(general.ServiceName.Trim()))
                {
                    if (service == null)
                    {
                        log.Warn("Windows service " + general.ServiceName + " isn't installed.");
                        return;
                    }
                    log.Info((dryRun ? "Would start " : "Starting ") + "service " + service.ServiceName);
                    if (dryRun || service.Status == ServiceControllerStatus.Running)
                        return;
                    service.Start();
                    service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromMinutes(1));
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(installFolder) || string.IsNullOrWhiteSpace(general.ServiceControllerExe))
            {
                log.Info("No service name or install folder set, so the service controller isn't started.");
                return;
            }

            var exe = Path.Combine(installFolder, general.ServiceControllerExe);
            if (!File.Exists(exe))
            {
                log.Warn("Service controller not found at " + exe + ".");
                return;
            }
            log.Info((dryRun ? "Would start " : "Starting ") + exe);
            if (!dryRun)
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = installFolder, UseShellExecute = true });
        }

        private static void StopService(string name, Log log, bool dryRun)
        {
            using (var service = Find(name))
            {
                if (service == null)
                {
                    log.Info("Windows service " + name + " isn't installed.");
                    return;
                }
                if (service.Status == ServiceControllerStatus.Stopped)
                    return;
                log.Info((dryRun ? "Would stop " : "Stopping ") + "service " + service.ServiceName);
                if (dryRun)
                    return;
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromMinutes(1));
            }
        }

        private static ServiceController Find(string name)
        {
            var services = ServiceController.GetServices();
            var match = services.FirstOrDefault(s => string.Equals(s.ServiceName, name, StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals(s.DisplayName, name, StringComparison.OrdinalIgnoreCase));
            foreach (var other in services.Where(s => s != match))
                other.Dispose();
            return match;
        }
    }
}
