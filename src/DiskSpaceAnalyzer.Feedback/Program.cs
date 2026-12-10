using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 32 * 1024);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in builder.Configuration.GetSection("TrustedProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(IPAddress.Parse(proxy));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 4, Window = TimeSpan.FromMinutes(10) })),
        PartitionedRateLimiter.Create<HttpContext, string>(_ => RateLimitPartition.GetFixedWindowLimiter("feedback",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromHours(1) })));
});

var settings = builder.Configuration.GetSection("FeedbackMail");
string? username = settings["UserName"]?.Trim();
string? password = settings["AppPassword"]?.Replace(" ", "", StringComparison.Ordinal);
if (!MailAddress.TryCreate(settings["Sender"], out var sender) || !MailAddress.TryCreate(settings["Recipient"], out var recipient)
    || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
    throw new InvalidOperationException("通知用 SMTP のサーバー設定を確認してください。");

var app = builder.Build();
app.UseForwardedHeaders();
app.UseRateLimiter();

app.MapPost("/api/feedback", async (FeedbackReport report, HttpContext context) =>
{
    if (!context.Request.IsHttps) return Results.BadRequest();
    string? message = report.Message?.Trim();
    string? softwareName = OptionalLabel(report.SoftwareName, "Disk Space Analyzer");
    string? category = OptionalLabel(report.Category, "未分類");
    if (report.Type is not ("bug" or "feedback") || !IsSingleLine(report.Version, 80)
        || !IsSingleLine(report.Environment, 256) || softwareName == null || category == null
        || string.IsNullOrEmpty(message) || message.Length > 4000)
        return Results.BadRequest();

    string reportType = report.Type == "bug" ? "不具合報告" : "ご意見・ご要望";
    var receivedAt = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
    using var mail = new MailMessage(sender, recipient)
    {
        Subject = $"【{reportType}】{softwareName}",
        SubjectEncoding = Encoding.UTF8,
        Body = $"送信日時  {receivedAt:yyyy-MM-dd HH:mm:ss zzz}\nソフトウェア名  {softwareName}\n分類  {category}\nバージョン  {report.Version}\n利用環境  {report.Environment}\n\n{message}",
        BodyEncoding = Encoding.UTF8
    };
    using var smtp = new SmtpClient("smtp.gmail.com", 587) { EnableSsl = true, Credentials = new NetworkCredential(username, password) };
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeout.CancelAfter(TimeSpan.FromSeconds(15));
    try
    {
        await smtp.SendMailAsync(mail, timeout.Token);
        return Results.NoContent();
    }
    catch (Exception error) when (error is SmtpException or OperationCanceledException)
    {
        if (!context.RequestAborted.IsCancellationRequested)
            app.Logger.LogWarning("Feedback email delivery could not be confirmed ({ErrorType}).", error.GetType().Name);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();

static bool IsSingleLine(string? value, int maxLength) =>
    !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

static string? OptionalLabel(JsonElement input, string fallback)
{
    if (input.ValueKind == JsonValueKind.Undefined) return fallback;
    string? value = input.ValueKind == JsonValueKind.String ? input.GetString() : null;
    return IsSingleLine(value, 80) ? value!.Trim() : null;
}

internal sealed record FeedbackReport(string? Type, string? Version, string? Environment, string? Message,
    JsonElement SoftwareName = default, JsonElement Category = default);
