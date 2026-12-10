using System.Windows;

namespace DiskSpaceAnalyzer.App;

public partial class FeedbackWindow : Window
{
    private readonly FeedbackClient _client;
    private readonly string _type;
    private readonly string _environment;
    private CancellationTokenSource? _sending;

    internal FeedbackWindow(Window owner, bool isBug, string mode, FeedbackClient? client = null)
    {
        InitializeComponent();
        Owner = owner;
        _client = client ?? FeedbackClient.Create();
        _type = isBug ? "bug" : "feedback";
        _environment = HelpTopics.ReportEnvironment(mode);
        string title = isBug ? "不具合報告" : "ご意見・ご要望";
        Title = $"{title} · Disk Space Analyzer";
        Heading.Text = title;
        ContentLabel.Content = isBug ? "症状と再現手順（4,000文字まで）" : "ご意見・ご要望の内容（4,000文字まで）";
        Details.Text = $"送信情報  {HelpTopics.Version} / {_environment}\n報告日時と入力内容を添えて送信します。";
        Status.Text = "個人情報やファイルの保存場所の記載はご遠慮ください。";
        Loaded += (_, _) => MessageInput.Focus();
    }

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        if (_sending != null || !SendButton.IsEnabled) return;
        string message = MessageInput.Text.Trim();
        if (message.Length == 0)
        {
            Status.Text = "送信する内容を入力してください。";
            MessageInput.Focus();
            return;
        }

        using var sending = new CancellationTokenSource();
        _sending = sending;
        MessageInput.IsReadOnly = true;
        SendButton.IsEnabled = false;
        Status.Text = "送信中です…";
        try
        {
            string? error = await _client.SendAsync(new(_type, HelpTopics.Version, _environment, message), sending.Token);
            if (sending.IsCancellationRequested) return;
            Status.Text = error ?? "送信しました。";
            MessageInput.IsReadOnly = error == null;
            SendButton.IsEnabled = error != null;
        }
        catch (OperationCanceledException) when (sending.IsCancellationRequested) { }
        finally
        {
            _sending = null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _sending?.Cancel();
        base.OnClosed(e);
    }
}
