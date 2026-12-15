using System.Drawing;
using System.Diagnostics;
using JellBell.HubCore;

namespace JellBell.Hub;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var hub = new HubWindow();
        if (args is ["--smoke-test"])
        {
            hub.Shown += (_, _) => hub.BeginInvoke(new Action(hub.Close));
        }
        Application.Run(hub);
    }
}

internal sealed class HubWindow : Form
{
    private const string DefaultStore = "https://jellbell-store.vercel.app";
    private const string DefaultStorage = "br-aged-dawn-besca72l.storage.c-9.us-east-2.aws.neon.tech";
    private static readonly Color Background = Color.FromArgb(18, 18, 24);
    private static readonly Color Surface = Color.FromArgb(30, 30, 42);
    private static readonly Color TextMain = Color.FromArgb(239, 240, 248);
    private static readonly Color Accent = Color.FromArgb(190, 175, 255);
    private readonly string _statePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JellBellEngine", "hub.json");
    private readonly ListBox _recent = new() { Dock = DockStyle.Fill, DisplayMember = nameof(RecentProject.Name) };
    private readonly ListBox _store = new() { Dock = DockStyle.Fill, DisplayMember = nameof(StoreAsset.Title) };
    private readonly TextBox _filter = new() { Dock = DockStyle.Fill, PlaceholderText = "Find a title, category or version" };
    private readonly TextBox _storeOrigin = new() { Dock = DockStyle.Fill, PlaceholderText = "https://store.example.com" };
    private readonly TextBox _storageHost = new() { Dock = DockStyle.Fill, PlaceholderText = "storage.example.com (if downloads redirect)" };
    private readonly TextBox _editor = new() { Dock = DockStyle.Fill, PlaceholderText = "Use the editor next to this Hub" };
    private readonly Label _active = new() { AutoSize = true, Text = "No project selected" };
    private readonly Label _detail = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "Refresh the catalog when a store is configured." };
    private readonly ToolStripStatusLabel _status = new("Ready") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _cancel = ButtonFor("Cancel");
    private readonly Button _refresh = ButtonFor("Refresh catalog");
    private readonly Button _online = ButtonFor("Verify & import");
    private readonly Button _offline = ButtonFor("Import a ZIP");
    private readonly Button _launch = ButtonFor("Launch editor");
    private HubState _state = new([], null, DefaultStore, DefaultStorage);
    private LocalProject? _project;
    private IReadOnlyList<StoreAsset> _assets = [];
    private CancellationTokenSource? _operation;
    private bool _savePreferences = true;
    private string? _catalogOrigin;
    private string? _catalogStorage;
    private bool _closing;

    public HubWindow()
    {
        Text = "JellBellEngine Hub";
        MinimumSize = new Size(790, 535);
        Size = new Size(960, 630);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Background;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10F);
        AutoScaleMode = AutoScaleMode.Dpi;

        var shell = Stack(3);
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 102));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        var heading = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(20, 12, 8, 6) };
        heading.Controls.Add(new Label { Text = "JellBellEngine", Font = new Font("Segoe UI Semibold", 25F), AutoSize = true, ForeColor = Accent });
        heading.Controls.Add(_active);
        shell.Controls.Add(heading, 0, 0);
        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 5) };
        tabs.TabPages.Add(ProjectTab());
        tabs.TabPages.Add(PackageTab());
        tabs.TabPages.Add(SettingsTab());
        shell.Controls.Add(tabs, 0, 1);
        var strip = new StatusStrip { Dock = DockStyle.Fill, BackColor = Surface, ForeColor = TextMain, SizingGrip = false };
        strip.Items.Add(_status);
        shell.Controls.Add(strip, 0, 2);
        Controls.Add(shell);

        StyleInput(_recent);
        StyleInput(_store);
        foreach (var input in new[] { _filter, _storeOrigin, _storageHost, _editor }) StyleInput(input);
        _filter.TextChanged += (_, _) => RefreshFilter();
        _store.SelectedIndexChanged += (_, _) => SelectAsset();
        _recent.SelectedIndexChanged += (_, _) => SelectRecent();
        _recent.DoubleClick += (_, _) => Guard(Launch);
        _launch.Click += (_, _) => Guard(Launch);
        _refresh.Click += async (_, _) => await RefreshCatalog();
        _online.Click += async (_, _) => await ImportOnline();
        _offline.Click += async (_, _) => await ImportOffline();
        _cancel.Click += (_, _) => _operation?.Cancel();
        FormClosing += (_, _) => { _closing = true; _operation?.Cancel(); };

        try { if (File.Exists(_statePath)) _state = Projects.LoadState(_statePath); }
        catch (Exception ex)
        {
            _savePreferences = false;
            ShowStatus("Preferences could not be read; the original file will be left alone. " + ex.Message);
        }
        _state = _state with { StoreOrigin = _state.StoreOrigin ?? DefaultStore };
        _editor.Text = _state.EditorPath ?? "";
        _storeOrigin.Text = _state.StoreOrigin ?? "";
        _storageHost.Text = _state.DownloadHost ?? "";
        RenderRecent();
        UpdateControls();
    }

    private TabPage ProjectTab()
    {
        var page = Page("Projects");
        var rows = Stack(3);
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        rows.Controls.Add(Note("Recent projects · double-click a saved project to launch the editor."), 0, 0);
        rows.Controls.Add(_recent, 0, 1);
        var create = ButtonFor("New project");
        var open = ButtonFor("Open project…");
        var remove = ButtonFor("Remove from recents");
        var workspace = ButtonFor("Team Workspace");
        workspace.Click += (_, _) => Guard(OpenTeamWorkspace);
        create.Click += (_, _) => Guard(Create);
        open.Click += (_, _) => Guard(OpenProject);
        remove.Click += (_, _) => Guard(RemoveRecent);
        rows.Controls.Add(Buttons(create, open, _launch, remove, workspace), 0, 2);
        page.Controls.Add(rows);
        return page;
    }

    private TabPage PackageTab()
    {
        var page = Page("Packages");
        var rows = Stack(5);
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        rows.Controls.Add(Note("Import verified data to Packages/<id>/<version>. The Hub never executes package files."), 0, 0);
        rows.Controls.Add(_filter, 0, 1);
        rows.Controls.Add(_store, 0, 2);
        rows.Controls.Add(_detail, 0, 3);
        rows.Controls.Add(Buttons(_refresh, _online, _offline, _cancel), 0, 4);
        page.Controls.Add(rows);
        return page;
    }

    private TabPage SettingsTab()
    {
        var page = Page("Settings");
        var rows = Stack(8);
        for (int i = 0; i < 7; i++) rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rows.Controls.Add(Note("Editor executable · optional when JellBell.Editor.exe is installed beside the Hub"), 0, 0);
        var editorRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        editorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        editorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        var browse = ButtonFor("Browse…");
        browse.Click += (_, _) =>
        {
            using var file = new OpenFileDialog { Filter = "JellBell Editor|JellBell.Editor.exe", CheckFileExists = true };
            if (file.ShowDialog(this) == DialogResult.OK) _editor.Text = file.FileName;
        };
        editorRow.Controls.Add(_editor, 0, 0);
        editorRow.Controls.Add(browse, 1, 0);
        rows.Controls.Add(editorRow, 0, 1);
        rows.Controls.Add(Note("Asset Store origin"), 0, 2);
        rows.Controls.Add(_storeOrigin, 0, 3);
        rows.Controls.Add(Note("Exact signed-download host · leave blank for same-origin downloads only"), 0, 4);
        rows.Controls.Add(_storageHost, 0, 5);
        var save = ButtonFor("Save settings");
        save.Click += (_, _) => Guard(SaveSettings);
        rows.Controls.Add(Buttons(save), 0, 6);
        rows.Controls.Add(Note("The store is optional. Local creation, opening, launching and verified ZIP imports do not require an account."), 0, 7);
        page.Controls.Add(rows);
        return page;
    }

    private void SelectRecent()
    {
        var entry = _recent.SelectedItem as RecentProject;
        if (entry is null) { _project = null; _active.Text = "No project selected"; UpdateControls(); return; }
        try
        {
            _project = Projects.Open(entry.Directory);
            _active.Text = _project.Info.Name + "  ·  " + _project.Directory;
        }
        catch (Exception ex)
        {
            _project = null;
            _active.Text = "Project unavailable: " + entry.Name;
            ShowStatus(ex.Message);
        }
        UpdateControls();
    }

    private void SelectAsset()
    {
        if (_store.SelectedItem is StoreAsset a)
            _detail.Text = $"{a.Title} · {a.Version} · {a.Category} · {a.SizeBytes / 1024.0 / 1024.0:F2} MiB\r\n{a.Description}";
        else _detail.Text = _assets.Count > 0 ? "Select a package to see its details." : "No packages loaded. Configure the store, then refresh.";
        UpdateControls();
    }

    private void Create()
    {
        using var pick = new FolderBrowserDialog { Description = "Choose the parent folder for your new project", UseDescriptionForTitle = true };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        var name = Prompt("New project", "Name your project", 48);
        if (name is null) return;
        Remember(Projects.Create(pick.SelectedPath, name));
        ShowStatus("Project created. Select Launch editor to open it.");
    }

    private void OpenProject()
    {
        using var pick = new OpenFileDialog
        {
            Filter = "JellBell project|project.jellbell.json",
            Title = "Choose the project.jellbell.json file",
            CheckFileExists = true
        };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        Remember(Projects.Open(pick.FileName));
        ShowStatus("Project selected.");
    }

    private void Remember(LocalProject project)
    {
        _state = Projects.WithRecent(_state, project);
        Persist();
        RenderRecent(project.Directory);
    }

    private void RemoveRecent()
    {
        if (_recent.SelectedItem is not RecentProject p) return;
        _state = _state with { Recent = _state.Recent.Where(x => !string.Equals(x.Directory, p.Directory, StringComparison.OrdinalIgnoreCase)).ToList() };
        Persist();
        RenderRecent();
        ShowStatus("Removed from recents. Project files were not changed.");
    }

    private void RenderRecent(string? highlight = null)
    {
        _recent.DataSource = null;
        _recent.DataSource = _state.Recent;
        if (highlight is not null)
        {
            var index = _state.Recent.FindIndex(p => string.Equals(p.Directory, highlight, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) _recent.SelectedIndex = index;
        }
    }

    private void Launch()
    {
        if (_project is not { } project) throw new InvalidOperationException("Select a local project first.");
        var editor = _state.EditorPath;
        if (string.IsNullOrWhiteSpace(editor))
        {
            var adjacent = Path.Combine(AppContext.BaseDirectory, Projects.EditorName);
            var inside = Path.Combine(AppContext.BaseDirectory, "editor", Projects.EditorName);
            editor = File.Exists(adjacent) ? adjacent : File.Exists(inside) ? inside : null;
        }
        if (editor is null) throw new FileNotFoundException("JellBell.Editor.exe was not found. Set its location in Settings.");
        Projects.Launch(project, editor);
        Remember(project);
        ShowStatus("Editor launched for " + project.Info.Name + ".");
    }

    private void OpenTeamWorkspace()
    {
        if (_state.StoreOrigin is null) throw new InvalidOperationException("Set the storefront origin in Settings first.");
        var origin = StoreClient.ValidateOrigin(_state.StoreOrigin);
        var target = new Uri(origin, "/workspace.html");
        using var browser = Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute = true });
        ShowStatus("Opened Team Workspace in your browser. Use your website account there.");
    }

    private void SaveSettings()
    {
        if (_operation is not null) throw new InvalidOperationException("Wait for or cancel the current store operation.");
        string? origin = TrimOrNull(_storeOrigin.Text);
        string? storage = TrimOrNull(_storageHost.Text);
        string? editor = TrimOrNull(_editor.Text);
        if (origin is not null) { using var probe = new StoreClient(origin, storage); }
        if (editor is not null && (!File.Exists(editor) ||
            !string.Equals(Path.GetFileName(editor), Projects.EditorName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Choose the installed JellBell.Editor.exe.");
        _state = _state with { StoreOrigin = origin, DownloadHost = storage, EditorPath = editor };
        Persist();
        _assets = [];
        _catalogOrigin = null;
        _catalogStorage = null;
        RefreshFilter();
        ShowStatus(_savePreferences ? "Settings saved." : "Settings applied for this session only.");
    }

    private async Task RefreshCatalog()
    {
        string? origin = _state.StoreOrigin;
        string? storage = _state.DownloadHost;
        if (origin is null) { ShowStatus("Set and save the store origin in Settings first."); return; }
        await Operate("Refreshing the Asset Store…", async ct =>
        {
            using var client = new StoreClient(origin, storage);
            _assets = await client.List(ct);
            _catalogOrigin = origin;
            _catalogStorage = storage;
            RefreshFilter();
            ShowStatus(_assets.Count == 0 ? "The store has no published packages yet." : $"Found {_assets.Count} published packages.");
        });
    }

    private async Task ImportOnline()
    {
        if (_project is not { } project || _store.SelectedItem is not StoreAsset asset
            || _catalogOrigin is not { } origin) return;
        if (MessageBox.Show(this, $"Import {asset.Title} {asset.Version} into {project.Info.Name}?\n\nThe Hub checks the catalog SHA-256 and does not run scripts.",
            "Import package", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        await Operate("Downloading and verifying package…", async ct =>
        {
            using var client = new StoreClient(origin, _catalogStorage);
            var result = await client.DownloadAndImport(project, asset, ct);
            ShowStatus($"Imported {result.PackageId} {result.Version} · {result.Files} files · {project.Info.Name}");
        });
    }

    private async Task ImportOffline()
    {
        if (_project is not { } project) return;
        using var pick = new OpenFileDialog { Filter = "Package ZIP|*.zip", CheckFileExists = true };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        var id = Prompt("Import ZIP", "Package ID (lowercase letters, digits, underscores or hyphens)", 64);
        if (id is null) return;
        var version = Prompt("Import ZIP", "Package version", 48, "1.0.0");
        if (version is null) return;
        var checksum = Prompt("Import ZIP", "Paste the expected SHA-256 from a source you trust", 64);
        if (checksum is null) return;
        var path = pick.FileName;
        await Operate("Checking the ZIP hash and archive paths…", async ct =>
        {
            var result = await Task.Run(() => Packages.ImportFile(project, path, id.Trim(), version.Trim(), checksum.Trim(), ct), ct);
            ShowStatus($"Imported {result.PackageId} {result.Version} · {result.Files} files · {project.Info.Name}");
        });
    }

    private async Task Operate(string description, Func<CancellationToken, Task> run)
    {
        if (_operation is not null) return;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateControls();
        ShowStatus(description);
        try { await run(cancellation.Token); }
        catch (OperationCanceledException) { ShowStatus(cancellation.IsCancellationRequested ? "Cancelled." : "The store operation timed out."); }
        catch (Exception ex) { ShowStatus(ex.Message); }
        finally
        {
            _operation = null;
            if (!_closing) UpdateControls();
        }
    }

    private void RefreshFilter()
    {
        var q = _filter.Text.Trim();
        _store.DataSource = _assets.Where(item => q.Length == 0 ||
            $"{item.Title} {item.Slug} {item.Category} {item.Version}".Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase).ToList();
        SelectAsset();
    }

    private void UpdateControls()
    {
        var idle = _operation is null;
        _refresh.Enabled = idle;
        _online.Enabled = idle && _project is not null && _store.SelectedItem is StoreAsset;
        _offline.Enabled = idle && _project is not null;
        _launch.Enabled = _project is not null;
        _cancel.Enabled = !idle;
    }

    private void Persist() { if (_savePreferences) Projects.SaveState(_statePath, _state); }
    private void ShowStatus(string message)
    {
        if (_closing) return;
        _status.Text = message;
        _status.ToolTipText = message;
    }
    private void Guard(Action action) { try { action(); } catch (Exception ex) { ShowStatus(ex.Message); } }
    private static string? TrimOrNull(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private string? Prompt(string title, string label, int limit, string value = "")
    {
        using var dialog = new Form
        {
            Text = title, Size = new Size(510, 145), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            BackColor = Surface, ForeColor = TextMain
        };
        var grid = Stack(3);
        grid.Padding = new Padding(10);
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var input = new TextBox { Dock = DockStyle.Fill, Text = value, MaxLength = limit, AccessibleName = label };
        StyleInput(input);
        var ok = ButtonFor("Continue"); ok.DialogResult = DialogResult.OK;
        var cancel = ButtonFor("Cancel"); cancel.DialogResult = DialogResult.Cancel;
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        grid.Controls.Add(Note(label), 0, 0);
        grid.Controls.Add(input, 0, 1);
        grid.Controls.Add(Buttons(ok, cancel), 0, 2);
        dialog.Controls.Add(grid);
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }

    private static TabPage Page(string label) => new(label) { Padding = new Padding(14), BackColor = Background, ForeColor = TextMain };
    private static Label Note(string text) => new() { Dock = DockStyle.Fill, Text = text, AutoEllipsis = true };
    private static TableLayoutPanel Stack(int rows) => new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows };
    private static FlowLayoutPanel Buttons(params Button[] buttons)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        panel.Controls.AddRange(buttons);
        return panel;
    }
    private static Button ButtonFor(string text)
    {
        return new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(95, 29),
            FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = TextMain,
            Padding = new Padding(6,0,6,0), Margin = new Padding(0,3,8,3)
        };
    }
    private static void StyleInput(Control control) { control.BackColor = Surface; control.ForeColor = TextMain; }
}
