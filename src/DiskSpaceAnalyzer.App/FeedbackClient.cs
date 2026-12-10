using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace DiskSpaceAnalyzer.App;

internal sealed record FeedbackReport(string SoftwareName, string Type, string Category, string Version, string Environment, string Message);

internal sealed class FeedbackClient(Uri? endpoint, HttpClient http)
{
    private const string ConfigurationUrl = "https://raw.githubusercontent.com/aki-sho/disk-space-analyzer/main/feedback/endpoint.json";
    private static readonly HttpClient SharedHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(22),
        MaxResponseContentBufferSize = 4096
    };

    internal static FeedbackClient Create()
    {
        var configured = System.Environment.GetEnvironmentVariable("DISKSPACEANALYZER_FEEDBACK_URL");
        return new(ParseEndpoint(configured), SharedHttp);
    }

    internal static Uri? ParseEndpoint(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 ? uri : null;

    // A null result means the server has accepted the report for delivery.
    internal async Task<string?> SendAsync(FeedbackReport report, CancellationToken cancellationToken)
    {
        try
        {
            var destination = endpoint ?? await ResolveEndpointAsync(cancellationToken);
            if (destination == null) return "通知サービスの公開設定が完了していないため、現在は送信できません。";
            using var request = new HttpRequestMessage(HttpMethod.Post, destination) { Content = JsonContent.Create(report) };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.StatusCode switch
            {
                HttpStatusCode.NoContent => null,
                HttpStatusCode.TooManyRequests => "送信回数の上限に達しました。時間をおいて再試行してください。",
                HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => "入力内容を確認して、もう一度お試しください。",
                HttpStatusCode.ServiceUnavailable => "通知サービスが送信を確認できませんでした。時間をおいて再試行してください。",
                _ => "通知サービスで送信を完了できませんでした。時間をおいて再試行してください。"
            };
        }
        catch (HttpRequestException)
        {
            return "送信結果を確認できませんでした。ネットワークの接続状況を確認してください。";
        }
        catch (JsonException)
        {
            return "通知サービスの接続先を取得できませんでした。時間をおいて再試行してください。";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "時間内に送信結果を確認できませんでした。";
        }
    }

    private async Task<Uri?> ResolveEndpointAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ConfigurationUrl);
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("url", out var url))
            throw new JsonException();
        if (url.ValueKind == JsonValueKind.Null) return null;
        return url.ValueKind == JsonValueKind.String && ParseEndpoint(url.GetString()) is { } valid ? valid : throw new JsonException();
    }
}
