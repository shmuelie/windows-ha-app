using System.Text.Json;
using System.Text.Json.Nodes;
using HAWindows.Dsc;
using HAWindows.Helpers;
using HAWindows.Models;
using HAWindows.Services;
using Shmuelie.Dsc.Hosting;
using Xunit;

namespace HAWindows.Tests;

public class DscResourceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public DscResourceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.DscTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCliAsync(
        string[] args,
        string? stdinJson = null)
    {
        using var stdin = new StringReader(stdinJson ?? string.Empty);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = await DscCliEntryPoint.RunAsync(args, stdin, stdout, stderr);
        return (exitCode, stdout.ToString().Trim(), stderr.ToString().Trim());
    }

    [Theory]
    [InlineData(new[] { "dsc", "settings", "get" }, true)]
    [InlineData(new[] { "DSC", "sensor", "schema" }, true)]
    [InlineData(new[] { "--minimized" }, false)]
    [InlineData(new string[0], false)]
    public void IsDscInvocation_DetectsSubcommand(string[] args, bool expected)
    {
        Assert.Equal(expected, DscCliEntryPoint.IsDscInvocation(args));
    }

    [Fact]
    public async Task Settings_GetSetTestExport_RoundTripsAndIsIdempotent()
    {
        // Initial get on non-existent file returns defaults without exposing secrets
        var (getCode, getOut, getErr) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "get"], "{}");
        Assert.Equal(0, getCode);
        Assert.True(string.IsNullOrEmpty(getErr), getErr);

        var initial = JsonNode.Parse(getOut)!.AsObject();
        Assert.Equal(true, initial["minimizeToTray"]?.GetValue<bool>());
        Assert.Equal(60, initial["sensorUpdateIntervalSeconds"]?.GetValue<int>());
        Assert.Equal("System", initial["appTheme"]?.GetValue<string>());
        Assert.Null(initial["accessToken"]);
        Assert.Null(initial["refreshToken"]);
        Assert.Null(initial["webhookId"]);
        Assert.Null(initial["webhookSecret"]);

        // Test reports drift before set (stateAndDiff: line 1 = actual state, line 2 = differing properties array)
        var desiredJson = """
            {
              "serverUrl": "https://ha.example.com/",
              "deviceName": "Workstation-01",
              "minimizeToTray": false,
              "startMinimized": true,
              "locationTrackingEnabled": true,
              "sensorUpdateIntervalSeconds": 30,
              "notificationsEnabled": false,
              "appTheme": "dark",
              "homeWifiSsid": "HomeNet"
            }
            """;
        var (testBeforeCode, testBeforeOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "test"], desiredJson);
        Assert.Equal(0, testBeforeCode);
        var testBeforeLines = testBeforeOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, testBeforeLines.Length);
        var diffBefore = JsonNode.Parse(testBeforeLines[1])!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Contains("appTheme", diffBefore);
        Assert.Contains("sensorUpdateIntervalSeconds", diffBefore);

        // WhatIf does not write to disk
        var (whatIfCode, _, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "set", "--what-if"], desiredJson);
        Assert.Equal(0, whatIfCode);
        Assert.False(File.Exists(_settingsPath));

        // Set writes normalized settings atomically
        var (setCode, setOut, setErr) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "set"], desiredJson);
        Assert.Equal(0, setCode);
        Assert.True(string.IsNullOrEmpty(setErr), setErr);
        Assert.True(File.Exists(_settingsPath));

        var setLines = setOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var afterObj = JsonNode.Parse(setLines[0])!.AsObject();
        Assert.Equal("https://ha.example.com", afterObj["serverUrl"]?.GetValue<string>());
        Assert.Equal("Workstation-01", afterObj["deviceName"]?.GetValue<string>());
        Assert.Equal(false, afterObj["minimizeToTray"]?.GetValue<bool>());
        Assert.Equal(true, afterObj["startMinimized"]?.GetValue<bool>());
        Assert.Equal(true, afterObj["locationTrackingEnabled"]?.GetValue<bool>());
        Assert.Equal(30, afterObj["sensorUpdateIntervalSeconds"]?.GetValue<int>());
        Assert.Equal(false, afterObj["notificationsEnabled"]?.GetValue<bool>());
        Assert.Equal("Dark", afterObj["appTheme"]?.GetValue<string>());
        Assert.Equal("HomeNet", afterObj["homeWifiSsid"]?.GetValue<string>());

        // Re-running test reports empty diff (in desired state)
        var (testAfterCode, testAfterOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "test"], desiredJson);
        Assert.Equal(0, testAfterCode);
        var testAfterLines = testAfterOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, testAfterLines.Length);
        Assert.Equal("[]", testAfterLines[1]);

        // Re-running set is idempotent (empty diff)
        var (setAgainCode, setAgainOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "set"], desiredJson);
        Assert.Equal(0, setAgainCode);
        var setAgainLines = setAgainOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, setAgainLines.Length);
        Assert.Equal("[]", setAgainLines[1]);

        // Export returns NDJSON (one JSON object per exported instance, omitting configPath for default)
        var (exportCode, exportOut, exportErr) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "export"]);
        Assert.Equal(0, exportCode);
        Assert.True(string.IsNullOrEmpty(exportErr), exportErr);
        var exportLines = exportOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var exportedSettings = JsonNode.Parse(Assert.Single(exportLines))!.AsObject();
        Assert.Equal("https://ha.example.com", exportedSettings["serverUrl"]?.GetValue<string>());
        Assert.Equal("Dark", exportedSettings["appTheme"]?.GetValue<string>());
        Assert.Null(exportedSettings["configPath"]);
        Assert.DoesNotContain("accessToken", exportOut);
    }

    [Fact]
    public async Task Settings_Set_PreservesDpapiSecretsDeviceIdSensorsAndUnknownKeys()
    {
        var svc = new SettingsService(_settingsPath, Helpers.DpapiSecretProtector.Instance);
        await svc.LoadAsync();
        svc.Data.ServerUrl = "https://ha.local:8123";
        svc.Data.AccessToken = "secret-access-token";
        svc.Data.RefreshToken = "secret-refresh-token";
        svc.Data.WebhookId = "secret-webhook-id";
        svc.Data.WebhookSecret = "secret-webhook-key";
        svc.Data.EnabledSensors["battery_level"] = false;
        await svc.SaveAsync();
        var originalDeviceId = svc.Data.DeviceId;

        // Inject an unrelated custom key into settings.json to verify preservation
        var rawObj = JsonNode.Parse(await File.ReadAllTextAsync(_settingsPath))!.AsObject();
        rawObj["customExternalKey"] = "keep-me";
        var originalEncryptedAccess = rawObj["accessToken"]!.GetValue<string>();
        await File.WriteAllTextAsync(_settingsPath, rawObj.ToJsonString());

        // Update only appTheme via DSC using inline configPath
        var input = JsonSerializer.Serialize(new DscSettingsProperties
        {
            ConfigPath = _settingsPath,
            AppTheme = "Light",
        }, DscJsonContext.Default.DscSettingsProperties);

        var (code, stdout, stderr) = await RunCliAsync(["dsc", "settings", "set"], input);
        Assert.Equal(0, code);
        Assert.True(string.IsNullOrEmpty(stderr), stderr);
        Assert.DoesNotContain("secret-access-token", stdout);
        Assert.DoesNotContain("secret-refresh-token", stdout);
        Assert.DoesNotContain("secret-webhook-id", stdout);
        Assert.DoesNotContain("secret-webhook-key", stdout);

        // Verify raw file kept encrypted token and unrelated key intact
        var persistedRaw = JsonNode.Parse(await File.ReadAllTextAsync(_settingsPath))!.AsObject();
        Assert.Equal("keep-me", persistedRaw["customExternalKey"]?.GetValue<string>());
        Assert.Equal(originalEncryptedAccess, persistedRaw["accessToken"]?.GetValue<string>());

        // Verify SettingsService still decrypts all secrets and preserved DeviceId + sensors
        var reloaded = new SettingsService(_settingsPath, Helpers.DpapiSecretProtector.Instance);
        await reloaded.LoadAsync();
        Assert.Equal("Light", reloaded.Data.AppTheme);
        Assert.Equal("secret-access-token", reloaded.Data.AccessToken);
        Assert.Equal("secret-refresh-token", reloaded.Data.RefreshToken);
        Assert.Equal("secret-webhook-id", reloaded.Data.WebhookId);
        Assert.Equal("secret-webhook-key", reloaded.Data.WebhookSecret);
        Assert.Equal(originalDeviceId, reloaded.Data.DeviceId);
        Assert.False(reloaded.Data.EnabledSensors["battery_level"]);
    }

    [Theory]
    [InlineData("""{"sensorUpdateIntervalSeconds": 5}""")]
    [InlineData("""{"appTheme": "Sepia"}""")]
    [InlineData("""{"serverUrl": "ftp://invalid.local"}""")]
    [InlineData("""{"serverUrl": "   "}""")]
    public async Task Settings_InvalidInput_ReturnsInvalidInputExitCodeAndDoesNotWrite(string badJson)
    {
        var (code, _, stderr) = await RunCliAsync(["dsc", "--config", _settingsPath, "settings", "set"], badJson);
        Assert.Equal(DscHostExitCodes.InvalidInput, code);
        Assert.False(string.IsNullOrWhiteSpace(stderr));
        Assert.False(File.Exists(_settingsPath));
    }

    [Fact]
    public async Task Sensor_GetSetTestExport_UpdatesSingleSensorWithoutTouchingOthers()
    {
        var setInput = """{"uniqueId":"battery_level","enabled":false}""";
        var (testBeforeCode, testBeforeOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "sensor", "test"], setInput);
        Assert.Equal(0, testBeforeCode);
        var testBeforeLines = testBeforeOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, testBeforeLines.Length);
        Assert.Equal("[\"enabled\"]", testBeforeLines[1]);

        var (setCode, setOut, setErr) = await RunCliAsync(["dsc", "--config", _settingsPath, "sensor", "set"], setInput);
        Assert.Equal(0, setCode);
        Assert.True(string.IsNullOrEmpty(setErr), setErr);
        Assert.Contains("\"uniqueId\":\"battery_level\"", setOut);
        Assert.Contains("\"enabled\":false", setOut);

        var (testAfterCode, testAfterOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "sensor", "test"], setInput);
        Assert.Equal(0, testAfterCode);
        var testAfterLines = testAfterOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, testAfterLines.Length);
        Assert.Equal("[]", testAfterLines[1]);

        // Other sensor remains true
        var (otherCode, otherOut, _) = await RunCliAsync(
            ["dsc", "--config", _settingsPath, "sensor", "get"],
            """{"uniqueId":"cpu_usage"}""");
        Assert.Equal(0, otherCode);
        Assert.Contains("\"enabled\":true", otherOut);

        // Export emits all 24 known sensors as NDJSON lines
        var (exportCode, exportOut, _) = await RunCliAsync(["dsc", "--config", _settingsPath, "sensor", "export"]);
        Assert.Equal(0, exportCode);
        var exportedLines = exportOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(AppSettings.CreateDefaultEnabledSensors().Count, exportedLines.Length);
        var exportedById = exportedLines
            .Select(line => JsonNode.Parse(line)!.AsObject())
            .ToDictionary(o => o["uniqueId"]!.GetValue<string>(), o => o["enabled"]!.GetValue<bool>());
        Assert.False(exportedById["battery_level"]);
        Assert.True(exportedById["cpu_usage"]);
    }

    [Theory]
    [InlineData("""{"uniqueId":""}""")]
    [InlineData("""{"uniqueId":"nonexistent_sensor","enabled":true}""")]
    public async Task Sensor_InvalidUniqueId_ReturnsInvalidInputExitCode(string badJson)
    {
        var (code, _, stderr) = await RunCliAsync(["dsc", "--config", _settingsPath, "sensor", "set"], badJson);
        Assert.Equal(DscHostExitCodes.InvalidInput, code);
        Assert.False(string.IsNullOrWhiteSpace(stderr));
    }

    [Fact]
    public async Task Schema_EmitsValidDraft202012SchemasForBothResources()
    {
        var (settingsCode, settingsSchemaJson, _) = await RunCliAsync(["dsc", "settings", "schema"]);
        Assert.Equal(0, settingsCode);
        var settingsSchema = JsonNode.Parse(settingsSchemaJson)!.AsObject();
        Assert.Equal(DscSchemaHelper.Draft202012SchemaUri, settingsSchema["$schema"]?.GetValue<string>());
        Assert.Equal(false, settingsSchema["additionalProperties"]?.GetValue<bool>());
        var settingsProps = settingsSchema["properties"]!.AsObject();
        Assert.NotNull(settingsProps["appTheme"]);
        var themeEnum = settingsProps["appTheme"]!["enum"]!.AsArray().Select(n => n?.GetValue<string>()).ToList();
        Assert.Contains("HomeAssistant", themeEnum);
        Assert.NotNull(settingsProps["sensorUpdateIntervalSeconds"]);
        Assert.Equal(15, settingsProps["sensorUpdateIntervalSeconds"]!["minimum"]?.GetValue<int>());
        Assert.Null(settingsProps["accessToken"]);
        Assert.Null(settingsProps["refreshToken"]);

        var (sensorCode, sensorSchemaJson, _) = await RunCliAsync(["dsc", "sensor", "schema"]);
        Assert.Equal(0, sensorCode);
        var sensorSchema = JsonNode.Parse(sensorSchemaJson)!.AsObject();
        Assert.Equal(DscSchemaHelper.Draft202012SchemaUri, sensorSchema["$schema"]?.GetValue<string>());
        Assert.Equal(false, sensorSchema["additionalProperties"]?.GetValue<bool>());
        Assert.Contains("uniqueId", sensorSchema["required"]!.AsArray().Select(n => n?.GetValue<string>()));
        var enumIds = sensorSchema["properties"]!["uniqueId"]!["enum"]!.AsArray().Select(n => n?.GetValue<string>()).ToList();
        Assert.Equal(AppSettings.CreateDefaultEnabledSensors().Count, enumIds.Count);
        Assert.Contains("battery_level", enumIds);
        Assert.Contains("user_active", enumIds);
        Assert.Contains("focus_assist", enumIds);
        Assert.Contains("app_version", enumIds);
    }

    [Fact]
    public async Task ManifestPrint_GeneratesValidCliManifests()
    {
        var (code, stdout, stderr) = await RunCliAsync(["dsc", "manifest", "print"]);
        Assert.Equal(0, code);
        Assert.True(string.IsNullOrEmpty(stderr), stderr);
        Assert.Contains("Shmuelie.HAWindows/Settings", stdout);
        Assert.Contains("Shmuelie.HAWindows/Sensor", stdout);
    }
}
