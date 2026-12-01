using System;
using System.IO;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>Points Arch.ini at a database. Only the database settings change; nothing is restored.</summary>
    public static class IniService
    {
        public static void ApplyDatabase(DbProfile db, string iniPath, Log log, bool dryRun)
        {
            log.Info((dryRun ? "Would point " : "Pointing ") + iniPath + " at " + db.Database + " on " + db.Server +
                     (db.WorkstationNumber > 0 ? ", workstation " + db.WorkstationNumber : ""));
            if (!File.Exists(iniPath))
                throw new FileNotFoundException(iniPath + " doesn't exist. Start Arch once so it creates it, then switch again.", iniPath);
            if (!db.IntegratedSecurity && string.IsNullOrEmpty(db.Password))
                throw new InvalidOperationException("The password for " + db.Name + " is empty. Enter it on the Databases tab.");
            if (dryRun)
                return;

            var folder = Path.Combine(SettingsStore.DataFolder, "Backups", "Arch.ini");
            Directory.CreateDirectory(folder);
            File.Copy(iniPath, Path.Combine(folder, "Arch." + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".ini"), overwrite: true);

            var ini = ArchIniFile.Load(iniPath);
            ini.ApplyDatabase(db.Server, db.Database, db.IntegratedSecurity, db.User, db.Password, db.BranchNumber, db.WorkstationNumber);
            ini.Save(iniPath);
            if (ini.Get(ArchIniFile.DataSource, "UseEncryption") == "False")
                log.Warn("Password saved unencrypted for now. Arch encrypts it the first time it starts.");
        }

        /// <summary>Arch.ini copies other than the main one that exist on this PC.</summary>
        public static System.Collections.Generic.List<string> OtherIniFiles(GeneralSettings general)
        {
            var main = Full(general.ArchIniPath);
            var candidates = new[]
            {
                general.ArchConfigFolder, Switcher.ArchFolder(general),
                general.ServiceControllerConfigFolder, Switcher.ServiceControllerFolder(general),
            };
            var result = new System.Collections.Generic.List<string>();
            foreach (var folder in candidates)
            {
                if (string.IsNullOrWhiteSpace(folder))
                    continue;
                var path = Full(Path.Combine(folder.Trim(), "Arch.ini"));
                if (path.Length > 0 && File.Exists(path) && !string.Equals(path, main, StringComparison.OrdinalIgnoreCase) &&
                    !result.Contains(path, StringComparer.OrdinalIgnoreCase))
                    result.Add(path);
            }
            return result;
        }

        private static string Full(string path)
        {
            try
            {
                return string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path.Trim());
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>What Arch.ini points at now, for the summary on the Switch tab.</summary>
        public static string Describe(string iniPath)
        {
            try
            {
                if (!File.Exists(iniPath))
                    return "no Arch.ini";
                var ini = ArchIniFile.Load(iniPath);
                return ini.Get(ArchIniFile.DataSource, "DatabaseonServer") + " on " + ini.Get(ArchIniFile.DataSource, "ServerName");
            }
            catch (Exception ex)
            {
                return "unreadable Arch.ini (" + ex.Message + ")";
            }
        }
    }
}
