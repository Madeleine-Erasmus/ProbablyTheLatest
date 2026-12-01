using System;
using System.Linq;
using System.Windows.Forms;
using ProbablyTheLatest.Services;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // The desktop shortcut: stop the service and start the service controller as a console, no window.
            if (args.Any(a => string.Equals(a, ProcessControl.ConsoleArgument, StringComparison.OrdinalIgnoreCase)))
            {
                var problems = "";
                try
                {
                    var general = SettingsStore.Load().General;
                    var log = new Log((text, kind) =>
                    {
                        if (kind == LogKind.Warning || kind == LogKind.Error)
                            problems += text.Trim() + Environment.NewLine;
                    });
                    ProcessControl.StartConsole(ProcessControl.FindServiceController(general), general, log, dryRun: false);
                }
                catch (Exception ex)
                {
                    problems += ex.Message;
                }
                if (problems.Length > 0)
                    MessageBox.Show(problems, "ProbablyTheLatest", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Application.Run(new MainForm());
        }
    }
}
