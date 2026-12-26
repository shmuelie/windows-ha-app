using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages pinned Quick Entity Controls across System Tray, Taskbar Jump List, Windows 11 Widgets, and External Bus entity/add_to.
/// </summary>
public sealed class QuickControlsService
{
    private readonly SettingsService _settings;
    private readonly WebhookService _webhook;
    private readonly HaApiService _api;
    private readonly AppLogger _logger;

    public event Action? ActionsChanged;

    public QuickControlsService(
        SettingsService settings,
        WebhookService webhook,
        HaApiService api,
        AppLogger? logger = null)
    {
        _settings = settings;
        _webhook = webhook;
        _api = api;
        _logger = logger ?? AppLogger.Shared;
    }

    public IReadOnlyList<QuickActionItem> GetActions() =>
        _settings.Data.QuickActions.Select(a => a.Clone()).ToList();

    public IReadOnlyList<QuickActionItem> GetTrayActions() =>
        _settings.Data.QuickActions.Where(a => a.PinToTray).Select(a => a.Clone()).ToList();

    public IReadOnlyList<QuickActionItem> GetJumpListActions() =>
        _settings.Data.QuickActions.Where(a => a.PinToJumpList).Select(a => a.Clone()).ToList();

    public IReadOnlyList<QuickActionItem> GetWidgetActions() =>
        _settings.Data.QuickActions.Where(a => a.PinToWidget).Select(a => a.Clone()).ToList();

    public async Task<QuickActionItem> AddOrUpdateAsync(QuickActionItem item)
    {
        item.EntityId = item.EntityId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(item.Name))
            item.Name = QuickActionItem.FormatFriendlyNameFromEntityId(item.EntityId);
        if (string.IsNullOrWhiteSpace(item.Id))
            item.Id = Guid.NewGuid().ToString("N");

        var existingIdx = _settings.Data.QuickActions.FindIndex(a =>
            string.Equals(a.Id, item.Id, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.EntityId, item.EntityId, StringComparison.OrdinalIgnoreCase));

        if (existingIdx >= 0)
        {
            item.Id = _settings.Data.QuickActions[existingIdx].Id;
            _settings.Data.QuickActions[existingIdx] = item.Clone();
        }
        else
        {
            _settings.Data.QuickActions.Add(item.Clone());
        }

        await _settings.SaveAsync();
        ActionsChanged?.Invoke();
        return item;
    }

    public async Task<QuickActionItem> AddFromFrontendAsync(string entityId, string? appPayload)
    {
        var normalized = entityId.Trim().ToLowerInvariant();
        var existing = _settings.Data.QuickActions.FirstOrDefault(a =>
            string.Equals(a.EntityId, normalized, StringComparison.OrdinalIgnoreCase));

        var payload = (appPayload ?? "all").Trim().ToLowerInvariant();
        var item = existing?.Clone() ?? new QuickActionItem
        {
            EntityId = normalized,
            Name = QuickActionItem.FormatFriendlyNameFromEntityId(normalized),
            PinToTray = false,
            PinToJumpList = false,
            PinToWidget = false,
        };

        switch (payload)
        {
            case "tray":
                item.PinToTray = true;
                break;
            case "jumplist":
                item.PinToJumpList = true;
                break;
            case "widget":
                item.PinToWidget = true;
                break;
            default:
                item.PinToTray = true;
                item.PinToJumpList = true;
                item.PinToWidget = true;
                break;
        }

        return await AddOrUpdateAsync(item);
    }

    public async Task<bool> RemoveAsync(string id)
    {
        var removed = _settings.Data.QuickActions.RemoveAll(a =>
            string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed)
        {
            await _settings.SaveAsync();
            ActionsChanged?.Invoke();
        }
        return removed;
    }

    public async Task<bool> MoveAsync(string id, int delta)
    {
        var list = _settings.Data.QuickActions;
        var idx = list.FindIndex(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        var target = Math.Clamp(idx + delta, 0, list.Count - 1);
        if (target == idx) return false;

        var item = list[idx];
        list.RemoveAt(idx);
        list.Insert(target, item);
        await _settings.SaveAsync();
        ActionsChanged?.Invoke();
        return true;
    }

    public Task<bool> ExecuteByIdAsync(string id)
    {
        var item = _settings.Data.QuickActions.FirstOrDefault(a =>
            string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.EntityId, id, StringComparison.OrdinalIgnoreCase));
        if (item == null)
            return Task.FromResult(false);

        return ExecuteAsync(item);
    }

    public async Task<bool> ExecuteAsync(QuickActionItem item)
    {
        if (string.IsNullOrWhiteSpace(item.EntityId) || !_settings.IsRegistered)
            return false;

        try
        {
            var domain = QuickActionItem.InferServiceDomain(item.EntityId, item.Service);
            var service = item.EffectiveService;
            var res = await _webhook.SendAsync("call_service", new CallServiceData
            {
                Domain = domain,
                Service = service,
                ServiceData = new Dictionary<string, object>
                {
                    ["entity_id"] = item.EntityId,
                },
            });

            _logger.Info("QuickControls", $"Called {domain}.{service} on {item.EntityId}.");
            return res != null;
        }
        catch (Exception ex)
        {
            _logger.Error("QuickControls", $"Failed executing quick action on {item.EntityId}", ex);
            return false;
        }
    }

    public async Task<Dictionary<string, string>> FetchEntityStatesAsync()
    {
        var states = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!_settings.IsAuthenticated || _settings.Data.QuickActions.Count == 0)
            return states;

        var needed = _settings.Data.QuickActions
            .Select(a => a.EntityId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        try
        {
            var raw = await _api.GetRawAsync("/api/states");
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return states;

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (!elem.TryGetProperty("entity_id", out var eidProp) || eidProp.ValueKind != JsonValueKind.String)
                    continue;
                var eid = eidProp.GetString();
                if (eid == null || !needed.Contains(eid))
                    continue;

                var state = elem.TryGetProperty("state", out var stProp) ? stProp.GetString() ?? "unknown" : "unknown";
                states[eid] = state;
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("QuickControls", $"Could not fetch live entity states: {ex.Message}");
        }

        return states;
    }
}
