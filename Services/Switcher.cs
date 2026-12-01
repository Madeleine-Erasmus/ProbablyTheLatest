using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// Runs a switch in order and stops at the first failure. With dryRun it only logs what it would do.
    /// </summary>
    public static class Switcher
    {
        public static bool Run(QaEnvironment environment, AppSettings settings, Log log, bool dryRun)
        {
            try
            {
                var general = settings.General;
                var product = settings.FindProduct(environment.Product)
                              ?? throw new InvalidOperationException("Pick a product for " + environment.Name + ".");
                var chosen = environment.Chosen().Select(c => new
                {
                    c.Type,
                    Implementation = settings.FindImplementation(c.Implementation)
                                     ?? throw new InvalidOperationException(c.Type + " implementation " + c.Implementation + " isn't set up on the Implementations tab."),
                }).ToList();
                var implementations = chosen.Select(c => c.Implementation).Distinct().ToList();
                var db = !environment.WriteDatabase ? null
                    : settings.FindDb(environment.Database)
                      ?? throw new InvalidOperationException("Pick a database for " + environment.Name + ", or untick 'Write database into Arch.ini'.");

                log.Step((dryRun ? "Preview: " : "") + "Switching to " + environment.Name);
                var build = BuildCatalog.Resolve(product, environment.Version, environment.Build);
                log.Info(product.Name + " build " + build.Build + (string.IsNullOrWhiteSpace(environment.Build) ? " (latest " + build.Version + ")" : "") +
                         " from " + build.Folder);

                var state = settings.InstalledFor(product.Name);
                var installed = MsiService.FindInstalled(product.InstalledProductNames);
                var alreadyThere = installed.Count > 0 && state.Build == build.Build &&
                                   installed.Any(p => MsiService.VersionMatches(p.DisplayVersion, build.Build));
                if (installed.Count == 0)
                    log.Info("Installed now: no " + product.Name + " found");
                foreach (var item in installed)
                    log.Info("Installed now: " + item);

                var reinstall = environment.Reinstall == ReinstallMode.Always ||
                                (environment.Reinstall == ReinstallMode.WhenDifferent && !alreadyThere);
                if (environment.Reinstall == ReinstallMode.Never && !alreadyThere)
                    log.Warn("Reinstall is set to Never, but " + build.Build + " doesn't look installed.");
                if (!reinstall && alreadyThere)
                    log.Info(build.Build + " is already installed, so only the DLLs and Arch.ini change.");

                log.Step("Closing Arch and the service controller");
                ProcessControl.StopAll(general, log, dryRun);

                if (reinstall)
                {
                    log.Step("Reinstalling " + product.Name + " " + build.Build);
                    var msis = BuildCatalog.FindMsis(product, build);
                    if (general.CacheMsis && !dryRun)
                        msis = MsiService.CacheLocally(build, msis, general.CachedBuildsToKeep, log);

                    // Put back files the last implementation replaced first, so the uninstall removes a clean install.
                    ImplementationService.Undo(state, log, dryRun);
                    foreach (var old in installed)
                    {
                        if (dryRun)
                            log.Info("Would uninstall " + old + " " + old.ProductCode);
                        else
                            MsiService.Uninstall(old, general.MsiTimeoutMinutes, log);
                    }

                    foreach (var msi in msis)
                    {
                        if (dryRun)
                            log.Info("Would install " + msi + (string.IsNullOrWhiteSpace(product.InstallProperties) ? "" : " " + product.InstallProperties));
                        else
                            MsiService.Install(msi, product.InstallProperties, general.MsiTimeoutMinutes, log);
                    }

                    if (!dryRun)
                    {
                        state.Build = build.Build;
                        state.Implementation = "";
                        state.CopiedFiles.Clear();
                        state.When = DateTime.Now;
                    }
                }

                var archFolder = ArchFolder(general);
                var scFolder = ServiceControllerFolder(general);
                if (implementations.Count > 0 && environment.CopyImplementation)
                {
                    log.Step("Copying " + string.Join(", ", implementations.Select(i => i.Name)) + " DLLs");
                    if (!reinstall)
                        ImplementationService.Undo(state, log, dryRun);

                    var bridgeFolder = BuildCatalog.BridgeFolder(product, build.Version);
                    string bridgeFiles = null;
                    var common = new Implementation { Name = "Bridge common files", Files = general.BridgeCommonFiles };
                    foreach (var implementation in new[] { common }.Concat(implementations))
                    {
                        if (implementation.UsesBridgeFiles && bridgeFiles == null)
                            bridgeFiles = BridgeFiles.Resolve(product, build.Version, general, log, dryRun);
                        var source = implementation.ExpandSourceFolder(general.ImplementationLibraryFolder, build.Version, build.Build, bridgeFolder, bridgeFiles ?? "");
                        if (implementation != common)
                            log.Info(implementation.Name + " from " + source);
                        var targets = new List<CopyTarget>();
                        if (implementation.CopyToArch)
                            targets.Add(new CopyTarget("Arch", archFolder));
                        if (implementation.CopyToServiceController)
                            targets.Add(new CopyTarget("Service controller", scFolder));
                        if (!dryRun || Directory.Exists(source))
                            ImplementationService.Copy(implementation, source, targets, general.ReplaceExistingDependencies, state, log, dryRun);
                    }
                    if (!dryRun)
                        state.Implementation = string.Join(", ", implementations.Select(i => i.Name));
                }

                if (chosen.Count > 0)
                {
                    log.Step("Setting the implementations in TransactionBridgeConfig.xml");
                    foreach (var choice in chosen)
                    {
                        BridgeConfigService.SetImplementation("Arch", general.ArchConfigFolder, choice.Type, choice.Implementation.BridgeValue, log, dryRun);
                        BridgeConfigService.SetImplementation("Service controller", general.ServiceControllerConfigFolder, choice.Type, choice.Implementation.BridgeValue, log, dryRun);
                    }

                    var configFiles = implementations.Select(i => i.ConfigFileName).Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
                    if (configFiles.Count > 0)
                    {
                        log.Step("Implementation config files");
                        foreach (var missing in BridgeConfigService.PrepareConfigFiles(environment.Name, configFiles, general, log, dryRun))
                            log.Warn(missing + " isn't set up yet. Click 'Configure bridge' after the switch to create it.");
                    }
                }

                if (db != null)
                {
                    log.Step("Writing " + db.Name + " into Arch.ini");
                    IniService.ApplyDatabase(db, general.ArchIniPath, log, dryRun);

                    // A service controller with UseLocalINI keeps its own copy next to its config.
                    var ownIni = Path.Combine(general.ServiceControllerConfigFolder ?? "", "Arch.ini");
                    if (File.Exists(ownIni) && !string.Equals(Path.GetFullPath(ownIni), Path.GetFullPath(general.ArchIniPath), StringComparison.OrdinalIgnoreCase))
                        IniService.ApplyDatabase(db, ownIni, log, dryRun);
                }

                if (environment.StartServiceController != ServiceControllerStart.None)
                {
                    log.Step("Starting the service controller " + (environment.StartServiceController == ServiceControllerStart.Console ? "as a console" : "as a service"));
                    ProcessControl.Start(environment.StartServiceController, general, log, dryRun);
                }

                if (general.CreateDesktopShortcut && !dryRun)
                {
                    try
                    {
                        ProcessControl.CreateDesktopShortcut(log);
                    }
                    catch (Exception ex)
                    {
                        log.Warn("Couldn't create the desktop shortcut: " + ex.Message);
                    }
                }

                if (!dryRun)
                    settings.LastEnvironment = environment.Name;
                log.Ok(dryRun ? "Preview done. Nothing was changed." : "Done. " + environment.Name + " (" + build.Build + ") is set up.");
                return true;
            }
            catch (Exception ex)
            {
                log.Error(ex.Message);
                if (!dryRun)
                    log.Error("Stopped. Steps before this one were applied.");
                return false;
            }
        }

        /// <summary>The Arch install folder from Options, or the folder Windows recorded for the installed Arch.</summary>
        public static string ArchFolder(GeneralSettings general) =>
            !string.IsNullOrWhiteSpace(general.ArchInstallFolder) ? general.ArchInstallFolder : MsiService.InstallFolder(general.ArchProductName);

        /// <summary>The service controller install folder from Options, or found from the installer and its Windows service.</summary>
        public static string ServiceControllerFolder(GeneralSettings general) =>
            !string.IsNullOrWhiteSpace(general.ServiceControllerInstallFolder) ? general.ServiceControllerInstallFolder
                : ProcessControl.FindServiceController(general).Folder ?? "";
    }
}
