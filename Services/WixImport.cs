using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// Reads the TransactionBridge installer source (Setup\WIX Setup Package\Product.wxs): each
    /// &lt;Feature&gt; is an implementation the installer lets you tick, and its components list the files
    /// it installs. That is exactly what the interactive Bridge install would copy.
    /// </summary>
    public static class WixImport
    {
        private static readonly XNamespace Wix = "http://schemas.microsoft.com/wix/2006/wi";

        /// <summary>Features that aren't implementations.</summary>
        private static readonly string[] Skip = { "TransactionBridge_CommonComponents", "ApplicationRegistryEntries" };


        public static List<Implementation> FromProductWxs(string path)
        {
            var doc = XDocument.Load(path);

            // Product.wxs is in Trunk.DNF\Setup\WIX Setup Package; the implementation projects are in Trunk.DNF.
            var sourceRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", "..", ".."));
            var components = doc.Descendants(Wix + "Component")
                .Where(c => c.Attribute("Id") != null)
                .GroupBy(c => (string)c.Attribute("Id"))
                .ToDictionary(g => g.Key, g => g.First().Elements(Wix + "File").Select(FileName).Where(n => n.Length > 0).ToList());

            var result = new List<Implementation>();
            foreach (var feature in doc.Descendants(Wix + "Feature"))
            {
                var id = (string)feature.Attribute("Id") ?? "";
                if (id.Length == 0 || Skip.Contains(id, StringComparer.OrdinalIgnoreCase))
                    continue;

                var files = new List<string>();
                foreach (var reference in feature.Elements())
                {
                    var refId = (string)reference.Attribute("Id") ?? "";
                    if (reference.Name == Wix + "ComponentRef" && components.TryGetValue(refId, out var componentFiles))
                        files.AddRange(componentFiles);
                    else if (reference.Name == Wix + "ComponentGroupRef")
                        files.Add("# " + refId + " is generated when the installer is built: check its files");
                }

                // The main DLL first. Some features only reference a generated group (Adyen).
                var main = files.FirstOrDefault(f => f.StartsWith("TransactionBridge_", StringComparison.OrdinalIgnoreCase) &&
                                                     f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                                                     !f.Equals("TransactionBridge_Common.dll", StringComparison.OrdinalIgnoreCase))
                           ?? "TransactionBridge_" + id + ".dll";
                if (!files.Contains(main, StringComparer.OrdinalIgnoreCase))
                    files.Insert(0, main);

                var implementationName = Path.GetFileNameWithoutExtension(main).Substring("TransactionBridge_".Length);
                var implementation = new Implementation
                {
                    Name = id,
                    Description = (string)feature.Attribute("Title") ?? id,
                    SourceFolder = "{bridgefiles}",
                    Files = string.Join(Environment.NewLine, files.Distinct(StringComparer.OrdinalIgnoreCase)),
                };
                ReadSource(sourceRoot, implementationName, implementation);
                result.Add(implementation);
            }
            return result;
        }

        /// <summary>
        /// Reads the implementation's project (Trunk.DNF\TransactionBridge_X) for what the installer doesn't say:
        /// the types it exports ([Export(typeof(IFiscalImplementation))]), its name in TransactionBridgeConfig.xml
        /// (EnumImplementations.X) and its own config file (ConstConfigFileName / ConstFileName).
        /// </summary>
        public static void ReadSource(string sourceRoot, string implementationName, Implementation implementation)
        {
            if (!Directory.Exists(sourceRoot))
                return;
            var folder = Directory.GetDirectories(sourceRoot)
                .FirstOrDefault(d => Regex.IsMatch(Path.GetFileName(d), "^TransactionBridger?_" + Regex.Escape(implementationName) + "$", RegexOptions.IgnoreCase));
            if (folder == null)
                return;

            var text = string.Join("\n", Directory.GetFiles(folder, "*.cs").Select(File.ReadAllText));
            var types = Regex.Matches(text, @"Export\(typeof\(I(\w+)Implementation\)\)").Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(t => BridgeConfigService.ImplementationTypes.Contains(t, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => Array.FindIndex(BridgeConfigService.ImplementationTypes, x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (types.Count > 0)
                implementation.Types = string.Join(", ", types);

            var names = Regex.Matches(text, @"EnumImplementations\.(\w+)").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            implementation.ConfigName = names.Count == 1 ? names[0] : implementation.Name;

            var file = Regex.Match(text, @"const\s+string\s+Const(?:Config)?FileName\s*=\s*""([^""]+\.xml)""");
            if (file.Success)
                implementation.ConfigFileName = file.Groups[1].Value;
        }

        private static string FileName(XElement file)
        {
            var name = (string)file.Attribute("Name");
            if (!string.IsNullOrEmpty(name))
                return name;
            var source = (string)file.Attribute("Source") ?? "";
            return source.Substring(source.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }
    }
}
