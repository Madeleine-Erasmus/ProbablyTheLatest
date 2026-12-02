using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>One environment in a file someone else can import: the environment, its database and its config files.</summary>
    [XmlRoot("EnvironmentExport")]
    public sealed class EnvironmentExport
    {
        [XmlAttribute] public int FormatVersion { get; set; } = 1;
        [XmlAttribute] public string ExportedBy { get; set; } = "";
        [XmlAttribute] public DateTime Exported { get; set; }

        public QaEnvironment Environment { get; set; }

        /// <summary>The database, without its password (that is encrypted for the exporter's Windows login).</summary>
        public DbProfile Database { get; set; }

        [XmlArray("ConfigFiles"), XmlArrayItem("File")]
        public List<ExportedFile> ConfigFiles { get; set; } = new List<ExportedFile>();
    }

    public sealed class ExportedFile
    {
        [XmlAttribute] public string Name { get; set; }
        [XmlText] public string Base64 { get; set; }
    }

    public static class EnvironmentTransfer
    {
        public const string Extension = ".ptlenv";
        public const string Filter = "Environment export (*.ptlenv)|*.ptlenv|All files (*.*)|*.*";

        /// <summary>Writes the environment, its database (no password) and its saved config files to one file.</summary>
        public static int Export(QaEnvironment environment, AppSettings settings, string path)
        {
            var export = new EnvironmentExport
            {
                ExportedBy = System.Environment.UserName,
                Exported = DateTime.Now,
                Environment = environment,
            };
            var db = settings.FindDb(environment.Database);
            if (db != null)
                export.Database = new DbProfile
                {
                    Name = db.Name, Server = db.Server, Database = db.Database, IntegratedSecurity = db.IntegratedSecurity,
                    User = db.User, BranchNumber = db.BranchNumber, WorkstationNumber = db.WorkstationNumber,
                };

            var folder = BridgeConfigService.EnvironmentFolder(environment.Name);
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    export.ConfigFiles.Add(new ExportedFile { Name = Path.GetFileName(file), Base64 = Convert.ToBase64String(File.ReadAllBytes(file)) });

            using (var stream = File.Create(path))
                new XmlSerializer(typeof(EnvironmentExport)).Serialize(stream, export);
            return export.ConfigFiles.Count;
        }

        /// <summary>Reads an export file. Its config files are written to a temporary folder: file name to path.</summary>
        public static EnvironmentExport Import(string path, out Dictionary<string, string> configFiles)
        {
            EnvironmentExport export;
            using (var stream = File.OpenRead(path))
                export = (EnvironmentExport)new XmlSerializer(typeof(EnvironmentExport)).Deserialize(stream);
            if (export?.Environment == null)
                throw new InvalidDataException(Path.GetFileName(path) + " isn't an environment export.");

            configFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var temp = Path.Combine(Path.GetTempPath(), "ProbablyTheLatest-import-" + Guid.NewGuid().ToString("N"));
            foreach (var file in export.ConfigFiles.Where(f => !string.IsNullOrWhiteSpace(f.Name)))
            {
                // Only a plain file name: an export can't write anywhere else.
                var name = Path.GetFileName(file.Name.Trim());
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    continue;
                Directory.CreateDirectory(temp);
                var target = Path.Combine(temp, name);
                File.WriteAllBytes(target, Convert.FromBase64String(file.Base64 ?? ""));
                configFiles[name] = target;
            }
            return export;
        }
    }
}
