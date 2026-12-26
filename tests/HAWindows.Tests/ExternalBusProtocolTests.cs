using System.Text.Json;
using HAWindows.Helpers;
using Xunit;

namespace HAWindows.Tests;

public class ExternalBusProtocolTests
{
    [Fact]
    public void TryParse_V2ExternalBusEnvelopes_ParsesAllSupportedMessageTypes()
    {
        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"id":1,"type":"config/get"}}""",
            out var configMsg));
        var configGet = Assert.IsType<ExternalBusConfigGetMessage>(configMsg);
        Assert.Equal(1, configGet.Id);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"id":2,"type":"config_screen/show"}}""",
            out var configScreen));
        Assert.IsType<ExternalBusConfigScreenShowMessage>(configScreen);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"connection-status","payload":{"event":"disconnected"}}}""",
            out var connMsg));
        var conn = Assert.IsType<ExternalBusConnectionStatusMessage>(connMsg);
        Assert.True(conn.IsDisconnected);
        Assert.False(conn.IsConnected);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"frontend/loaded"}}""",
            out var loadedMsg));
        Assert.IsType<ExternalBusFrontendLoadedMessage>(loadedMsg);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"theme-update"}}""",
            out var themeMsg));
        Assert.IsType<ExternalBusThemeUpdateMessage>(themeMsg);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"frontend/reload_and_clear_cache"}}""",
            out var reloadMsg));
        Assert.IsType<ExternalBusReloadAndClearCacheMessage>(reloadMsg);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"id":7,"type":"result","success":false,"error":{"code":"not_ready","message":"Not ready"}}}""",
            out var resMsg));
        var res = Assert.IsType<ExternalBusCommandResultMessage>(resMsg);
        Assert.Equal(7, res.Id);
        Assert.False(res.Success);
        Assert.Equal("not_ready", res.ErrorCode);
        Assert.Equal("Not ready", res.ErrorMessage);
    }

    [Fact]
    public void TryParse_V2AndV1AuthMessages_EnforcesExpectedCallbackNames()
    {
        // Valid V2 getExternalAuth
        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"getExternalAuth","payload":{"callback":"externalAuthSetToken","force":true}}""",
            out var v2Auth));
        var getAuth = Assert.IsType<ExternalBusGetAuthMessage>(v2Auth);
        Assert.Equal(ExternalBusProtocol.ExpectedGetAuthCallback, getAuth.Callback);
        Assert.True(getAuth.Force);

        // Valid V1 flat getExternalAuth
        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"getExternalAuth","callback":"externalAuthSetToken","force":false}""",
            out var v1Auth));
        Assert.False(Assert.IsType<ExternalBusGetAuthMessage>(v1Auth).Force);

        // Valid V2 revokeExternalAuth
        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"revokeExternalAuth","payload":{"callback":"externalAuthRevokeToken"}}""",
            out var v2Revoke));
        Assert.IsType<ExternalBusRevokeAuthMessage>(v2Revoke);

        // Rejects unexpected/malicious callback names
        Assert.False(ExternalBusProtocol.TryParse(
            """{"type":"getExternalAuth","payload":{"callback":"evilCallback"}}""",
            out _));
        Assert.False(ExternalBusProtocol.TryParse(
            """{"type":"revokeExternalAuth","payload":{"callback":"alert(1)"}}""",
            out _));
    }

    [Fact]
    public void TryParse_LegacyFlatExternalBusAndUnknownMessages_HandledGracefully()
    {
        Assert.True(ExternalBusProtocol.TryParse("""{"id":9,"type":"config/get"}""", out var flatConfig));
        Assert.Equal(9, Assert.IsType<ExternalBusConfigGetMessage>(flatConfig).Id);

        Assert.True(ExternalBusProtocol.TryParse("""{"type":"externalBus","payload":{"type":"haptic","payload":{"hapticType":"light"}}}""", out var unknown));
        Assert.Equal("haptic", Assert.IsType<ExternalBusUnknownMessage>(unknown).MessageType);

        Assert.False(ExternalBusProtocol.TryParse("not-json", out _));
        Assert.False(ExternalBusProtocol.TryParse("""{"type":"config/get"}""", out _));
    }

    [Fact]
    public void SerializeConfigResponse_IncludesAppVersionSplashscreenAndDownloads()
    {
        var json = ExternalBusProtocol.SerializeConfigResponse(42, "1.2.3");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(42, root.GetProperty("id").GetInt64());
        Assert.Equal("result", root.GetProperty("type").GetString());
        Assert.True(root.GetProperty("success").GetBoolean());

        var result = root.GetProperty("result");
        Assert.True(result.GetProperty("hasSettingsScreen").GetBoolean());
        Assert.True(result.GetProperty("hasSplashscreen").GetBoolean());
        Assert.True(result.GetProperty("downloadFileSupported").GetBoolean());
        Assert.False(result.GetProperty("canWriteTag").GetBoolean());
        Assert.False(result.GetProperty("hasExoPlayer").GetBoolean());
        Assert.Equal("1.2.3", result.GetProperty("appVersion").GetString());
    }

    [Fact]
    public void SerializeCommands_ProducesValidExternalBusCommandPayloads()
    {
        var navJson = ExternalBusProtocol.SerializeNavigateCommand(5, "config/dashboard", replace: true);
        using (var doc = JsonDocument.Parse(navJson))
        {
            Assert.Equal(5, doc.RootElement.GetProperty("id").GetInt64());
            Assert.Equal("command", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("navigate", doc.RootElement.GetProperty("command").GetString());
            var payload = doc.RootElement.GetProperty("payload");
            Assert.Equal("/config/dashboard", payload.GetProperty("path").GetString());
            Assert.True(payload.GetProperty("options").GetProperty("replace").GetBoolean());
        }

        var simpleJson = ExternalBusProtocol.SerializeSimpleCommand(6, "sidebar/toggle");
        using (var doc = JsonDocument.Parse(simpleJson))
        {
            Assert.Equal(6, doc.RootElement.GetProperty("id").GetInt64());
            Assert.Equal("command", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("sidebar/toggle", doc.RootElement.GetProperty("command").GetString());
        }
    }

    [Fact]
    public void BuildInjectionScript_EnforcesMainFrameAndExposesV2AndV1Bridges()
    {
        var script = ExternalBusProtocol.BuildInjectionScript(["https://ha.example.com"]);
        Assert.Contains("window !== window.top", script);
        Assert.Contains("window.externalAppV2", script);
        Assert.Contains("window.externalApp", script);
        Assert.Contains("config_screen/show", script);
        Assert.Contains("https://ha.example.com", script);
    }
}
