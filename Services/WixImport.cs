using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        /// <summary>Fiscal implementations, whose name goes into &lt;FiscalImplementation&gt;.</summary>
        private static readonly string[] Fiscal = { "AGT", "Zimra", "MRA", "ZRA", "Zatca", "RevMax" };

        public static List<Implementation> FromProductWxs(string path)
        {
            var doc = XDocument.Load(path);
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
                var isFiscal = Fiscal.Contains(id, StringComparer.OrdinalIgnoreCase);
                result.Add(new Implementation
                {
                    Name = id,
                    Description = (string)feature.Attribute("Title") ?? id,
                    SourceFolder = "{bridgefiles}",
                    Files = string.Join(Environment.NewLine, files.Distinct(StringComparer.OrdinalIgnoreCase)),
                    BridgeImplementationType = isFiscal ? "Fiscal" : "",
                    BridgeImplementationValue = isFiscal ? implementationName : "",
                });
            }
            return result;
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
