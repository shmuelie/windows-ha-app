using System.Text.Json;
using System.Threading.Channels;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class PlatformAbstractionsTests : IDisposable
{
    private readonly string _tempDir;

    public PlatformAbstractionsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.PlatformTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    private sealed class PrefixSecretProtector : ISecretProtector
    {
        private const string Prefix = "custom:";

        public string? Protect(string? plaintext)
        {
            if (string.IsNullOrEmpty(plaintext) || plaintext.StartsWith(Prefix, StringComparison.Ordinal))
                return plaintext;
            return Prefix + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plaintext));
        }

        public string? Unprotect(string? stored, out bool wasPlaintext)
        {
            wasPlaintext = false;
            if (string.IsNullOrEmpty(stored))
                return stored;
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            {
                wasPlaintext = true;
                return stored;
            }
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(stored[Prefix.Length..]));
        }
    }

    private sealed class FakeDeviceInfoProvider(string manufacturer, string model) : IDeviceInfoProvider
    {
        public string GetManufacturer() => manufacturer;
        public string GetModel() => model;
    }

    private sealed class FakePermissionStatusProvider(IReadOnlyList<SensorPermissionInfo> items) : IPermissionStatusProvider
    {
        public IReadOnlyList<SensorPermissionInfo> GetSensorPermissions() => items;
    }

    private sealed class FakeMicrophoneRecorder : IMicrophoneRecorder
    {
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        public ChannelReader<byte[]> Start()
        {
            Started = true;
            var channel = Channel.CreateUnbounded<byte[]>();
            channel.Writer.TryWrite([1, 2, 3, 4]);
            channel.Writer.Complete();
            return channel.Reader;
        }

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeRecorderFactory(FakeMicrophoneRecorder recorder) : IMicrophoneRecorderFactory
    {
        public IMicrophoneRecorder Create() => recorder;
    }

    private sealed class VoiceAssistStub : IAssistService
    {
        public int BytesReceived { get; private set; }

        public Task<IReadOnlyList<AssistPipelineInfo>> ListPipelinesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AssistPipelineInfo>>([]);

        public Task<AssistTurnResult> SendTextAsync(
            string text,
            string? pipelineId = null,
            string? conversationId = null,
            bool requestTts = false,
            CancellationToken ct = default) =>
            Task.FromResult(new AssistTurnResult(true, text, "ok", conversationId, null, null));

        public async Task<AssistTurnResult> RunVoicePipelineAsync(
            ChannelReader<byte[]> pcmChunks,
            string? pipelineId = null,
            string? conversationId = null,
            Action<string>? onStatus = null,
            CancellationToken ct = default)
        {
            await foreach (var chunk in pcmChunks.ReadAllAsync(ct))
            {
                BytesReceived += chunk.Length;
            }
            return new AssistTurnResult(true, "hello", "Hi there!", "conv-voice", null, null);
        }
    }

    [Fact]
    public async Task AppStoragePaths_RoutesSettingsLogsAndNotificationHistoryUnderInjectedRoot()
    {
        var paths = new AppStoragePaths(_tempDir);
        var protector = new PrefixSecretProtector();

        var settings = new SettingsService(paths, protector);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.example.local";
        settings.Data.RefreshToken = "my-custom-refresh";
        await settings.SaveAsync();

        Assert.True(File.Exists(paths.SettingsFilePath));
        var raw = await File.ReadAllTextAsync(paths.SettingsFilePath);
        Assert.Contains("custom:", raw);
        Assert.DoesNotContain("my-custom-refresh", raw);

        var reloaded = new SettingsService(paths, protector);
        await reloaded.LoadAsync();
        Assert.Equal("my-custom-refresh", reloaded.Data.RefreshToken);

        var logger = new AppLogger(paths);
        logger.Info("PlatformTest", "Hello from injected storage paths");
        Assert.Equal(paths.LogsDirectory, logger.LogDirectory);
        Assert.True(File.Exists(logger.LogFilePath));

        var history = new NotificationHistoryService(paths);
        await history.RecordAsync(new NotificationHistoryEntry { Title = "Test", Message = "Ping" });
        Assert.True(File.Exists(paths.NotificationHistoryFilePath));
    }

    [Fact]
    public async Task RegistrationService_UsesInjectedDeviceInfoProvider()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "https://ha.example.local";
        scope.Settings.Data.AccessToken = "tok";
        scope.Settings.Data.RefreshToken = "ref";

        string? capturedBody = null;
        using var handler = new MockHttpMessageHandler((req, body, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/auth/token", StringComparison.Ordinal))
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok","token_type":"Bearer","expires_in":1800}"""));

            capturedBody = body;
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"webhook_id":"wh-1","secret":"sec-1"}"""));
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var reg = new RegistrationService(
            scope.Settings,
            api,
            webhook,
            appInfo: null,
            deviceInfo: new FakeDeviceInfoProvider("Contoso", "Surface Kiosk"));

        var ok = await reg.RegisterDeviceAsync();

        Assert.True(ok);
        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("Contoso", doc.RootElement.GetProperty("manufacturer").GetString());
        Assert.Equal("Surface Kiosk", doc.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public void SensorsViewModel_UsesInjectedPermissionStatusProvider()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        var provider = new FakePermissionStatusProvider(
        [
            new SensorPermissionInfo("location", "Location", "Desc", PermissionAccessState.Denied, "ms-settings:privacy-location"),
            new SensorPermissionInfo("microphone", "Microphone", "Desc", PermissionAccessState.Allowed, "ms-settings:privacy-microphone"),
        ]);

        var vm = new SensorsViewModel(mgr, new ImmediateDispatcher(), scope.Settings, provider);
        vm.RefreshPermissions();

        Assert.Equal(2, vm.Permissions.Count);
        Assert.True(vm.HasDeniedPermissions);
        Assert.Contains("1 permission denied", vm.PermissionsSummary);
    }

    [Fact]
    public async Task AssistViewModel_UsesInjectedMicrophoneRecorderFactory()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        var recorder = new FakeMicrophoneRecorder();
        var assist = new VoiceAssistStub();
        var vm = new AssistViewModel(assist, scope.Settings, new ImmediateDispatcher(), new FakeRecorderFactory(recorder));

        await vm.ToggleVoiceAsync();

        Assert.True(recorder.Started);
        Assert.True(recorder.Disposed);
        Assert.Equal(4, assist.BytesReceived);
        Assert.Contains(vm.Messages, m => m.Text == "Hi there!");
    }
}
