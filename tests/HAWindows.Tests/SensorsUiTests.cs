using HAWindows.Sensors;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class SensorsUiTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    [Fact]
    public void SensorFormatting_FormatsBinaryAndUnitsCleanly()
    {
        Assert.Equal("In Use", SensorFormatting.FormatState(new MicrophoneInUseSensor(), true));
        Assert.Equal("Idle", SensorFormatting.FormatState(new MicrophoneInUseSensor(), false));
        Assert.Equal("Active", SensorFormatting.FormatState(new UserActiveSensor(), true));
        Assert.Equal("Away", SensorFormatting.FormatState(new UserActiveSensor(), false));
        Assert.Equal("Muted", SensorFormatting.FormatState(new AudioMutedSensor(), true));
        Assert.Equal("Unmuted", SensorFormatting.FormatState(new AudioMutedSensor(), false));
        Assert.Equal("On", SensorFormatting.FormatState(new BluetoothStateSensor(), true));
        Assert.Equal("Off", SensorFormatting.FormatState(new BluetoothStateSensor(), false));
        Assert.Equal("75%", SensorFormatting.FormatState(new CpuUsageSensor(), 75));
        Assert.Equal("12.5 GB", SensorFormatting.FormatState(new StorageFreeSensor(), 12.5));
        Assert.Equal("Unknown", SensorFormatting.FormatState(new CpuUsageSensor(), null));
    }

    [Fact]
    public async Task SensorsViewModel_GroupingStatusFiltersAndEmptyStateWork()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.EnabledSensors["current_user"] = false;
        scope.Settings.Data.EnabledSensors["app_version"] = true;

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        var vm = new SensorsViewModel(mgr, new ImmediateDispatcher(), scope.Settings);
        await vm.InitializeAsync();

        Assert.NotEmpty(vm.GroupedSensors);
        Assert.False(vm.ShowEmptyFilterState);
        Assert.Contains("enabled", vm.EnabledSummary, StringComparison.OrdinalIgnoreCase);

        // Disabled sensor displays "Disabled"
        var disabledItem = vm.FilteredSensors.First(s => s.UniqueId == "current_user");
        Assert.Equal("Disabled", disabledItem.CurrentState);
        Assert.Equal(0.45, disabledItem.StateOpacity);

        // Status filter: Disabled
        vm.SetStatusFilter(SensorStatusFilter.Disabled);
        Assert.Contains(vm.FilteredSensors, s => s.UniqueId == "current_user");
        Assert.All(vm.FilteredSensors, s => Assert.False(s.IsEnabled));

        // Status filter: Enabled
        vm.SetStatusFilter(SensorStatusFilter.Enabled);
        Assert.DoesNotContain(vm.FilteredSensors, s => s.UniqueId == "current_user");
        Assert.All(vm.FilteredSensors, s => Assert.True(s.IsEnabled));

        // Category-aware search
        vm.ClearFilters();
        vm.ApplyFilter("Display & Audio");
        Assert.NotEmpty(vm.FilteredSensors);
        Assert.All(vm.FilteredSensors, s => Assert.Equal(SensorCategories.DisplayAndAudio, s.Category));

        // Empty filter state
        vm.ApplyFilter("no_such_sensor_xyz_12345");
        Assert.True(vm.ShowEmptyFilterState);
        vm.ClearFilters();
        Assert.False(vm.ShowEmptyFilterState);

        // Inline update interval persistence
        await vm.SetUpdateIntervalSecondsAsync(30);
        Assert.Equal(30, vm.UpdateIntervalSeconds);
        Assert.Equal(30, scope.Settings.Data.SensorUpdateIntervalSeconds);
    }

    [Fact]
    public async Task SensorDetailViewModel_LoadsMetadataAttributesAndIdleThreshold()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        var vm = new SensorDetailViewModel(mgr, scope.Settings, new ImmediateDispatcher());
        await vm.LoadAsync("user_active");

        Assert.Equal("user_active", vm.UniqueId);
        Assert.Equal("User Active", vm.Name);
        Assert.True(vm.SupportsIdleThreshold);
        Assert.True(vm.HasAttributes);
        Assert.Contains(vm.Attributes, a => a.Key == "idle_threshold_seconds");

        await vm.SaveIdleThresholdAsync(180);
        Assert.Equal(180, vm.IdleThresholdSeconds);
        Assert.Equal(180, scope.Settings.Data.UserIdleThresholdSeconds);
    }

    [Fact]
    public void PermissionStatusService_ReturnsWindowsPermissionsWithDeepLinks()
    {
        var perms = PermissionStatusService.GetSensorPermissions();
        Assert.Equal(5, perms.Count);
        Assert.All(perms, p => Assert.StartsWith("ms-settings:", p.SettingsUri, StringComparison.Ordinal));
    }
}
