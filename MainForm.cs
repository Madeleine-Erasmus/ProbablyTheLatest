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
            Text = AppName;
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

            BuildSwitchTab();
            BuildBuildsTab();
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
                Text = AppName + "  (saved " + DateTime.Now.ToString("HH:mm:ss") + ")";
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
        private ComboBox _dbCombo;
        private PropertyGrid _envGrid;
        private TableLayoutPanel _status;

        private QaEnvironment CurrentEnvironment => _envCombo.SelectedItem as QaEnvironment;

        private void BuildSwitchTab()
        {
            var page = new TabPage("Switch environment") { Padding = new Padding(8) };

            _envCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
            _envCombo.SelectedIndexChanged += (s, e) => ShowEnvironment();
            _busyControls.Add(_envCombo);

            _dbCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            _dbCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || CurrentEnvironment == null)
                    return;
                CurrentEnvironment.Database = _dbCombo.SelectedItem as string ?? "";
                _envGrid.Refresh();
                SaveSettings();
            };
            _busyControls.Add(_dbCombo);

            var top = MakeRow(MakeLabel("Environment"), _envCombo,
                              MakeButton("New", (s, e) => AddEnvironment(copy: false)),
                              MakeButton("Copy", (s, e) => AddEnvironment(copy: true)),
                              MakeButton("Delete", (s, e) => DeleteEnvironment()),
                              MakeLabel("   Database"), _dbCombo);

            var statusBox = new GroupBox { Text = "This PC", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 4) };
            _status = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var scButtons = MakeRow(MakeButton("Refresh", async (s, e) => await RefreshStatus(), busyAware: false),
                                    MakeButton("Service controller: start as console", async (s, e) => await ServiceControllerAction(ServiceControllerStart.Console)),
                                    MakeButton("Start as service", async (s, e) => await ServiceControllerAction(ServiceControllerStart.Service)),
                                    MakeButton("Stop", async (s, e) => await ServiceControllerAction(ServiceControllerStart.None)),
                                    MakeButton("Desktop shortcut", async (s, e) => await RunBusy("Desktop shortcut", ProcessControl.CreateDesktopShortcut)));
            statusBox.Controls.Add(scButtons);
            statusBox.Controls.Add(_status);

            _envGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
            _envGrid.PropertyValueChanged += (s, e) =>
            {
                var env = CurrentEnvironment;
                if (env == null)
                    return;
                FillEnvironments(env.Name);
                SaveSettings();
            };

            var switchButton = MakeButton("Switch", async (s, e) => await RunSwitch(dryRun: false));
            switchButton.Font = new Font(Font, FontStyle.Bold);
            var bottom = MakeRow(switchButton,
                                 MakeButton("Preview (changes nothing)", async (s, e) => await RunSwitch(dryRun: true)),
                                 MakeButton("Refresh builds", async (s, e) => await ScanBuilds(quiet: false)));
            bottom.Dock = DockStyle.Bottom;

            page.Controls.Add(_envGrid);
            page.Controls.Add(statusBox);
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

        private void FillDbCombo()
        {
            _loading = true;
            _dbCombo.Items.Clear();
            _dbCombo.Items.Add("");
            foreach (var db in _settings.DbProfiles)
                _dbCombo.Items.Add(db.Name);
            var env = CurrentEnvironment;
            var current = env == null ? null : _settings.FindDb(env.Database);
            _dbCombo.SelectedItem = current?.Name ?? "";
            _loading = false;
        }

        private void ShowEnvironment()
        {
            if (_loading)
                return;
            _envGrid.SelectedObject = CurrentEnvironment;
            FillDbCombo();
            UpdateSummary();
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

        private void AddEnvironment(bool copy)
        {
            var current = CurrentEnvironment;
            var env = copy && current != null ? Clone(current) : new QaEnvironment { Product = _settings.Products.FirstOrDefault()?.Name ?? "" };
            env.Name = UniqueName(copy && current != null ? current.Name + " copy" : "New environment", _settings.Environments.Select(e => e.Name));
            _settings.Environments.Add(env);
            FillEnvironments(env.Name);
            SaveSettings();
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

        // ---------------------------------------------------------------- Builds tab

        private ComboBox _buildProduct;
        private ListView _builds;

        private void BuildBuildsTab()
        {
            var page = new TabPage("Builds") { Padding = new Padding(8) };
            _buildProduct = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            _buildProduct.SelectedIndexChanged += (s, e) => ShowBuilds();

            _builds = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
            _builds.Columns.Add("Version", 80);
            _builds.Columns.Add("Build", 140);
            _builds.Columns.Add("Date", 130);
            _builds.Columns.Add("Folder", 600);
            _builds.DoubleClick += (s, e) => UseSelectedBuild();

            page.Controls.Add(_builds);
            page.Controls.Add(MakeRow(MakeLabel("Product"), _buildProduct,
                                      MakeButton("Refresh", async (s, e) => await ScanBuilds(quiet: false)),
                                      MakeButton("Use for current environment", (s, e) => UseSelectedBuild()),
                                      MakeButton("Show installed", async (s, e) => await ShowInstalled())));
            _tabs.TabPages.Add(page);
            FillBuildProducts();
        }

        private void FillBuildProducts()
        {
            var selected = (_buildProduct.SelectedItem as Product)?.Name;
            _buildProduct.Items.Clear();
            foreach (var product in _settings.Products)
                _buildProduct.Items.Add(product);
            var target = _settings.FindProduct(selected) ?? _settings.Products.FirstOrDefault();
            if (target != null)
                _buildProduct.SelectedItem = target;
        }

        private void ShowBuilds()
        {
            _builds.BeginUpdate();
            _builds.Items.Clear();
            if (_buildProduct.SelectedItem is Product product)
                foreach (var build in Enumerable.Reverse(BuildCatalog.Cached(product)))
                    _builds.Items.Add(new ListViewItem(new[] { build.Version, build.Build, build.Modified.ToString("yyyy-MM-dd HH:mm"), build.Folder }) { Tag = build });
            _builds.EndUpdate();
        }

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
            ShowBuilds();
        }

        private void UseSelectedBuild()
        {
            var env = CurrentEnvironment;
            if (env == null || _builds.SelectedItems.Count == 0 || !(_buildProduct.SelectedItem is Product product))
                return;
            var build = (BuildInfo)_builds.SelectedItems[0].Tag;
            env.Product = product.Name;
            env.Version = build.Version;
            env.Build = build.Build;
            _envGrid.Refresh();
            SaveSettings();
            Write(env.Name + " now uses " + product.Name + " " + build.Build + ".", LogKind.Info);
        }

        private async Task ShowInstalled()
        {
            await RunBusy("Show installed", log =>
            {
                foreach (var product in _settings.Products)
                {
                    var installed = MsiService.FindInstalled(product.InstalledProductNames);
                    if (installed.Count == 0)
                        log.Info(product.Name + ": nothing installed matches " + product.InstalledProductNames);
                    foreach (var item in installed)
                        log.Info(product.Name + ": " + item + " " + item.ProductCode +
                                 (string.IsNullOrEmpty(item.InstallLocation) ? "" : " in " + item.InstallLocation));
                }
            });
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
            var bridge = product == null ? "" : BuildCatalog.BridgeFolder(product, version);
            var bridgeFiles = product != null && impl.UsesBridgeFiles
                ? BridgeFiles.Resolve(product, version, _settings.General, log ?? new Log((t, k) => { }), dryRun: !unpack)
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
                var lines = Implementation.Patterns(existing.Files).ToList();
                var missing = Implementation.Patterns(impl.Files).Where(f => !lines.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
                if (missing.Count == 0)
                    continue;
                existing.Files = (existing.Files ?? "").TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, missing);
                updated++;
                Write(impl.Name + ": added " + string.Join(", ", missing), LogKind.Info);
            }
            _settings.Implementations.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            ((Action<Implementation>)_implList.Tag)(null);
            SaveSettings();
            Write("From " + path + ": " + imported.Count + " implementations, " + added + " new, " + updated + " with extra files.", LogKind.Success);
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
            list = MakeListEditor(page, _settings.DbProfiles, () => new DbProfile(), d => d.Name, (d, n) => d.Name = n, FillDbCombo,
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
            {
                var builder = new System.Data.SqlClient.SqlConnectionStringBuilder
                {
                    DataSource = db.Server, InitialCatalog = db.Database, IntegratedSecurity = db.IntegratedSecurity, ConnectTimeout = 10,
                };
                if (!db.IntegratedSecurity)
                {
                    builder.UserID = db.User;
                    builder.Password = db.Password;
                }
                using (var connection = new System.Data.SqlClient.SqlConnection(builder.ConnectionString))
                {
                    connection.Open();
                    log.Ok("Connected to " + db.Database + " on " + db.Server + " (SQL Server " + connection.ServerVersion + ").");
                }
            });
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
            MakeListEditor(productPage, _settings.Products, () => new Product(), p => p.Name, (p, n) => p.Name = n, FillBuildProducts);

            inner.TabPages.Add(generalPage);
            inner.TabPages.Add(productPage);
            page.Controls.Add(inner);
            _tabs.TabPages.Add(page);
        }
    }
}
