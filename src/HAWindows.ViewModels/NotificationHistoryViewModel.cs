using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class NotificationHistoryViewModel : ObservableObject
{
    private readonly NotificationHistoryService _history;
    private readonly IUiDispatcher _dispatcher;

    public ObservableCollection<NotificationHistoryEntry> Entries { get; } = new();

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = "No notifications received yet";

    public NotificationHistoryViewModel(NotificationHistoryService history, IUiDispatcher dispatcher)
    {
        _history = history;
        _dispatcher = dispatcher;
    }

    public void Attach()
    {
        _history.HistoryChanged -= OnHistoryChanged;
        _history.HistoryChanged += OnHistoryChanged;
        Refresh();
    }

    public void Detach()
    {
        _history.HistoryChanged -= OnHistoryChanged;
    }

    private void OnHistoryChanged() => _dispatcher.TryEnqueue(Refresh);

    public void Refresh()
    {
        var all = _history.GetEntries();
        var q = (SearchQuery ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? all
            : all.Where(e =>
                e.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (e.Subtitle?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                e.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (e.Tag?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        Entries.Clear();
        foreach (var e in filtered)
            Entries.Add(e);

        IsEmpty = Entries.Count == 0;
        SummaryText = all.Count == 0
            ? "No notifications received yet"
            : $"{Entries.Count} of {all.Count} recent item{(all.Count == 1 ? "" : "s")}";
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        await _history.ClearAsync();
        Refresh();
    }
}
