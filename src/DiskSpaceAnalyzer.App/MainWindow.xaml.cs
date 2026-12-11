using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DiskSpaceAnalyzer.Core;
using Microsoft.Win32;

namespace DiskSpaceAnalyzer.App;

public partial class MainWindow : Window
{
    private const int PageSize = 250;
    private readonly SettingsStore _settings;
    private readonly DispatcherTimer _filterTimer;
    private readonly Stack<int> _back = [], _forward = [];
    private List<Volume> _volumes = [];
    private ScanResult? _scan;
    private CancellationTokenSource? _running, _query;
    private FolderBranch? _tree, _activeBranch, _marked;
    private List<DiskNode> _rows = [];
    private List<ExtensionGroup>? _extensions;
    private int _folder, _page, _driveGeneration;
    private int? _selectAfterLoad;
    private bool _navBusy, _treeBusy, _closed, _descending = true;
    private string _view = "Home";
    private SortField _sort = SortField.Bytes;
    private GridLength _treeWidth = new(175), _mapHeight = new(0.62, GridUnitType.Star);
    private bool Binary => _settings.Value.BinaryUnits;
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public MainWindow(SettingsStore settings, string? initialPath = null)
    {
        _settings = settings;
        _filterTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
        _filterTimer.Tick += (_, _) => { _filterTimer.Stop(); RefreshView(); };
        InitializeComponent();
        Title = HelpTopics.ProductName;
        BuildText.Text = HelpTopics.Version;
        StoreStatus.Text = HelpTopics.DeploymentName(_settings.Mode);
        Map.ItemActivated += MapActivated;
        ApplyPreferences();
        RestoreWindow();
        SetNavigation("Home");
        Loaded += async (_, _) =>
        {
            await ReloadDrives();
            if (_settings.Notice != null) StatusText.Text = _settings.Notice;
            if (initialPath != null && !_closed) await StartScan(initialPath);
        };
    }

    private void SetNavigation(string selected)
    {
        _navBusy = true;
        bool ready = _scan != null;
        NavigationLink Link(string key, string title, string icon) =>
            new(key, title, (Geometry)FindResource(icon), ready || key == "Home");
        NavigationLink[] links = [Link("Home", "ホーム", "HomeIcon"), Link("Folder", "フォルダー分析", "MapIcon"),
            Link("Largest", "大容量ファイル", "RankIcon"), Link("Extensions", "拡張子別の集計", "TypeIcon"),
            Link("Search", "検索", "SearchIcon"), Link("Issues", "警告", "AlertIcon")];
        Nav.ItemsSource = links;
        Nav.SelectedItem = links.First(l => l.Key == selected);
        _navBusy = false;
        ChangeView(selected);
    }

    private void GoTo(string key)
    {
        if (_view == key) { RefreshView(); return; }
        Nav.SelectedItem = Nav.Items.OfType<NavigationLink>().First(l => l.Key == key);
    }

    private void NavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_navBusy && Nav.SelectedItem is NavigationLink link && link.Available) ChangeView(link.Key);
    }
    private void ChangeView(string key)
    {
        if (_view == "Folder" && key != "Folder")
        {
            if (TreeCol.Width.Value > 0) _treeWidth = TreeCol.Width;
            if (MapRow.Height.Value > 0) _mapHeight = MapRow.Height;
        }
        _view = key; _page = 0; _sort = SortField.Bytes; _descending = true;
        RefreshView();
    }

    private async Task ReloadDrives()
    {
        int generation = ++_driveGeneration;
        try
        {
            var volumes = await Task.Run(WindowsStorage.Volumes);
            if (_closed || generation != _driveGeneration) return;
            _volumes = volumes;
            RenderVolumes();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { StatusText.Text = "ドライブ情報を取得できませんでした。" + e.Message; }
    }
    private void RenderVolumes()
    {
        DriveList.ItemsSource = _volumes.Select(v => new VolumeRow(v, Binary)).ToList();
        var known = _volumes.Where(v => v.Ready && v.Total.HasValue && v.Free.HasValue).ToList();
        long total = known.Sum(v => v.Total!.Value), free = known.Sum(v => v.Free!.Value);
        double fraction = total > 0 ? (double)(total - free) / total : 0;
        HeroSize.Text = known.Count == 0 ? "—" : Display.Size(total - free, Binary);
        HeroFree.Text = "空き " + (known.Count == 0 ? "—" : Display.Size(free, Binary));
        HeroTotal.Text = "総容量 " + (known.Count == 0 ? "—" : Display.Size(total, Binary));
        HeroPercent.Text = total > 0 ? fraction.ToString("P0") : "—";
        HeroScope.Text = $"容量を取得できた {known.Count} 台の合計 · 現在のユーザーが使用できる領域";
        UsageArc.Data = Arc(fraction);
        DriveCount.Text = _volumes.Count.ToString() + " 台";
        DriveEmpty.Visibility = Show(_volumes.Count == 0);
    }
    private static Geometry? Arc(double fraction)
    {
        if (fraction <= 0) return null;
        if (fraction >= 1) return new EllipseGeometry(new Point(60, 60), 48, 48);
        double angle = fraction * Math.Tau;
        var end = new Point(60 + 48 * Math.Sin(angle), 60 - 48 * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = new(60, 12), IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new(48, 48), 0, fraction > .5, SweepDirection.Clockwise, true));
        return new PathGeometry([figure]);
    }

    private async void PickClick(object sender, RoutedEventArgs e)
    {
        if (_running != null) return;
        var picker = new OpenFolderDialog { Title = "分析するフォルダーを選択", Multiselect = false };
        if (picker.ShowDialog(this) == true) await StartScan(picker.FolderName);
    }
    private async void DriveClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VolumeRow row }) await StartScan(row.Volume.Root);
    }
    private async void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (_view == "Home") await ReloadDrives();
        else if (_scan != null) await StartScan(_scan.RootPath);
    }
    private void RecentClick(object sender, RoutedEventArgs e) => GoTo("Folder");
    internal async Task StartScan(string path)
    {
        if (_running != null || _closed) return;
        using var session = new CancellationTokenSource();
        _running = session;
        PickButton.IsEnabled = RefreshButton.IsEnabled = DriveList.IsEnabled = false;
        StopButton.IsEnabled = true; ScanBanner.Visibility = Visibility.Visible;
        ScanLine.Text = "標準スキャンを開始しています…"; ScanPath.Text = path;
        StatusText.Text = "読み取り専用で分析中";
        var progress = new Progress<ScanProgress>(p =>
        {
            if (_closed || _running != session) return;
            ScanLine.Text = $"ファイル {p.Files:N0} 件   ·   フォルダー {p.Folders:N0} 件   ·   警告 {p.Warnings:N0} 件   ·   {p.Elapsed:hh\\:mm\\:ss}";
            ScanPath.Text = p.Path;
        });
        try
        {
            var result = await Task.Run(() => new StandardScanner().Scan(path, progress, session.Token));
            if (_closed || _running != session) return;
            _scan = result; _folder = _page = 0; _back.Clear(); _forward.Clear();
            _marked = _activeBranch = null; _selectAfterLoad = null; _extensions = null;
            _tree = new(result, result.Root) { Expanded = true };
            _treeBusy = true; FolderTree.ItemsSource = new[] { _tree }; _tree.Selected = true; _activeBranch = _tree; _treeBusy = false;
            RecentCard.Visibility = Visibility.Visible; RecentPath.Text = result.RootPath;
            SetNavigation("Folder");
            StatusText.Text = $"{StatusName(result)}   ·   経過 {result.Elapsed:hh\\:mm\\:ss}   ·   警告 {result.WarningCount:N0} 件   ·   リンク等の対象外 {result.SkippedCount:N0} 件";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        {
            if (!_closed)
            {
                StatusText.Text = "分析を開始できませんでした。 " + e.Message;
                StatusText.ToolTip = StatusText.Text;
            }
        }
        finally
        {
            _running = null;
            if (!_closed) { ScanBanner.Visibility = Visibility.Collapsed; PickButton.IsEnabled = RefreshButton.IsEnabled = DriveList.IsEnabled = true; }
        }
    }

    private void StopClick(object sender, RoutedEventArgs e) => ConfirmStop(() =>
        MessageBox.Show(this, "スキャンを中止し、取得済みの項目を表示しますか？", "スキャンの中止",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);

    internal void ConfirmStop(Func<bool> confirm)
    {
        var scan = _running;
        if (scan == null || scan.IsCancellationRequested || !confirm() || _closed || _running != scan || scan.IsCancellationRequested)
            return;
        scan.Cancel();
        StopButton.IsEnabled = false;
        ScanPath.Text = "取得済みの項目を集計しています…";
    }
    private static string StatusName(ScanResult scan) => scan.Status switch
    {
        ScanStatus.Cancelled => "中止・部分結果", ScanStatus.Failed => "失敗",
        ScanStatus.Warnings => "完了（警告あり）", _ => "完了"
    };

    private async void RefreshView()
    {
        _query?.Cancel(); _query = null;
        bool home = _view == "Home", folder = _view == "Folder", search = _view == "Search";
        var scan = _scan;
        HomePage.Visibility = Show(home); ResultsPage.Visibility = Show(!home);
        PageTitle.Text = _view switch { "Folder" => "フォルダー分析", "Largest" => "大容量ファイル", "Extensions" => "拡張子別の集計",
            "Search" => "検索", "Issues" => "警告", _ => "ストレージの概要" };
        RefreshLabel.Text = home ? "再読み込み" : "再分析";
        System.Windows.Automation.AutomationProperties.SetName(RefreshButton, RefreshLabel.Text);
        if (home)
        {
            PageSub.Text = "分析するドライブまたはフォルダーを選択してください。";
            if (_scan == null && _running == null) StatusText.Text = _settings.Notice ?? "分析待機中";
            return;
        }
        if (scan == null) return;
        PageSub.Text = _view switch
        {
            "Largest" => $"分析対象全体の上位 {_settings.Value.RankLimit} 件  ·  {scan.RootPath}",
            "Extensions" => "ファイルを拡張子ごとに集計  ·  " + scan.RootPath,
            "Search" => "分析対象全体から条件に一致する項目を表示  ·  " + scan.RootPath,
            _ => scan.RootPath
        };
        PageSub.ToolTip = scan.RootPath;
        StatBytes.Text = scan.Root.SizeKnown ? Display.Size(scan.Root.Bytes, Binary) : "—";
        StatFiles.Text = scan.Root.Files.ToString("N0"); StatFolders.Text = scan.Root.Folders.ToString("N0");
        StatStatus.Text = StatusName(scan);
        FolderBar.Visibility = Show(folder); SearchBar.Visibility = Show(search);
        TreeCard.Visibility = TreeSplitter.Visibility = MapCard.Visibility = MapSplitter.Visibility = Show(folder);
        if (!folder || TreeCol.Width.Value == 0) TreeCol.Width = folder ? _treeWidth : new GridLength(0);
        TreeSplitCol.Width = new(folder ? 5 : 0);
        if (!folder || MapRow.Height.Value == 0) MapRow.Height = folder ? _mapHeight : new GridLength(0);
        MapSplitRow.Height = new(folder ? 5 : 0);
        FolderPath.Text = scan.GetPath(_folder); FolderPath.ToolTip = FolderPath.Text;
        Back.IsEnabled = _back.Count > 0; Forward.IsEnabled = _forward.Count > 0; Up.IsEnabled = _folder != 0;
        bool listing = folder || search || _view == "Largest";
        ListArea.Visibility = Show(listing); ExtensionPanel.Visibility = Show(_view == "Extensions"); IssuePanel.Visibility = Show(_view == "Issues");
        if (_view == "Issues")
        {
            IssueHeading.Text = $"警告 {scan.WarningCount:N0} 件   ·   リンク等の対象外 {scan.SkippedCount:N0} 件"
                + (scan.Issues.Count < scan.WarningCount ? $"   ·   先頭 {scan.Issues.Count:N0} 件を表示" : "");
            IssueGrid.ItemsSource = scan.Issues; return;
        }
        if (listing) { _rows = []; ItemGrid.ItemsSource = null; ListCount.Text = "一覧を準備しています…"; PrevPage.IsEnabled = NextPage.IsEnabled = false; }
        if (folder) Map.SetItems([], Binary);
        using var request = new CancellationTokenSource(); _query = request;
        var token = request.Token;
        try
        {
            if (_view == "Extensions")
            {
                var groups = _extensions ?? await Task.Run(() => Analysis.Extensions(scan, token), token);
                if (token.IsCancellationRequested || _closed) return;
                _extensions = groups;
                ExtensionGrid.ItemsSource = groups.Select(g => new ExtensionRow(g, scan.Root.Bytes, Binary)).ToList();
                return;
            }
            var query = new Query();
            if (search && !TryFilter(out query))
            {
                ListCount.Text = "最小・最大は0以上の数値で、最小が最大以下になるよう指定してください。";
                return;
            }
            var view = folder ? Listing.Folder : search ? Listing.Search : Listing.Largest;
            int parent = _folder, limit = _settings.Value.RankLimit;
            var field = _sort; bool descending = _descending;
            var data = await Task.Run(() =>
            {
                var nodes = Analysis.List(scan, view, parent, query, limit, field, descending, token);
                var tiles = folder ? Treemap.Items(scan, parent) : [];
                return (nodes, tiles);
            }, token);
            if (token.IsCancellationRequested || _closed) return;
            _rows = data.nodes;
            if (folder) Map.SetItems(data.tiles, Binary);
            if (_selectAfterLoad is int wanted)
            {
                int position = _rows.FindIndex(n => n.Id == wanted);
                if (position >= 0) _page = position / PageSize;
            }
            RenderPage(_selectAfterLoad); _selectAfterLoad = null;
        }
        catch (OperationCanceledException) { }
        catch (OverflowException) { if (!token.IsCancellationRequested) StatusText.Text = "合計容量が表示可能な範囲を超えました。"; }
        finally { if (_query == request) _query = null; }
    }

    private void RenderPage(int? selected = null)
    {
        if (_scan == null) return;
        _page = Math.Clamp(_page, 0, Math.Max(0, (_rows.Count - 1) / PageSize));
        var scope = _view == "Folder" ? _scan.Nodes[_folder] : _scan.Root;
        var display = _rows.Skip(_page * PageSize).Take(PageSize).Select(n => new NodeRow(_scan, n, scope.SizeKnown ? scope.Bytes : null, Binary)).ToList();
        ItemGrid.ItemsSource = display;
        foreach (var col in ItemGrid.Columns) col.SortDirection = col.SortMemberPath == _sort.ToString()
            ? (_descending ? ListSortDirection.Descending : ListSortDirection.Ascending) : null;
        PrevPage.IsEnabled = _page > 0; NextPage.IsEnabled = (_page + 1) * PageSize < _rows.Count;
        string relative = _view == "Folder" ? "この階層" : "分析全体";
        ListCount.Text = _rows.Count == 0 ? "該当する項目はありません" :
            $"{_rows.Count:N0} 件" + (_rows.Count > PageSize ? $"  ·  {_page * PageSize + 1:N0}–{_page * PageSize + display.Count:N0} 件を表示" : "")
            + $"  ·  占有率の基準は{relative}の判明分";
        if (selected.HasValue && display.FirstOrDefault(r => r.Id == selected.Value) is { } row)
        { ItemGrid.SelectedItem = row; ItemGrid.ScrollIntoView(row); }
    }

    private bool TryFilter(out Query query)
    {
        query = new();
        if (!TryMiB(MinInput.Text, true, out var min) || !TryMiB(MaxInput.Text, false, out var max) || min > max) return false;
        query = new(NameInput.Text, ExtInput.Text, min, max); return true;
    }
    private static bool TryMiB(string input, bool minimum, out long? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (!decimal.TryParse(input, NumberStyles.Number, CultureInfo.CurrentCulture, out var mib) ||
            mib < 0 || mib > (decimal)long.MaxValue / 1048576) return false;
        value = (long)(minimum ? decimal.Ceiling(mib * 1048576) : decimal.Floor(mib * 1048576));
        return true;
    }
    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_view != "Search") return;
        _page = 0; _filterTimer.Stop(); _filterTimer.Start();
    }
    private void ClearClick(object sender, RoutedEventArgs e) => NameInput.Text = ExtInput.Text = MinInput.Text = MaxInput.Text = "";
    private void PrevClick(object sender, RoutedEventArgs e) { _page--; RenderPage(); }
    private void NextClick(object sender, RoutedEventArgs e) { _page++; RenderPage(); }
    private void SortGrid(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!Enum.TryParse<SortField>(e.Column.SortMemberPath, out var field)) return;
        _descending = field == _sort ? !_descending : field is SortField.Bytes or SortField.Files or SortField.Modified;
        _sort = field; _page = 0; RefreshView();
    }

    private void NavigateFolder(int id, bool remember = true, int? select = null)
    {
        if (_scan == null || !_scan.Nodes[id].IsDirectory) return;
        if (remember && _folder != id) { _back.Push(_folder); _forward.Clear(); }
        _folder = id; _page = 0; _selectAfterLoad = select;
        if (_marked != null) { _marked.Marked = false; _marked = null; }
        if (_tree != null)
        {
            _treeBusy = true;
            var stack = new Stack<int>();
            for (var node = _scan.Nodes[id]; node.ParentId >= 0; node = _scan.Nodes[node.ParentId]) stack.Push(node.Id);
            var branch = _tree;
            foreach (var child in stack)
            {
                branch.Expanded = true;
                branch = branch.Children.First(b => b.Node.Id == child);
            }
            if (_activeBranch != null && _activeBranch != branch) _activeBranch.Selected = false;
            branch.Selected = true; _activeBranch = branch; _treeBusy = false;
        }
        GoTo("Folder");
    }
    private void TreeChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_treeBusy && _view == "Folder" && e.NewValue is FolderBranch branch && branch.Node.Id != _folder) NavigateFolder(branch.Node.Id);
    }
    private void BackClick(object sender, RoutedEventArgs e) { if (_back.TryPop(out int id)) { _forward.Push(_folder); NavigateFolder(id, false); } }
    private void ForwardClick(object sender, RoutedEventArgs e) { if (_forward.TryPop(out int id)) { _back.Push(_folder); NavigateFolder(id, false); } }
    private void UpClick(object sender, RoutedEventArgs e) { if (_scan != null && _folder != 0) NavigateFolder(_scan.Nodes[_folder].ParentId); }
    private void MapActivated(int id, bool open)
    {
        if (_scan == null) return;
        if (open && _scan.Nodes[id].IsDirectory) { NavigateFolder(id); return; }
        int index = _rows.FindIndex(n => n.Id == id);
        if (index >= 0) { _page = index / PageSize; RenderPage(id); }
    }
    private void RowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_view != "Folder") return;
        var row = ItemGrid.SelectedItem as NodeRow;
        Map.Select(row?.Id);
        if (_marked != null) _marked.Marked = false;
        _marked = row?.Folder == true ? _activeBranch?.Children.FirstOrDefault(b => b.Node.Id == row.Id) : null;
        if (_marked != null) _marked.Marked = true;
    }
    private void ExtensionDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!OnRow(ExtensionGrid, e.OriginalSource) || ExtensionGrid.SelectedItem is not ExtensionRow row) return;
        NameInput.Clear(); MinInput.Clear(); MaxInput.Clear();
        ExtInput.Text = row.Group.Extension.Length == 0 ? "." : row.Group.Extension;
        GoTo("Search");
    }
    private static bool OnRow(DataGrid grid, object source) => source is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow;
    private void RowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OnRow(ItemGrid, e.OriginalSource)) ActivateRow();
    }
    private void ActivateRow()
    {
        if (ItemGrid.SelectedItem is not NodeRow row) return;
        if (row.Folder) NavigateFolder(row.Id); else RunRowAction("open");
    }
    private void SelectRightRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ItemGrid, d) is DataGridRow row)
            ItemGrid.SelectedItem = row.Item;
        else ItemGrid.SelectedItem = null;
    }
    private void RowMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu) foreach (var entry in menu.Items.OfType<MenuItem>()) entry.IsEnabled = ItemGrid.SelectedItem != null;
    }
    private void RowAction(object sender, RoutedEventArgs e) { if (sender is MenuItem { Tag: string action }) RunRowAction(action); }
    private void RunRowAction(string action)
    {
        if (ItemGrid.SelectedItem is not NodeRow row) return;
        try
        {
            switch (action)
            {
                case "parent": NavigateFolder(row.Node.ParentId, select: row.Id); break;
                case "copy": Clipboard.SetText(row.Path); StatusText.Text = "パスをコピーしました。"; break;
                default:
                    if (!File.Exists(row.Path) && !Directory.Exists(row.Path)) throw new IOException("対象が見つかりません。再分析して現在の状態を確認してください。");
                    if (action == "properties") ShellActions.Properties(row.Path, new WindowInteropHelper(this).Handle);
                    else if (action == "reveal") ShellActions.Reveal(row.Path);
                    else ShellActions.Open(row.Path);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        { MessageBox.Show(this, ex.Message, "操作を完了できませんでした", MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void ManualClick(object sender, RoutedEventArgs e) => HelpTopics.ShowManual(this);

    private void BugReportClick(object sender, RoutedEventArgs e) =>
        new FeedbackWindow(this, isBug: true, _settings.Mode).ShowDialog();

    private void FeedbackClick(object sender, RoutedEventArgs e) =>
        new FeedbackWindow(this, isBug: false, _settings.Mode).ShowDialog();

    private void UpdateClick(object sender, RoutedEventArgs e) => HelpTopics.ShowUpdates(this, _settings.Mode);

    private void AboutClick(object sender, RoutedEventArgs e) => HelpTopics.ShowAbout(this, _settings.Mode);

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        if (new SettingsWindow(_settings) { Owner = this }.ShowDialog() != true) return;
        _settings.Save(); ApplyPreferences(); RenderVolumes(); RefreshView();
        StatusText.Text = _settings.Notice ?? "設定を保存しました。";
    }
    private void ApplyPreferences()
    {
        ExtColumn.Visibility = Show(_settings.Value.ShowExtension);
        DateColumn.Visibility = Show(_settings.Value.ShowModified);
        FilesColumn.Visibility = Show(_settings.Value.ShowFiles);
    }
    private void RestoreWindow()
    {
        var p = _settings.Value; var work = SystemParameters.WorkArea;
        Width = Math.Clamp(p.Width, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(p.Height, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        if (p.Left is double x && p.Top is double y &&
            new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)
                .Contains(new Point(x + 60, y + 15)))
        { WindowStartupLocation = WindowStartupLocation.Manual; Left = x; Top = y; }
        else { Width = Math.Min(Width, work.Width); Height = Math.Min(Height, work.Height); }
        if (p.Maximized) WindowState = WindowState.Maximized;
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        _closed = true; _running?.Cancel(); _query?.Cancel(); _filterTimer.Stop();
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (!bounds.IsEmpty && double.IsFinite(bounds.Left) && double.IsFinite(bounds.Top))
        {
            var p = _settings.Value; p.Left = bounds.Left; p.Top = bounds.Top;
            p.Width = bounds.Width; p.Height = bounds.Height; p.Maximized = WindowState == WindowState.Maximized;
            _settings.Save();
        }
    }
    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers; var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (mods == ModifierKeys.None && key == Key.F1 && !e.IsRepeat) ManualClick(this, e);
        else if (mods == ModifierKeys.Control && key == Key.O && PickButton.IsEnabled) PickClick(this, e);
        else if (mods == ModifierKeys.Control && key == Key.F && _scan != null) { GoTo("Search"); NameInput.Focus(); }
        else if (key == Key.F5 && RefreshButton.IsEnabled) RefreshClick(this, e);
        else if (key == Key.Escape && _running != null) StopClick(this, e);
        else if (ItemGrid.IsKeyboardFocusWithin && mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C) RunRowAction("copy");
        else if (ItemGrid.IsKeyboardFocusWithin && mods == ModifierKeys.Alt && key == Key.Enter) RunRowAction("properties");
        else if (ItemGrid.IsKeyboardFocusWithin && mods == ModifierKeys.None && key == Key.Enter) ActivateRow();
        else return;
        e.Handled = true;
    }
}
