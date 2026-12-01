using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>A folder that gets implementation DLLs: Arch or the service controller.</summary>
    public sealed class CopyTarget
    {
        public CopyTarget(string name, string folder)
        {
            Name = name;
            Folder = folder;
        }

        public string Name { get; }
        public string Folder { get; }
    }

    /// <summary>
    /// Copies an implementation's DLLs from the library into the installed Arch and service
    /// controller folders, and puts back what was there before when switching away.
    /// </summary>
    public static class ImplementationService
    {
        /// <summary>Source files for each pattern. Patterns that match nothing are returned with an empty list.</summary>
        public static List<KeyValuePair<string, string[]>> Resolve(string sourceFolder, string patterns)
        {
            var result = new List<KeyValuePair<string, string[]>>();
            foreach (var pattern in Implementation.Patterns(patterns))
            {
                var folder = Path.Combine(sourceFolder, Path.GetDirectoryName(pattern) ?? "");
                var files = Directory.Exists(folder) ? Directory.GetFiles(folder, Path.GetFileName(pattern)) : new string[0];
                result.Add(new KeyValuePair<string, string[]>(pattern, files));
            }
            return result;
        }

        public static void Copy(Implementation implementation, string sourceFolder, IEnumerable<CopyTarget> targets,
                                bool replaceExisting, InstalledState state, Log log, bool dryRun)
        {
            if (!Directory.Exists(sourceFolder))
                throw new DirectoryNotFoundException("The " + implementation.Name + " source folder " + sourceFolder + " doesn't exist. " +
                                                     "Fill it from the Bridge installer on the Implementations tab, or fix the source folder.");

            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            var copied = 0;
            foreach (var target in targets)
            {
                var matches = Resolve(sourceFolder, implementation.Files);
                if (matches.Count == 0)
                    continue;
                if (string.IsNullOrWhiteSpace(target.Folder))
                    throw new InvalidOperationException("Set the " + target.Name + " install folder on the Options tab.");
                if (!Directory.Exists(target.Folder))
                    throw new DirectoryNotFoundException(target.Name + " folder " + target.Folder + " doesn't exist. Is it installed?");

                foreach (var match in matches)
                {
                    if (match.Value.Length == 0)
                        log.Warn(target.Name + ": nothing matches " + match.Key + " in " + sourceFolder + ".");

                    foreach (var file in match.Value)
                    {
                        var destination = Path.Combine(target.Folder, Path.GetFileName(file));
                        var isBridge = Path.GetFileName(file).StartsWith("TransactionBridge", StringComparison.OrdinalIgnoreCase);
                        var ours = state.CopiedFiles.Any(c => string.Equals(c.Target, destination, StringComparison.OrdinalIgnoreCase));
                        if (!isBridge && !replaceExisting && !ours && File.Exists(destination))
                        {
                            log.Info(target.Name + ": " + Path.GetFileName(file) + " is already there, kept");
                            continue;
                        }
                        log.Info(target.Name + ": " + (dryRun ? "would copy " : "copying ") + Path.GetFileName(file));
                        copied++;
                        if (dryRun)
                            continue;

                        var record = state.CopiedFiles.FirstOrDefault(c => string.Equals(c.Target, destination, StringComparison.OrdinalIgnoreCase));
                        if (record == null)
                        {
                            record = new CopiedFile { Target = destination, Backup = "" };
                            if (File.Exists(destination))
                            {
                                var backupFolder = Path.Combine(SettingsStore.DataFolder, "Backups", stamp, target.Name);
                                Directory.CreateDirectory(backupFolder);
                                record.Backup = Path.Combine(backupFolder, Path.GetFileName(destination));
                                File.Copy(destination, record.Backup, overwrite: true);
                            }
                            state.CopiedFiles.Add(record);
                        }
                        File.Copy(file, destination, overwrite: true);
                    }
                }
            }

            if (copied == 0)
                log.Warn(implementation.Name + " copied nothing. Check its files and the Copy to Arch / service controller ticks.");
        }

        /// <summary>Puts back the files the last implementation replaced, and removes the ones it added.</summary>
        public static void Undo(InstalledState state, Log log, bool dryRun)
        {
            if (state.CopiedFiles.Count == 0)
                return;

            log.Info((dryRun ? "Would put back " : "Putting back ") + state.CopiedFiles.Count + " file(s) changed for " +
                     (string.IsNullOrEmpty(state.Implementation) ? "the last implementation" : state.Implementation));
            if (dryRun)
                return;

            foreach (var file in Enumerable.Reverse(state.CopiedFiles).ToList())
            {
                try
                {
                    if (!string.IsNullOrEmpty(file.Backup) && File.Exists(file.Backup))
                        File.Copy(file.Backup, file.Target, overwrite: true);
                    else if (string.IsNullOrEmpty(file.Backup) && File.Exists(file.Target))
                        File.Delete(file.Target);
                    state.CopiedFiles.Remove(file);
                }
                catch (Exception ex)
                {
                    log.Warn("Couldn't put back " + file.Target + ": " + ex.Message);
                }
            }
        }
    }
}
