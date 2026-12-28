using HAWindows.Services;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace HAWindows.Platform;

/// <summary>
/// Updates the Windows MSIX taskbar badge via BadgeUpdateManager with graceful degradation when unpackaged or shell-less.
/// </summary>
internal static class TaskbarBadgeService
{
    public static void Apply(TaskbarBadgeSnapshot snapshot)
    {
        try
        {
            var updater = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
            var xml = TaskbarBadgeResolver.BuildBadgeXml(snapshot);
            if (string.IsNullOrEmpty(xml))
            {
                updater.Clear();
                return;
            }

            var doc = new XmlDocument();
            doc.LoadXml(xml);
            updater.Update(new BadgeNotification(doc));
        }
        catch
        {
            // Ignore when running unpackaged or when Windows shell badge APIs are unavailable.
        }
    }

    public static void Clear()
    {
        try
        {
            BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear();
        }
        catch { }
    }
}
