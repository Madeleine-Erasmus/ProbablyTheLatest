using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ProbablyTheLatest.Services
{
    internal static class XmlFiles
    {
        /// <summary>Reads the text of a top-level element under the root, or null if it isn't there.</summary>
        public static string GetElement(string path, string name)
        {
            var doc = new XmlDocument();
            doc.Load(path);
            return doc.DocumentElement?.SelectSingleNode(name)?.InnerText;
        }

        /// <summary>
        /// Sets a top-level element. Changes only that element's text so the rest of the file stays
        /// byte for byte the same; adds the element if it is missing.
        /// </summary>
        public static void SetElement(string path, string name, string value)
        {
            var text = File.ReadAllText(path);
            var pattern = new Regex("(<" + Regex.Escape(name) + ">)[^<]*(</" + Regex.Escape(name) + ">)");
            if (pattern.Matches(text).Count == 1)
            {
                var updated = pattern.Replace(text, m => m.Groups[1].Value + SecurityElementEscape(value) + m.Groups[2].Value);
                File.WriteAllText(path, updated, new UTF8Encoding(false));
                return;
            }

            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(path);
            var node = doc.DocumentElement.SelectSingleNode(name);
            if (node == null)
            {
                node = doc.CreateElement(name);
                doc.DocumentElement.AppendChild(node);
            }
            node.InnerText = value;
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
                doc.Save(writer);
        }

        private static string SecurityElementEscape(string value) => System.Security.SecurityElement.Escape(value) ?? "";
    }
}
