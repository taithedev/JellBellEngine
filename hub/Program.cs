using System.Drawing;
using System.Diagnostics;
using System.Reflection;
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
            hub.Shown += (_, _) => hub.BeginInvoke(new Action(()=>
            {
                try { hub.SmokeNewProject(); }
                catch(Exception e) { Trace.WriteLine(e);Environment.ExitCode=1; }
                finally { hub.Close(); }
            }));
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
    private static readonly string BundledVersion = typeof(HubWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(x => x.Key == "BundledEditorVersion").Value!;
    private readonly ListBox _versions = new() { Dock = DockStyle.Fill, DisplayMember = nameof(EditorChoice.Label), AccessibleName = "Editor versions" };
    private readonly Label _versionDetail = Note("");
    private readonly Button _pin = ButtonFor("Editor version…");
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
        tabs.TabPages.Add(EditorTab());
        tabs.TabPages.Add(PackageTab());
        tabs.TabPages.Add(SettingsTab());
        shell.Controls.Add(tabs, 0, 1);
        var strip = new StatusStrip { Dock = DockStyle.Fill, BackColor = Surface, ForeColor = TextMain, SizingGrip = false };
        strip.Items.Add(_status);
        shell.Controls.Add(strip, 0, 2);
        Controls.Add(shell);

        StyleInput(_recent);
        StyleInput(_store);
        StyleInput(_versions);
        foreach (var input in new[] { _filter, _storeOrigin, _storageHost }) StyleInput(input);
        _versions.SelectedIndexChanged += (_, _) => RenderVersionDetail();
        _pin.Click += (_, _) => Guard(PinProjectVersion);
        tabs.SelectedIndexChanged += (_, _) => Guard(() => { RenderVersions(); UpdateControls(); });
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
        RenderVersions();
        _storeOrigin.Text = _state.StoreOrigin ?? "";
        _storageHost.Text = _state.DownloadHost ?? "";
        RenderRecent();
        UpdateControls();
    }

    private TabPage ProjectTab()
    {
        var page = Page("Projects");
        var rows = Stack(4);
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
        var projectActions = Buttons(create, open, _launch, _pin);
        rows.Controls.Add(projectActions, 0, 2);
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        rows.Controls.Add(Buttons(remove, workspace), 0, 3);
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

    private TabPage EditorTab()
    {
        var page = Page("Editor versions");
        var rows = Stack(4);
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));
        rows.Controls.Add(Note($"This Hub ships with editor v{BundledVersion}. Register trusted editors already extracted on this PC. Install verified releases from GitHub or register an editor you already have."), 0, 0);
        rows.Controls.Add(_versions, 0, 1);
        rows.Controls.Add(_versionDetail, 0, 2);
        var download = ButtonFor("Get editors…");
        download.Click += (_, _) => Guard(ShowOfficialEditors);
        var add = ButtonFor("Register editor…");
        var use = ButtonFor("Set default");
        var reset = ButtonFor("Automatic default");
        var remove = ButtonFor("Remove registration");
        add.Click += (_, _) => Guard(RegisterEditor);
        use.Click += (_, _) => Guard(() =>
        {
            if (_versions.SelectedItem is not EditorChoice { Version: { } version, Available: true })
                throw new InvalidOperationException("Select an available versioned editor.");
            SaveEditorState(_state with { DefaultEditorVersion = version }, "Default editor: v" + version + ".");
        });
        reset.Click += (_, _) => Guard(() => SaveEditorState(_state with { DefaultEditorVersion = null }, "Automatic editor selection is now the default."));
        remove.Click += (_, _) => Guard(() =>
        {
            if (_versions.SelectedItem is EditorChoice { Source: "Previous setting" })
            {
                SaveEditorState(_state with { EditorPath = null }, "Removed the previous editor setting; no files were deleted.");
                return;
            }
            if (_versions.SelectedItem is not EditorChoice { Version: { } version, Source: "Registered" })
                throw new InvalidOperationException("Select a manually registered editor. This does not delete any editor files.");
            SaveEditorState(EditorVersions.Unregister(_state, version), $"Removed the registration for v{version}; no files were deleted.");
        });
        rows.Controls.Add(Buttons(download, add, use, reset, remove), 0, 3);
        page.Controls.Add(rows);
        return page;
    }

    private void ShowOfficialEditors()
    {
        if (_operation is not null) throw new InvalidOperationException("Finish or cancel the current package operation first.");
        using var dialog = new Form
        {
            Text = "Official JellBell editors", Size = new Size(635, 430), MinimumSize = new Size(550, 365),
            StartPosition = FormStartPosition.CenterParent, BackColor = Background, ForeColor = TextMain
        };
        var grid = Stack(5);
        grid.Padding = new Padding(13);
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        var list = new ListBox { Dock = DockStyle.Fill, DisplayMember = nameof(OfficialEditorRelease.Label), AccessibleName = "Published Windows editor releases" };
        StyleInput(list);
        var bar = new ProgressBar { Dock = DockStyle.Top, Height = 18, Minimum = 0, Maximum = 100 };
        var details = Note("Checking GitHub for stable Windows builds...");
        var refresh = ButtonFor("Refresh");
        var install = ButtonFor("Verify & install");
        var close = ButtonFor("Close");
        CancellationTokenSource? current = null;

        grid.Controls.Add(Note("Stable Windows x64 releases from taithedev/JellBellEngine. Versions install separately and are not opened automatically."), 0, 0);
        grid.Controls.Add(list, 0, 1);
        grid.Controls.Add(bar, 0, 2);
        grid.Controls.Add(details, 0, 3);
        grid.Controls.Add(Buttons(refresh, install, close), 0, 4);
        dialog.Controls.Add(grid);
        list.SelectedIndexChanged += (_, _) => UpdateSelection();
        refresh.Click += async (_, _) => await Refresh();
        install.Click += async (_, _) => await Install();
        close.Click += (_, _) => { if (current is { } running) running.Cancel(); else dialog.Close(); };
        dialog.FormClosing += (_, e) => { if (current is { } running) { e.Cancel = true; running.Cancel(); } };
        dialog.Shown += async (_, _) => await Refresh();
        dialog.ShowDialog(this);

        void UpdateSelection()
        {
            var selected = list.SelectedItem as OfficialEditorRelease;
            bool available = selected is not null && DiscoverEditors().Any(x => x.Version == selected.Version && x.Available);
            install.Enabled = current is null && selected is not null && !available;
            if (current is not null) return;
            if (selected is not null) details.Text = available
                ? "This editor is already available in the Hub."
                : "Only the editor is installed. The ZIP is checked against GitHub's SHA-256 first.";
        }

        async Task Run(Func<CancellationToken, Task> run)
        {
            if (current is not null) return;
            using var cancellation = new CancellationTokenSource();
            current = cancellation;
            close.Text = "Cancel";
            refresh.Enabled = list.Enabled = install.Enabled = false;
            try { await run(cancellation.Token); }
            catch (OperationCanceledException) { details.Text = cancellation.IsCancellationRequested ? "Cancelled." : "GitHub did not respond in time. Try again."; }
            catch (Exception ex) { details.Text = ex.Message; }
            finally
            {
                current = null;
                close.Text = "Close";
                refresh.Enabled = list.Enabled = true;
                install.Enabled = list.SelectedItem is OfficialEditorRelease release &&
                    !DiscoverEditors().Any(x => x.Version == release.Version && x.Available);
                if (bar.Style == ProgressBarStyle.Marquee) bar.Style = ProgressBarStyle.Blocks;
            }
        }

        Task Refresh() => Run(async ct =>
        {
            bar.Style = ProgressBarStyle.Marquee;
            bar.Value = 0;
            details.Text = "Checking GitHub for stable Windows builds...";
            list.DataSource = null;
            using var source = new OfficialEditorReleases();
            list.DataSource = (await source.List(ct)).ToList();
            details.Text = list.Items.Count == 0
                ? "No verified stable Windows releases are currently listed."
                : list.SelectedItem is OfficialEditorRelease selected && DiscoverEditors().Any(x => x.Version == selected.Version && x.Available)
                    ? "This editor is already available in the Hub."
                    : "Choose a release to verify and install.";
        });

        Task Install()
        {
            if (list.SelectedItem is not OfficialEditorRelease selected) return Task.CompletedTask;
            return Run(async ct =>
            {
                if (DiscoverEditors().Any(x => x.Version == selected.Version && x.Available))
                {
                    details.Text = "This editor is already available in the Hub.";
                    return;
                }
                if (!_savePreferences)
                    throw new IOException("Hub preferences could not be read. Restart after repairing preferences before installing an editor.");
                if (EditorVersions.Normalize(_state.Editors).Count >= 100
                    && !EditorVersions.Normalize(_state.Editors).Any(x => x.Version == selected.Version))
                    throw new InvalidOperationException("Remove a registration before installing another version.");
                string folders = Path.Combine(Path.GetDirectoryName(_statePath)!, "Editors");
                bar.Style = ProgressBarStyle.Blocks;
                bar.Value = 0;
                details.Text = $"Downloading and verifying v{selected.Version}...";
                var progress = new Progress<long>(size =>
                {
                    if (current is not null && !dialog.IsDisposed)
                        bar.Value = (int)Math.Clamp(size * 90 / selected.SizeBytes, 0, 90);
                });
                try
                {
                    using var source = new OfficialEditorReleases();
                    var result = await source.Install(selected, folders, progress, ct);
                    SaveEditorState(EditorVersions.Register(_state, result.Version, result.Executable),
                        $"Verified editor v{result.Version} is ready.");
                    bar.Value = 100;
                    details.Text = result.AlreadyPresent
                        ? $"Verified existing v{result.Version}; it is now registered."
                        : $"Installed v{result.Version}. Pin it on Projects or set it as your default.";
                }
                catch { bar.Value = 0; throw; }
            });
        }
    }

    private void RegisterEditor()
    {
        using var file = new OpenFileDialog { Title = "Choose an editor you trust", Filter = "JellBell Editor|JellBell.Editor.exe", CheckFileExists = true };
        if (file.ShowDialog(this) != DialogResult.OK) return;
        var label = Prompt("Register editor", "Enter the version shown on the release you installed (e.g. 0.1.0)", 32);
        if (label is null) return;
        string version = EditorVersions.ParseVersion(label);
        if (DiscoverEditors().Any(x => x.Version == version && x.Source == "Bundled" && x.Available))
            throw new InvalidOperationException($"v{version} is already bundled and available in this Hub.");
        if ((_state.Editors ?? []).Any(x => x.Version == version)
            && MessageBox.Show(this, $"Replace the location registered for v{version}? No files will be deleted.",
                "Update editor location", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        SaveEditorState(EditorVersions.Register(_state, version, file.FileName), $"Registered v{version}.");
    }

    private void PinProjectVersion()
    {
        var project = _project ?? throw new InvalidOperationException("Select a local project first.");
        var choices = new List<string> { "Use Hub default" };
        var available = DiscoverEditors().Where(x => x.Available && x.Version is not null).Select(x => x.Version!)
            .ToHashSet(StringComparer.Ordinal);
        var versionIds = available.OrderByDescending(x => Version.Parse(x)).ToList();
        if (project.Info.EditorVersion is { } current && !versionIds.Contains(current)) versionIds.Add(current);
        choices.AddRange(versionIds.Select(v => "v" + v + (available.Contains(v) ? "" : " (missing)")));
        using var dialog = new Form
        {
            Text = "Project editor version", Size = new Size(440, 172), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            BackColor = Surface, ForeColor = TextMain
        };
        var rows = Stack(3);
        rows.Padding = new Padding(10);
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var choice = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Project editor version" };
        StyleInput(choice);
        choice.Items.AddRange(choices.ToArray());
        choice.SelectedIndex = project.Info.EditorVersion is { } pin ? 1 + versionIds.IndexOf(pin) : 0;
        var ok = ButtonFor("Save"); ok.DialogResult = DialogResult.OK;
        var cancel = ButtonFor("Cancel"); cancel.DialogResult = DialogResult.Cancel;
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        rows.Controls.Add(Note("Missing pinned versions never fall back to another editor."), 0, 0);
        rows.Controls.Add(choice, 0, 1);
        rows.Controls.Add(Buttons(ok, cancel), 0, 2);
        dialog.Controls.Add(rows);
        if (dialog.ShowDialog(this) != DialogResult.OK || choice.SelectedIndex < 0) return;
        string? selected = choice.SelectedIndex == 0 ? null : versionIds[choice.SelectedIndex - 1];
        _project = Projects.SetEditorVersion(project, selected);
        UpdateProjectHeader();
        ShowStatus(selected is null ? "Project now uses the Hub default." : $"Project pinned to v{selected}.");
    }

    private IReadOnlyList<EditorChoice> DiscoverEditors() => EditorVersions.Discover(_state, AppContext.BaseDirectory, BundledVersion);

    private void RenderVersions()
    {
        var previous = _versions.SelectedItem as EditorChoice;
        var next = DiscoverEditors().ToList();
        _versions.DataSource = next;
        var index = next.FindIndex(x => x.Version == previous?.Version && x.Source == previous?.Source);
        if (index >= 0) _versions.SelectedIndex = index;
        RenderVersionDetail();
    }

    private void RenderVersionDetail()
    {
        string use = _state.DefaultEditorVersion is { } version ? "Default: v" + version : "Default: automatic";
        _versionDetail.Text = _versions.SelectedItem is EditorChoice entry
            ? use + "\r\n" + entry.Executable
            : use;
    }

    private void SaveEditorState(HubState updated, string status)
    {
        if (_savePreferences) Projects.SaveState(_statePath, updated);
        _state = updated;
        RenderVersions();
        UpdateProjectHeader();
        ShowStatus(_savePreferences ? status : status + " Changes apply to this session only.");
    }

    private TabPage SettingsTab()
    {
        var page = Page("Settings");
        var rows = Stack(6);
        for (int i = 0; i < 5; i++) rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rows.Controls.Add(Note("Asset Store origin"), 0, 0);
        rows.Controls.Add(_storeOrigin, 0, 1);
        rows.Controls.Add(Note("Exact signed-download host · leave blank for same-origin downloads only"), 0, 2);
        rows.Controls.Add(_storageHost, 0, 3);
        var save = ButtonFor("Save settings");
        save.Click += (_, _) => Guard(SaveSettings);
        rows.Controls.Add(Buttons(save), 0, 4);
        rows.Controls.Add(Note("The store is optional. Local creation, opening, launching and verified ZIP imports do not require an account."), 0, 5);
        page.Controls.Add(rows);
        return page;
    }

    private void UpdateProjectHeader()
    {
        if (_project is not { } project) return;
        string label;
        try
        {
            var actual = EditorVersions.Resolve(project, _state, AppContext.BaseDirectory, BundledVersion);
            label = (actual.Version is null ? "unversioned" : "v" + actual.Version) + (project.Info.EditorVersion is null ? " (default)" : " (pinned)");
        }
        catch (FileNotFoundException)
        {
            label = project.Info.EditorVersion is { } pin ? $"v{pin} (missing)" : "no editor available";
        }
        _active.Text = project.Info.Name + "  ·  " + label + "  ·  " + project.Directory;
    }

    private void SelectRecent()
    {
        var entry = _recent.SelectedItem as RecentProject;
        if (entry is null) { _project = null; _active.Text = "No project selected"; UpdateControls(); return; }
        try
        {
            _project = Projects.Open(entry.Directory);
            UpdateProjectHeader();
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

    private string LastProjectParent()
    {
        foreach(var item in _state.Recent)
        {
            var parent=Path.GetDirectoryName(item.Directory);
            if(parent is not null&&Directory.Exists(parent))return parent;
        }
        var documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(documents)?documents:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }
    private void Create()
    {
        using var dialog=new NewProjectDialog(DiscoverEditors(),_state.DefaultEditorVersion,LastProjectParent());
        if(dialog.ShowDialog(this)!=DialogResult.OK||dialog.CreatedProject is not LocalProject project)return;
        Remember(project);
        ShowStatus($"Created {project.Info.Name}.");
        if(!dialog.LaunchAfterCreate)return;
        try
        {
            var editor=EditorVersions.Resolve(project,_state,AppContext.BaseDirectory,BundledVersion);
            Projects.Launch(project,editor.Executable);
            ShowStatus($"Created {project.Info.Name} and opened editor v{editor.Version}.");
        }
        catch(Exception error)
        {
            ShowStatus($"Created {project.Info.Name}. Editor did not start: {error.Message}");
        }
    }
    internal void SmokeNewProject()
    {
        using var dialog=new NewProjectDialog(DiscoverEditors(),_state.DefaultEditorVersion,LastProjectParent());
        dialog.Shown+=(_,_)=>dialog.BeginInvoke(new Action(()=>
        {
            try{dialog.VerifySmoke();}
            catch(Exception e){Trace.WriteLine(e);Environment.ExitCode=1;}
            finally{dialog.Close();}
        }));
        dialog.ShowDialog(this);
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
        project = Projects.Open(project.Directory);
        var editor = EditorVersions.Resolve(project, _state, AppContext.BaseDirectory, BundledVersion);
        Projects.Launch(project, editor.Executable);
        Remember(project);
        ShowStatus("Editor " + (editor.Version is null ? "(" + editor.Source + ")" : "v" + editor.Version) + " launched for " + project.Info.Name + ".");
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
        if (origin is not null) { using var probe = new StoreClient(origin, storage); }
        _state = _state with { StoreOrigin = origin, DownloadHost = storage };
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
        _pin.Enabled = _project is not null;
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
