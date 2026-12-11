using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiskSpaceAnalyzer.App;

namespace DiskSpaceAnalyzer.Checks;

internal static class UiChecks
{
    internal static void Run(string run, string output)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("pack://application:,,,/DiskSpaceAnalyzer;component/Resources/Styles.xaml") });
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var settings = new SettingsStore("Portable", run, Path.Combine(run, "profile"));
        settings.Value.Width = 1280; settings.Value.Height = 720;
        var home = new MainWindow(settings);
        home.Show();
        Program.Require(home.Title == "NX Disk Space Analyzer", "main window uses the renamed product title");
        Wait(() => Find<TextBlock>(home, "HeroSize").Text.Length > 0, "home drive information");
        Program.Require(Find<TextBlock>(home, "PageTitle").Text == "ストレージの概要" && Find<ItemsControl>(home, "DriveList").Items.Count > 0, "home loads live local drives");
        Capture(home, Path.Combine(output, "home.png"));
        CheckHelp(home, output);
        home.Close();

        string fixture = Path.Combine(run, "制作データ");
        var groups = new (string Name, string File, int Bytes)[] { ("動画素材", "収録.mp4", 56000), ("写真", "風景.jpg", 32000),
            ("プロジェクト", "design.psd", 24000), ("音声", "収録.wav", 16000), ("資料", "手順.pdf", 12000), ("バックアップ", "archive.zip", 8000) };
        foreach (var g in groups) Program.FileOfSize(Path.Combine(fixture, g.Name), g.File, g.Bytes);
        for (int i = 0; i < 266; i++) Program.FileOfSize(Path.Combine(fixture, "資料"), $"短報-{i:D3}.txt", i);
        var window = new MainWindow(settings, fixture);
        window.Show();
        var grid = Find<DataGrid>(window, "ItemGrid");
        var nav = Find<ListBox>(window, "Nav");
        void To(string key) => nav.SelectedItem = nav.Items.OfType<NavigationLink>().Single(n => n.Key == key);
        Wait(() => grid.Items.Count == groups.Length, "startup scan result");
        Program.Require(Find<TextBlock>(window, "StatFiles").Text == "272", "startup folder scan populates the dashboard");
        Capture(window, Path.Combine(output, "analysis.png"));
        var scanning = window.StartScan(fixture);
        Program.Require(!scanning.IsCompleted, "scan is pending when the stop confirmation opens");
        window.ConfirmStop(() =>
        {
            Wait(() => scanning.IsCompleted, "scan finishes while the stop dialog is open");
            return true;
        });
        Program.Require(scanning.IsCompletedSuccessfully && Find<Button>(window, "PickButton").IsEnabled,
            "confirming after a completed scan leaves the window usable");
        Wait(() => grid.Items.Count == groups.Length, "analysis after a completed stop confirmation");
        var map = Find<TreemapView>(window, "Map");
        var mapPeer = UIElementAutomationPeer.CreatePeerForElement(map);
        Program.Require(map.Focusable && map.HandleKey(Key.Home) && mapPeer.GetName().Contains("動画素材")
            && mapPeer.GetHelpText().Contains("矢印キー"), "treemap selection is keyboard operable and exposed to UI Automation");
        Program.Require(map.HandleKey(Key.Enter), "Enter opens a selected treemap folder");
        Wait(() => Find<TextBlock>(window, "FolderPath").Text.EndsWith("動画素材"), "treemap keyboard activation navigates");
        Find<Button>(window, "Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => grid.Items.Count == groups.Length, "keyboard navigation returns to analysis root");
        var tree = Find<TreeView>(window, "FolderTree");
        var branch = (FolderBranch)tree.Items[0];
        branch.Children.Single(c => c.Name == "資料").Selected = true;
        Wait(() => grid.Items.Count == 250 && Find<TextBlock>(window, "FolderPath").Text.EndsWith("資料"), "tree selects a folder");
        Find<Button>(window, "NextPage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Program.Require(grid.Items.Count == 17, "paging covers a directory with over 250 entries");
        Find<Button>(window, "Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => grid.Items.Count == groups.Length, "back to root");
        Program.Require(Find<TextBlock>(window, "FolderPath").Text == fixture, "tree and back navigation agree");
        To("Largest");
        Wait(() => grid.Items.Count == 100, "largest list");
        Program.Require(((NodeRow)grid.Items[0]).Name == "収録.mp4", "largest list uses files across subdirectories");
        To("Extensions");
        Wait(() => Find<DataGrid>(window, "ExtensionGrid").Items.Count == 7, "extension groups");
        To("Search"); Find<TextBox>(window, "NameInput").Text = "収録"; Find<TextBox>(window, "ExtInput").Text = "WAV";
        Wait(() => grid.Items.Count == 1 && ((NodeRow)grid.Items[0]).Name == "収録.wav", "search filters combined");
        Find<TextBox>(window, "MinInput").Text = "5";
        Wait(() => grid.Items.Count == 0 && Find<TextBlock>(window, "ListCount").Text.Contains("該当"), "size filter excludes small file");
        Find<TextBox>(window, "MaxInput").Text = "1";
        Wait(() => Find<TextBlock>(window, "ListCount").Text.Contains("最小・最大"), "invalid range feedback");
        To("Issues");
        Program.Require(Find<TextBlock>(window, "IssueHeading").Text.Contains("警告 0 件"), "warning page reflects the current scan");
        var dialog = new SettingsWindow(settings) { Owner = window };
        dialog.Dispatcher.BeginInvoke(() =>
        {
            Find<ComboBox>(dialog, "Units").SelectedIndex = 1;
            var save = FindButton(dialog, "保存") ?? throw new Exception("Save button not found");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, DispatcherPriority.ApplicationIdle);
        Program.Require(dialog.ShowDialog() == true && settings.Value.BinaryUnits, "settings dialog saves IEC units");
        window.Close();
        var invalid = new MainWindow(settings, "--ui");
        invalid.Show();
        Wait(() => Find<TextBlock>(invalid, "StatusText").Text.StartsWith("分析を開始できませんでした。"), "invalid startup path produces inline feedback");
        Program.Require(app.Windows.Count == 1 && invalid.IsEnabled && Find<Button>(invalid, "PickButton").IsEnabled, "invalid input leaves the home window usable");
        invalid.Close(); app.Shutdown();
    }

    private static void CheckHelp(MainWindow owner, string output)
    {
        var menu = Find<MenuItem>(owner, "HelpMenu");
        double width = owner.Width, height = owner.Height;
        owner.Width = owner.MinWidth;
        owner.Height = owner.MinHeight;
        owner.UpdateLayout();
        var viewport = Find<ScrollViewer>(owner, "LayoutViewport");
        Wait(() => viewport.ScrollableWidth > 0 && viewport.ScrollableHeight > 0, "compact window exposes both scroll axes");
        menu.BringIntoView();
        Wait(() => menu.ActualWidth > 60 && menu.TranslatePoint(new Point(menu.ActualWidth, 0), owner).X < owner.ActualWidth,
            "help menu can be reached at minimum window size");
        viewport.ScrollToBottom();
        Wait(() => viewport.VerticalOffset == viewport.ScrollableHeight, "compact window reaches the bottom of the layout");
        Capture(owner, Path.Combine(output, "home-compact.png"));
        viewport.ScrollToHome();
        Program.Require(menu.Items.OfType<MenuItem>().Select(item => (string)item.Header).SequenceEqual(
            new[] { "操作マニュアル", "不具合報告", "ご意見・ご要望", "アップデートの確認", "バージョン情報" }), "five help entries appear in order");
        owner.Width = width;
        owner.Height = height;

        Open(Find<MenuItem>(owner, "ManualMenuItem"), dialog =>
        {
            string manual = Find<TextBox>(dialog, "Body").Text;
            Program.Require(manual.Contains("分析を始める") && manual.Contains("F1"), "built-in manual is available offline");
            Capture(dialog, Path.Combine(output, "help-manual.png"));
        });
        Open(Find<MenuItem>(owner, "UpdateMenuItem"), dialog =>
        {
            Program.Require(Find<TextBox>(dialog, "Body").Text.Contains(HelpTopics.Version) &&
                Equals(Find<Button>(dialog, "ActionButton").Content, "GitHub の配布ページを開く"), "update dialog displays current version and releases link");
        });
        Open(Find<MenuItem>(owner, "AboutMenuItem"), dialog =>
        {
            Program.Require(Find<TextBox>(dialog, "Body").Text.Contains(HelpTopics.Version), "about uses the running assembly version");
            Capture(dialog, Path.Combine(output, "help-about.png"));
            WithDialog(dialog, () => Click(Find<Button>(dialog, "ActionButton")), terms =>
            {
                Program.Require(Find<TextBox>(terms, "Body").Text.Contains("Copyright (c) 2026 aki-sho"), "about opens the embedded product license");
                WithDialog(terms, () => Click(Find<Button>(terms, "ActionButton")), notices =>
                    Program.Require(Find<TextBox>(notices, "Body").Text.Contains("The MIT License"), "license dialog opens embedded third-party notices"));
            });
        });
        Open(Find<MenuItem>(owner, "BugMenuItem"), dialog => CheckCategories(dialog, "不具合報告",
            ["未選択", "起動・終了時の不具合", "機能・処理の不具合", "画面表示の不具合", "操作時の不具合",
                "動作遅延・フリーズ", "強制終了・クラッシュ", "インストール・アップデート", "その他"]));
        Open(Find<MenuItem>(owner, "FeedbackMenuItem"), dialog => CheckCategories(dialog, "ご意見・ご要望",
            ["未選択", "新機能の追加", "既存機能の改善", "画面デザインの改善", "操作性の改善",
                "処理速度・性能の改善", "対応環境の拡充", "操作マニュアルの改善", "その他"]));

        var handler = new FeedbackHandler();
        using var client = new HttpClient(handler);
        var feedback = new FeedbackWindow(owner, isBug: true, "Portable", new FeedbackClient(null, client));
        WithDialog(owner, () => feedback.ShowDialog(), dialog =>
        {
            var send = Find<Button>(dialog, "SendButton");
            var input = Find<TextBox>(dialog, "MessageInput");
            var status = Find<TextBlock>(dialog, "Status");
            var categories = Find<ComboBox>(dialog, "CategoryInput");
            WithDialog(dialog, () => Click(Find<Button>(dialog, "PrivacyButton")), privacy =>
                Program.Require(Find<TextBox>(privacy, "Body").Text.Contains("https://github.com/aki-sho/disk-space-analyzer/issues"),
                    "feedback form opens the offline privacy policy"));
            Click(send);
            Program.Require(!send.IsEnabled && handler.Posts == 0, "empty report stays local");
            input.Text = "起動時に表示がずれます。";
            Program.Require(!send.IsEnabled, "text alone cannot be submitted");
            categories.SelectedItem = "画面表示の不具合";
            Program.Require(send.IsEnabled, "valid classification and details enable Send");
            Click(send);
            Wait(() => handler.Posts == 1, "client fetches the public endpoint and submits a report");
            Click(send);
            Program.Require(!send.IsEnabled && !categories.IsEnabled && input.IsReadOnly && handler.Posts == 1,
                "sending locks the controls and prevents duplicate submissions");
            handler.FirstResult.SetResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            Wait(() => status.Text.Contains("上限"), "rate limit appears in the report form");
            Program.Require(send.IsEnabled && categories.IsEnabled && Equals(categories.SelectedItem, "画面表示の不具合")
                && input.Text == "起動時に表示がずれます。" && !input.IsReadOnly, "failed report preserves classification and editable details for retry");
            Capture(dialog, Path.Combine(output, "feedback-error.png"));
            Click(send);
            Wait(() => status.Text == "送信しました。", "successful report is acknowledged");
            Program.Require(input.IsReadOnly && !categories.IsEnabled && !send.IsEnabled && handler.Posts == 2 &&
                Equals(Find<Button>(dialog, "CancelButton").Content, "閉じる"), "successful report can only be closed");
        });

        void Open(MenuItem item, Action<Window> check) => WithDialog(owner, () => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), check);
    }

    private static void CheckCategories(Window dialog, string title, string[] expectedCategories)
    {
        var categories = Find<ComboBox>(dialog, "CategoryInput");
        var input = Find<TextBox>(dialog, "MessageInput");
        var send = Find<Button>(dialog, "SendButton");
        Program.Require(Find<TextBlock>(dialog, "Heading").Text == title && categories.Items.Cast<string>().SequenceEqual(expectedCategories),
            $"{title} opens with the required categories in order");
        Program.Require(categories.SelectedIndex == 0 && !send.IsEnabled && Equals(Find<Button>(dialog, "CancelButton").Content, "キャンセル"),
            $"{title} starts unselected with Send disabled");
        categories.SelectedIndex = 1;
        input.Text = " \t\r\n 　";
        Program.Require(!send.IsEnabled, $"{title} requires details beyond whitespace");
        dialog.Width = dialog.MinWidth;
        dialog.Height = dialog.MinHeight;
        dialog.UpdateLayout();
        Point sendEdge = send.TranslatePoint(new Point(send.ActualWidth, send.ActualHeight), dialog);
        Program.Require(input.ActualHeight > 70 && categories.ActualWidth > 300 &&
            sendEdge.X <= dialog.ActualWidth && sendEdge.Y <= dialog.ActualHeight,
            $"{title} fits at minimum window size");
    }

    private static void WithDialog(Window owner, Action open, Action<Window> check)
    {
        owner.Dispatcher.BeginInvoke(() =>
        {
            var dialog = Application.Current.Windows.OfType<Window>().Single(window => window.Owner == owner);
            try { check(dialog); }
            finally { dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        open();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class FeedbackHandler : HttpMessageHandler
    {
        internal int Posts { get; private set; }
        internal TaskCompletionSource<HttpResponseMessage> FirstResult { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                Program.Require(request.RequestUri!.Host == "raw.githubusercontent.com" && request.Content == null,
                    "configuration request does not contain report fields");
                return new(HttpStatusCode.OK) { Content = new StringContent("{\"url\":\"https://support.example/api/feedback\"}") };
            }
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var report = json.RootElement;
            Program.Require(report.EnumerateObject().Count() == 6 && report.GetProperty("type").GetString() == "bug" &&
                report.GetProperty("softwareName").GetString() == HelpTopics.ProductName && report.GetProperty("category").GetString() == "画面表示の不具合" &&
                report.GetProperty("version").GetString() == HelpTopics.Version && report.GetProperty("environment").GetString()!.Contains("ポータブル版") &&
                report.GetProperty("message").GetString() == "起動時に表示がずれます。", "report POST sends only the documented data");
            return ++Posts == 1 ? await FirstResult.Task.WaitAsync(cancellationToken) : new(HttpStatusCode.NoContent);
        }
    }

    private static T Find<T>(FrameworkElement parent, string name) where T : FrameworkElement => (T)parent.FindName(name);
    private static Button? FindButton(DependencyObject element, string text)
    {
        if (element is Button button && Equals(button.Content, text)) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindButton(VisualTreeHelper.GetChild(element, i), text) is { } found) return found;
        return null;
    }
    private static void Wait(Func<bool> condition, string description)
    {
        var timeout = Stopwatch.StartNew();
        while (!condition())
        {
            if (timeout.Elapsed.TotalSeconds > 15) throw new TimeoutException(description);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(12);
        }
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Program.Require(true, description);
    }
    private static void Capture(Window window, string file)
    {
        var element = (FrameworkElement)window.Content; element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        var bounds = new Rect(element.RenderSize);
        using (var canvas = drawing.RenderOpen())
        {
            canvas.DrawRectangle(window.Background, null, bounds);
            canvas.DrawRectangle(new VisualBrush(element) { Viewbox = bounds, ViewboxUnits = BrushMappingMode.Absolute }, null, bounds);
        }
        bitmap.Render(drawing);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file); png.Save(stream);
    }
}
