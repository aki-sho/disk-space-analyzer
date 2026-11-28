using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        Wait(() => Find<TextBlock>(home, "HeroSize").Text.Length > 0, "home drive information");
        Program.Require(Find<TextBlock>(home, "PageTitle").Text == "ストレージの概要" && Find<ItemsControl>(home, "DriveList").Items.Count > 0, "home loads live local drives");
        Capture(home, Path.Combine(output, "home.png"));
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
        bitmap.Render(element);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file); png.Save(stream);
    }
}
