using System.Threading.Channels;
using HAWindows.Helpers;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class AssistTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    private sealed class FakeAssistService : IAssistService
    {
        public List<AssistPipelineInfo> Pipelines { get; } =
        [
            new AssistPipelineInfo("pipe-1", "Home Assistant", "en", true),
            new AssistPipelineInfo("pipe-2", "Local Whisper", "en", false),
        ];

        public string? LastSentText { get; private set; }
        public string? LastConversationId { get; private set; }
        public AssistTurnResult NextResult { get; set; } = new(
            true,
            "Turn on kitchen lights",
            "Turned on the kitchen lights.",
            "conv-42",
            "https://ha.local/api/tts_proxy/reply.mp3",
            null);

        public Task<IReadOnlyList<AssistPipelineInfo>> ListPipelinesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AssistPipelineInfo>>(Pipelines);

        public Task<AssistTurnResult> SendTextAsync(
            string text,
            string? pipelineId = null,
            string? conversationId = null,
            bool requestTts = false,
            CancellationToken ct = default)
        {
            LastSentText = text;
            LastConversationId = conversationId;
            return Task.FromResult(NextResult);
        }

        public Task<AssistTurnResult> RunVoicePipelineAsync(
            ChannelReader<byte[]> pcmChunks,
            string? pipelineId = null,
            string? conversationId = null,
            Action<string>? onStatus = null,
            CancellationToken ct = default) =>
            Task.FromResult(NextResult);
    }

    [Fact]
    public void ExternalBusProtocol_AdvertisesHasAssistAndParsesAssistShow()
    {
        var cfg = ExternalBusProtocol.CreateConfigResponse(1, "1.1.0");
        Assert.True(cfg.Result.HasAssist);

        var serialized = ExternalBusProtocol.SerializeConfigResponse(1, "1.1.0");
        Assert.Contains("\"hasAssist\":true", serialized);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"assist/show","payload":{"pipeline_id":"pipe-2","start_listening":true}}}""",
            out var parsed));
        var show = Assert.IsType<ExternalBusAssistShowMessage>(parsed);
        Assert.Equal("pipe-2", show.PipelineId);
        Assert.True(show.StartListening);
    }

    [Fact]
    public void HotkeyParser_ParsesValidChordsAndRejectsInvalidOnes()
    {
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+A", out var h1));
        Assert.Equal((uint)'A', h1.VirtualKey);
        Assert.Equal("Ctrl+Alt+A", h1.CanonicalDisplay);
        Assert.NotEqual(0u, h1.Modifiers & HotkeyParser.MOD_CONTROL);
        Assert.NotEqual(0u, h1.Modifiers & HotkeyParser.MOD_ALT);

        Assert.True(HotkeyParser.TryParse("alt+space", out var h2));
        Assert.Equal(0x20u, h2.VirtualKey);
        Assert.Equal("Alt+Space", h2.CanonicalDisplay);

        Assert.True(HotkeyParser.TryParse("Ctrl+Shift+F9", out var h3));
        Assert.Equal("Ctrl+Shift+F9", h3.CanonicalDisplay);

        Assert.False(HotkeyParser.TryParse("A", out _));
        Assert.False(HotkeyParser.TryParse("Ctrl+Alt", out _));
        Assert.False(HotkeyParser.TryParse("", out _));
    }

    [Fact]
    public void AssistService_ParsesPipelineListAndWebhookFallbackResponse()
    {
        var listJson = """
        {
          "id": 1,
          "type": "result",
          "success": true,
          "result": {
            "preferred_pipeline": "p2",
            "pipelines": [
              { "id": "p1", "name": "Default", "language": "en" },
              { "id": "p2", "name": "Office Voice", "language": "en" }
            ]
          }
        }
        """;

        var pipelines = AssistService.ParsePipelineListResponse(listJson);
        Assert.Equal(2, pipelines.Count);
        Assert.False(pipelines[0].IsPreferred);
        Assert.True(pipelines[1].IsPreferred);
        Assert.Equal("Office Voice", pipelines[1].Name);

        var webhookJson = """
        {
          "conversation_id": "conv-99",
          "response": {
            "speech": {
              "plain": {
                "speech": "The thermostat is set to 72 degrees."
              }
            }
          }
        }
        """;

        var turn = AssistService.ParseConversationProcessWebhookResponse(webhookJson, "What is the temp?", null);
        Assert.True(turn.Success);
        Assert.Equal("conv-99", turn.ConversationId);
        Assert.Equal("The thermostat is set to 72 degrees.", turn.ResponseSpeech);
    }

    [Fact]
    public async Task AssistViewModel_LoadsPipelinesSendsTextPreservesConversationIdAndEmitsTts()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.AssistAutoPlayTts = true;

        var fakeAssist = new FakeAssistService();
        var vm = new AssistViewModel(fakeAssist, scope.Settings, new ImmediateDispatcher());

        string? receivedTtsUrl = null;
        vm.TtsAudioReady += url => receivedTtsUrl = url;

        await vm.LoadPipelinesAsync();
        Assert.Equal(2, vm.Pipelines.Count);
        Assert.Equal("pipe-1", vm.SelectedPipelineId);

        vm.InputText = "Turn on kitchen lights";
        await vm.SendTextAsync();

        Assert.Equal("Turn on kitchen lights", fakeAssist.LastSentText);
        Assert.Equal(2, vm.Messages.Count);
        Assert.True(vm.Messages[0].IsUser);
        Assert.False(vm.Messages[1].IsUser);
        Assert.Equal("Turned on the kitchen lights.", vm.Messages[1].Text);
        Assert.Equal("https://ha.local/api/tts_proxy/reply.mp3", receivedTtsUrl);

        // Second turn carries forward conversation_id
        vm.InputText = "Dim them to 50%";
        await vm.SendTextAsync();
        Assert.Equal("conv-42", fakeAssist.LastConversationId);

        vm.ClearConversation();
        Assert.Empty(vm.Messages);
    }

    [Fact]
    public void LaunchArguments_ParsesAssistProtocolAndNavigateTarget()
    {
        Assert.True(LaunchArguments.TryParseNavigationUri(["hawindows://assist"], out var uri1));
        Assert.Equal("assist", uri1?.Host);

        Assert.True(LaunchArguments.TryParseNavigationUri(["--navigate", "assist"], out var uri2));
        Assert.Equal("assist", uri2?.Host);
    }
}
