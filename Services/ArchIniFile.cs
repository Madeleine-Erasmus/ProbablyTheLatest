using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualBasic;

namespace ProbablyTheLatest.Services
{
    /// <summary>
    /// Reads and edits Arch.ini the way Arch itself writes it (Main.WriteIni): UTF-16 with a BOM,
    /// [General] for branch and workstation, [Data Source] for the database, and the SQL password
    /// encrypted with Arch's CryptoHelper.
    /// </summary>
    public sealed class ArchIniFile
    {
        public const string General = "General";
        public const string DataSource = "Data Source";

        private readonly List<string> _lines;

        private ArchIniFile(List<string> lines)
        {
            _lines = lines;
        }

        public static ArchIniFile Load(string path)
        {
            // Detects the BOM. Arch writes Encoding.Unicode; older hand-made files may be ANSI.
            string text;
            using (var reader = new StreamReader(path, Encoding.Default, detectEncodingFromByteOrderMarks: true))
                text = reader.ReadToEnd();
            return new ArchIniFile(text.Replace("\r\n", "\n").Split('\n').ToList());
        }

        public void Save(string path)
        {
            while (_lines.Count > 0 && _lines[_lines.Count - 1].Length == 0)
                _lines.RemoveAt(_lines.Count - 1);
            File.WriteAllText(path, string.Join("\r\n", _lines) + "\r\n", Encoding.Unicode);
        }

        public string Get(string section, string key)
        {
            var index = FindKey(section, key);
            if (index < 0)
                return null;
            var line = _lines[index];
            return line.Substring(line.IndexOf('=') + 1).Trim();
        }

        public void Set(string section, string key, string value)
        {
            var index = FindKey(section, key);
            if (index >= 0)
            {
                _lines[index] = key + "=" + value;
                return;
            }

            var sectionStart = FindSection(section);
            if (sectionStart < 0)
            {
                _lines.Add("");
                _lines.Add("[" + section + "]");
                _lines.Add("");
                _lines.Add(key + "=" + value);
                return;
            }

            // Insert after the last key in the section, before trailing blank lines.
            var end = SectionEnd(sectionStart);
            var insertAt = end;
            while (insertAt > sectionStart + 1 && _lines[insertAt - 1].Trim().Length == 0)
                insertAt--;
            _lines.Insert(insertAt, key + "=" + value);
        }

        /// <summary>Writes the database and workstation the way Arch would, with an encrypted password.</summary>
        public void ApplyDatabase(string server, string database, bool integratedSecurity, string user, string password,
                                  int branchNumber, int workstationNumber)
        {
            if (branchNumber > 0)
                Set(General, "BranchNumber", branchNumber.ToString());
            if (workstationNumber > 0)
                Set(General, "WorkstationNumber", workstationNumber.ToString());

            Set(DataSource, "DatabaseType", "SQL");
            Set(DataSource, "ServerName", server);
            Set(DataSource, "DatabaseonServer", database);
            Set(DataSource, "IntegratedSecurity", integratedSecurity ? "1" : "0");
            Set(DataSource, "SQLUser", integratedSecurity ? "" : user);

            var plain = integratedSecurity ? "" : password ?? "";
            var encrypted = ArchCrypto.Encrypt(plain);
            if (ArchCrypto.IsIniSafe(encrypted) && ArchCrypto.Decrypt(encrypted) == plain)
            {
                Set(DataSource, "SQLPassword", encrypted);
                Set(DataSource, "UseEncryption", "True");
            }
            else
            {
                // The encrypted form has a character an ini line can't hold. Arch encrypts a
                // plain password itself the first time it starts (Main.EnsureEncryptedINI).
                Set(DataSource, "SQLPassword", plain);
                Set(DataSource, "UseEncryption", "False");
            }
        }

        private int FindSection(string section)
        {
            for (var i = 0; i < _lines.Count; i++)
                if (string.Equals(_lines[i].Trim(), "[" + section + "]", StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        private int SectionEnd(int sectionStart)
        {
            var i = sectionStart + 1;
            while (i < _lines.Count && !_lines[i].TrimStart().StartsWith("["))
                i++;
            return i;
        }

        private int FindKey(string section, string key)
        {
            var start = FindSection(section);
            if (start < 0)
                return -1;
            var end = SectionEnd(start);
            for (var i = start + 1; i < end; i++)
            {
                var line = _lines[i];
                var eq = line.IndexOf('=');
                if (eq > 0 && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }
    }

    /// <summary>Same algorithm as Spinnaker.ArchG1.CR.Framework.Crypto.CryptoHelper.</summary>
    public static class ArchCrypto
    {
        private const string Key = "d23h9ncvidwnj3466nncdk";

        public static string Encrypt(string text) => Shift(text, +1);
        public static string Decrypt(string text) => Shift(text, -1);

        private static string Shift(string text, int direction)
        {
            var buffer = new StringBuilder();
            for (var idx = 1; idx <= text.Length; idx++)
            {
                var number = Strings.Asc(text[idx - 1]) + direction * Strings.Asc(Key[idx % Key.Length]);
                buffer.Append(Strings.Chr(number & 0xFF));
            }
            return buffer.ToString();
        }

        /// <summary>GetPrivateProfileString stops at line breaks and NULs, and trims spaces and quotes.</summary>
        public static bool IsIniSafe(string value) =>
            value.Length == 0 ||
            (value.IndexOfAny(new[] { '\0', '\r', '\n' }) < 0 &&
             !char.IsWhiteSpace(value[0]) && !char.IsWhiteSpace(value[value.Length - 1]) &&
             value[0] != '"' && value[0] != '\'');
    }
}
