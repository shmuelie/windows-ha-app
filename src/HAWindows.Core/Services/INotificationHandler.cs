using System.Text.Json;

namespace HAWindows.Services;

/// <summary>
/// Receives Home Assistant push notification events from <see cref="WebSocketService"/>.
/// </summary>
public interface INotificationHandler
{
    void ShowNotification(JsonElement eventData);
}
