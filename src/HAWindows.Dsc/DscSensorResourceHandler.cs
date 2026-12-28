using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;

namespace HAWindows.Dsc;

public sealed class DscSensorResourceHandler(string? defaultConfigPath = null)
    : DscResourceHandlerBase<DscSensorProperties>(DscJsonContext.Default.DscSensorProperties)
{
    private static readonly Lazy<string> CachedSchema = new(DscSchemaHelper.GenerateSensorSchema);

    public override string ResourceType => "Shmuelie.HAWindows/Sensor";
    public override string CommandName => "sensor";
    public override string Description => "Manage enablement of an individual HA Windows device sensor.";
    public override IReadOnlyList<string> Tags => ["windows", "home-assistant", "sensors", "configuration"];

    public override DscResourceCapabilities Capabilities =>
        DscResourceCapabilities.Get |
        DscResourceCapabilities.Test |
        DscResourceCapabilities.Set |
        DscResourceCapabilities.WhatIf |
        DscResourceCapabilities.Export;

    public override string JsonSchemaText => CachedSchema.Value;

    protected override Task<DscSensorProperties> GetCoreAsync(
        DscSensorProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.UniqueId))
            throw new DscResourceInputException("uniqueId is required.");

        var explicitPath = NormalizeExplicitPath(input.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        return Task.FromResult(DscSettingsStore.ReadSensor(path, input.UniqueId, explicitPath));
    }

    protected override Task<DscResourceTestResult<DscSensorProperties>> TestCoreAsync(
        DscSensorProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        if (input is null)
            throw new DscResourceInputException("Sensor resource input is required.");

        DscSettingsStore.ValidateSensorInput(input);
        var explicitPath = NormalizeExplicitPath(input.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var actual = DscSettingsStore.ReadSensor(path, input.UniqueId, explicitPath);
        var diff = new List<string>();
        if (input.Enabled is bool desiredEnabled && actual.Enabled != desiredEnabled)
            diff.Add("enabled");

        return Task.FromResult(new DscResourceTestResult<DscSensorProperties>(actual, diff.Count == 0, diff));
    }

    protected override Task<DscResourceSetResult<DscSensorProperties>> SetCoreAsync(
        DscSensorProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        if (input is null)
            throw new DscResourceInputException("Sensor resource input is required.");

        var explicitPath = NormalizeExplicitPath(input.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var whatIf = context.ExecutionType == DscExecutionKind.WhatIf;
        var (before, after, changed) = DscSettingsStore.ApplySensor(path, input, explicitPath, whatIf);
        return Task.FromResult(new DscResourceSetResult<DscSensorProperties>(before, after, changed));
    }

    protected override Task<DscConfigurationDocument> ExportCoreAsync(
        DscSensorProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        var explicitPath = NormalizeExplicitPath(input?.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var builder = new DscConfigurationDocumentBuilder();
        foreach (var item in DscSettingsStore.ExportSensors(path, explicitPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resource = new DscConfigurationResource
            {
                Name = $"sensor-{item.UniqueId}",
                Type = ResourceType,
            }.WithProperties(item, DscJsonContext.Default.DscSensorProperties);
            builder.AddResource(resource);
        }

        return Task.FromResult(builder.Build());
    }

    private static string? NormalizeExplicitPath(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
