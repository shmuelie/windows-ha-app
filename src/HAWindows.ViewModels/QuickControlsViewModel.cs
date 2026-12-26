using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Models;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class QuickControlsViewModel : ObservableObject
{
    private readonly QuickControlsService _service;
    private readonly IUiDispatcher _dispatcher;

    public ObservableCollection<QuickActionItem> Actions { get; } = new();

    [ObservableProperty]
    public partial string NewEntityId { get; set; } = "";

    [ObservableProperty]
    public partial string NewDisplayName { get; set; } = "";

    [ObservableProperty]
    public partial string NewServiceOverride { get; set; } = "";

    [ObservableProperty]
    public partial bool NewPinToTray { get; set; } = true;

    [ObservableProperty]
    public partial bool NewPinToJumpList { get; set; } = true;

    [ObservableProperty]
    public partial bool NewPinToWidget { get; set; } = true;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    public QuickControlsViewModel(QuickControlsService service, IUiDispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
    }

    public void Attach()
    {
        _service.ActionsChanged -= OnActionsChanged;
        _service.ActionsChanged += OnActionsChanged;
        Refresh();
    }

    public void Detach()
    {
        _service.ActionsChanged -= OnActionsChanged;
    }

    private void OnActionsChanged() => _dispatcher.TryEnqueue(Refresh);

    public void Refresh()
    {
        var items = _service.GetActions();
        Actions.Clear();
        foreach (var item in items)
            Actions.Add(item);

        IsEmpty = Actions.Count == 0;
    }

    [RelayCommand]
    public async Task AddActionAsync()
    {
        var eid = (NewEntityId ?? string.Empty).Trim();
        if (!eid.Contains('.') || eid.StartsWith('.') || eid.EndsWith('.'))
        {
            StatusText = "Enter a valid Home Assistant entity ID (for example: light.kitchen or scene.movie_night).";
            return;
        }

        await _service.AddOrUpdateAsync(new QuickActionItem
        {
            EntityId = eid,
            Name = (NewDisplayName ?? string.Empty).Trim(),
            Service = string.IsNullOrWhiteSpace(NewServiceOverride) ? null : NewServiceOverride.Trim(),
            PinToTray = NewPinToTray,
            PinToJumpList = NewPinToJumpList,
            PinToWidget = NewPinToWidget,
        });

        NewEntityId = "";
        NewDisplayName = "";
        NewServiceOverride = "";
        StatusText = $"Pinned {eid}.";
        Refresh();
    }

    public async Task TestActionAsync(string id)
    {
        var ok = await _service.ExecuteByIdAsync(id);
        StatusText = ok ? "Quick control executed." : "Failed to execute quick control (check connection).";
    }

    public async Task RemoveActionAsync(string id)
    {
        await _service.RemoveAsync(id);
        StatusText = "Removed quick control.";
        Refresh();
    }

    public async Task MoveActionAsync(string id, int delta)
    {
        await _service.MoveAsync(id, delta);
        Refresh();
    }
}
