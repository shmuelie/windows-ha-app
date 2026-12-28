using System.Text.Json;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class AppActionsTests
{
    [Fact]
    public void TryParseUri_ParsesAllAppActionVerbs()
    {
        Assert.True(AppActionService.TryParseUri(
            new Uri("hawindows://app-action/ask-assist?prompt=Turn%20off%20kitchen%20lights"),
            out var assist));
        Assert.NotNull(assist);
        Assert.Equal(AppActionKind.AskAssist, assist!.Kind);
        Assert.Equal("Turn off kitchen lights", assist.Argument);

        Assert.True(AppActionService.TryParseUri(
            new Uri("hawindows://app-action/quick-action?query=Office+Lamp"),
            out var quick));
        Assert.NotNull(quick);
        Assert.Equal(AppActionKind.RunQuickAction, quick!.Kind);
        Assert.Equal("Office Lamp", quick.Argument);

        Assert.True(AppActionService.TryParseUri(
            new Uri("hawindows://app-action/open-dashboard"),
            out var dash));
        Assert.NotNull(dash);
        Assert.Equal(AppActionKind.OpenDashboard, dash!.Kind);

        Assert.False(AppActionService.TryParseUri(new Uri("hawindows://dashboard"), out _));
        Assert.False(AppActionService.TryParseUri(new Uri("hawindows://app-action/unknown"), out _));
    }

    [Fact]
    public void FindQuickAction_AndCanInvoke_WorkAsExpected()
    {
        var actions = new List<QuickActionItem>
        {
            new() { Id = "act1", Name = "Office Lamp", EntityId = "light.office_lamp", Service = "toggle" },
            new() { Id = "act2", Name = "Goodnight Scene", EntityId = "scene.goodnight", Service = "turn_on" },
        };

        Assert.Equal("act1", AppActionService.FindQuickAction(actions, "act1")?.Id);
        Assert.Equal("act1", AppActionService.FindQuickAction(actions, "office lamp")?.Id);
        Assert.Equal("act2", AppActionService.FindQuickAction(actions, "scene.goodnight")?.Id);
        Assert.Equal("act2", AppActionService.FindQuickAction(actions, "Goodnight")?.Id);
        Assert.Null(AppActionService.FindQuickAction(actions, "nonexistent"));

        Assert.True(AppActionService.CanInvoke(true, false, false));
        Assert.False(AppActionService.CanInvoke(false, false, false));
        Assert.False(AppActionService.CanInvoke(true, true, false));
        Assert.False(AppActionService.CanInvoke(true, false, true));
    }

    [Fact]
    public void AppActionsRegistrationJson_IsValidVersion3Manifest()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HAWindows.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        var jsonPath = Path.Combine(dir!.FullName, "src", "HAWindows", "Assets", "app-actions.json");
        Assert.True(File.Exists(jsonPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        Assert.Equal(3, doc.RootElement.GetProperty("version").GetInt32());
        var actions = doc.RootElement.GetProperty("actions");
        Assert.Equal(3, actions.GetArrayLength());
    }
}
