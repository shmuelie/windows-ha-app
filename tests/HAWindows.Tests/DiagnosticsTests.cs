using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class DiagnosticsTests : IDisposable
{
    private readonly string _tempDir;

    public DiagnosticsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.DiagTests.{Guid.NewGuid():N}");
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

    private sealed class FakePlatformService : ITroubleshootingPlatformService
    {
        public string? CopiedText { get; private set; }
        public (string FileName, string Content)? Exported { get; private set; }
        public string? OpenedFolder { get; private set; }
        public bool ClearCacheCalled { get; private set; }
        public bool ForceReRegisterCalled { get; private set; }

        public void CopyToClipboard(string text) => CopiedText = text;
        public Task<bool> ExportTextFileAsync(string suggestedFileName, string content)
        {
            Exported = (suggestedFileName, content);
            return Task.FromResult(true);
        }
        public Task<bool> OpenFolderAsync(string path)
        {
            OpenedFolder = path;
            return Task.FromResult(true);
        }
        public Task<bool> ClearWebViewCacheAsync()
        {
            ClearCacheCalled = true;
            return Task.FromResult(true);
        }
        public Task<bool> ForceReRegisterAndSyncAsync()
        {
            ForceReRegisterCalled = true;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public void AppLogger_RedactsRegisteredSecretsAndSensitivePatterns()
    {
        var logger = new AppLogger(_tempDir, maxEntries: 50, maxFileBytes: 64 * 1024);
        logger.RegisterSecret("super-secret-webhook-id-12345");
        logger.RegisterSecret("https://hooks.nabu.casa/secret-cloudhook-token");

        logger.Info("Webhook", "POST https://ha.local/api/webhook/abc123def456 with Authorization: Bearer eyJhbGciOi.payload.sig");
        logger.Warning("Auth", """Body: {"access_token":"tok_abc","refresh_token":"ref_xyz","secret":"sec_999"}""");
        logger.Error("Webhook", "Failed cloudhook https://hooks.nabu.casa/secret-cloudhook-token and id super-secret-webhook-id-12345");

        var exported = logger.FormatExportText();
        Assert.DoesNotContain("abc123def456", exported);
        Assert.DoesNotContain("eyJhbGciOi.payload.sig", exported);
        Assert.DoesNotContain("tok_abc", exported);
        Assert.DoesNotContain("ref_xyz", exported);
        Assert.DoesNotContain("sec_999", exported);
        Assert.DoesNotContain("super-secret-webhook-id-12345", exported);
        Assert.DoesNotContain("secret-cloudhook-token", exported);
        Assert.Contains("[REDACTED]", exported);
        Assert.True(File.Exists(logger.LogFilePath));
    }

    [Fact]
    public void AppLogger_EnforcesRingBufferLimitAndRotatesFiles()
    {
        var logger = new AppLogger(_tempDir, maxEntries: 15, maxFileBytes: 4096);
        for (int i = 0; i < 60; i++)
        {
            logger.Info("Test", $"Log entry number {i} with enough padding text to trigger file rotation cleanly.");
        }

        var all = logger.GetEntries();
        Assert.Equal(15, all.Count);
        Assert.Contains("number 59", all[^1].Message);
        Assert.True(File.Exists(logger.LogFilePath));
        Assert.True(File.Exists(Path.Combine(_tempDir, "hawindows.1.log")));
    }

    [Fact]
    public async Task TroubleshootingViewModel_FiltersLogsAndExecutesMaintenanceCommands()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "https://ha.example.com";
        scope.Settings.Data.WebhookId = "wh-secret-987654";

        var logger = new AppLogger(_tempDir);
        logger.RegisterSecret(scope.Settings.Data.WebhookId);

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api, logger);
        using var ws = new WebSocketService(scope.Settings, tokenSvc, logger);
        using var sm = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings, logger);
        var loc = new LocationService(webhook, scope.Settings, logger);
        var platform = new FakePlatformService();

        var vm = new TroubleshootingViewModel(
            logger, scope.Settings, ws, webhook, sm, loc, new ImmediateDispatcher(), platform);

        vm.Attach();
        logger.Debug("Test", "Debug line");
        logger.Warning("Test", "Warn line");
        logger.Error("Test", "Error line");

        Assert.Equal(3, vm.FilteredLogs.Count);

        vm.SetMinLevel(AppLogLevel.Warning);
        Assert.Equal(2, vm.FilteredLogs.Count);
        Assert.All(vm.FilteredLogs, e => Assert.True(e.Level >= AppLogLevel.Warning));

        vm.CopyLogsCommand.Execute(null);
        Assert.NotNull(platform.CopiedText);
        Assert.Contains("Error line", platform.CopiedText);
        Assert.DoesNotContain("Debug line", platform.CopiedText);

        await vm.ExportLogsCommand.ExecuteAsync(null);
        Assert.NotNull(platform.Exported);
        Assert.EndsWith(".log", platform.Exported!.Value.FileName);

        await vm.OpenLogFolderCommand.ExecuteAsync(null);
        Assert.Equal(_tempDir, platform.OpenedFolder);

        await vm.ClearWebViewCacheCommand.ExecuteAsync(null);
        Assert.True(platform.ClearCacheCalled);

        await vm.ForceReRegisterCommand.ExecuteAsync(null);
        Assert.True(platform.ForceReRegisterCalled);

        vm.ClearLogsCommand.Execute(null);
        Assert.Empty(vm.FilteredLogs);

        vm.Detach();
    }
}
