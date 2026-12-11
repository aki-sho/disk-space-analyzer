using System.Windows;

namespace DiskSpaceAnalyzer.App;

public partial class FeedbackWindow : Window
{
    private static readonly string[] BugCategories =
    [
        "未選択", "起動・終了時の不具合", "機能・処理の不具合", "画面表示の不具合", "操作時の不具合",
        "動作遅延・フリーズ", "強制終了・クラッシュ", "インストール・アップデート", "その他"
    ];

    private static readonly string[] FeedbackCategories =
    [
        "未選択", "新機能の追加", "既存機能の改善", "画面デザインの改善", "操作性の改善",
        "処理速度・性能の改善", "対応環境の拡充", "操作マニュアルの改善", "その他"
    ];

    private readonly FeedbackClient _client;
    private readonly string _type;
    private readonly string _environment;
    private CancellationTokenSource? _sending;
    private bool _sent;

    internal FeedbackWindow(Window owner, bool isBug, string mode, FeedbackClient? client = null)
    {
        InitializeComponent();
        Owner = owner;
        _client = client ?? FeedbackClient.Create();
        _type = isBug ? "bug" : "feedback";
        _environment = HelpTopics.ReportEnvironment(mode);
        string title = isBug ? "不具合報告" : "ご意見・ご要望";
        Title = $"{title} · {HelpTopics.ProductName}";
        Heading.Text = title;
        CategoryLabel.Content = isBug ? "不具合の分類（必須）" : "ご意見・ご要望の分類（必須）";
        ContentLabel.Content = isBug ? "不具合の詳細（必須・4,000文字まで）" : "ご意見・ご要望の詳細（必須・4,000文字まで）";
        Details.Text = $"ソフトウェア名  {HelpTopics.ProductName}\nバージョン  {HelpTopics.Version}\n利用環境  {_environment}";
        CategoryInput.ItemsSource = isBug ? BugCategories : FeedbackCategories;
        CategoryInput.SelectedIndex = 0;
        Status.Text = "個人情報やファイルの保存場所の記載はご遠慮ください。";
        CategoryInput.SelectionChanged += (_, _) => UpdateInputState();
        MessageInput.TextChanged += (_, _) => UpdateInputState();
        Loaded += (_, _) => CategoryInput.Focus();
    }

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        if (!SendButton.IsEnabled || CategoryInput.SelectedItem is not string category) return;
        var report = new FeedbackReport(HelpTopics.ProductName, _type, category, HelpTopics.Version, _environment, MessageInput.Text.Trim());

        using var sending = new CancellationTokenSource();
        _sending = sending;
        UpdateInputState();
        Status.Text = "送信中です…";
        try
        {
            string? error = await _client.SendAsync(report, sending.Token);
            if (sending.IsCancellationRequested) return;
            _sent = error == null;
            Status.Text = error ?? "送信しました。";
            if (_sent) CancelButton.Content = "閉じる";
        }
        catch (OperationCanceledException) when (sending.IsCancellationRequested) { }
        finally
        {
            _sending = null;
            if (!sending.IsCancellationRequested) UpdateInputState();
        }
    }

    private void UpdateInputState()
    {
        bool editable = !_sent && _sending == null;
        CategoryInput.IsEnabled = editable;
        MessageInput.IsReadOnly = !editable;
        SendButton.IsEnabled = editable && CategoryInput.SelectedIndex > 0 && !string.IsNullOrWhiteSpace(MessageInput.Text);
    }

    private void PrivacyClick(object sender, RoutedEventArgs e) => HelpTopics.ShowPrivacy(this);

    protected override void OnClosed(EventArgs e)
    {
        _sending?.Cancel();
        base.OnClosed(e);
    }
}
