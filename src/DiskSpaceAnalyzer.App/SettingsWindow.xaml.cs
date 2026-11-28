using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace DiskSpaceAnalyzer.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    public SettingsWindow(SettingsStore store)
    {
        _store = store; InitializeComponent();
        Units.SelectedIndex = store.Value.BinaryUnits ? 1 : 0;
        Ranks.ItemsSource = new[] { 50, 100, 250, 500 }; Ranks.SelectedItem = store.Value.RankLimit;
        Extension.IsChecked = store.Value.ShowExtension; Modified.IsChecked = store.Value.ShowModified; Files.IsChecked = store.Value.ShowFiles;
        Location.Text = store.Root; Notice.Text = store.Notice;
        Notice.Visibility = store.Notice == null ? Visibility.Collapsed : Visibility.Visible;
    }
    private void SaveClick(object sender, RoutedEventArgs e)
    {
        var p = _store.Value; p.BinaryUnits = Units.SelectedIndex == 1; p.RankLimit = (int)Ranks.SelectedItem;
        p.ShowExtension = Extension.IsChecked == true; p.ShowModified = Modified.IsChecked == true; p.ShowFiles = Files.IsChecked == true;
        DialogResult = true;
    }
    private void NoticesClick(object sender, RoutedEventArgs e)
    {
        using var stream = typeof(SettingsWindow).Assembly.GetManifestResourceStream("DiskSpaceAnalyzer.App.Resources.Notices.txt")!;
        using var reader = new StreamReader(stream);
        var box = new TextBox { Text = reader.ReadToEnd(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12), VerticalContentAlignment = VerticalAlignment.Top };
        new Window { Title = "ライセンス · Disk Space Analyzer", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 620, Height = 440, Content = box, FontFamily = FontFamily }.ShowDialog();
    }
}
