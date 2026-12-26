using HAWindows.Helpers;
using HAWindows.Models;
using Windows.UI.StartScreen;

namespace HAWindows.Platform;

/// <summary>
/// Manages Windows taskbar Jump List quick-navigation items and pinned Quick Entity Controls for packaged MSIX runs.
/// </summary>
internal static class JumpListService
{
    private static readonly Uri DefaultLogoUri = new("ms-appx:///Assets/Square44x44Logo.png");

    public static async Task UpdateAsync(bool isAuthenticated, IReadOnlyList<QuickActionItem>? quickActions = null)
    {
        try
        {
            if (!JumpList.IsSupported())
                return;

            var jumpList = await JumpList.LoadCurrentAsync();
            jumpList.SystemGroupKind = JumpListSystemGroupKind.None;
            jumpList.Items.Clear();

            if (isAuthenticated)
            {
                jumpList.Items.Add(CreateItem(
                    LaunchArguments.DashboardUri,
                    ResourceStrings.Get("JumpList_Dashboard", "Dashboard")));
                jumpList.Items.Add(CreateItem(
                    LaunchArguments.AssistUri,
                    ResourceStrings.Get("JumpList_Assist", "Assist")));
                jumpList.Items.Add(CreateItem(
                    LaunchArguments.SensorsUri,
                    ResourceStrings.Get("JumpList_Sensors", "Sensors")));
                jumpList.Items.Add(CreateItem(
                    LaunchArguments.SettingsUri,
                    ResourceStrings.Get("JumpList_Settings", "Settings")));

                if (quickActions != null)
                {
                    foreach (var action in quickActions.Where(a => a.PinToJumpList).Take(6))
                    {
                        var item = CreateItem(
                            $"{LaunchArguments.ActionUriPrefix}{action.Id}",
                            action.DisplayName);
                        item.GroupName = "Quick Controls";
                        jumpList.Items.Add(item);
                    }
                }
            }

            await jumpList.SaveAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[JumpList] Failed to update taskbar Jump List: {ex.Message}");
        }
    }

    private static JumpListItem CreateItem(string arguments, string displayName)
    {
        var item = JumpListItem.CreateWithArguments(arguments, displayName);
        item.Logo = DefaultLogoUri;
        return item;
    }
}
