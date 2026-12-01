using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace ProbablyTheLatest.Settings
{
    /// <summary>
    /// The implementations live in their own editable XML file, so a missing DLL can be added by hand
    /// (in the app or in Notepad) and later copied into the repo's Implementations.xml as the new default.
    /// </summary>
    public static class ImplementationStore
    {
        public const string FileName = "Implementations.xml";

        /// <summary>The Implementations.xml shipped next to the exe: the defaults from the repo.</summary>
        public static string DefaultsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        /// <summary>Set when the user's file couldn't be read at start-up, so the window can say so.</summary>
        public static string BrokenFile { get; private set; }

        public static string PathFor(GeneralSettings general) =>
            string.IsNullOrWhiteSpace(general.ImplementationsFile) ? Path.Combine(SettingsStore.DataFolder, FileName) : general.ImplementationsFile.Trim();

        /// <summary>
        /// Reads the user's file and adds any implementation from the shipped defaults that it doesn't
        /// have yet, so new defaults reach everyone without overwriting their edits.
        /// </summary>
        public static List<Implementation> Load(GeneralSettings general, out int added)
        {
            added = 0;
            var path = PathFor(general);
            var list = new List<Implementation>();
            if (File.Exists(path))
            {
                try
                {
                    list = Read(path);
                }
                catch (InvalidOperationException)
                {
                    // Broken by a hand edit: keep it for reference and start again from the defaults.
                    File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".broken", overwrite: true);
                    BrokenFile = path;
                }
            }

            if (File.Exists(DefaultsPath) && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(DefaultsPath), StringComparison.OrdinalIgnoreCase))
            {
                List<Implementation> defaults;
                try
                {
                    defaults = Read(DefaultsPath);
                }
                catch (InvalidOperationException)
                {
                    defaults = new List<Implementation>();
                }

                foreach (var implementation in defaults)
                {
                    var mine = list.FirstOrDefault(i => AppSettings.Same(i.Name, implementation.Name));
                    if (mine == null)
                    {
                        list.Add(implementation);
                        added++;
                    }
                    else if (FillBridgeDetails(mine, implementation))
                    {
                        added++;
                    }
                }
            }
            foreach (var implementation in list)
                if (FillBridgeDetails(implementation, null))
                    added++;

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            if (added > 0)
                Save(general, list);
            return list;
        }

        /// <summary>
        /// Fills the types, config name and config file of an implementation saved by an older version
        /// (which had one BridgeImplementationType) from that, or from the shipped default. Never overwrites.
        /// </summary>
        private static bool FillBridgeDetails(Implementation mine, Implementation defaults)
        {
            var changed = false;
            if (string.IsNullOrWhiteSpace(mine.Types))
            {
                var types = !string.IsNullOrWhiteSpace(mine.BridgeImplementationValue) ? mine.BridgeImplementationType : defaults?.Types;
                if (!string.IsNullOrWhiteSpace(types))
                {
                    mine.Types = types;
                    changed = true;
                }
            }
            if (string.IsNullOrWhiteSpace(mine.ConfigName))
            {
                var name = !string.IsNullOrWhiteSpace(mine.BridgeImplementationValue) ? mine.BridgeImplementationValue : defaults?.ConfigName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    mine.ConfigName = name;
                    changed = true;
                }
            }
            if (string.IsNullOrWhiteSpace(mine.ConfigFileName) && !string.IsNullOrWhiteSpace(defaults?.ConfigFileName))
            {
                mine.ConfigFileName = defaults.ConfigFileName;
                changed = true;
            }
            return changed;
        }

        public static void Save(GeneralSettings general, List<Implementation> list) => Write(PathFor(general), list);

        public static List<Implementation> Read(string path)
        {
            using (var stream = File.OpenRead(path))
                return (List<Implementation>)new XmlSerializer(typeof(List<Implementation>), new XmlRootAttribute("Implementations")).Deserialize(stream);
        }

        public static void Write(string path, List<Implementation> list)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            using (var stream = File.Create(temp))
                new XmlSerializer(typeof(List<Implementation>), new XmlRootAttribute("Implementations")).Serialize(stream, list);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
    }
}
