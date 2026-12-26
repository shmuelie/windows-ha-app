using System.Collections.Concurrent;
using System.Text.Json;
using HAWindows.Helpers;
using HAWindows.Services;
using Microsoft.Windows.Widgets.Providers;

namespace HAWindows.Widgets;

/// <summary>
/// Windows 11 Widgets Board provider exposing pinned Home Assistant Quick Entity Controls via Adaptive Cards.
/// </summary>
public sealed partial class HaWidgetProvider : IWidgetProvider
{
    public const string QuickControlsDefinitionId = "HAWindows_QuickControls";

    private readonly SettingsService _settings;
    private readonly QuickControlsService _quickControls;
    private readonly ConcurrentDictionary<string, WidgetInfo> _activeWidgets = new();
    private readonly ManualResetEventSlim? _emptySignal;

    public HaWidgetProvider(
        SettingsService settings,
        QuickControlsService quickControls,
        ManualResetEventSlim? emptySignal = null)
    {
        _settings = settings;
        _quickControls = quickControls;
        _emptySignal = emptySignal;
        RecoverExistingWidgets();
    }

    private void RecoverExistingWidgets()
    {
        try
        {
            var infos = WidgetManager.GetDefault().GetWidgetInfos();
            if (infos == null) return;
            foreach (var info in infos)
            {
                if (info?.WidgetContext?.Id is { } id)
                    _activeWidgets[id] = info;
            }
        }
        catch { }
    }

    public void CreateWidget(WidgetContext widgetContext)
    {
        _ = UpdateWidgetAsync(widgetContext.Id);
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        _activeWidgets.TryRemove(widgetId, out _);
        if (_activeWidgets.IsEmpty)
            _emptySignal?.Set();
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        var widgetId = actionInvokedArgs.WidgetContext.Id;
        var verb = actionInvokedArgs.Verb;
        var data = actionInvokedArgs.Data;
        _ = HandleActionAsync(widgetId, verb, data);
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        _ = UpdateWidgetAsync(contextChangedArgs.WidgetContext.Id);
    }

    public void Activate(WidgetContext widgetContext)
    {
        _ = UpdateWidgetAsync(widgetContext.Id);
    }

    public void Deactivate(string widgetId)
    {
    }

    private async Task HandleActionAsync(string widgetId, string verb, string data)
    {
        try
        {
            await _settings.LoadAsync();
            if (string.Equals(verb, "ha_toggle", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(data))
            {
                using var doc = JsonDocument.Parse(data);
                string? targetId = null;
                if (doc.RootElement.TryGetProperty("actionId", out var aid) && aid.ValueKind == JsonValueKind.String)
                    targetId = aid.GetString();
                else if (doc.RootElement.TryGetProperty("entityId", out var eid) && eid.ValueKind == JsonValueKind.String)
                    targetId = eid.GetString();

                if (!string.IsNullOrWhiteSpace(targetId))
                {
                    await _quickControls.ExecuteByIdAsync(targetId);
                    await Task.Delay(350);
                }
            }
        }
        catch { }

        await UpdateWidgetAsync(widgetId);
    }

    public async Task UpdateAllActiveWidgetsAsync()
    {
        try
        {
            var infos = WidgetManager.GetDefault().GetWidgetInfos();
            if (infos == null || infos.Length == 0) return;

            var cardJson = await BuildCurrentCardJsonAsync();
            foreach (var info in infos)
            {
                if (info?.WidgetContext?.Id is not { } id) continue;
                PushWidgetCard(id, cardJson);
            }
        }
        catch { }
    }

    private async Task UpdateWidgetAsync(string widgetId)
    {
        try
        {
            await _settings.LoadAsync();
            var cardJson = await BuildCurrentCardJsonAsync();
            PushWidgetCard(widgetId, cardJson);
        }
        catch { }
    }

    private async Task<string> BuildCurrentCardJsonAsync()
    {
        var serverName = _settings.GetActiveServer()?.Name ?? "Home Assistant";
        var actions = _quickControls.GetWidgetActions();
        var states = await _quickControls.FetchEntityStatesAsync();
        return WidgetCardBuilder.BuildQuickControlsCardJson(serverName, actions, states);
    }

    private static void PushWidgetCard(string widgetId, string cardJson)
    {
        try
        {
            var options = new WidgetUpdateRequestOptions(widgetId)
            {
                Template = cardJson,
                Data = "{}",
                CustomState = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            };
            WidgetManager.GetDefault().UpdateWidget(options);
        }
        catch { }
    }
}
