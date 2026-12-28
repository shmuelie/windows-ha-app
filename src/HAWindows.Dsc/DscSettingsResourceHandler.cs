using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;

namespace HAWindows.Dsc;

public sealed class DscSettingsResourceHandler(string? defaultConfigPath = null)
    : DscResourceHandlerBase<DscSettingsProperties>(DscJsonContext.Default.DscSettingsProperties)
{
    private static readonly Lazy<string> CachedSchema = new(DscSchemaHelper.GenerateSettingsSchema);

    public override string ResourceType => "Shmuelie.HAWindows/Settings";
    public override string CommandName => "settings";
    public override string Description => "Manage non-secret HA Windows application preferences.";
    public override IReadOnlyList<string> Tags => ["windows", "home-assistant", "settings", "configuration"];

    public override DscResourceCapabilities Capabilities =>
        DscResourceCapabilities.Get |
        DscResourceCapabilities.Test |
        DscResourceCapabilities.Set |
        DscResourceCapabilities.WhatIf |
        DscResourceCapabilities.Export;

    public override string JsonSchemaText => CachedSchema.Value;

    protected override Task<DscSettingsProperties> GetCoreAsync(
        DscSettingsProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        var explicitPath = NormalizeExplicitPath(input?.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        return Task.FromResult(DscSettingsStore.ReadSettings(path, explicitPath));
    }

    protected override Task<DscResourceTestResult<DscSettingsProperties>> TestCoreAsync(
        DscSettingsProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        var desired = input ?? new DscSettingsProperties();
        DscSettingsStore.ValidateSettingsInput(desired);
        var explicitPath = NormalizeExplicitPath(desired.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var actual = DscSettingsStore.ReadSettings(path, explicitPath);
        var diff = DscSettingsStore.ComputeSettingsDiff(actual, desired);
        return Task.FromResult(new DscResourceTestResult<DscSettingsProperties>(actual, diff.Count == 0, diff));
    }

    protected override Task<DscResourceSetResult<DscSettingsProperties>> SetCoreAsync(
        DscSettingsProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        var desired = input ?? new DscSettingsProperties();
        var explicitPath = NormalizeExplicitPath(desired.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var whatIf = context.ExecutionType == DscExecutionKind.WhatIf;
        var (before, after, changed) = DscSettingsStore.ApplySettings(path, desired, explicitPath, whatIf);
        return Task.FromResult(new DscResourceSetResult<DscSettingsProperties>(before, after, changed));
    }

    protected override Task<DscConfigurationDocument> ExportCoreAsync(
        DscSettingsProperties? input,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        var explicitPath = NormalizeExplicitPath(input?.ConfigPath);
        var path = DscSettingsStore.ResolveConfigPath(explicitPath, defaultConfigPath);
        var settings = DscSettingsStore.ReadSettings(path, explicitPath);

        var resource = new DscConfigurationResource
        {
            Name = "HAWindowsSettings",
            Type = ResourceType,
        }.WithProperties(settings, DscJsonContext.Default.DscSettingsProperties);

        var doc = new DscConfigurationDocumentBuilder()
            .AddResource(resource)
            .Build();
        return Task.FromResult(doc);
    }

    private static string? NormalizeExplicitPath(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
