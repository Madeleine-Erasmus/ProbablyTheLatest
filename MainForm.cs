using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using ProbablyTheLatest.Services;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest
{
    public sealed class MainForm : Form
    {
        private const string AppName = "ProbablyTheLatest";

        /// <summary>The window title with the version the setup package was built as, for example 1.0.12.</summary>
        private static string Title
        {
            get
            {
                var version = typeof(MainForm).Assembly.GetName().Version;
                return AppName + (version == null || version.Major == 0 && version.Minor == 0 ? "" : " " + version.ToString(3));
            }
        }

        private AppSettings _settings;
        private readonly List<Control> _busyControls = new List<Control>();
        private bool _loading;

        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly RichTextBox _log = new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 9f), BackColor = Color.White,
            WordWrap = false, DetectUrls = false,
        };

        public MainForm()
        {
            Text = Title;
            Size = new Size(1100, 820);
            MinimumSize = new Size(900, 650);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);

            try
            {
                _settings = SettingsStore.Load();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Couldn't read " + SettingsStore.SettingsPath + ":\r\n" + ex.Message +
                                "\r\n\r\nStarting with the default settings. The old file is left as it is until you save.",
                                AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _settings = Defaults.Create();
                SettingsStore.Use(_settings);
            }

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2 };
            split.Panel1.Controls.Add(_tabs);

            var logHeader = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(2) };
            logHeader.Controls.Add(new Label { Text = "Log", AutoSize = true, Margin = new Padding(3, 7, 10, 0), Font = new Font(Font, FontStyle.Bold) });
            logHeader.Controls.Add(MakeButton("Clear", (s, e) => _log.Clear(), busyAware: false));
            logHeader.Controls.Add(MakeButton("Open install logs", (s, e) => OpenFolder(MsiService.LogFolder), busyAware: false));
            logHeader.Controls.Add(MakeButton("Open settings folder", (s, e) => OpenFolder(SettingsStore.DataFolder), busyAware: false));
            split.Panel2.Controls.Add(_log);
            split.Panel2.Controls.Add(logHeader);
            Controls.Add(split);

            BuildMyPcTab();
            BuildSwitchTab();
            BuildUpgradeTab();
            BuildLocalTab();
            BuildImplementationsTab();
            BuildDatabasesTab();
            BuildOptionsTab();

            Shown += async (s, e) =>
            {
                split.SplitterDistance = Math.Max(300, ClientSize.Height - 230);
                if (ImplementationStore.BrokenFile != null)
                    Write(ImplementationStore.BrokenFile + " couldn't be read (a copy was kept as .broken). Started from the default implementations.", LogKind.Warning);
                Write("Settings: " + SettingsStore.SettingsPath + (File.Exists(SettingsStore.SettingsPath) ? "" : " (new, saved on first change)"), LogKind.Info);
                await ScanBuilds(quiet: true);
                await RefreshStatus();
            };
        }

        // ---------------------------------------------------------------- helpers

        private Log NewLog() => new Log((text, kind) => BeginInvoke((Action)(() => Write(text, kind))));

        private void Write(string text, LogKind kind)
        {
            _log.SelectionStart = _log.TextLength;
            _log.SelectionLength = 0;
            _log.SelectionColor = kind == LogKind.Error ? Color.Firebrick
                : kind == LogKind.Warning ? Color.DarkOrange
                : kind == LogKind.Success ? Color.ForestGreen
                : kind == LogKind.Step ? Color.Navy
                : Color.Black;
            _log.SelectionFont = kind == LogKind.Step || kind == LogKind.Success ? new Font(_log.Font, FontStyle.Bold) : _log.Font;
            _log.AppendText((kind == LogKind.Step ? DateTime.Now.ToString("HH:mm:ss ") : "") + text + Environment.NewLine);
            _log.ScrollToCaret();
        }

        private Button MakeButton(string text, EventHandler click, bool busyAware = true)
        {
            var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 2, 6, 2) };
            button.Click += click;
            if (busyAware)
                _busyControls.Add(button);
            return button;
        }

        private static Label MakeLabel(string text) =>
            new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

        private static FlowLayoutPanel MakeRow(params Control[] controls)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 4), WrapContents = true };
            row.Controls.AddRange(controls);
            return row;
        }

        private async Task RunBusy(string title, Action<Log> work)
        {
            foreach (var control in _busyControls)
                control.Enabled = false;
            UseWaitCursor = true;
            var log = NewLog();
            try
            {
                await Task.Run(() =>
                {
                    try
                    {
                        work(log);
                    }
                    catch (Exception ex)
                    {
                        log.Error(title + ": " + ex.Message);
                    }
                });
            }
            finally
            {
                foreach (var control in _busyControls)
                    control.Enabled = true;
                UseWaitCursor = false;
            }
        }

        private void SaveSettings()
        {
            try
            {
                SettingsStore.Save(_settings);
                Text = Title + "  (saved " + DateTime.Now.ToString("HH:mm:ss") + ")";
            }
            catch (Exception ex)
            {
                Write("Couldn't save settings: " + ex.Message, LogKind.Error);
            }
        }

        private static void OpenFolder(string folder)
        {
            Directory.CreateDirectory(folder);
            Process.Start("explorer.exe", "\"" + folder + "\"");
        }

        private static string UniqueName(string baseName, IEnumerable<string> existing)
        {
            var names = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            if (!names.Contains(baseName))
                return baseName;
            for (var i = 2; ; i++)
                if (!names.Contains(baseName + " " + i))
                    return baseName + " " + i;
        }

        private static T Clone<T>(T value)
        {
            var serializer = new XmlSerializer(typeof(T));
            using (var stream = new MemoryStream())
            {
                serializer.Serialize(stream, value);
                stream.Position = 0;
                return (T)serializer.Deserialize(stream);
            }
        }

        /// <summary>
        /// A list on the left and a property grid on the right, with New, Copy and Delete. Every edit is
        /// saved straight away. Returns the list box so callers can react to the selection.
        /// </summary>
        private ListBox MakeListEditor<T>(Control parent, List<T> items, Func<T> create, Func<T, string> getName, Action<T, string> setName,
                                          Action changed, params Control[] extraButtons) where T : class
        {
            var list = new ListBox { Dock = DockStyle.Left, Width = 240, IntegralHeight = false };
            var grid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };

            void Fill(T select)
            {
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var item in items)
                    list.Items.Add(item);
                list.EndUpdate();
                if (select != null)
                    list.SelectedItem = select;
                else if (list.Items.Count > 0)
                    list.SelectedIndex = 0;
                grid.SelectedObject = list.SelectedItem;
            }

            list.SelectedIndexChanged += (s, e) => grid.SelectedObject = list.SelectedItem;
            grid.PropertyValueChanged += (s, e) =>
            {
                var item = (T)grid.SelectedObject;
                var index = list.SelectedIndex;
                if (index >= 0)
                    list.Items[index] = item; // refresh the name
                SaveSettings();
                changed?.Invoke();
            };

            var add = MakeButton("New", (s, e) =>
            {
                var item = create();
                setName(item, UniqueName(getName(item), items.Select(getName)));
                items.Add(item);
                Fill(item);
                SaveSettings();
                changed?.Invoke();
            });
            var copy = MakeButton("Copy", (s, e) =>
            {
                if (!(list.SelectedItem is T current))
                    return;
                var item = Clone(current);
                setName(item, UniqueName(getName(current) + " copy", items.Select(getName)));
                items.Add(item);
                Fill(item);
                SaveSettings();
                changed?.Invoke();
            });
            var delete = MakeButton("Delete", (s, e) =>
            {
                if (!(list.SelectedItem is T current))
                    return;
                if (MessageBox.Show("Delete " + getName(current) + "?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                items.Remove(current);
                Fill(null);
                SaveSettings();
                changed?.Invoke();
            });

            var buttons = MakeRow(new Control[] { add, copy, delete }.Concat(extraButtons).ToArray());
            var body = new Panel { Dock = DockStyle.Fill };
            body.Controls.Add(grid);
            body.Controls.Add(new Splitter { Dock = DockStyle.Left });
            body.Controls.Add(list);
            parent.Controls.Add(body);
            parent.Controls.Add(buttons);
            Fill(null);
            list.Tag = (Action<T>)Fill;
            return list;
        }

        // ---------------------------------------------------------------- Switch tab

        private ComboBox _envCombo;
        private TableLayoutPanel _details;
        private TableLayoutPanel _status;

        private QaEnvironment CurrentEnvironment => _envCombo.SelectedItem as QaEnvironment;

        /// <summary>What is installed and running on this PC, and the service controller buttons.</summary>
        private void BuildMyPcTab()
        {
            var page = new TabPage("My PC") { Padding = new Padding(8) };
            var statusBox = new GroupBox { Text = "This PC", Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4) };
            var statusScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _status = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var scButtons = MakeRow(MakeButton("Refresh", async (s, e) => await RefreshStatus(), busyAware: false),
                                    MakeButton("Service controller: start as console", async (s, e) => await ServiceControllerAction(ServiceControllerStart.Console)),
                                    MakeButton("Start as service", async (s, e) => await ServiceControllerAction(ServiceControllerStart.Service)),
                                    MakeButton("Stop", async (s, e) => await ServiceControllerAction(ServiceControllerStart.None)),
                                    MakeButton("Desktop shortcut", async (s, e) => await RunBusy("Desktop shortcut", ProcessControl.CreateDesktopShortcut)));
            scButtons.Dock = DockStyle.Bottom;
            statusScroll.Controls.Add(_status);
            statusBox.Controls.Add(statusScroll);
            statusBox.Controls.Add(scButtons);

            page.Controls.Add(statusBox);
            page.Enter += async (s, e) => await RefreshStatus();
            _tabs.TabPages.Add(page);
        }

        private void BuildSwitchTab()
        {
            var page = new TabPage("Switch environment") { Padding = new Padding(8) };

            _envCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
            _envCombo.SelectedIndexChanged += (s, e) => ShowEnvironment();
            _busyControls.Add(_envCombo);

            var helpMe = MakeButton("Help me set up an environment", (s, e) => EditEnvironment(null));
            helpMe.Font = new Font(Font, FontStyle.Bold);
            var top = MakeRow(MakeLabel("Environment"), _envCombo,
                              MakeButton("Edit", (s, e) => EditEnvironment(CurrentEnvironment)),
                              MakeButton("Copy", (s, e) => CopyEnvironment()),
                              MakeButton("Delete", (s, e) => DeleteEnvironment()),
                              MakeButton("Export...", (s, e) => ExportEnvironment()),
                              MakeButton("Import...", (s, e) => ImportEnvironment()),
                              MakeLabel("   "), helpMe);

            // The selected environment, read only: only what is filled in. Edit opens the step-by-step window.
            var envBox = new GroupBox { Text = "Environment", Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4) };
            _details = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            _details.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var configButtons = MakeRow(MakeLabel("Bridge config"),
                                        MakeButton("Configure bridge...", async (s, e) => await ConfigureBridge()),
                                        MakeButton("Save config for this environment", async (s, e) => await SaveBridgeConfig()),
                                        MakeOpenConfigButton());
            configButtons.Dock = DockStyle.Bottom;
            envBox.Controls.Add(_details);
            envBox.Controls.Add(configButtons);

            var switchButton = MakeButton("Switch", async (s, e) => await RunSwitch(dryRun: false));
            switchButton.Font = new Font(Font, FontStyle.Bold);
            var bottom = MakeRow(switchButton,
                                 MakeButton("Preview (changes nothing)", async (s, e) => await RunSwitch(dryRun: true)),
                                 MakeButton("Refresh builds", async (s, e) => await ScanBuilds(quiet: false)));
            bottom.Dock = DockStyle.Bottom;

            page.Controls.Add(envBox);
            page.Controls.Add(top);
            page.Controls.Add(bottom);
            _tabs.TabPages.Add(page);

            FillEnvironments(_settings.LastEnvironment);
        }

        private void FillEnvironments(string select)
        {
            _loading = true;
            _envCombo.BeginUpdate();
            _envCombo.Items.Clear();
            foreach (var env in _settings.Environments)
                _envCombo.Items.Add(env);
            _envCombo.EndUpdate();
            _loading = false;

            var target = _settings.FindEnvironment(select) ?? _settings.Environments.FirstOrDefault();
            if (target != null)
                _envCombo.SelectedItem = target;
            else
                ShowEnvironment();
        }

        private void ShowEnvironment()
        {
            if (_loading)
                return;
            ShowDetails();
            UpdateSummary();
        }

        /// <summary>The environment's details: only what is filled in, or differs from the usual.</summary>
        private void ShowDetails()
        {
            _details.SuspendLayout();
            _details.Controls.Clear();
            var env = CurrentEnvironment;
            var rows = new List<KeyValuePair<string, string>>();
            void Add(string label, string text) => rows.Add(new KeyValuePair<string, string>(label, text));

            if (env == null)
            {
                Add("", "No environment yet. Click \"Help me set up an environment\".");
            }
            else
            {
                Add("Build", (env.Product + " " + env.Version).Trim() + (string.IsNullOrWhiteSpace(env.Build) ? ", latest build" : ", build " + env.Build));
                if (!string.IsNullOrWhiteSpace(env.BridgeVersion) || !string.IsNullOrWhiteSpace(env.BridgeBuild) || !string.IsNullOrWhiteSpace(env.BridgeTestingBranch))
                    Add("TransactionBridge", env.DescribeBridgeSource());
                var apps = env.AppsFor(_settings.FindProduct(env.Product));
                Add("Installs", apps.Count == 0 ? "nothing" : string.Join(", ", apps.Select(a => a.Name)));
                foreach (var choice in env.Chosen())
                {
                    var impl = _settings.FindImplementation(choice.Implementation);
                    Add(choice.Type, choice.Implementation + (impl == null ? "  (not on the Implementations tab)"
                                                                  : string.IsNullOrWhiteSpace(impl.ConfigFileName) ? "" : "  (" + impl.ConfigFileName + ")"));
                }
                if (!string.IsNullOrWhiteSpace(env.Database))
                {
                    var db = _settings.FindDb(env.Database);
                    Add("Database", env.Database + (db == null ? "  (not saved on the Databases tab)" : "  (" + db.Database + " on " + db.Server + ")") +
                                    (env.WriteDatabase ? "" : ", not written to Arch.ini"));
                }
                Add("Service controller", EnvironmentWizard.Describe(env.StartServiceController));
                if (env.Reinstall != ReinstallMode.WhenDifferent)
                    Add("Reinstall", EnvironmentWizard.Describe(env.Reinstall));
                if (!env.CopyImplementation)
                    Add("DLLs", "not copied");
            }

            _details.RowCount = rows.Count;
            foreach (var row in rows)
            {
                _details.Controls.Add(new Label { Text = row.Key, AutoSize = true, Margin = new Padding(0, 3, 16, 3), ForeColor = Color.DimGray });
                _details.Controls.Add(new Label { Text = row.Value, AutoSize = true, Margin = new Padding(0, 3, 0, 3) });
            }
            _details.ResumeLayout();
        }

        private void UpdateSummary() => _ = RefreshStatus();

        private bool _refreshing;

        /// <summary>The quick check at the top of the home screen. Runs in the background so the window stays responsive.</summary>
        private async Task RefreshStatus()
        {
            if (_refreshing)
                return;
            _refreshing = true;
            try
            {
                List<StatusLine> lines;
                try
                {
                    lines = await Task.Run(() => StatusService.Check(_settings));
                }
                catch (Exception ex)
                {
                    lines = new List<StatusLine> { new StatusLine("Status", "couldn't check: " + ex.Message, StatusKind.Attention) };
                }

                _status.SuspendLayout();
                _status.Controls.Clear();
                _status.RowCount = lines.Count;
                foreach (var line in lines)
                {
                    _status.Controls.Add(new Label { Text = line.Label, AutoSize = true, Margin = new Padding(0, 2, 16, 2), ForeColor = Color.DimGray });
                    _status.Controls.Add(new Label
                    {
                        Text = line.Text, AutoSize = true, Margin = new Padding(0, 2, 0, 2),
                        ForeColor = line.Kind == StatusKind.Good ? Color.ForestGreen : line.Kind == StatusKind.Attention ? Color.DarkOrange : Color.Black,
                        Font = line.Kind == StatusKind.Attention ? new Font(Font, FontStyle.Bold) : Font,
                    });
                }
                _status.ResumeLayout();
            }
            finally
            {
                _refreshing = false;
            }
        }

        private async Task ServiceControllerAction(ServiceControllerStart action)
        {
            await RunBusy("Service controller", log =>
            {
                var general = _settings.General;
                if (action == ServiceControllerStart.None)
                {
                    log.Step("Stopping the service controller");
                    var sc = ProcessControl.FindServiceController(general);
                    var stopOnly = new GeneralSettings
                    {
                        ArchProcessNames = "", ServiceControllerProcessNames = general.ServiceControllerProcessNames,
                        ServiceName = general.ServiceName, ServiceControllerExe = general.ServiceControllerExe,
                        ServiceControllerInstallFolder = general.ServiceControllerInstallFolder,
                        ServiceControllerProductName = general.ServiceControllerProductName,
                    };
                    ProcessControl.StopAll(stopOnly, log, dryRun: false);
                    log.Ok("Stopped" + (sc.ServiceName.Length > 0 ? " (" + sc.DisplayName + ")" : "") + ".");
                }
                else
                {
                    log.Step("Starting the service controller " + (action == ServiceControllerStart.Console ? "as a console" : "as a service"));
                    ProcessControl.Start(action, general, log, dryRun: false);
                }
            });
            await RefreshStatus();
        }

        /// <summary>The step-by-step window: a new environment when env is null, otherwise edits it.</summary>
        private void EditEnvironment(QaEnvironment env) => RunWizard(env, new EnvironmentWizard(_settings, env));

        /// <summary>Writes the current environment, its database (without the password) and its config files to one file.</summary>
        private void ExportEnvironment()
        {
            var env = CurrentEnvironment;
            if (env == null)
                return;
            var safeName = string.Concat(env.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            using (var dialog = new SaveFileDialog { Title = "Export " + env.Name, Filter = EnvironmentTransfer.Filter, FileName = safeName + EnvironmentTransfer.Extension })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                try
                {
                    var files = EnvironmentTransfer.Export(env, _settings, dialog.FileName);
                    Write("Exported " + env.Name + " with " + files + " config file(s) to " + dialog.FileName +
                          (ConfigFilesOf(env).Count > files ? ". Some of its config files aren't saved for it yet: save them first (Edit, step 2) and export again." : "."),
                          ConfigFilesOf(env).Count > files ? LogKind.Warning : LogKind.Success);
                }
                catch (Exception ex)
                {
                    Write("Couldn't export " + env.Name + ": " + ex.Message, LogKind.Error);
                }
            }
        }

        /// <summary>Opens an export file in the setup window, to save it as a new environment under any name.</summary>
        private void ImportEnvironment()
        {
            using (var dialog = new OpenFileDialog { Title = "Import an environment", Filter = EnvironmentTransfer.Filter })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                EnvironmentExport export;
                Dictionary<string, string> files;
                try
                {
                    export = EnvironmentTransfer.Import(dialog.FileName, out files);
                }
                catch (Exception ex)
                {
                    Write("Couldn't import " + dialog.FileName + ": " + (ex.InnerException?.Message ?? ex.Message), LogKind.Error);
                    return;
                }
                var imported = export.Environment;
                if (_settings.FindEnvironment(imported.Name) != null)
                    imported.Name = UniqueName(imported.Name, _settings.Environments.Select(e => e.Name));
                // A database already saved under the same name is used as it is.
                var existingDb = export.Database == null ? null : _settings.FindDb(export.Database.Name);
                if (export.Database != null && existingDb == null)
                    imported.Database = export.Database.Name;
                try
                {
                    RunWizard(null, EnvironmentWizard.ForImport(_settings, imported, export.Database, files));
                }
                finally
                {
                    var temp = files.Values.Select(Path.GetDirectoryName).FirstOrDefault();
                    if (temp != null)
                        try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
                }
            }
        }

        private async void RunWizard(QaEnvironment env, EnvironmentWizard created)
        {
            bool switchNow;
            using (var wizard = created)
            {
                if (wizard.ShowDialog(this) != DialogResult.OK)
                    return;
                if (wizard.NewDatabase != null)
                    _settings.DbProfiles.Add(wizard.NewDatabase);

                var result = wizard.Result;
                if (env == null)
                {
                    _settings.Environments.Add(result);
                }
                else
                {
                    if (!AppSettings.Same(env.Name, result.Name))
                        MoveSavedConfig(env.Name, result.Name);
                    _settings.Environments[_settings.Environments.IndexOf(env)] = result;
                }
                SavePickedConfig(result.Name, wizard.PendingConfigFiles);
                switchNow = wizard.SwitchNow;
                FillEnvironments(result.Name);
                SaveSettings();
                Write((env == null ? "Added " : "Saved ") + result.Name + ".", LogKind.Info);
            }
            if (switchNow)
                await RunSwitch(dryRun: false);
        }

        private void CopyEnvironment()
        {
            var current = CurrentEnvironment;
            if (current == null)
                return;
            var env = Clone(current);
            env.Name = UniqueName(current.Name + " copy", _settings.Environments.Select(e => e.Name));
            CopySavedConfig(current.Name, env.Name);
            _settings.Environments.Add(env);
            FillEnvironments(env.Name);
            SaveSettings();
            EditEnvironment(env);
        }

        /// <summary>Keeps the config files picked in the setup window as the environment's own.</summary>
        private void SavePickedConfig(string environmentName, Dictionary<string, string> files)
        {
            if (files.Count == 0)
                return;
            var folder = BridgeConfigService.EnvironmentFolder(environmentName);
            foreach (var pair in files)
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var target = Path.Combine(folder, pair.Key);
                    if (!string.Equals(Path.GetFullPath(pair.Value), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                        File.Copy(pair.Value, target, overwrite: true);
                    Write("Saved " + pair.Key + " for " + environmentName + ". It is put back in the Arch and service controller config folders on every switch.", LogKind.Info);
                }
                catch (Exception ex)
                {
                    Write("Couldn't save " + pair.Key + " for " + environmentName + ": " + ex.Message, LogKind.Warning);
                }
            }
        }

        /// <summary>A copied environment gets its own copy of the saved config files.</summary>
        private void CopySavedConfig(string fromName, string toName)
        {
            try
            {
                var from = BridgeConfigService.EnvironmentFolder(fromName);
                if (!Directory.Exists(from))
                    return;
                var to = BridgeConfigService.EnvironmentFolder(toName);
                Directory.CreateDirectory(to);
                foreach (var file in Directory.GetFiles(from))
                    File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
            }
            catch (Exception ex)
            {
                Write("Couldn't copy the saved bridge config: " + ex.Message, LogKind.Warning);
            }
        }

        private void MoveSavedConfig(string oldName, string newName)
        {
            try
            {
                var from = BridgeConfigService.EnvironmentFolder(oldName);
                var to = BridgeConfigService.EnvironmentFolder(newName);
                if (Directory.Exists(from) && !Directory.Exists(to))
                    Directory.Move(from, to);
            }
            catch (Exception ex)
            {
                Write("Couldn't move the saved bridge config to the new name: " + ex.Message, LogKind.Warning);
            }
        }

        /// <summary>The own config files of the environment's implementations.</summary>
        private List<string> ConfigFilesOf(QaEnvironment env) =>
            env == null ? new List<string>()
                : env.Chosen().Select(c => _settings.FindImplementation(c.Implementation)?.ConfigFileName)
                     .Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// Opens TransactionBridge_Configuration.exe from the Arch folder, then offers to keep what was
        /// configured as this environment's own config files (also copied to the service controller).
        /// </summary>
        /// <summary>"Open config folder" with a drop-down: Arch's, the service controller's, or the environment's saved files.</summary>
        private Button MakeOpenConfigButton()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Arch config folder", null, (s, e) => OpenFolder(_settings.General.ArchConfigFolder));
            menu.Items.Add("Service controller config folder", null, (s, e) => OpenFolder(_settings.General.ServiceControllerConfigFolder));
            menu.Items.Add("This environment's saved config files", null, (s, e) =>
            {
                if (CurrentEnvironment != null)
                    OpenFolder(BridgeConfigService.EnvironmentFolder(CurrentEnvironment.Name));
            });
            Button button = null;
            button = MakeButton("Open config folder ▾", (s, e) => menu.Show(button, new Point(0, button.Height)), busyAware: false);
            return button;
        }

        private async Task ConfigureBridge()
        {
            var env = CurrentEnvironment;
            var opened = false;
            await RunBusy("Configure bridge", log =>
            {
                BridgeConfigService.RunConfigurator(_settings.General, log);
                opened = true;
            });
            var files = ConfigFilesOf(env);
            if (!opened || env == null || files.Count == 0)
                return;
            if (MessageBox.Show(this, "Keep this config as " + env.Name + "'s?\r\n\r\n" + string.Join("\r\n", files) +
                                      "\r\n\r\nIt is copied to the service controller now and put back every time you switch to " + env.Name + ".",
                                AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await SaveBridgeConfig();
        }

        private async Task SaveBridgeConfig()
        {
            var env = CurrentEnvironment;
            if (env == null)
                return;
            var files = ConfigFilesOf(env);
            if (files.Count == 0)
            {
                Write(env.Name + "'s implementations have no config files of their own.", LogKind.Info);
                return;
            }
            await RunBusy("Save bridge config", log =>
            {
                var saved = BridgeConfigService.SaveForEnvironment(env.Name, files, _settings.General, log);
                if (saved > 0)
                    log.Ok("Saved " + saved + " config file(s) for " + env.Name + " in " + BridgeConfigService.EnvironmentFolder(env.Name) + ".");
            });
        }

        private void DeleteEnvironment()
        {
            var env = CurrentEnvironment;
            if (env == null || MessageBox.Show("Delete " + env.Name + "?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _settings.Environments.Remove(env);
            FillEnvironments(null);
            SaveSettings();
        }

        private async Task RunSwitch(bool dryRun)
        {
            var env = CurrentEnvironment;
            if (env == null)
                return;
            if (!dryRun && MessageBox.Show("Switch to " + env.Name + "?\r\n\r\nArch and the service controller will be closed" +
                                           (env.Reinstall == ReinstallMode.Never ? "." : " and Arch may be uninstalled and reinstalled."),
                                           AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            await RunBusy("Switch", log => Switcher.Run(env, _settings, log, dryRun));
            if (!dryRun)
                SaveSettings();
            UpdateSummary();
        }

        // ---------------------------------------------------------------- Upgrade tab

        private const string UpLatest = "Latest";
        private const string UpReleased = "Released builds (ArchV build share)";
        private const string UpTestingPrefix = "Testing: ";
        private const string UpSameAsInstalled = "Same as installed Arch";

        private ComboBox _upEnv, _upVersion, _upBuild, _upSource, _upBridgeVersion, _upBridgeBuild;
        private Label _upSourceHint;
        private const string UpNone = "(none)";
        private readonly Dictionary<string, ComboBox> _upTypes = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        private CheckBox _upToArch, _upToSc;
        private Label _upArchNow, _upArchLatest, _upBridgeNow, _upBridgeHint, _upArchHint, _upBridgeWhat;
        private CheckBox _upSave;
        private bool _upLoading;

        private void BuildUpgradeTab()
        {
            var page = new TabPage("Upgrade") { Padding = new Padding(8) };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };

            _upEnv = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
            _upEnv.SelectedIndexChanged += (s, e) => ShowUpgrade();
            _busyControls.Add(_upEnv);
            _upSave = new CheckBox { Text = "Also save what I pick here in the environment", AutoSize = true, Margin = new Padding(16, 6, 3, 3) };
            var envRow = MakeRow(MakeLabel("Environment"), _upEnv, _upSave);
            var envHint = Hint("Its implementations, and how it starts the service controller, are used for both upgrades.");

            // Arch
            _upArchNow = MakeLabel("");
            _upVersion = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            _upBuild = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
            _upArchLatest = MakeLabel("");
            _upArchHint = Hint("");
            _upVersion.SelectedIndexChanged += (s, e) => { FillUpgradeBuilds(); ShowArchLatest(); };
            _upBuild.SelectedIndexChanged += (s, e) => ShowArchLatest();
            var archBox = UpgradeBox("Upgrade Arch",
                MakeRow(MakeLabel("Installed now:"), _upArchNow),
                MakeRow(MakeLabel("Upgrade to version"), _upVersion, MakeLabel("build"), _upBuild, _upArchLatest),
                _upArchHint,
                MakeRow(Bold(MakeButton("Upgrade Arch", async (s, e) => await RunUpgradeArch(dryRun: false))),
                        MakeButton("Preview (changes nothing)", async (s, e) => await RunUpgradeArch(dryRun: true)),
                        MakeButton("Refresh builds", async (s, e) => { await ScanBuilds(quiet: false); ShowUpgrade(); })));

            // TransactionBridge
            _upBridgeNow = MakeLabel("");
            _upSource = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
            _upSourceHint = MakeLabel("");
            _upSourceHint.ForeColor = Color.DimGray;
            _upSource.SelectedIndexChanged += (s, e) => { if (!_upLoading) { _upBridgeBuild.Items.Clear(); _upBridgeBuild.Items.Add(UpLatest); _upBridgeBuild.SelectedIndex = 0; } ShowBridgeSourceHint(); };
            _upBridgeVersion = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
            _upBridgeVersion.SelectedIndexChanged += (s, e) => ShowBridgeSourceHint();
            _upBridgeBuild = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
            _upBridgeBuild.DropDown += (s, e) => FillUpgradeBridgeBuilds();
            _upBridgeHint = MakeLabel("");
            _upBridgeHint.ForeColor = Color.DimGray;
            _upBridgeWhat = Hint("Sets them in TransactionBridgeConfig.xml too. Arch isn't reinstalled and Arch.ini is left alone.");

            // One implementation per type, like step 2 of the setup window.
            var types = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Dock = DockStyle.Top, Padding = new Padding(0, 2, 0, 4) };
            foreach (var type in BridgeConfigService.ImplementationTypes)
            {
                var options = _settings.Implementations.Where(i => i.HasType(type)).Select(i => i.Name).ToList();
                if (options.Count == 0)
                    continue;
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 24, 3) };
                combo.Items.Add(UpNone);
                combo.Items.AddRange(options.Cast<object>().ToArray());
                combo.SelectedIndex = 0;
                _upTypes[type] = combo;
                types.Controls.Add(MakeLabel(type));
                types.Controls.Add(combo);
            }
            _upToArch = new CheckBox { Text = "Arch", AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            _upToSc = new CheckBox { Text = "Service controller", AutoSize = true, Margin = new Padding(3, 6, 12, 3) };

            var bridgeBox = UpgradeBox("Upgrade TransactionBridge",
                MakeRow(MakeLabel("Now:"), _upBridgeNow),
                MakeRow(MakeLabel("From"), _upSource, _upSourceHint),
                MakeRow(MakeLabel("Arch version"), _upBridgeVersion, _upBridgeHint),
                MakeRow(MakeLabel("TransactionBridge build"), _upBridgeBuild),
                MakeRow(MakeLabel("Implementations to copy (filled in from the environment):")),
                types,
                MakeRow(MakeLabel("Copy into"), _upToArch, _upToSc),
                _upBridgeWhat,
                MakeRow(Bold(MakeButton("Upgrade TransactionBridge", async (s, e) => await RunUpgradeBridge(dryRun: false))),
                        MakeButton("Preview (changes nothing)", async (s, e) => await RunUpgradeBridge(dryRun: true))));

            // Docked top controls stack in reverse order of adding.
            scroll.Controls.Add(bridgeBox);
            scroll.Controls.Add(archBox);
            scroll.Controls.Add(envHint);
            scroll.Controls.Add(envRow);
            page.Controls.Add(scroll);
            page.Enter += async (s, e) =>
            {
                FillUpgradeEnvironments();
                await LoadUpgradeSources();
            };
            _tabs.TabPages.Add(page);
        }

        private static Button Bold(Button button)
        {
            button.Font = new Font(button.Font, FontStyle.Bold);
            return button;
        }

        private static Label Hint(string text) =>
            new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, Dock = DockStyle.Top, Padding = new Padding(3, 2, 3, 6), MaximumSize = new Size(900, 0) };

        private static GroupBox UpgradeBox(string title, params Control[] rows)
        {
            var box = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 8) };
            foreach (var row in rows.Reverse())
                box.Controls.Add(row);
            return box;
        }

        private QaEnvironment UpgradeEnvironment => _upEnv.SelectedItem as QaEnvironment;

        private void FillUpgradeEnvironments()
        {
            var keep = UpgradeEnvironment?.Name ?? CurrentEnvironment?.Name ?? _settings.LastEnvironment;
            _upLoading = true;
            _upEnv.Items.Clear();
            foreach (var env in _settings.Environments)
                _upEnv.Items.Add(env);
            _upLoading = false;
            var target = _settings.FindEnvironment(keep) ?? _settings.FindEnvironment(_settings.LastEnvironment) ?? _settings.Environments.FirstOrDefault();
            if (target != null)
                _upEnv.SelectedItem = target;
            else
                ShowUpgrade();
        }

        /// <summary>What is installed, the builds on offer and where the environment's Bridge comes from.</summary>
        private void ShowUpgrade()
        {
            if (_upLoading)
                return;
            var env = UpgradeEnvironment;
            var product = env == null ? _settings.Products.FirstOrDefault() : _settings.FindProduct(env.Product) ?? _settings.Products.FirstOrDefault();
            _upLoading = true;
            try
            {
                var installed = new List<string>();
                if (product != null)
                    foreach (var app in product.EffectiveApps())
                        foreach (var item in MsiService.FindInstalled(app.InstalledNames))
                            installed.Add(app.Name + " " + item.DisplayVersion);
                _upArchNow.Text = installed.Count == 0 ? "nothing" : string.Join(", ", installed);
                var installedBuild = product == null ? "" : Switcher.InstalledBuild(product, _settings);
                var installedVersion = Version.TryParse(installedBuild, out var parsed) ? BuildCatalog.VersionOf(parsed) : env?.Version ?? "";

                _upVersion.Items.Clear();
                var versions = product == null ? new List<string>() : BuildCatalog.Cached(product).Select(b => b.Version).Distinct().Reverse().ToList();
                foreach (var v in versions)
                    _upVersion.Items.Add(v);
                if (installedVersion.Length > 0 && !versions.Contains(installedVersion))
                    _upVersion.Items.Add(installedVersion);
                _upVersion.SelectedItem = installedVersion.Length > 0 ? installedVersion : versions.FirstOrDefault();
                if (_upVersion.SelectedIndex < 0 && _upVersion.Items.Count > 0)
                    _upVersion.SelectedIndex = 0;
                FillUpgradeBuilds();

                var newestVersion = versions.FirstOrDefault();
                var apps = product == null ? new List<string>() : product.EffectiveApps().Where(a => MsiService.FindInstalled(a.InstalledNames).Count > 0).Select(a => a.Name).ToList();
                _upArchHint.Text = (apps.Count > 0 ? "Reinstalls what is installed now (" + string.Join(", ", apps) + ")" : "Installs " + (env == null ? "the environment's apps" : env.Name + "'s apps")) +
                                   " with the build you pick, then copies " + (env?.Name ?? "the environment") + "'s Bridge DLLs back. Arch.ini is left alone." +
                                   (newestVersion != null && newestVersion != installedVersion && installedVersion.Length > 0 &&
                                    Version.TryParse(newestVersion, out var nv) && Version.TryParse(installedVersion, out var iv) && nv > iv
                                       ? "  Version " + newestVersion + " is on the build share." : "");

                // TransactionBridge
                var state = product == null ? null : _settings.InstalledFor(product.Name);
                _upBridgeNow.Text = state == null || string.IsNullOrWhiteSpace(state.Bridge) ? "not known yet (shown after the next switch or upgrade)"
                                  : state.Bridge + (string.IsNullOrWhiteSpace(state.Implementation) ? "" : " for " + state.Implementation) + ", " + state.When.ToString("yyyy-MM-dd HH:mm");
                _upSource.Items.Clear();
                _upSource.Items.Add(UpReleased);
                var branch = env?.BridgeTestingBranch?.Trim() ?? "";
                if (branch.Length > 0)
                    _upSource.Items.Add(UpTestingPrefix + branch);
                _upSource.SelectedIndex = branch.Length > 0 ? 1 : 0;

                _upBridgeVersion.Items.Clear();
                _upBridgeVersion.Items.Add(UpSameAsInstalled);
                foreach (var v in versions)
                    _upBridgeVersion.Items.Add(v);
                var bridgeVersion = env?.BridgeVersion?.Trim() ?? "";
                if (bridgeVersion.Length > 0 && !_upBridgeVersion.Items.Contains(bridgeVersion))
                    _upBridgeVersion.Items.Add(bridgeVersion);
                _upBridgeVersion.SelectedItem = bridgeVersion.Length > 0 ? bridgeVersion : UpSameAsInstalled;

                _upBridgeBuild.Items.Clear();
                _upBridgeBuild.Items.Add(UpLatest);
                var pinned = env?.BridgeBuild?.Trim() ?? "";
                if (pinned.Length > 0)
                    _upBridgeBuild.Items.Add(pinned);
                _upBridgeBuild.SelectedIndex = pinned.Length > 0 ? 1 : 0;
                foreach (var pair in _upTypes)
                {
                    var picked = env?.Get(pair.Key) ?? "";
                    pair.Value.SelectedItem = picked.Length > 0 && pair.Value.Items.Contains(picked) ? picked : UpNone;
                }
                var (archThere, scThere) = product == null ? (false, false) : Switcher.InstalledApps(product);
                _upToArch.Checked = _upToArch.Enabled = archThere;
                _upToSc.Checked = _upToSc.Enabled = scThere;
                _upToArch.Text = archThere ? "Arch" : "Arch (not installed)";
                _upToSc.Text = scThere ? "Service controller" : "Service controller (not installed)";
            }
            catch (Exception ex)
            {
                Write("Couldn't read what is installed: " + ex.Message, LogKind.Warning);
            }
            finally
            {
                _upLoading = false;
            }
            ShowArchLatest();
            ShowBridgeSourceHint();
        }

        private void FillUpgradeBuilds()
        {
            var product = _settings.FindProduct(UpgradeEnvironment?.Product) ?? _settings.Products.FirstOrDefault();
            _upBuild.Items.Clear();
            _upBuild.Items.Add(UpLatest);
            if (product != null && _upVersion.SelectedItem is string version)
                foreach (var build in BuildCatalog.Cached(product).Where(b => b.Version == version).Select(b => b.Build).Reverse())
                    _upBuild.Items.Add(build);
            _upBuild.SelectedIndex = 0;
        }

        /// <summary>The build an Arch upgrade would install, compared with what is installed.</summary>
        private void ShowArchLatest()
        {
            if (_upLoading)
                return;
            var product = _settings.FindProduct(UpgradeEnvironment?.Product) ?? _settings.Products.FirstOrDefault();
            var target = UpgradeTargetBuild(product);
            if (target.Length == 0)
            {
                _upArchLatest.Text = BuildCatalog.Cached(product ?? new Product()).Count == 0 ? "(click Refresh builds)" : "";
                return;
            }
            var installed = product == null ? "" : Switcher.InstalledBuild(product, _settings);
            var comparison = !Version.TryParse(installed, out var i) || !Version.TryParse(target, out var t) ? ""
                           : t > i ? " (newer than installed)" : t == i ? " (already installed)" : " (older than installed)";
            _upArchLatest.Text = (_upBuild.SelectedItem as string == UpLatest ? "latest is " : "") + target + comparison;
            _upArchLatest.ForeColor = comparison.Contains("newer") ? Color.ForestGreen : Color.DimGray;
        }

        private string UpgradeTargetBuild(Product product)
        {
            if (product == null || !(_upVersion.SelectedItem is string version))
                return "";
            if (_upBuild.SelectedItem is string build && build != UpLatest)
                return build;
            return BuildCatalog.Cached(product).LastOrDefault(b => b.Version == version)?.Build ?? "";
        }

        /// <summary>Reads the testing branches in the background, then offers them under "From".</summary>
        private async Task LoadUpgradeSources()
        {
            _upSourceHint.Text = "looking in " + _settings.General.BridgeTestingFolder + "...";
            var (branches, problem) = await Task.Run(() => BridgeFiles.FindTestingBranches(_settings.General));
            var selected = _upSource.SelectedItem as string;
            _upLoading = true;
            try
            {
                _upSource.Items.Clear();
                _upSource.Items.Add(UpReleased);
                foreach (var branch in branches)
                    _upSource.Items.Add(UpTestingPrefix + branch);
                if (selected != null && !_upSource.Items.Contains(selected))
                    _upSource.Items.Add(selected);
                _upSource.SelectedItem = selected ?? UpReleased;
            }
            finally
            {
                _upLoading = false;
            }
            _upSourceHint.Text = problem.Length > 0
                ? problem + (branches.Count > 0 ? " Showing the branches already on this PC." : "")
                : branches.Count + " testing branches in " + _settings.General.BridgeTestingFolder;
            _upSourceHint.ForeColor = problem.Length > 0 ? Color.DarkOrange : Color.DimGray;
            if (problem.Length > 0)
                Write("TransactionBridge testing builds: " + problem, LogKind.Warning);
            ShowBridgeSourceHint();
        }

        private string UpgradeBranch() =>
            _upSource.SelectedItem is string source && source.StartsWith(UpTestingPrefix) ? source.Substring(UpTestingPrefix.Length).Trim() : "";

        /// <summary>The Arch version whose _TransactionBridge folder the Bridge upgrade reads.</summary>
        private string UpgradeBridgeVersion(Product product)
        {
            if (_upBridgeVersion.SelectedItem is string picked && picked != UpSameAsInstalled)
                return picked;
            var installed = product == null ? "" : Switcher.InstalledBuild(product, _settings);
            return Version.TryParse(installed, out var parsed) ? BuildCatalog.VersionOf(parsed) : UpgradeEnvironment?.Version ?? "";
        }

        private void ShowBridgeSourceHint()
        {
            if (_upLoading)
                return;
            var product = _settings.FindProduct(UpgradeEnvironment?.Product) ?? _settings.Products.FirstOrDefault();
            var branch = UpgradeBranch();
            _upBridgeVersion.Enabled = branch.Length == 0;
            if (branch.Length > 0)
            {
                _upBridgeHint.Text = "not used: the testing build comes from " + BuildCatalog.TestingFolder(_settings.General, branch);
                return;
            }
            var version = UpgradeBridgeVersion(product);
            if (product == null || version.Length == 0)
            {
                _upBridgeHint.Text = "";
                return;
            }
            var folder = BuildCatalog.BridgeFolder(product, version).TrimEnd('\\');
            _upBridgeHint.Text = "uses " + Path.GetFileName(Path.GetDirectoryName(folder) ?? "") + "\\" + Path.GetFileName(folder);
        }

        /// <summary>Lists the builds of the picked source when the list is opened (it reads the share).</summary>
        private void FillUpgradeBridgeBuilds()
        {
            var product = _settings.FindProduct(UpgradeEnvironment?.Product) ?? _settings.Products.FirstOrDefault();
            var selected = _upBridgeBuild.SelectedItem as string;
            _upBridgeBuild.Items.Clear();
            _upBridgeBuild.Items.Add(UpLatest);
            try
            {
                if (product != null)
                {
                    var branch = UpgradeBranch();
                    var builds = branch.Length > 0 ? BridgeFiles.TestingBuilds(product, _settings.General, branch)
                                                   : BuildCatalog.BridgeBuilds(product, UpgradeBridgeVersion(product));
                    foreach (var build in Enumerable.Reverse(builds))
                        _upBridgeBuild.Items.Add(build.Build);
                    // Copies on this PC can be picked when the share no longer has them.
                    var local = branch.Length > 0 ? BridgeFiles.LocalBuildsIn(BridgeFiles.TestingRoot(branch)) : BridgeFiles.LocalBuilds();
                    foreach (var build in Enumerable.Reverse(local))
                        if (!_upBridgeBuild.Items.Contains(build.Build))
                            _upBridgeBuild.Items.Add(build.Build);
                }
            }
            catch (Exception ex)
            {
                Write("Couldn't list the TransactionBridge builds: " + ex.Message, LogKind.Warning);
            }
            if (selected != null && !_upBridgeBuild.Items.Contains(selected))
                _upBridgeBuild.Items.Add(selected);
            _upBridgeBuild.SelectedItem = selected ?? UpLatest;
        }

        private async Task RunUpgradeArch(bool dryRun)
        {
            var saved = UpgradeEnvironment;
            if (saved == null)
            {
                Write("Pick an environment first, or set one up on the Switch tab.", LogKind.Warning);
                return;
            }
            var product = _settings.FindProduct(saved.Product);
            if (product == null || !(_upVersion.SelectedItem is string version))
            {
                Write("Pick a version to upgrade to. Click Refresh builds if the list is empty.", LogKind.Warning);
                return;
            }
            var build = _upBuild.SelectedItem as string == UpLatest ? "" : _upBuild.SelectedItem as string ?? "";
            var env = Clone(saved);
            env.Version = version;
            env.Build = build;
            env.Reinstall = ReinstallMode.WhenDifferent;
            env.WriteDatabase = false;
            var installedApps = product.EffectiveApps().Where(a => MsiService.FindInstalled(a.InstalledNames).Count > 0).Select(a => a.Name).ToList();
            if (installedApps.Count > 0)
                env.Apps = installedApps;
            if (!dryRun && MessageBox.Show(this, "Upgrade " + string.Join(", ", env.Apps.DefaultIfEmpty(product.Name)) + " to " +
                                                 (build.Length > 0 ? build : "the latest " + version + " build") + "?\r\n\r\n" +
                                                 "Arch and the service controller will be closed, uninstalled and reinstalled.",
                                           AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            await RunBusy("Upgrade Arch", log => Switcher.Run(env, _settings, log, dryRun));
            if (!dryRun)
            {
                if (_upSave.Checked)
                {
                    saved.Version = version;
                    saved.Build = build;
                }
                SaveSettings();
            }
            ShowUpgrade();
            UpdateSummary();
        }

        private async Task RunUpgradeBridge(bool dryRun)
        {
            var saved = UpgradeEnvironment;
            if (saved == null)
            {
                Write("Pick an environment first, or set one up on the Switch tab.", LogKind.Warning);
                return;
            }
            var product = _settings.FindProduct(saved.Product);
            var branch = UpgradeBranch();
            var bridgeVersion = _upBridgeVersion.SelectedItem is string picked && picked != UpSameAsInstalled ? picked : "";
            var bridgeBuild = _upBridgeBuild.SelectedItem as string == UpLatest ? "" : _upBridgeBuild.SelectedItem as string ?? "";
            var env = Clone(saved);
            env.BridgeTestingBranch = branch;
            env.BridgeVersion = branch.Length > 0 ? saved.BridgeVersion : (bridgeVersion.Length > 0 ? bridgeVersion : UpgradeBridgeVersion(product));
            env.BridgeBuild = bridgeBuild;
            env.CopyImplementation = true;
            env.Bridge.Clear();
            foreach (var pair in _upTypes)
                if (pair.Value.SelectedItem is string choice && choice != UpNone)
                    env.Set(pair.Key, choice);
            if (!env.Chosen().Any())
            {
                Write("Pick at least one implementation to copy.", LogKind.Warning);
                return;
            }
            if (!_upToArch.Checked && !_upToSc.Checked)
            {
                Write("Tick Arch or the service controller to copy the DLLs into.", LogKind.Warning);
                return;
            }
            var toArch = _upToArch.Checked;
            var toSc = _upToSc.Checked;
            var from = branch.Length > 0 ? "testing " + branch : "Arch " + env.BridgeVersion + "'s _TransactionBridge";
            if (!dryRun && MessageBox.Show(this, "Copy " + env.DescribeBridge() + " into " + (toArch && toSc ? "Arch and the service controller" : toArch ? "Arch" : "the service controller") +
                                                 ", from the TransactionBridge " + from + (bridgeBuild.Length > 0 ? " build " + bridgeBuild : " (newest build)") +
                                                 "?\r\n\r\nArch and the service controller will be closed. Arch isn't reinstalled.",
                                           AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            await RunBusy("Upgrade TransactionBridge", log => Switcher.UpgradeBridge(env, _settings, log, dryRun, toArch, toSc));
            if (!dryRun)
            {
                if (_upSave.Checked)
                {
                    saved.BridgeTestingBranch = branch;
                    saved.BridgeVersion = branch.Length > 0 ? saved.BridgeVersion : bridgeVersion;
                    saved.BridgeBuild = bridgeBuild;
                    saved.Bridge = env.Bridge.ToList();
                }
                SaveSettings();
            }
            ShowUpgrade();
            UpdateSummary();
        }

        // ---------------------------------------------------------------- Builds on the share

        private async Task ScanBuilds(bool quiet)
        {
            await RunBusy("Refresh builds", log =>
            {
                foreach (var product in _settings.Products)
                {
                    try
                    {
                        var builds = BuildCatalog.Scan(product);
                        if (!quiet)
                            log.Info(product.Name + ": " + builds.Count + " builds on " + product.BuildShareFolder);
                    }
                    catch (Exception ex)
                    {
                        log.Warn(product.Name + ": " + ex.Message);
                    }
                }
            });
        }

        // ---------------------------------------------------------------- Local builds tab

        private ListView _local;

        /// <summary>Builds and TransactionBridge builds saved on this PC, used before the share, kept until deleted here.</summary>
        private void BuildLocalTab()
        {
            var page = new TabPage("Local builds") { Padding = new Padding(8) };
            _local = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
            _local.Columns.Add("What", 140);
            _local.Columns.Add("Build", 130);
            _local.Columns.Add("Contents", 380);
            _local.Columns.Add("Size", 80, HorizontalAlignment.Right);
            _local.Columns.Add("Saved", 120);
            _local.DoubleClick += (s, e) => OpenSelectedLocal();

            page.Controls.Add(_local);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 34, ForeColor = Color.DimGray,
                Text = "A switch uses these first and only copies from the build share what isn't here yet. They stay until you delete them. " +
                       "Saved in " + SettingsStore.DataFolder + ".",
            });
            page.Controls.Add(MakeRow(MakeButton("Refresh", (s, e) => ShowLocal(), busyAware: false),
                                      MakeButton("Open folder", (s, e) => OpenSelectedLocal(), busyAware: false),
                                      MakeButton("Delete", async (s, e) => await DeleteSelectedLocal())));
            page.Enter += (s, e) => ShowLocal();
            _tabs.TabPages.Add(page);
        }

        private void ShowLocal()
        {
            _local.BeginUpdate();
            _local.Items.Clear();
            try
            {
                foreach (var build in Enumerable.Reverse(MsiService.LocalBuilds()))
                {
                    var msis = Directory.GetFiles(build.Folder, "*.msi", SearchOption.AllDirectories).Select(Path.GetFileName);
                    AddLocal(build.Version.Length > 0 ? "Arch " + build.Version : "Arch", build.Build, string.Join(", ", msis), build.Folder, build.Modified);
                }
                foreach (var build in Enumerable.Reverse(BridgeFiles.LocalBuilds()))
                {
                    var root = Path.Combine(BridgeFiles.ExtractRoot, build.Build);
                    var dlls = Directory.GetFiles(build.Folder, "TransactionBridge_*.dll").Length;
                    AddLocal("TransactionBridge", build.Build, dlls + " TransactionBridge DLLs", root, build.Modified);
                }
                foreach (var (branch, build) in BridgeFiles.LocalTestingBuilds().OrderByDescending(b => b.Build.Modified))
                {
                    var root = Path.Combine(BridgeFiles.TestingRoot(branch), build.Build);
                    var dlls = Directory.GetFiles(build.Folder, "TransactionBridge_*.dll").Length;
                    AddLocal("TransactionBridge testing " + branch, build.Build, dlls + " TransactionBridge DLLs", root, build.Modified);
                }
                // Unpacked by older versions of this app, per Arch version.
                if (Directory.Exists(BridgeFiles.ExtractRoot))
                    foreach (var folder in Directory.GetDirectories(BridgeFiles.ExtractRoot))
                    {
                        var name = Path.GetFileName(folder);
                        if (name.StartsWith("_") || name == "Testing" || (Version.TryParse(name, out var v) && v.Revision >= 0))
                            continue;
                        foreach (var sub in Directory.GetDirectories(folder))
                            AddLocal("TransactionBridge (" + name + ")", "", Path.GetFileName(sub), sub, Directory.GetLastWriteTime(sub));
                    }
            }
            catch (Exception ex)
            {
                Write("Couldn't list the files on this PC: " + ex.Message, LogKind.Warning);
            }
            _local.EndUpdate();
        }

        private void AddLocal(string what, string build, string contents, string folder, DateTime saved)
        {
            long bytes = 0;
            try
            {
                bytes = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            }
            catch (IOException)
            {
                // Size is only for show.
            }
            _local.Items.Add(new ListViewItem(new[]
            {
                what, build, contents, (bytes / (1024.0 * 1024.0)).ToString("0") + " MB", saved.ToString("yyyy-MM-dd HH:mm"),
            }) { Tag = folder });
        }

        private void OpenSelectedLocal()
        {
            if (_local.SelectedItems.Count == 0)
                OpenFolder(SettingsStore.DataFolder);
            else
                OpenFolder((string)_local.SelectedItems[0].Tag);
        }

        private async Task DeleteSelectedLocal()
        {
            var folders = _local.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
            if (folders.Count == 0)
                return;
            var names = _local.SelectedItems.Cast<ListViewItem>().Select(i => (i.SubItems[0].Text + " " + i.SubItems[1].Text).Trim());
            if (MessageBox.Show(this, "Delete from this PC?\r\n\r\n" + string.Join("\r\n", names) +
                                      "\r\n\r\nThey are copied from the build share again the next time an environment needs them.",
                                AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            await RunBusy("Delete", log =>
            {
                foreach (var folder in folders)
                {
                    try
                    {
                        Directory.Delete(folder, recursive: true);
                        log.Info("Deleted " + folder);
                    }
                    catch (Exception ex)
                    {
                        log.Warn("Couldn't delete " + folder + ": " + ex.Message);
                    }
                }
            });
            ShowLocal();
        }

        // ---------------------------------------------------------------- Implementations tab

        private ListBox _implList;

        private void BuildImplementationsTab()
        {
            var page = new TabPage("Implementations") { Padding = new Padding(8) };
            var help = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 48, ForeColor = Color.DimGray,
                Text = "Each implementation lists the files the Bridge installer would install for it (taken from the TransactionBridge setup project). " +
                       "They are copied into the Arch and service controller folders instead of running the installer. Add a line when a file is missing. " +
                       "Saved in " + ImplementationStore.PathFor(_settings.General) + ".",
            };

            _implList = MakeListEditor(page, _settings.Implementations,
                                       () => new Implementation(), i => i.Name, (i, n) => i.Name = n,
                                       null,
                                       MakeButton("Check files", async (s, e) => await CheckImplementationFiles()),
                                       MakeButton("Open source folder", (s, e) => OpenImplementationFolder()),
                                       MakeButton("Update from Bridge setup...", (s, e) => ImportFromWix()),
                                       MakeButton("Open file", (s, e) => OpenImplementationsFile()),
                                       MakeButton("Extract Bridge installer...", async (s, e) => await ExtractBridge()),
                                       MakeButton("Export...", (s, e) => ExportImplementations()),
                                       MakeButton("Import...", (s, e) => ImportImplementations()));
            page.Controls.Add(help);
            _tabs.TabPages.Add(page);
        }

        /// <summary>The version used to fill {version}: the current environment's.</summary>
        private string CurrentVersion() => CurrentEnvironment?.Version?.Trim() ?? "";

        /// <summary>
        /// The implementation's source folder for the current environment's version and build. With
        /// unpack, a TransactionBridge installer is unpacked when {bridgefiles} needs it.
        /// </summary>
        private string SourceFolderFor(Implementation impl, Log log, bool unpack)
        {
            var env = CurrentEnvironment;
            var product = env == null ? _settings.Products.FirstOrDefault() : _settings.FindProduct(env.Product);
            var version = CurrentVersion();
            var bridgeEnv = env ?? new QaEnvironment { Version = version };
            var bridge = product == null ? "" : BridgeFiles.SourceFolder(product, bridgeEnv, version, _settings.General);
            var bridgeFiles = product != null && impl.UsesBridgeFiles
                ? BridgeFiles.Resolve(product, bridgeEnv, version, _settings.General, log ?? new Log((t, k) => { }), dryRun: !unpack)
                : "";
            return impl.ExpandSourceFolder(_settings.General.ImplementationLibraryFolder, version, env?.Build ?? "", bridge, bridgeFiles);
        }

        private async Task CheckImplementationFiles()
        {
            if (!(_implList.SelectedItem is Implementation impl))
                return;
            var version = CurrentVersion();
            await RunBusy("Check files", log =>
            {
                var source = SourceFolderFor(impl, log, unpack: true);
                log.Step(impl.Name + " for " + (version.Length > 0 ? version : "(no version)") + ": " + source);
                if (!Directory.Exists(source))
                {
                    log.Warn("Folder doesn't exist.");
                    return;
                }
                foreach (var match in ImplementationService.Resolve(source, impl.Files))
                {
                    if (match.Value.Length == 0)
                        log.Warn("Missing: " + match.Key);
                    foreach (var file in match.Value)
                        log.Info("Found: " + file.Substring(source.Length).TrimStart('\\'));
                }
            });
        }

        private void OpenImplementationFolder()
        {
            if (!(_implList.SelectedItem is Implementation impl))
                return;
            try
            {
                OpenFolder(SourceFolderFor(impl, null, unpack: false));
            }
            catch (Exception ex)
            {
                Write(ex.Message, LogKind.Warning);
            }
        }

        private async Task ExtractBridge()
        {
            string msi;
            var env = CurrentEnvironment;
            var product = env == null ? _settings.Products.FirstOrDefault() : _settings.FindProduct(env.Product);
            var bridgeFolder = product == null ? "" : BuildCatalog.BridgeFolder(product, CurrentVersion());
            using (var dialog = new OpenFileDialog { Title = "Bridge installer", Filter = "Windows Installer (*.msi)|*.msi|All files (*.*)|*.*" })
            {
                try
                {
                    if (bridgeFolder.Length > 0 && Directory.Exists(bridgeFolder))
                        dialog.InitialDirectory = bridgeFolder;
                }
                catch (IOException)
                {
                    // Share not reachable: start wherever Windows likes.
                }
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                msi = dialog.FileName;
            }

            var version = Microsoft.VisualBasic.Interaction.InputBox(
                "Which Arch version is this Bridge installer for? Its files go to <library>\\<version>\\_Bridge.", AppName, CurrentVersion());
            if (string.IsNullOrWhiteSpace(version))
                return;

            var target = Path.Combine(_settings.General.ImplementationLibraryFolder, version.Trim(), "_Bridge");
            await RunBusy("Extract Bridge installer", log =>
            {
                log.Step("Extracting the Bridge installer (administrative install, no device screens)");
                MsiService.Extract(msi, target, _settings.General.MsiTimeoutMinutes, log);
                var count = Directory.GetFiles(target, "*.dll", SearchOption.AllDirectories).Length;
                log.Ok("Done: " + count + " DLLs in " + target + ". Point an implementation's files at them, " +
                       "for example source folder {library}\\{version}\\_Bridge and file pattern <sub folder>\\TransactionBridge_AGT*.dll.");
            });
        }

        /// <summary>
        /// Reads Setup\WIX Setup Package\Product.wxs from the TransactionBridge source. New implementations
        /// are added; for existing ones, files the installer has and the list doesn't are added, and
        /// lines added by hand are kept.
        /// </summary>
        private void ImportFromWix()
        {
            string path;
            using (var dialog = new OpenFileDialog
            {
                Title = "TransactionBridge setup: Setup\\WIX Setup Package\\Product.wxs",
                Filter = "WiX source (Product.wxs)|*.wxs",
                FileName = "Product.wxs",
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                path = dialog.FileName;
            }

            List<Implementation> imported;
            try
            {
                imported = WixImport.FromProductWxs(path);
            }
            catch (Exception ex)
            {
                Write("Couldn't read " + path + ": " + ex.Message, LogKind.Error);
                return;
            }

            int added = 0, updated = 0;
            foreach (var impl in imported)
            {
                var existing = _settings.FindImplementation(impl.Name);
                if (existing == null)
                {
                    _settings.Implementations.Add(impl);
                    added++;
                    continue;
                }
                var filled = false;
                if (string.IsNullOrWhiteSpace(existing.Types) && !string.IsNullOrWhiteSpace(impl.Types)) { existing.Types = impl.Types; filled = true; }
                if (string.IsNullOrWhiteSpace(existing.ConfigName) && !string.IsNullOrWhiteSpace(impl.ConfigName)) { existing.ConfigName = impl.ConfigName; filled = true; }
                if (string.IsNullOrWhiteSpace(existing.ConfigFileName) && !string.IsNullOrWhiteSpace(impl.ConfigFileName)) { existing.ConfigFileName = impl.ConfigFileName; filled = true; }

                var lines = Implementation.Patterns(existing.Files).ToList();
                var missing = Implementation.Patterns(impl.Files).Where(f => !lines.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
                if (missing.Count == 0)
                {
                    if (filled)
                        updated++;
                    continue;
                }
                existing.Files = (existing.Files ?? "").TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, missing);
                updated++;
                Write(impl.Name + ": added " + string.Join(", ", missing), LogKind.Info);
            }
            _settings.Implementations.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            ((Action<Implementation>)_implList.Tag)(null);
            SaveSettings();
            Write("From " + path + ": " + imported.Count + " implementations, " + added + " new, " + updated + " updated.", LogKind.Success);
        }

        private void OpenImplementationsFile()
        {
            var path = ImplementationStore.PathFor(_settings.General);
            SaveSettings();
            Process.Start("notepad.exe", "\"" + path + "\"");
            Write("Opened " + path + " in Notepad. Restart the app after saving changes there.", LogKind.Info);
        }

        private void ExportImplementations()
        {
            using (var dialog = new SaveFileDialog { Title = "Export implementations", Filter = "XML (*.xml)|*.xml", FileName = ImplementationStore.FileName })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                ImplementationStore.Write(dialog.FileName, _settings.Implementations);
                Write("Exported " + _settings.Implementations.Count + " implementations to " + dialog.FileName, LogKind.Info);
            }
        }

        private void ImportImplementations()
        {
            using (var dialog = new OpenFileDialog { Title = "Import implementations", Filter = "XML (*.xml)|*.xml" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                List<Implementation> imported;
                try
                {
                    imported = ImplementationStore.Read(dialog.FileName);
                }
                catch (Exception ex)
                {
                    Write("Couldn't import " + dialog.FileName + ": " + ex.Message, LogKind.Error);
                    return;
                }

                foreach (var impl in imported)
                {
                    var existing = _settings.FindImplementation(impl.Name);
                    if (existing != null)
                        _settings.Implementations[_settings.Implementations.IndexOf(existing)] = impl;
                    else
                        _settings.Implementations.Add(impl);
                }
                ((Action<Implementation>)_implList.Tag)(null);
                SaveSettings();
                Write("Imported " + imported.Count + " implementations (same names replaced).", LogKind.Info);
            }
        }

        // ---------------------------------------------------------------- Databases tab

        private void BuildDatabasesTab()
        {
            var page = new TabPage("Databases") { Padding = new Padding(8) };
            ListBox list = null;
            list = MakeListEditor(page, _settings.DbProfiles, () => new DbProfile(), d => d.Name, (d, n) => d.Name = n, ShowDetails,
                                  MakeButton("Test connection", async (s, e) => await TestDb(list.SelectedItem as DbProfile)));
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 30, ForeColor = Color.DimGray,
                Text = "Switching only writes the database settings into Arch.ini. Passwords are encrypted for your Windows login on this PC.",
            });
            _tabs.TabPages.Add(page);
        }

        private async Task TestDb(DbProfile db)
        {
            if (db == null)
                return;
            await RunBusy("Test connection", log =>
                log.Ok("Connected to " + db.Database + " on " + db.Server + " (SQL Server " + DbTest.Connect(db) + ")."));
        }

        // ---------------------------------------------------------------- Options tab

        private void BuildOptionsTab()
        {
            var page = new TabPage("Options") { Padding = new Padding(4) };
            var inner = new TabControl { Dock = DockStyle.Fill };

            var generalPage = new TabPage("Paths") { Padding = new Padding(6) };
            var generalGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, SelectedObject = _settings.General };
            generalGrid.PropertyValueChanged += (s, e) =>
            {
                SaveSettings();
                UpdateSummary();
            };
            generalPage.Controls.Add(generalGrid);

            var productPage = new TabPage("Products and build shares") { Padding = new Padding(6) };
            MakeListEditor(productPage, _settings.Products, () => new Product(), p => p.Name, (p, n) => p.Name = n, () => { });

            inner.TabPages.Add(generalPage);
            inner.TabPages.Add(productPage);
            page.Controls.Add(inner);
            _tabs.TabPages.Add(page);
        }
    }
}
