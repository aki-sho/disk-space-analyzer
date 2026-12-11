using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace DiskSpaceAnalyzer.App;

internal static class HelpTopics
{
    private const string Repository = "https://github.com/aki-sho/disk-space-analyzer";
    private static readonly Assembly AppAssembly = typeof(HelpTopics).Assembly;

    internal static string ProductName { get; } = AppAssembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    internal static string Version { get; } = "v" + AppAssembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal static string DeploymentName(string mode) => mode switch
    {
        "Portable" => "ポータブル版",
        "SingleExe" => "単体EXE版",
        "Store" => "Microsoft Store 版",
        _ => "インストーラー版"
    };

    internal static void ShowManual(Window owner) => ShowText(owner, "操作マニュアル", "Manual.txt");

    internal static void ShowNotices(Window owner) => ShowText(owner, "ライブラリのライセンス", "Notices.txt");

    internal static void ShowPrivacy(Window owner) => ShowText(owner, "プライバシーポリシー", "Privacy.txt");

    private static void ShowLicense(Window owner)
    {
        string terms = string.Join("\n\n", ReadResource("ProductLicense.txt"), ReadResource("EULA.txt"), ReadResource("ThirdParty.txt"));
        new HelpWindow(owner, "利用条件とライセンス", terms, "第三者ライセンス本文", ShowNotices)
            { Width = 680, Height = 480 }.ShowDialog();
    }

    internal static void ShowAbout(Window owner, string mode) => new HelpWindow(owner, "バージョン情報",
        $"{ProductName}\nバージョン  {Version}\n配布形式  {DeploymentName(mode)}\n\n"
        + "本体の利用条件と同梱ライブラリのライセンスを確認できます。",
        "ライセンスを表示", ShowLicense).ShowDialog();

    internal static void ShowUpdates(Window owner, string mode)
    {
        const string title = "アップデートの確認";
        string current = $"現在のバージョン  {Version}\n\n";
        if (mode == "Store")
        {
            new HelpWindow(owner, title, current + "Microsoft Store のライブラリからこのアプリの更新を確認できます。",
                "Microsoft Store を開く", _ => ShellActions.Open("ms-windows-store:")).ShowDialog();
            return;
        }
        using var closed = new CancellationTokenSource();
        var window = new HelpWindow(owner, title, current + "GitHub で確認しています…",
            "GitHub の配布ページを開く", _ => ShellActions.Open(Repository + "/releases"));
        window.Closed += (_, _) => closed.Cancel();
        window.Loaded += async (_, _) =>
        {
            try
            {
                string result = await ReleaseClient.CheckAsync(Version, closed.Token);
                if (!closed.IsCancellationRequested) window.SetBody(current + result);
            }
            catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
        };
        window.ShowDialog();
    }

    internal static string ReportEnvironment(string mode) =>
        $"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture}) / {DeploymentName(mode)}";

    private static void ShowText(Window owner, string title, string resource) =>
        new HelpWindow(owner, title, ReadResource(resource)) { Width = 680, Height = 480 }.ShowDialog();

    private static string ReadResource(string resource)
    {
        using var stream = AppAssembly.GetManifestResourceStream($"DiskSpaceAnalyzer.App.Resources.{resource}")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
