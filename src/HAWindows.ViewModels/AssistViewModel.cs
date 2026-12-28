using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed record AssistChatMessage(string Role, string Text, DateTimeOffset TimestampUtc)
{
    public bool IsUser => string.Equals(Role, "user", StringComparison.OrdinalIgnoreCase);
    public string RoleLabel => IsUser ? "You" : "Assist";
    public string TimeLabel => TimestampUtc.ToLocalTime().ToString("t");
}

public sealed partial class AssistViewModel : ObservableObject
{
    private readonly IAssistService _assist;
    private readonly SettingsService _settings;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMicrophoneRecorderFactory? _recorderFactory;
    private string? _conversationId;
    private IMicrophoneRecorder? _recorder;
    private CancellationTokenSource? _voiceCts;

    public ObservableCollection<AssistChatMessage> Messages { get; } = new();
    public ObservableCollection<AssistPipelineInfo> Pipelines { get; } = new();

    public event Action<string>? TtsAudioReady;

    [ObservableProperty]
    public partial string InputText { get; set; } = "";

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Ask Home Assistant anything...";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VoiceButtonLabel))]
    public partial bool IsListening { get; set; }

    [ObservableProperty]
    public partial string? SelectedPipelineId { get; set; }

    [ObservableProperty]
    public partial bool AutoPlayTts { get; set; } = true;

    public bool CanSend => !IsBusy;
    public string VoiceButtonLabel => IsListening ? "Stop Listening" : "Speak";

    public AssistViewModel(
        IAssistService assist,
        SettingsService settings,
        IUiDispatcher dispatcher,
        IMicrophoneRecorderFactory? recorderFactory = null)
    {
        _assist = assist;
        _settings = settings;
        _dispatcher = dispatcher;
        _recorderFactory = recorderFactory;
        AutoPlayTts = settings.Data.AssistAutoPlayTts;
        SelectedPipelineId = settings.Data.AssistPreferredPipelineId;
    }

    public async Task LoadPipelinesAsync(string? overridePipelineId = null)
    {
        var list = await _assist.ListPipelinesAsync();
        _dispatcher.TryEnqueue(() =>
        {
            Pipelines.Clear();
            foreach (var p in list)
                Pipelines.Add(p);

            if (!string.IsNullOrWhiteSpace(overridePipelineId) && Pipelines.Any(p => p.Id == overridePipelineId))
                SelectedPipelineId = overridePipelineId;
            else if (string.IsNullOrWhiteSpace(SelectedPipelineId) || !Pipelines.Any(p => p.Id == SelectedPipelineId))
                SelectedPipelineId = Pipelines.FirstOrDefault(p => p.IsPreferred)?.Id ?? Pipelines.FirstOrDefault()?.Id;
        });
    }

    [RelayCommand]
    public async Task SendTextAsync()
    {
        var text = (InputText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text) || IsBusy)
            return;

        InputText = string.Empty;
        Messages.Add(new AssistChatMessage("user", text, DateTimeOffset.UtcNow));
        IsBusy = true;
        StatusText = "Thinking...";

        try
        {
            var result = await _assist.SendTextAsync(
                text,
                SelectedPipelineId,
                _conversationId,
                requestTts: AutoPlayTts);

            ApplyResult(result, addUserMessageIfMissing: false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task ToggleVoiceAsync()
    {
        if (IsListening)
        {
            await StopVoiceCaptureAsync();
            return;
        }

        if (IsBusy) return;

        IsBusy = true;
        IsListening = true;
        StatusText = "Starting microphone...";
        _voiceCts = new CancellationTokenSource();

        try
        {
            if (_recorderFactory == null)
                throw new InvalidOperationException("Microphone recording is not available on this platform.");

            _recorder = _recorderFactory.Create();
            var reader = _recorder.Start();
            var result = await _assist.RunVoicePipelineAsync(
                reader,
                SelectedPipelineId,
                _conversationId,
                onStatus: s => _dispatcher.TryEnqueue(() => StatusText = s),
                ct: _voiceCts.Token);

            ApplyResult(result, addUserMessageIfMissing: true);
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
            Messages.Add(new AssistChatMessage("assist", $"Voice error: {ex.Message}", DateTimeOffset.UtcNow));
        }
        finally
        {
            await CleanupRecorderAsync();
            IsListening = false;
            IsBusy = false;
        }
    }

    public async Task StopVoiceCaptureAsync()
    {
        if (_recorder != null)
        {
            StatusText = "Processing speech...";
            await _recorder.StopAsync();
        }
    }

    private async Task CleanupRecorderAsync()
    {
        var rec = Interlocked.Exchange(ref _recorder, null);
        if (rec != null)
        {
            await rec.StopAsync();
            rec.Dispose();
        }

        var cts = Interlocked.Exchange(ref _voiceCts, null);
        cts?.Dispose();
    }

    private void ApplyResult(AssistTurnResult result, bool addUserMessageIfMissing)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (!string.IsNullOrEmpty(result.ConversationId))
                _conversationId = result.ConversationId;

            if (addUserMessageIfMissing && !string.IsNullOrWhiteSpace(result.RecognizedText))
            {
                Messages.Add(new AssistChatMessage("user", result.RecognizedText!, DateTimeOffset.UtcNow));
            }

            if (result.Success && !string.IsNullOrWhiteSpace(result.ResponseSpeech))
            {
                Messages.Add(new AssistChatMessage("assist", result.ResponseSpeech!, DateTimeOffset.UtcNow));
                StatusText = "Ready";
                if (AutoPlayTts && !string.IsNullOrWhiteSpace(result.TtsAudioUrl))
                {
                    TtsAudioReady?.Invoke(result.TtsAudioUrl!);
                }
            }
            else
            {
                var err = result.ErrorMessage ?? "Assist could not complete that request.";
                Messages.Add(new AssistChatMessage("assist", err, DateTimeOffset.UtcNow));
                StatusText = err;
            }
        });
    }

    [RelayCommand]
    public void ClearConversation()
    {
        _conversationId = null;
        Messages.Clear();
        StatusText = "Ask Home Assistant anything...";
    }
}
