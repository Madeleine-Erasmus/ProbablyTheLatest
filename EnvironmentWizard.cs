using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ProbablyTheLatest.Services;
using ProbablyTheLatest.Settings;

namespace ProbablyTheLatest
{
    /// <summary>
    /// "Help me set up an environment", and Edit for an existing one: the steps one under the other on
    /// one screen, each opened with Next step. When the steps are settled they can move to pages of their own.
    /// </summary>
    public sealed class EnvironmentWizard : Form
    {
        private const string NoneText = "(none)";
        private const string LatestText = "Latest build";

        private readonly AppSettings _settings;
        private readonly QaEnvironment _original;
        private readonly bool _editing;
        private readonly List<GroupBox> _steps = new List<GroupBox>();
        private readonly List<Button> _nextButtons = new List<Button>();

        // Step 1
        private readonly TextBox _name = new TextBox { Width = 300 };
        private readonly ComboBox _product = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        private readonly ComboBox _version = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 120 };
        private readonly ComboBox _build = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
        private readonly FlowLayoutPanel _apps = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        private List<string> _appsWanted;

        // Step 2
        private const string SameAsArchText = "Same as Arch";
        private const string ReleasedText = "Released builds";
        private const string TestingPrefix = "Testing: ";
        private readonly ComboBox _bridgeSource = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        private readonly Label _bridgeSourceHint = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(6, 7, 3, 3) };
        private readonly ComboBox _bridgeVersion = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
        private readonly Label _bridgeVersionHint = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(6, 7, 3, 3) };
        private readonly ComboBox _bridgeBuild = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
        private readonly Dictionary<string, ComboBox> _types = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);

        // Step 3
        private readonly RadioButton _useSaved = new RadioButton { Text = "Use a saved database", AutoSize = true, Checked = true };
        private readonly RadioButton _addNew = new RadioButton { Text = "Add a new database", AutoSize = true };
        private readonly ComboBox _savedDb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        private readonly TextBox _dbName = new TextBox { Width = 300 };
        private readonly TextBox _server = new TextBox { Width = 300 };
        private readonly TextBox _database = new TextBox { Width = 300 };
        private readonly CheckBox _windowsLogin = new CheckBox { Text = "Windows authentication", AutoSize = true };
        private readonly TextBox _user = new TextBox { Width = 200 };
        private readonly TextBox _password = new TextBox { Width = 200, UseSystemPasswordChar = true };
        private readonly NumericUpDown _branch = new NumericUpDown { Width = 80, Maximum = 99999, Value = 1 };
        private readonly NumericUpDown _workstation = new NumericUpDown { Width = 80, Maximum = 99999 };
        private readonly ComboBox _workstations = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420, Visible = false };
        private readonly Label _testResult = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
        private TableLayoutPanel _newDbFields;

        // Step 4
        private readonly ComboBox _reinstall = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        private readonly ComboBox _start = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        private readonly CheckBox _copyDlls = new CheckBox { Text = "Copy the implementation DLLs", AutoSize = true, Checked = true };
        private readonly CheckBox _writeDb = new CheckBox { Text = "Write the database into Arch.ini", AutoSize = true, Checked = true };

        // Step 5
        private readonly Label _summary = new Label { AutoSize = true, MaximumSize = new Size(700, 0), Margin = new Padding(3, 3, 3, 10) };

        /// <summary>The environment as filled in. A copy: the caller puts it in place of the original.</summary>
        public QaEnvironment Result { get; private set; }

        /// <summary>Config files picked in step 2 to keep as the environment's own: file name to the file to copy.</summary>
        public Dictionary<string, string> PendingConfigFiles { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly TableLayoutPanel _configFiles = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 4, 0, 0) };

        /// <summary>A database added in step 3, for the caller to add to the saved databases.</summary>
        public DbProfile NewDatabase { get; private set; }

        public bool SwitchNow { get; private set; }

        /// <summary>An imported environment, saved as a new one: filled in from the export file, under any name.</summary>
        private readonly QaEnvironment _template;

        public EnvironmentWizard(AppSettings settings, QaEnvironment existing) : this(settings, existing, null, null, null)
        {
        }

        /// <summary>Saves an imported environment as a new one, with its database and config files.</summary>
        public static EnvironmentWizard ForImport(AppSettings settings, QaEnvironment imported, DbProfile database, Dictionary<string, string> configFiles) =>
            new EnvironmentWizard(settings, null, imported, database, configFiles);

        private EnvironmentWizard(AppSettings settings, QaEnvironment existing, QaEnvironment template, DbProfile importedDb, Dictionary<string, string> configFiles)
        {
            _settings = settings;
            _original = existing;
            _template = template;
            _editing = existing != null;

            Text = _editing ? "Edit " + existing.Name : template != null ? "Import " + template.Name : "Set up a new environment";
            Size = new Size(820, 860);
            MinimumSize = new Size(700, 500);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);
            ShowInTaskbar = false;

            var body = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12),
            };
            body.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(740, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 0, 3, 10),
                Text = _template != null
                    ? "Imported from an export file. Give it the name you want, check each step and click Save. Its config files are copied to this PC when you save." +
                      (importedDb != null && !importedDb.IntegratedSecurity && settings.FindDb(importedDb.Name) == null ? " Type the SQL password in step 3: it isn't in the export file." : "")
                    : _editing
                    ? "Change what you need and click Save. Every step is open because the environment is already set up."
                    : "Fill in each step and click Next step. You can go back to any open step to change it.",
            });

            body.Controls.Add(Step("1. Name and build", BuildStep1()));
            body.Controls.Add(Step("2. Bridge implementations", BuildStep2()));
            body.Controls.Add(Step("3. Database", BuildStep3()));
            body.Controls.Add(Step("4. When switching", BuildStep4()));
            body.Controls.Add(Step("5. Check and save", BuildStep5(), last: true));
            Controls.Add(body);

            LoadFrom(existing ?? template ?? new QaEnvironment { Product = settings.Products.FirstOrDefault()?.Name ?? "" });
            if (template != null)
            {
                _name.Text = template.Name;
                if (importedDb != null && settings.FindDb(importedDb.Name) == null)
                    FillNewDatabase(importedDb);
                foreach (var pair in configFiles ?? new Dictionary<string, string>())
                    PendingConfigFiles[pair.Key] = pair.Value;
                ShowConfigFiles();
            }
            Open(_editing || template != null ? _steps.Count - 1 : 0);
            Shown += async (s, e) => await LoadBridgeSources();
        }

        // ---------------------------------------------------------------- layout

        private GroupBox Step(string title, Control content, bool last = false)
        {
            var box = new GroupBox
            {
                Text = title, Width = 740, Height = 100, Margin = new Padding(3, 3, 3, 12), Font = new Font(Font, FontStyle.Bold),
            };
            var inner = new FlowLayoutPanel { Location = new Point(10, 22), AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Font = Font };
            inner.Controls.Add(content);
            if (!last)
            {
                var index = _steps.Count;
                var next = new Button { Text = "Next step", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(3, 8, 3, 3) };
                next.Click += (s, e) => Next(index);
                _nextButtons.Add(next);
                inner.Controls.Add(next);
            }
            box.Controls.Add(inner);
            // GroupBox's own AutoSize cuts off the bottom row, so size it from its content.
            void Fit() => box.Size = new Size(Math.Max(740, inner.Right + 14), inner.Bottom + 14);
            inner.SizeChanged += (s, e) => Fit();
            Fit();
            _steps.Add(box);
            return box;
        }

        private static TableLayoutPanel Fields()
        {
            var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return table;
        }

        private static void AddField(TableLayoutPanel table, string label, Control control, string hint = null)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
            if (hint == null)
            {
                table.Controls.Add(control);
                return;
            }
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(control);
            row.Controls.Add(new Label { Text = hint, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(6, 7, 3, 3) });
            table.Controls.Add(row);
        }

        private static Label Hint(string text) =>
            new Label { Text = text, AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 3, 3, 8) };

        private Control BuildStep1()
        {
            var table = Fields();
            AddField(table, "Name", _name, "for example Zimra 27.20");
            foreach (var product in _settings.Products)
                _product.Items.Add(product.Name);
            AddField(table, "Product", _product);
            AddField(table, "Version", _version, "the ArchV folder on the build share, for example 27.20");
            AddField(table, "Build", _build, "the latest build each time, or pin one");
            AddField(table, "Install", _apps);

            _product.SelectedIndexChanged += (s, e) =>
            {
                FillVersions();
                FillApps();
            };
            _version.TextChanged += (s, e) =>
            {
                FillBuilds();
                ShowBridgeVersionHint();
            };
            return table;
        }

        private Control BuildStep2()
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            var bridgeRow = Fields();
            var versionRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            versionRow.Controls.Add(_bridgeVersion);
            versionRow.Controls.Add(_bridgeVersionHint);
            var sourceRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            sourceRow.Controls.Add(_bridgeSource);
            sourceRow.Controls.Add(_bridgeSourceHint);
            AddField(bridgeRow, "TransactionBridge from", sourceRow);
            AddField(bridgeRow, "Arch version", versionRow);
            _bridgeSource.Items.Add(ReleasedText);
            _bridgeSource.SelectedIndex = 0;
            _bridgeSource.SelectedIndexChanged += (s, e) => ShowBridgeVersionHint();
            AddField(bridgeRow, "TransactionBridge build", _bridgeBuild, "the newest TransactionBridge_Imp build each time, or pin one");
            _bridgeVersion.DropDown += (s, e) => FillBridgeVersions();
            _bridgeVersion.TextChanged += (s, e) => ShowBridgeVersionHint();
            _bridgeBuild.DropDown += (s, e) => FillBridgeBuilds();
            panel.Controls.Add(bridgeRow);
            panel.Controls.Add(Hint("Pick one implementation for each type this environment uses, for example Fiscal Zimra and EFT Adyen. " +
                                    "Leave the others on (none). Their DLLs are copied and they are set in TransactionBridgeConfig.xml."));
            var table = Fields();
            table.ColumnCount = 4;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            foreach (var type in BridgeConfigService.ImplementationTypes)
            {
                var options = _settings.Implementations.Where(i => i.HasType(type)).Select(i => i.Name).ToList();
                if (options.Count == 0)
                    continue;
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 24, 3) };
                combo.Items.Add(NoneText);
                combo.Items.AddRange(options.Cast<object>().ToArray());
                combo.SelectedIndex = 0;
                _types[type] = combo;
                combo.SelectedIndexChanged += (s, e) => ShowConfigFiles();
                table.Controls.Add(new Label { Text = type, AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
                table.Controls.Add(combo);
            }
            panel.Controls.Add(table);

            // The implementations' own config files, kept with the environment and put back on every switch.
            panel.Controls.Add(new Label { Text = "Config files", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 0) });
            panel.Controls.Add(Hint("Each implementation's own config file is saved with this environment and copied into the Arch and service " +
                                    "controller config folders on every switch. Configure it, then take Arch's current copy, or pick a file."));
            panel.Controls.Add(_configFiles);
            var configure = new Button { Text = "Configure bridge...", AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
            configure.Click += async (s, e) => await Configure(configure);
            var openArch = new Button { Text = "Open Arch config folder", AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
            openArch.Click += (s, e) => OpenFolder(_settings.General.ArchConfigFolder);
            var configButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            configButtons.Controls.Add(configure);
            configButtons.Controls.Add(openArch);
            panel.Controls.Add(configButtons);
            return panel;
        }

        private Control BuildStep3()
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            panel.Controls.Add(Hint("Written into Arch.ini on every switch. Nothing is restored."));

            _savedDb.Items.Add(NoneText);
            foreach (var db in _settings.DbProfiles)
                _savedDb.Items.Add(db.Name);
            _savedDb.SelectedIndex = 0;
            var saved = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            saved.Controls.Add(_useSaved);
            saved.Controls.Add(_savedDb);
            panel.Controls.Add(saved);
            panel.Controls.Add(_addNew);

            _newDbFields = Fields();
            _newDbFields.Margin = new Padding(20, 0, 0, 0);
            AddField(_newDbFields, "Name", _dbName, "how it shows in the list");
            AddField(_newDbFields, "Server", _server);
            AddField(_newDbFields, "Database", _database);
            AddField(_newDbFields, "", _windowsLogin);
            AddField(_newDbFields, "SQL user", _user);
            AddField(_newDbFields, "SQL password", _password, "encrypted for your Windows login");
            AddField(_newDbFields, "Branch number", _branch);
            var find = new Button { Text = "Find workstations", AutoSize = true };
            find.Click += async (s, e) => await FindWorkstations();
            var workstationRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            workstationRow.Controls.Add(_workstation);
            workstationRow.Controls.Add(find);
            workstationRow.Controls.Add(_workstations);
            AddField(_newDbFields, "Workstation number", workstationRow);
            _workstations.SelectedIndexChanged += (s, e) =>
            {
                if (_workstations.SelectedItem is WorkstationRow row)
                    _workstation.Value = Math.Min(_workstation.Maximum, row.Number);
            };
            var test = new Button { Text = "Test connection", AutoSize = true };
            test.Click += async (s, e) => await TestConnection();
            var testRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            testRow.Controls.Add(test);
            testRow.Controls.Add(_testResult);
            AddField(_newDbFields, "", testRow);
            panel.Controls.Add(_newDbFields);

            // The two options sit in different panels, so Windows doesn't switch them as a pair: do it here.
            _useSaved.CheckedChanged += (s, e) =>
            {
                if (_useSaved.Checked)
                    _addNew.Checked = false;
                UpdateDbMode();
            };
            _addNew.CheckedChanged += (s, e) =>
            {
                if (_addNew.Checked)
                    _useSaved.Checked = false;
                UpdateDbMode();
            };
            _windowsLogin.CheckedChanged += (s, e) => _user.Enabled = _password.Enabled = !_windowsLogin.Checked;
            _server.TextChanged += (s, e) => SuggestDbName();
            _database.TextChanged += (s, e) => SuggestDbName();
            UpdateDbMode();
            return panel;
        }

        private Control BuildStep4()
        {
            var table = Fields();
            foreach (ReinstallMode mode in Enum.GetValues(typeof(ReinstallMode)))
                _reinstall.Items.Add(new Choice<ReinstallMode>(mode, Describe(mode)));
            foreach (ServiceControllerStart mode in Enum.GetValues(typeof(ServiceControllerStart)))
                _start.Items.Add(new Choice<ServiceControllerStart>(mode, Describe(mode)));
            AddField(table, "Reinstall Arch", _reinstall);
            AddField(table, "Start the service controller", _start);
            AddField(table, "", _copyDlls);
            AddField(table, "", _writeDb);
            return table;
        }

        private Control BuildStep5()
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            panel.Controls.Add(_summary);
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var save = new Button { Text = _editing ? "Save changes" : "Save environment", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Font = new Font(Font, FontStyle.Bold) };
            save.Click += (s, e) => Finish(switchNow: false);
            var saveAndSwitch = new Button { Text = "Save and switch now", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
            saveAndSwitch.Click += (s, e) => Finish(switchNow: true);
            var cancel = new Button { Text = "Cancel", AutoSize = true, Padding = new Padding(8, 2, 8, 2), DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(save);
            buttons.Controls.Add(saveAndSwitch);
            buttons.Controls.Add(cancel);
            panel.Controls.Add(buttons);
            CancelButton = cancel;
            return panel;
        }

        // ---------------------------------------------------------------- filling in

        private void LoadFrom(QaEnvironment env)
        {
            _name.Text = _editing ? env.Name : "";
            _appsWanted = env.AppsFor(_settings.FindProduct(env.Product)).Select(a => a.Name).ToList();
            _product.SelectedItem = _settings.FindProduct(env.Product)?.Name ?? _product.Items.Cast<string>().FirstOrDefault();
            FillVersions();
            FillApps();
            _version.Text = env.Version ?? "";
            FillBuilds();
            _build.Text = string.IsNullOrWhiteSpace(env.Build) ? LatestText : env.Build;
            _bridgeVersion.Text = string.IsNullOrWhiteSpace(env.BridgeVersion) ? SameAsArchText : env.BridgeVersion;
            _bridgeBuild.Text = string.IsNullOrWhiteSpace(env.BridgeBuild) ? LatestText : env.BridgeBuild;
            _bridgeSource.Items.Clear();
            _bridgeSource.Items.Add(ReleasedText);
            if (!string.IsNullOrWhiteSpace(env.BridgeTestingBranch))
                _bridgeSource.Items.Add(TestingPrefix + env.BridgeTestingBranch.Trim());
            _bridgeSource.SelectedIndex = _bridgeSource.Items.Count - 1;

            foreach (var pair in _types)
            {
                var chosen = env.Get(pair.Key);
                var match = pair.Value.Items.Cast<string>().FirstOrDefault(i => AppSettings.Same(i, chosen));
                if (match == null && chosen.Length > 0)
                {
                    pair.Value.Items.Add(chosen); // kept even if the implementation no longer lists the type
                    match = chosen;
                }
                pair.Value.SelectedItem = match ?? NoneText;
            }
            ShowConfigFiles();

            var db = _settings.FindDb(env.Database);
            _savedDb.SelectedItem = db?.Name ?? NoneText;
            _useSaved.Checked = true;

            _reinstall.SelectedItem = _reinstall.Items.Cast<Choice<ReinstallMode>>().First(c => c.Value == env.Reinstall);
            _start.SelectedItem = _start.Items.Cast<Choice<ServiceControllerStart>>().First(c => c.Value == env.StartServiceController);
            _copyDlls.Checked = env.CopyImplementation;
            _writeDb.Checked = env.WriteDatabase;
        }

        private void FillVersions()
        {
            var text = _version.Text;
            _version.Items.Clear();
            var product = _settings.FindProduct(_product.SelectedItem as string);
            if (product != null)
                foreach (var version in BuildCatalog.Cached(product).Select(b => b.Version).Distinct().Reverse())
                    _version.Items.Add(version);
            _version.Text = text;
        }

        /// <summary>A tick per app of the product: Arch, Service controller, PLU tool, Stacker.</summary>
        private void FillApps()
        {
            var product = _settings.FindProduct(_product.SelectedItem as string);
            var ticked = _apps.Controls.Count > 0
                ? _apps.Controls.OfType<CheckBox>().Where(c => c.Checked).Select(c => c.Text).ToList()
                : _appsWanted ?? new List<string>();
            _apps.Controls.Clear();
            if (product == null)
                return;
            foreach (var app in product.EffectiveApps())
                _apps.Controls.Add(new CheckBox
                {
                    Text = app.Name, AutoSize = true, Margin = new Padding(3, 5, 12, 3),
                    Checked = ticked.Count == 0 ? app.InstallByDefault : ticked.Any(t => AppSettings.Same(t, app.Name)),
                });
        }

        /// <summary>The Arch version whose TransactionBridge folder is used.</summary>
        private string BridgeVersion()
        {
            var text = _bridgeVersion.Text.Trim();
            return text.Length == 0 || text == SameAsArchText ? _version.Text.Trim() : text;
        }

        private void FillBridgeVersions()
        {
            var text = _bridgeVersion.Text;
            _bridgeVersion.Items.Clear();
            _bridgeVersion.Items.Add(SameAsArchText);
            var product = _settings.FindProduct(_product.SelectedItem as string);
            if (product != null)
                foreach (var version in BuildCatalog.Cached(product).Select(b => b.Version).Distinct().Reverse())
                    _bridgeVersion.Items.Add(version);
            _bridgeVersion.Text = string.IsNullOrWhiteSpace(text) ? SameAsArchText : text;
        }

        /// <summary>Reads the testing branches in the background when the window opens, then offers them.</summary>
        private async Task LoadBridgeSources()
        {
            _bridgeSourceHint.Text = "looking for testing builds...";
            var (branches, problem) = await Task.Run(() => BridgeFiles.FindTestingBranches(_settings.General));
            if (IsDisposed)
                return;
            var selected = _bridgeSource.SelectedItem as string ?? ReleasedText;
            _bridgeSource.Items.Clear();
            _bridgeSource.Items.Add(ReleasedText);
            foreach (var branch in branches)
                _bridgeSource.Items.Add(TestingPrefix + branch);
            if (!_bridgeSource.Items.Contains(selected))
                _bridgeSource.Items.Add(selected);
            _bridgeSource.SelectedItem = selected;
            _bridgeSourceHint.Text = problem.Length > 0
                ? "can't reach the testing folder" + (branches.Count > 0 ? ", showing the copies on this PC" : "")
                : "or one of " + branches.Count + " testing branches";
            _bridgeSourceHint.ForeColor = problem.Length > 0 ? Color.DarkOrange : Color.DimGray;
        }

        /// <summary>The testing branch picked, or empty for released builds.</summary>
        private string TestingBranch() =>
            _bridgeSource.SelectedItem is string source && source.StartsWith(TestingPrefix) ? source.Substring(TestingPrefix.Length).Trim() : "";

        /// <summary>Shows which _TransactionBridge folder "Same as Arch" means (27.20 borrows 27.19's).</summary>
        private void ShowBridgeVersionHint()
        {
            var branch = TestingBranch();
            _bridgeVersion.Enabled = branch.Length == 0;
            if (branch.Length > 0)
            {
                _bridgeVersionHint.Text = "not used: " + BuildCatalog.TestingFolder(_settings.General, branch);
                return;
            }
            var product = _settings.FindProduct(_product.SelectedItem as string);
            var version = BridgeVersion();
            if (product == null || version.Length == 0)
            {
                _bridgeVersionHint.Text = "";
                return;
            }
            var folder = BuildCatalog.BridgeFolder(product, version);
            var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(folder.TrimEnd('\\')) ?? "");
            _bridgeVersionHint.Text = "uses " + (parent.Length > 0 ? parent + "\\" : "") + System.IO.Path.GetFileName(folder.TrimEnd('\\'));
        }

        /// <summary>Lists the TransactionBridge builds of the version when the list is opened (it reads the share).</summary>
        private void FillBridgeBuilds()
        {
            var text = _bridgeBuild.Text;
            _bridgeBuild.Items.Clear();
            _bridgeBuild.Items.Add(LatestText);
            var product = _settings.FindProduct(_product.SelectedItem as string);
            try
            {
                if (product != null)
                {
                    var branch = TestingBranch();
                    var builds = branch.Length > 0 ? BridgeFiles.TestingBuilds(product, _settings.General, branch)
                                                   : BuildCatalog.BridgeBuilds(product, BridgeVersion());
                    foreach (var build in Enumerable.Reverse(builds))
                        _bridgeBuild.Items.Add(build.Build);
                }
            }
            catch (Exception)
            {
                // Share not reachable: the field can still be typed in.
            }
            _bridgeBuild.Text = string.IsNullOrWhiteSpace(text) ? LatestText : text;
        }

        private List<string> TickedApps() => _apps.Controls.OfType<CheckBox>().Where(c => c.Checked).Select(c => c.Text).ToList();

        private void FillBuilds()
        {
            var text = _build.Text;
            _build.Items.Clear();
            _build.Items.Add(LatestText);
            var product = _settings.FindProduct(_product.SelectedItem as string);
            if (product != null)
                foreach (var build in BuildCatalog.Cached(product).Where(b => b.Version == _version.Text.Trim()).Select(b => b.Build).Reverse())
                    _build.Items.Add(build);
            _build.Text = string.IsNullOrWhiteSpace(text) ? LatestText : text;
        }

        private void UpdateDbMode()
        {
            _savedDb.Enabled = _useSaved.Checked;
            _newDbFields.Enabled = _addNew.Checked;
        }

        private bool _dbNameTouched;

        private void SuggestDbName()
        {
            if (_dbNameTouched && _dbName.Text.Length > 0)
                return;
            _dbName.Text = _database.Text.Trim() + (_server.Text.Trim().Length > 0 ? " on " + _server.Text.Trim() : "");
            _dbNameTouched = false;
            _dbName.TextChanged -= DbNameTyped;
            _dbName.TextChanged += DbNameTyped;
        }

        private void DbNameTyped(object sender, EventArgs e)
        {
            if (_dbName.Focused)
                _dbNameTouched = true;
        }

        /// <summary>An imported database that isn't saved on this PC yet: shown as a new one in step 3.</summary>
        private void FillNewDatabase(DbProfile db)
        {
            _addNew.Checked = true;
            _server.Text = db.Server;
            _database.Text = db.Database;
            _windowsLogin.Checked = db.IntegratedSecurity;
            _user.Text = db.User;
            _branch.Value = Math.Max(_branch.Minimum, Math.Min(_branch.Maximum, db.BranchNumber));
            _workstation.Value = Math.Max(_workstation.Minimum, Math.Min(_workstation.Maximum, db.WorkstationNumber));
            _dbName.Text = db.Name;
            _dbNameTouched = true;
        }

        private DbProfile NewDbFromFields() => new DbProfile
        {
            Name = _dbName.Text.Trim(), Server = _server.Text.Trim(), Database = _database.Text.Trim(),
            IntegratedSecurity = _windowsLogin.Checked, User = _user.Text.Trim(), Password = _password.Text,
            BranchNumber = (int)_branch.Value, WorkstationNumber = (int)_workstation.Value,
        };

        private async Task TestConnection()
        {
            var db = NewDbFromFields();
            _testResult.ForeColor = Color.DimGray;
            _testResult.Text = "Connecting...";
            try
            {
                var version = await Task.Run(() => DbTest.Connect(db));
                _testResult.ForeColor = Color.ForestGreen;
                _testResult.Text = "Connected (SQL Server " + version + ")";
            }
            catch (Exception ex)
            {
                _testResult.ForeColor = Color.Firebrick;
                _testResult.Text = ex.Message;
            }
        }

        /// <summary>Lists the database's workstations (this PC's first) and the free numbers to pick from.</summary>
        private async Task FindWorkstations()
        {
            if (_server.Text.Trim().Length == 0 || _database.Text.Trim().Length == 0)
            {
                _testResult.ForeColor = Color.Firebrick;
                _testResult.Text = "Fill in the server and database first.";
                return;
            }
            var db = NewDbFromFields();
            _testResult.ForeColor = Color.DimGray;
            _testResult.Text = "Reading workstations...";
            try
            {
                var rows = await Task.Run(() => WorkstationLookup.Find(db));
                _workstations.Items.Clear();
                _workstations.Items.AddRange(rows.Cast<object>().ToArray());
                _workstations.Visible = true;
                var pick = rows.FirstOrDefault(r => r.Number == (int)_workstation.Value && !r.IsFree)
                           ?? rows.FirstOrDefault(r => r.IsThisPc) ?? rows.FirstOrDefault(r => r.IsFree);
                if (pick != null)
                    _workstations.SelectedItem = pick;
                var mine = rows.Count(r => r.IsThisPc);
                _testResult.ForeColor = Color.ForestGreen;
                _testResult.Text = rows.Count(r => !r.IsFree) + " workstations, " +
                                   (mine == 0 ? "none for " + Environment.MachineName + " yet: pick a free number" : mine + " for this PC") + ".";
            }
            catch (Exception ex)
            {
                _testResult.ForeColor = Color.Firebrick;
                _testResult.Text = ex.Message;
            }
        }

        // ---------------------------------------------------------------- steps

        private int _open;

        private void Open(int index)
        {
            _open = Math.Max(_open, index);
            for (var i = 0; i < _steps.Count; i++)
                _steps[i].Enabled = i <= _open;
            for (var i = 0; i < _nextButtons.Count; i++)
                _nextButtons[i].Visible = i >= _open;
            if (_open == _steps.Count - 1)
                _summary.Text = Summary();
        }

        private void Next(int step)
        {
            var problem = Check(step);
            if (problem != null)
            {
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Open(step + 1);
            if (_open == _steps.Count - 1)
                _summary.Text = Summary();
            ((ScrollableControl)_steps[step + 1].Parent).ScrollControlIntoView(_steps[step + 1]);
        }

        /// <summary>What is wrong with a step, or null.</summary>
        private string Check(int step)
        {
            switch (step)
            {
                case 0:
                    var name = _name.Text.Trim();
                    if (name.Length == 0)
                        return "Give the environment a name, for example Zimra 27.20.";
                    var other = _settings.FindEnvironment(name);
                    if (other != null && other != _original)
                        return "There is already an environment called " + name + ".";
                    if (_product.SelectedItem == null)
                        return "Pick a product. Products are set up on Options.";
                    if (_version.Text.Trim().Length == 0)
                        return "Fill in the version, for example 27.20.";
                    if (_apps.Controls.Count > 0 && TickedApps().Count == 0)
                        return "Tick at least one thing to install, for example Arch.";
                    return null;
                case 2:
                    if (_addNew.Checked)
                    {
                        if (_server.Text.Trim().Length == 0 || _database.Text.Trim().Length == 0)
                            return "Fill in the server and the database.";
                        if (_dbName.Text.Trim().Length == 0)
                            return "Give the database a name.";
                        if (_settings.FindDb(_dbName.Text) != null)
                            return "There is already a saved database called " + _dbName.Text.Trim() + ". Pick it from the list or use another name.";
                    }
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>The own config files of the implementations picked in step 2.</summary>
        private List<string> PickedConfigFiles() =>
            _types.Values.Select(c => c.SelectedItem as string).Where(n => n != null && n != NoneText)
                  .Select(n => _settings.FindImplementation(n)?.ConfigFileName)
                  .Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>One row per config file: whether the environment has it, and buttons to take or pick one.</summary>
        private void ShowConfigFiles()
        {
            _configFiles.SuspendLayout();
            _configFiles.Controls.Clear();
            _configFiles.RowCount = 0;
            var files = PickedConfigFiles();
            if (files.Count == 0)
                _configFiles.Controls.Add(new Label { Text = "The implementations picked have no config files of their own.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 3) });
            var savedFolder = _original == null ? null : BridgeConfigService.EnvironmentFolder(_original.Name);
            foreach (var file in files)
            {
                var arch = Path.Combine(_settings.General.ArchConfigFolder ?? "", file);
                var saved = savedFolder == null ? null : Path.Combine(savedFolder, file);
                string status;
                var color = Color.DimGray;
                if (PendingConfigFiles.TryGetValue(file, out var pending))
                {
                    status = _template != null && pending.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
                        ? "from the export file, copied to this PC when you click Save"
                        : "saved from " + pending + " when you click Save";
                    color = Color.ForestGreen;
                }
                else if (saved != null && File.Exists(saved))
                {
                    status = "saved for this environment (" + File.GetLastWriteTime(saved).ToString("yyyy-MM-dd HH:mm") + ")";
                    color = Color.ForestGreen;
                }
                else if (File.Exists(arch))
                {
                    status = "not saved for this environment yet. Arch has one";
                    color = Color.DarkOrange;
                }
                else
                {
                    status = "not configured yet. Click Configure bridge";
                    color = Color.DarkOrange;
                }
                _configFiles.Controls.Add(new Label { Text = file, AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
                _configFiles.Controls.Add(new Label { Text = status, AutoSize = true, ForeColor = color, Margin = new Padding(3, 7, 12, 3) });
                var take = new Button { Text = "Use Arch's current", AutoSize = true, Enabled = File.Exists(arch) };
                take.Click += (s, e) =>
                {
                    PendingConfigFiles[file] = arch;
                    ShowConfigFiles();
                };
                var browse = new Button { Text = "Pick a file...", AutoSize = true };
                browse.Click += (s, e) =>
                {
                    using (var dialog = new OpenFileDialog { Title = "Config file to use as " + file, Filter = "Config files (*.xml)|*.xml|All files (*.*)|*.*" })
                    {
                        if (Directory.Exists(_settings.General.ArchConfigFolder))
                            dialog.InitialDirectory = _settings.General.ArchConfigFolder;
                        if (dialog.ShowDialog(this) != DialogResult.OK)
                            return;
                        PendingConfigFiles[file] = dialog.FileName;
                        ShowConfigFiles();
                    }
                };
                _configFiles.Controls.Add(take);
                _configFiles.Controls.Add(browse);
            }
            _configFiles.ResumeLayout();
        }

        /// <summary>Runs TransactionBridge_Configuration.exe, then offers to keep what it wrote.</summary>
        private async Task Configure(Button button)
        {
            button.Enabled = false;
            string problem = null;
            try
            {
                await Task.Run(() => BridgeConfigService.RunConfigurator(_settings.General, new Log((t, k) => { })));
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            finally
            {
                button.Enabled = true;
            }
            if (problem != null)
            {
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            // What the configurator wrote in Arch's config folder becomes the environment's.
            foreach (var file in PickedConfigFiles())
            {
                var arch = Path.Combine(_settings.General.ArchConfigFolder ?? "", file);
                if (File.Exists(arch))
                    PendingConfigFiles[file] = arch;
            }
            ShowConfigFiles();
        }

        private static void OpenFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return;
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
        }

        private QaEnvironment Build()
        {
            var env = _original != null ? Clone(_original) : _template != null ? Clone(_template) : new QaEnvironment();
            env.Name = _name.Text.Trim();
            env.Product = _product.SelectedItem as string ?? "";
            env.Version = _version.Text.Trim();
            env.Build = _build.Text.Trim() == LatestText ? "" : _build.Text.Trim();
            env.Apps = TickedApps();
            env.BridgeBuild = _bridgeBuild.Text.Trim() == LatestText ? "" : _bridgeBuild.Text.Trim();
            env.BridgeVersion = _bridgeVersion.Text.Trim() == SameAsArchText ? "" : _bridgeVersion.Text.Trim();
            env.BridgeTestingBranch = TestingBranch();
            foreach (var pair in _types)
                env.Set(pair.Key, pair.Value.SelectedItem as string == NoneText ? "" : pair.Value.SelectedItem as string);
            env.Database = _addNew.Checked ? _dbName.Text.Trim() : (_savedDb.SelectedItem as string == NoneText ? "" : _savedDb.SelectedItem as string ?? "");
            env.Reinstall = ((Choice<ReinstallMode>)_reinstall.SelectedItem).Value;
            env.StartServiceController = ((Choice<ServiceControllerStart>)_start.SelectedItem).Value;
            env.CopyImplementation = _copyDlls.Checked;
            env.WriteDatabase = _writeDb.Checked && env.Database.Length > 0;
            return env;
        }

        private string Summary()
        {
            var env = Build();
            var lines = new List<string>
            {
                env.Name + ": " + env.Product + " " + env.Version + ", " + (env.Build.Length == 0 ? "latest build" : "build " + env.Build),
                "Installs: " + (env.Apps.Count == 0 ? "nothing" : string.Join(", ", env.Apps)),
                (env.Chosen().Any() ? "Bridge: " + env.DescribeBridge() : "Bridge: no implementations") +
                    ", TransactionBridge " + env.DescribeBridgeSource(),
                env.Database.Length > 0 ? "Database: " + env.Database + (_addNew.Checked ? " (new)" : "") : "Database: Arch.ini is left alone",
                "Reinstall: " + Describe(env.Reinstall).ToLowerInvariant() + ". Service controller: " + Describe(env.StartServiceController).ToLowerInvariant() + ".",
            };
            if (!env.CopyImplementation)
                lines.Add("The implementation DLLs are not copied.");
            return string.Join(Environment.NewLine, lines);
        }

        private void Finish(bool switchNow)
        {
            for (var step = 0; step < _steps.Count; step++)
            {
                var problem = Check(step);
                if (problem == null)
                    continue;
                Open(step);
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Result = Build();
            NewDatabase = _addNew.Checked ? NewDbFromFields() : null;
            SwitchNow = switchNow;
            DialogResult = DialogResult.OK;
            Close();
        }

        // ---------------------------------------------------------------- small helpers

        private sealed class Choice<T>
        {
            public Choice(T value, string text)
            {
                Value = value;
                Text = text;
            }

            public T Value { get; }
            public string Text { get; }
            public override string ToString() => Text;
        }

        internal static string Describe(Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            var attribute = field == null ? null
                : (System.ComponentModel.DescriptionAttribute)Attribute.GetCustomAttribute(field, typeof(System.ComponentModel.DescriptionAttribute));
            return attribute?.Description ?? value.ToString();
        }

        private static T Clone<T>(T value)
        {
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(T));
            using (var stream = new System.IO.MemoryStream())
            {
                serializer.Serialize(stream, value);
                stream.Position = 0;
                return (T)serializer.Deserialize(stream);
            }
        }
    }

    internal static class DbTest
    {
        /// <summary>Opens a connection and returns the SQL Server version, or throws.</summary>
        public static string Connect(DbProfile db)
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
                return connection.ServerVersion;
            }
        }
    }
}
