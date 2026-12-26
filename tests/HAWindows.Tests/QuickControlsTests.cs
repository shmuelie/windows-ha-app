using System.Text.Json;
using HAWindows.Helpers;
using HAWindows.Models;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class QuickControlsTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    [Fact]
    public void ExternalBusProtocol_AdvertisesEntityAddToAndParsesMessages()
    {
        var cfg = ExternalBusProtocol.CreateConfigResponse(1, "1.1.0");
        Assert.True(cfg.Result.HasEntityAddTo);

        var serializedCfg = ExternalBusProtocol.SerializeConfigResponse(1, "1.1.0");
        Assert.Contains("\"hasEntityAddTo\":true", serializedCfg);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"id":7,"type":"entity/add_to/get_actions","payload":{"entity_id":"light.office"}}}""",
            out var getMsg));
        var getActions = Assert.IsType<ExternalBusEntityAddToGetActionsMessage>(getMsg);
        Assert.Equal(7, getActions.Id);
        Assert.Equal("light.office", getActions.EntityId);

        var actionsJson = ExternalBusProtocol.SerializeEntityAddToGetActionsResponse(7);
        Assert.Contains("\"app_payload\":\"widget\"", actionsJson);
        Assert.Contains("\"app_payload\":\"tray\"", actionsJson);
        Assert.Contains("\"app_payload\":\"jumplist\"", actionsJson);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"id":8,"type":"entity/add_to","payload":{"entity_id":"scene.evening","app_payload":"widget"}}}""",
            out var addMsg));
        var addTo = Assert.IsType<ExternalBusEntityAddToMessage>(addMsg);
        Assert.Equal(8, addTo.Id);
        Assert.Equal("scene.evening", addTo.EntityId);
        Assert.Equal("widget", addTo.AppPayload);
    }

    [Fact]
    public void QuickActionItem_InfersDomainServiceAndFriendlyName()
    {
        Assert.Equal("light", QuickActionItem.ExtractDomain("light.living_room"));
        Assert.Equal("toggle", QuickActionItem.InferDefaultService("light.living_room"));
        Assert.Equal("turn_on", QuickActionItem.InferDefaultService("scene.movie_night"));
        Assert.Equal("press", QuickActionItem.InferDefaultService("button.restart_router"));
        Assert.Equal("trigger", QuickActionItem.InferDefaultService("automation.good_morning"));
        Assert.Equal("Living Room", QuickActionItem.FormatFriendlyNameFromEntityId("light.living_room"));
    }

    [Fact]
    public async Task QuickControlsService_PersistsAddsExecutesAndReordersActions()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "https://ha.local:8123";
        scope.Settings.Data.RefreshToken = "refresh-tok";
        scope.Settings.Data.WebhookId = "wh-quick";

        string? lastCallServiceBody = null;
        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            lastCallServiceBody = body;
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var svc = new QuickControlsService(scope.Settings, webhook, api);

        var added = await svc.AddFromFrontendAsync("light.desk_lamp", "widget");
        Assert.Equal("light.desk_lamp", added.EntityId);
        Assert.Equal("Desk Lamp", added.Name);
        Assert.True(added.PinToWidget);
        Assert.False(added.PinToTray);

        // Pinning same entity to tray merges without duplicating
        await svc.AddFromFrontendAsync("light.desk_lamp", "tray");
        Assert.Single(svc.GetActions());
        Assert.True(svc.GetActions()[0].PinToWidget);
        Assert.True(svc.GetActions()[0].PinToTray);

        var scene = await svc.AddFromFrontendAsync("scene.movie_night", "all");
        Assert.Equal(2, svc.GetActions().Count);

        // Reorder scene to top
        Assert.True(await svc.MoveAsync(scene.Id, -1));
        Assert.Equal("scene.movie_night", svc.GetActions()[0].EntityId);

        // Execute scene -> calls scene.turn_on via webhook call_service
        Assert.True(await svc.ExecuteByIdAsync(scene.Id));
        Assert.NotNull(lastCallServiceBody);
        Assert.Contains("\"type\":\"call_service\"", lastCallServiceBody);
        Assert.Contains("\"domain\":\"scene\"", lastCallServiceBody);
        Assert.Contains("\"service\":\"turn_on\"", lastCallServiceBody);
        Assert.Contains("\"entity_id\":\"scene.movie_night\"", lastCallServiceBody);

        // ViewModel validation & removal
        var vm = new QuickControlsViewModel(svc, new ImmediateDispatcher());
        vm.Attach();
        Assert.Equal(2, vm.Actions.Count);
        vm.NewEntityId = "invalid_entity_no_dot";
        await vm.AddActionAsync();
        Assert.Equal(2, vm.Actions.Count);
        await vm.RemoveActionAsync(scene.Id);
        Assert.Single(vm.Actions);
    }

    [Fact]
    public void WidgetCardBuilder_GeneratesValidAdaptiveCardJsonWithLiveStatesAndEmptyState()
    {
        var emptyJson = WidgetCardBuilder.BuildQuickControlsCardJson("My Home", []);
        using (var doc = JsonDocument.Parse(emptyJson))
        {
            Assert.Equal("AdaptiveCard", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("1.5", doc.RootElement.GetProperty("version").GetString());
            Assert.Contains("No pinned quick controls", emptyJson);
        }

        var items = new[]
        {
            new QuickActionItem { Id = "a1", EntityId = "light.kitchen", Name = "Kitchen", PinToWidget = true },
            new QuickActionItem { Id = "a2", EntityId = "button.garage", Name = "Garage Door", PinToWidget = true },
        };
        var states = new Dictionary<string, string> { ["light.kitchen"] = "on" };

        var cardJson = WidgetCardBuilder.BuildQuickControlsCardJson("My Home", items, states);
        using var cardDoc = JsonDocument.Parse(cardJson);
        Assert.Equal("AdaptiveCard", cardDoc.RootElement.GetProperty("type").GetString());
        Assert.Contains("Kitchen", cardJson);
        Assert.Contains("Turn Off", cardJson);
        Assert.Contains("\"verb\":\"ha_toggle\"", cardJson);
        Assert.Contains("\"actionId\":\"a1\"", cardJson);
        Assert.Contains("\"verb\":\"ha_refresh\"", cardJson);
    }
}
