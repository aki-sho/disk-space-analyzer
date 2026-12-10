using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiskSpaceAnalyzer.App;

internal static class ReleaseClient
{
    private const string Releases = "https://api.github.com/repos/aki-sho/disk-space-analyzer/releases?per_page=30";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static async Task<string> CheckAsync(string currentTag, CancellationToken cancellationToken)
    {
        if (ReleaseVersion.Parse(currentTag) is not { } current) return "現在のバージョンを比較できませんでした。";
        using var request = new HttpRequestMessage(HttpMethod.Get, Releases);
        request.Headers.UserAgent.ParseAdd("DiskSpaceAnalyzer");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        try
        {
            using var response = await Http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var releases = await response.Content.ReadFromJsonAsync<Release[]>(cancellationToken);
            return Describe(current, releases ?? []);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return "配布情報を取得できませんでした。接続を確認するか、GitHub の配布ページをご確認ください。";
        }
    }

    internal static string Describe(ReleaseVersion current, IEnumerable<Release> releases)
    {
        var latest = releases.Where(r => !r.Draft && (!r.Prerelease || current.Prerelease.Length > 0))
            .Select(r => ReleaseVersion.Parse(r.Tag)).OfType<ReleaseVersion>()
            .Where(r => r.Prerelease.Length == 0 || current.Prerelease.Length > 0).Max();
        if (latest == null) return "比較できる配布版がありません。GitHub の配布ページをご確認ください。";
        return latest.CompareTo(current) > 0 ? $"{latest.Tag} が利用できます。配布ページからダウンロードできます。"
            : "現在公開されている配布版との比較では、新しいバージョンはありません。";
    }

    internal sealed record Release([property: JsonPropertyName("tag_name")] string? Tag, bool Prerelease, bool Draft);

    internal sealed record ReleaseVersion(string Tag, Version Core, string[] Prerelease) : IComparable<ReleaseVersion>
    {
        internal static ReleaseVersion? Parse(string? tag)
        {
            if (string.IsNullOrEmpty(tag) || tag.Length > 80) return null;
            var parts = tag.TrimStart('v').Split('+', 2)[0].Split('-', 2);
            if (!Version.TryParse(parts[0], out var core) || core.Build < 0 || core.Revision >= 0) return null;
            var prerelease = parts.Length == 2 ? parts[1].Split('.') : [];
            if (prerelease.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) return null;
            return new(tag, core, prerelease);
        }

        public int CompareTo(ReleaseVersion? other)
        {
            if (other == null) return 1;
            int core = Core.CompareTo(other.Core);
            if (core != 0) return core;
            if (Prerelease.Length == 0 || other.Prerelease.Length == 0)
                return (Prerelease.Length == 0).CompareTo(other.Prerelease.Length == 0);
            for (int i = 0; i < Math.Min(Prerelease.Length, other.Prerelease.Length); i++)
            {
                string left = Prerelease[i], right = other.Prerelease[i];
                bool leftNumber = left.All(char.IsAsciiDigit), rightNumber = right.All(char.IsAsciiDigit);
                if (leftNumber != rightNumber) return leftNumber ? -1 : 1;
                if (leftNumber && left.Length != right.Length) return left.Length.CompareTo(right.Length);
                int comparison = string.CompareOrdinal(left, right);
                if (comparison != 0) return comparison;
            }
            return Prerelease.Length.CompareTo(other.Prerelease.Length);
        }
    }
}
