using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest.Services
{
    public sealed class WorkstationRow
    {
        public int Number { get; set; }
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public bool IsThisPc { get; set; }
        public bool IsFree { get; set; }

        public override string ToString() =>
            IsFree ? Number + "  (free: Arch reserves it for this PC the first time it starts)"
                   : Number + "  " + Name + (Path.Length > 0 ? "  (" + Path + ")" : "") + (IsThisPc ? "  <- this PC" : "");
    }

    /// <summary>
    /// Reads the Workstations table, as the ArchEnvSwitcher did. Arch links a number to a PC through
    /// [Workstation Path], which holds the computer name. Read only.
    /// </summary>
    public static class WorkstationLookup
    {
        public const int HighestNumber = 250;

        /// <summary>This PC's workstations first, then the others, then the free numbers.</summary>
        public static List<WorkstationRow> Find(DbProfile db)
        {
            var rows = new List<WorkstationRow>();
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = db.Server, InitialCatalog = db.Database, IntegratedSecurity = db.IntegratedSecurity,
                ApplicationName = "ProbablyTheLatest", ConnectTimeout = 15,
            };
            if (!db.IntegratedSecurity)
            {
                builder.UserID = db.User;
                builder.Password = db.Password;
            }

            using (var connection = new SqlConnection(builder.ConnectionString))
            using (var command = new SqlCommand(
                "SELECT [Workstation Number], [Workstation Name], [Workstation Path] " +
                "FROM [Workstations] WITH (NOLOCK) ORDER BY [Workstation Number]", connection))
            {
                connection.Open();
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var row = new WorkstationRow
                        {
                            Number = Convert.ToInt32(reader[0]),
                            Name = (Convert.ToString(reader[1]) ?? "").Trim(),
                            Path = (Convert.ToString(reader[2]) ?? "").Trim(),
                        };
                        row.IsThisPc = string.Equals(row.Path, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                        rows.Add(row);
                    }
                }
            }

            var used = new HashSet<int>(rows.Select(r => r.Number));
            var free = Enumerable.Range(1, HighestNumber).Where(n => !used.Contains(n)).Select(n => new WorkstationRow { Number = n, IsFree = true });
            return rows.Where(r => r.IsThisPc).Concat(rows.Where(r => !r.IsThisPc)).Concat(free).ToList();
        }
    }
}
