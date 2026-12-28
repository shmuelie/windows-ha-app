using System.Collections.Concurrent;
using System.Net;
using System.Text;
using HAWindows.Services;

namespace HAWindows.Tests;

internal sealed class RecordedRequest
{
    public required HttpMethod Method { get; init; }
    public required string Url { get; init; }
    public string? Authorization { get; init; }
    public string? Body { get; init; }
}

internal sealed class MockHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> _responder;
    public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    public MockHttpMessageHandler(Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        _responder = responder;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content != null
            ? await request.Content.ReadAsStringAsync(cancellationToken)
            : null;

        Requests.Enqueue(new RecordedRequest
        {
            Method = request.Method,
            Url = request.RequestUri?.ToString() ?? "",
            Authorization = request.Headers.Authorization?.ToString(),
            Body = body,
        });

        return await _responder(request, body, cancellationToken);
    }

    public static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class TempSettingsScope : IDisposable
{
    public string DirectoryPath { get; }
    public string FilePath { get; }
    public SettingsService Settings { get; }

    public TempSettingsScope()
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), $"HAWindows.SvcTest.{Guid.NewGuid():N}");
        Directory.CreateDirectory(DirectoryPath);
        FilePath = Path.Combine(DirectoryPath, "settings.json");
        Settings = new SettingsService(FilePath);
    }

    public static SensorManager CreateDesktopSensorManager(
        WebhookService webhook,
        SettingsService settings,
        AppLogger? logger = null) =>
        new(
            webhook,
            settings,
            Sensors.DesktopSensorCatalog.CreateAllSensors(
                appInfo: null,
                getIdleThresholdSeconds: () => settings.Data.UserIdleThresholdSeconds),
            logger);

    public void Dispose()
    {
        try { Directory.Delete(DirectoryPath, recursive: true); } catch { }
    }
}
