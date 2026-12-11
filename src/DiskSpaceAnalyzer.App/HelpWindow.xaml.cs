using System.ComponentModel;
using System.Windows;

namespace DiskSpaceAnalyzer.App;

public partial class HelpWindow : Window
{
    private readonly Action<Window>? _action;

    internal HelpWindow(Window owner, string title, string text, string? actionLabel = null, Action<Window>? action = null)
    {
        _action = action;
        InitializeComponent();
        Owner = owner;
        Title = $"{title} · {HelpTopics.ProductName}";
        Heading.Text = title;
        SetBody(text);
        if (action != null)
        {
            ActionButton.Content = actionLabel;
            ActionButton.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => CloseButton.Focus();
    }

    internal void SetBody(string text) => Body.Text = text;

    private void ActionClick(object sender, RoutedEventArgs e)
    {
        ActionStatus.Visibility = Visibility.Collapsed;
        try
        {
            _action?.Invoke(this);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ActionStatus.Text = "操作を完了できませんでした。既定のブラウザーの設定を確認して、もう一度お試しください。";
            ActionStatus.Visibility = Visibility.Visible;
        }
    }
}
