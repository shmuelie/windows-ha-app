using System.Runtime.InteropServices;
using HAWindows.Platform;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.System;
using WinRT.Interop;

namespace HAWindows;

public sealed partial class AssistWindow : Window
{
    private readonly IntPtr _hWnd;
    private readonly AppWindow _appWindow;
    private readonly WindowTitleBarThemeHelper _titleBarTheme;
    private MediaPlayer? _mediaPlayer;

    public AssistViewModel ViewModel { get; }

    public AssistWindow()
    {
        ViewModel = App.Current.Services.GetRequiredService<AssistViewModel>();
        this.InitializeComponent();

        Title = ResourceStrings.Get("AssistWindow_Title", "Home Assistant Assist");
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AssistTitleBar);

        _hWnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hWnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _titleBarTheme = new WindowTitleBarThemeHelper(_hWnd, _appWindow, RootGrid, DispatcherQueue);
        RootGrid.ActualThemeChanged += (_, _) => _titleBarTheme.Apply();
        _titleBarTheme.Apply();

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "trayicon.ico");
        if (File.Exists(iconPath))
            _appWindow.SetIcon(iconPath);

        CenterSpotlightBounds(windowId);

        ViewModel.TtsAudioReady += OnTtsAudioReady;
        ViewModel.Messages.CollectionChanged += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
                MessagesScroller.ChangeView(null, MessagesScroller.ScrollableHeight, null));
        };
        this.Closed += OnClosed;
    }

    private void CenterSpotlightBounds(Microsoft.UI.WindowId windowId)
    {
        var dpi = GetDpiForWindow(_hWnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(400 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(420 * scale);
        }

        var w = (int)Math.Round(540 * scale);
        var h = (int)Math.Round(580 * scale);
        var workArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary)?.WorkArea;
        if (workArea is { Width: > 0, Height: > 0 })
        {
            var x = workArea.Value.X + Math.Max(0, (workArea.Value.Width - w) / 2);
            var y = workArea.Value.Y + Math.Max(0, (workArea.Value.Height - h) / 3);
            _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, Math.Min(w, workArea.Value.Width), Math.Min(h, workArea.Value.Height)));
        }
        else
        {
            _appWindow.Resize(new Windows.Graphics.SizeInt32(w, h));
        }
    }

    public async Task PrepareAsync(string? pipelineId = null, bool startListening = false)
    {
        BringToFront();
        PromptBox.Focus(FocusState.Programmatic);
        await ViewModel.LoadPipelinesAsync(pipelineId);
        if (startListening && !ViewModel.IsListening)
        {
            await ViewModel.ToggleVoiceAsync();
        }
    }

    public void BringToFront()
    {
        _appWindow.Show();
        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
        _ = SetForegroundWindow(_hWnd);
    }

    public void ApplyRequestedTheme(ElementTheme requested)
    {
        RootGrid.RequestedTheme = requested;
        _titleBarTheme.Apply();
    }

    private void OnTtsAudioReady(string audioUrl)
    {
        if (!Uri.TryCreate(audioUrl, UriKind.Absolute, out var uri))
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                _mediaPlayer ??= new MediaPlayer();
                _mediaPlayer.Source = MediaSource.CreateFromUri(uri);
                _mediaPlayer.Play();
            }
            catch { }
        });
    }

    private async void PromptBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.CanSend)
        {
            e.Handled = true;
            await ViewModel.SendTextAsync();
        }
    }

    private void EscapeAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        this.Closed -= OnClosed;
        _titleBarTheme.Dispose();
        ViewModel.TtsAudioReady -= OnTtsAudioReady;
        _ = ViewModel.StopVoiceCaptureAsync();
        try { _mediaPlayer?.Dispose(); } catch { }
        _mediaPlayer = null;
        App.Current.OnAssistWindowClosed(this);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);
}
