using System;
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
                var implementation = string.IsNullOrWhiteSpace(environment.Implementation) ? null
                    : settings.FindImplementation(environment.Implementation)
                      ?? throw new InvalidOperationException("Implementation " + environment.Implementation + " isn't set up on the Implementations tab.");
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

                var archFolder = ArchFolder(general, product);
                if (implementation != null && environment.CopyImplementation)
                {
                    log.Step("Copying " + implementation.Name + " DLLs");
                    if (!reinstall)
                        ImplementationService.Undo(state, log, dryRun);

                    var source = implementation.ExpandSourceFolder(general.ImplementationLibraryFolder, build.Version, build.Build);
                    log.Info("From " + source);
                    ImplementationService.Copy(implementation, source, new[]
                    {
                        new CopyTarget("Arch", archFolder, implementation.ArchFiles),
                        new CopyTarget("Service controller", general.ServiceControllerInstallFolder, implementation.ServiceControllerFiles),
                    }, state, log, dryRun);
                    if (!dryRun)
                        state.Implementation = implementation.Name;

                    if (!string.IsNullOrWhiteSpace(implementation.BridgeImplementationValue))
                    {
                        log.Step("Setting " + implementation.BridgeImplementationType + "Implementation to " + implementation.BridgeImplementationValue);
                        BridgeConfigService.SetImplementation("Arch", general.ArchConfigFolder, implementation.BridgeImplementationType,
                                                              implementation.BridgeImplementationValue.Trim(), log, dryRun);
                        BridgeConfigService.SetImplementation("Service controller", general.ServiceControllerConfigFolder, implementation.BridgeImplementationType,
                                                              implementation.BridgeImplementationValue.Trim(), log, dryRun);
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

                if (environment.StartServiceController)
                {
                    log.Step("Starting the service controller");
                    ProcessControl.StartServiceController(general, general.ServiceControllerInstallFolder, log, dryRun);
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

        /// <summary>The Arch install folder from Options, or the install location Windows recorded for the product.</summary>
        public static string ArchFolder(GeneralSettings general, Product product)
        {
            if (!string.IsNullOrWhiteSpace(general.ArchInstallFolder))
                return general.ArchInstallFolder;
            return MsiService.FindInstalled(product.InstalledProductNames)
                             .Select(p => p.InstallLocation)
                             .FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
        }
    }
}
