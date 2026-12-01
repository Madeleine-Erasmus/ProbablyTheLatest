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
                // Checks the implementations before anything changes.
                foreach (var c in environment.Chosen())
                    if (settings.FindImplementation(c.Implementation) == null)
                        throw new InvalidOperationException(c.Type + " implementation " + c.Implementation + " isn't set up on the Implementations tab.");
                var db = !environment.WriteDatabase ? null
                    : settings.FindDb(environment.Database)
                      ?? throw new InvalidOperationException("Pick a database for " + environment.Name + ", or untick 'Write database into Arch.ini'.");

                log.Step((dryRun ? "Preview: " : "") + "Switching to " + environment.Name);
                BuildInfo build;
                try
                {
                    build = BuildCatalog.Resolve(product, environment.Version, environment.Build);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                {
                    // Share not reachable, or the build is gone from it: a copy on this PC will do.
                    build = MsiService.LocalBuild(environment.Version, environment.Build);
                    if (build == null)
                        throw;
                    log.Warn(ex.Message + " Using " + build.Build + " saved on this PC.");
                }
                log.Info(product.Name + " build " + build.Build + (string.IsNullOrWhiteSpace(environment.Build) ? " (latest " + build.Version + ")" : "") +
                         " from " + build.Folder);

                var state = settings.InstalledFor(product.Name);
                var apps = environment.AppsFor(product);
                if (apps.Count == 0)
                    throw new InvalidOperationException(environment.Name + " installs no apps. Edit it and tick at least one in step 1.");
                var usesArch = apps.Any(a => AppSettings.Same(a.Name, AppInstaller.Arch)) || product.Apps.Count == 0;
                var usesServiceController = apps.Any(a => AppSettings.Same(a.Name, AppInstaller.ServiceController)) || product.Apps.Count == 0;

                // Per app: what is installed now, and whether it needs installing.
                var plan = new List<(AppInstaller App, List<InstalledProduct> Installed, bool Reinstall)>();
                foreach (var app in apps)
                {
                    var installed = MsiService.FindInstalled(app.InstalledNames);
                    var there = installed.Any(p => MsiService.VersionMatches(p.DisplayVersion, build.Build));
                    if (installed.Count == 0)
                        log.Info(app.Name + ": not installed");
                    foreach (var item in installed)
                        log.Info(app.Name + ": " + item + " installed");
                    var again = environment.Reinstall == ReinstallMode.Always || (environment.Reinstall == ReinstallMode.WhenDifferent && !there);
                    if (environment.Reinstall == ReinstallMode.Never && !there)
                        log.Warn(app.Name + ": reinstall is set to Never, but " + build.Build + " doesn't look installed.");
                    plan.Add((app, installed, again));
                }
                var reinstall = plan.Any(p => p.Reinstall);
                if (!reinstall)
                    log.Info(build.Build + " is already installed, so only the DLLs and Arch.ini change.");

                // Look the service controller up while it may still be running: some installs only show their folder that way.
                ServiceControllerFolder(general);

                log.Step("Closing Arch and the service controller");
                ProcessControl.StopAll(general, log, dryRun);

                // Products that must not be there alongside an app, such as service controller context 2.
                foreach (var app in apps.Where(a => !string.IsNullOrWhiteSpace(a.AlsoUninstall)))
                {
                    foreach (var extra in MsiService.FindInstalled(app.AlsoUninstall))
                    {
                        if (dryRun)
                        {
                            log.Info("Would uninstall " + extra + " " + extra.ProductCode + " (only one " + app.Name + " should be installed)");
                        }
                        else
                        {
                            log.Info("Removing " + extra + ": only one " + app.Name + " should be installed");
                            MsiService.Uninstall(extra, general.MsiTimeoutMinutes, log);
                        }
                    }
                }

                var undone = false;
                if (reinstall)
                {
                    log.Step("Installing " + build.Build + ": " + string.Join(", ", plan.Where(p => p.Reinstall).Select(p => p.App.Name)));

                    // Put back files the last implementation replaced first, so the uninstall removes a clean install.
                    if (plan.Any(p => p.Reinstall && (AppSettings.Same(p.App.Name, AppInstaller.Arch) || AppSettings.Same(p.App.Name, AppInstaller.ServiceController) || product.Apps.Count == 0)))
                    {
                        ImplementationService.Undo(state, log, dryRun);
                        undone = true;
                    }

                    foreach (var step in plan.Where(p => p.Reinstall))
                    {
                        // The copy on this PC first; the build share only when this PC doesn't have it yet.
                        var msis = general.CacheMsis || build.IsLocal ? MsiService.LocalMsis(step.App, build.Build) : new List<string>();
                        if (msis.Count > 0)
                        {
                            log.Info(step.App.Name + ": using the copy on this PC");
                        }
                        else
                        {
                            msis = BuildCatalog.FindMsis(step.App, build);
                            if (general.CacheMsis && !dryRun && !build.IsLocal)
                                msis = MsiService.CacheLocally(build, msis, general.CachedBuildsToKeep, log);
                        }

                        foreach (var old in step.Installed)
                        {
                            if (dryRun)
                                log.Info("Would uninstall " + old + " " + old.ProductCode);
                            else
                                MsiService.Uninstall(old, general.MsiTimeoutMinutes, log);
                        }

                        var properties = (product.InstallProperties + " " + step.App.InstallProperties).Trim();
                        foreach (var msi in msis)
                        {
                            if (dryRun)
                                log.Info("Would install " + msi + (properties.Length == 0 ? "" : " " + properties));
                            else
                                MsiService.Install(msi, properties, general.MsiTimeoutMinutes, log);
                        }
                    }

                    if (!dryRun)
                    {
                        state.Build = build.Build;
                        if (undone)
                        {
                            state.Implementation = "";
                            state.CopiedFiles.Clear();
                        }
                        state.When = DateTime.Now;
                    }
                }

                CopyBridge(environment, settings, product, build.Version, build.Build, state, usesArch, usesServiceController, undone, log, dryRun);

                if (db != null)
                {
                    log.Step("Writing " + db.Name + " into Arch.ini");
                    IniService.ApplyDatabase(db, general.ArchIniPath, log, dryRun);

                    // Arch and the service controller can also keep their own copy (UseLocalINI), next to their
                    // config or in their install folder: every copy that exists gets the same database.
                    foreach (var other in IniService.OtherIniFiles(general))
                        IniService.ApplyDatabase(db, other, log, dryRun);
                }

                if (environment.StartServiceController != ServiceControllerStart.None && usesServiceController)
                {
                    log.Step("Starting the service controller " + (environment.StartServiceController == ServiceControllerStart.Console ? "as a console" : "as a service"));
                    ProcessControl.Start(environment.StartServiceController, general, log, dryRun);
                }

                if (general.CreateDesktopShortcut && usesServiceController && !dryRun)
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

        /// <summary>
        /// Replaces only the TransactionBridge DLLs of what is installed now, from where the environment says
        /// (a released build or a testing branch). Arch isn't reinstalled and Arch.ini isn't touched.
        /// </summary>
        public static bool UpgradeBridge(QaEnvironment environment, AppSettings settings, Log log, bool dryRun,
                                         bool toArch = true, bool toServiceController = true)
        {
            try
            {
                var general = settings.General;
                var product = settings.FindProduct(environment.Product)
                              ?? throw new InvalidOperationException("Pick a product for " + environment.Name + ".");
                if (!environment.Chosen().Any())
                    throw new InvalidOperationException("Pick at least one implementation to copy.");
                foreach (var c in environment.Chosen())
                    if (settings.FindImplementation(c.Implementation) == null)
                        throw new InvalidOperationException(c.Type + " implementation " + c.Implementation + " isn't set up on the Implementations tab.");

                var (archInstalled, scInstalled) = InstalledApps(product);
                if (!archInstalled && !scInstalled)
                    throw new InvalidOperationException("Neither Arch nor the service controller is installed. Switch to an environment first.");
                if (toArch && !archInstalled)
                    log.Warn("Arch isn't installed, so it gets no DLLs.");
                if (toServiceController && !scInstalled)
                    log.Warn("The service controller isn't installed, so it gets no DLLs.");
                archInstalled &= toArch;
                scInstalled &= toServiceController;
                if (!archInstalled && !scInstalled)
                    throw new InvalidOperationException("Tick Arch or the service controller to copy the DLLs into.");

                var state = settings.InstalledFor(product.Name);
                var installedBuild = InstalledBuild(product, settings);
                var buildVersion = System.Version.TryParse(installedBuild, out var parsed) ? BuildCatalog.VersionOf(parsed) : environment.Version;

                log.Step((dryRun ? "Preview: " : "") + "Upgrading the TransactionBridge: " + environment.DescribeBridge() + " into " +
                         (archInstalled && scInstalled ? "Arch and the service controller" : archInstalled ? "Arch" : "the service controller") +
                         (installedBuild.Length > 0 ? " on " + product.Name + " " + installedBuild : ""));
                ServiceControllerFolder(general);
                log.Step("Closing Arch and the service controller");
                ProcessControl.StopAll(general, log, dryRun);

                CopyBridge(environment, settings, product, buildVersion, installedBuild, state, archInstalled, scInstalled, undone: false, log, dryRun);
                if (!dryRun)
                    state.When = DateTime.Now;

                if (environment.StartServiceController != ServiceControllerStart.None && scInstalled)
                {
                    log.Step("Starting the service controller " + (environment.StartServiceController == ServiceControllerStart.Console ? "as a console" : "as a service"));
                    ProcessControl.Start(environment.StartServiceController, general, log, dryRun);
                }
                log.Ok(dryRun ? "Preview done. Nothing was changed." : "Done. The TransactionBridge is " + (state.Bridge.Length > 0 ? state.Bridge : "upgraded") + ".");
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

        /// <summary>Whether Arch and the service controller are installed now.</summary>
        public static (bool Arch, bool ServiceController) InstalledApps(Product product)
        {
            if (product.Apps.Count == 0)
                return (true, true);
            bool Has(string name) => product.EffectiveApps().Where(a => AppSettings.Same(a.Name, name))
                                            .Any(a => MsiService.FindInstalled(a.InstalledNames).Count > 0);
            return (Has(AppInstaller.Arch), Has(AppInstaller.ServiceController));
        }

        /// <summary>The installed build: Arch's version in Apps and features, or the last switch's.</summary>
        public static string InstalledBuild(Product product, AppSettings settings)
        {
            foreach (var app in product.EffectiveApps())
            {
                var installed = MsiService.FindInstalled(app.InstalledNames).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.DisplayVersion));
                if (installed != null)
                    return installed.DisplayVersion.Trim();
            }
            return settings.InstalledFor(product.Name).Build ?? "";
        }

        /// <summary>
        /// Copies the common Bridge files and the environment's implementations into Arch and the service controller,
        /// and sets them in TransactionBridgeConfig.xml. Used by a switch and by a TransactionBridge upgrade.
        /// </summary>
        private static void CopyBridge(QaEnvironment environment, AppSettings settings, Product product, string buildVersion, string buildNumber,
                                       InstalledState state, bool usesArch, bool usesServiceController, bool undone, Log log, bool dryRun)
        {
            var general = settings.General;
            var chosen = environment.Chosen().Select(c => new
            {
                c.Type,
                Implementation = settings.FindImplementation(c.Implementation)
                                 ?? throw new InvalidOperationException(c.Type + " implementation " + c.Implementation + " isn't set up on the Implementations tab."),
            }).ToList();
            var implementations = chosen.Select(c => c.Implementation).Distinct().ToList();
            var archFolder = ArchFolder(general);
            var scFolder = ServiceControllerFolder(general);
            if (implementations.Count > 0 && environment.CopyImplementation && (usesArch || usesServiceController))
            {
                log.Step("Copying " + string.Join(", ", implementations.Select(i => i.Name)) + " DLLs");
                if (!undone)
                    ImplementationService.Undo(state, log, dryRun);

                var bridgeFolder = BridgeFiles.SourceFolder(product, environment, buildVersion, general);
                log.Info("TransactionBridge from " + bridgeFolder);
                string bridgeFiles = null;
                var common = new Implementation { Name = "Bridge common files", Files = general.BridgeCommonFiles };
                foreach (var implementation in new[] { common }.Concat(implementations))
                {
                    if (implementation.UsesBridgeFiles && bridgeFiles == null)
                        bridgeFiles = BridgeFiles.Resolve(product, environment, buildVersion, general, log, dryRun);
                    var source = implementation.ExpandSourceFolder(general.ImplementationLibraryFolder, buildVersion, buildNumber, bridgeFolder, bridgeFiles ?? "");
                    if (implementation != common)
                        log.Info(implementation.Name + " from " + source);
                    var targets = new List<CopyTarget>();
                    if (implementation.CopyToArch && usesArch)
                        targets.Add(new CopyTarget("Arch", archFolder));
                    if (implementation.CopyToServiceController && usesServiceController)
                    {
                        if (string.IsNullOrWhiteSpace(scFolder))
                        {
                            if (implementation == common)
                                log.Warn("Couldn't find the service controller's folder, so it gets no DLLs. Start it once (Start as service), " +
                                         "or set its install folder on Options, and switch again.");
                        }
                        else
                        {
                            targets.Add(new CopyTarget("Service controller", scFolder));
                        }
                    }
                    if (!dryRun || Directory.Exists(source))
                        ImplementationService.Copy(implementation, source, targets, general.ReplaceExistingDependencies, state, log, dryRun);
                }
                if (!dryRun)
                {
                    state.Implementation = string.Join(", ", implementations.Select(i => i.Name));
                    if (bridgeFiles != null)
                        state.Bridge = BridgeFiles.Describe(bridgeFiles);
                }
            }

            if (chosen.Count > 0 && (usesArch || usesServiceController))
            {
                log.Step("Setting the implementations in TransactionBridgeConfig.xml");
                foreach (var choice in chosen)
                {
                    if (usesArch)
                        BridgeConfigService.SetImplementation("Arch", general.ArchConfigFolder, choice.Type, choice.Implementation.BridgeValue, log, dryRun);
                    if (usesServiceController)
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
        }

        /// <summary>The Arch install folder from Options, or the folder Windows recorded for the installed Arch.</summary>
        public static string ArchFolder(GeneralSettings general)
        {
            var configured = (general.ArchInstallFolder ?? "").Trim();
            if (configured.Length > 0 && Directory.Exists(configured))
                return configured;
            var detected = MsiService.InstallFolder(general.ArchProductName);
            return detected.Length > 0 ? detected : configured;
        }

        /// <summary>The service controller install folder from Options, or found from the installer and its Windows service.</summary>
        public static string ServiceControllerFolder(GeneralSettings general) =>
            ProcessControl.FindServiceController(general).Folder ?? "";
    }
}
