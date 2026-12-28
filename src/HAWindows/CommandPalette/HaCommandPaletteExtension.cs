using HAWindows.Models;
using HAWindows.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace HAWindows.CommandPalette;

/// <summary>
/// Windows Command Palette (com.microsoft.commandpalette) out-of-process extension hosted in HAWindows.exe.
/// </summary>
public sealed partial class HaCommandPaletteExtension : IExtension, IDisposable
{
    public static readonly Guid ExtensionClsid = new("B7F2D9A1-4E63-4A18-8C5D-2F9E1A3B7C04");

    private readonly HaCommandProvider _provider;
    private readonly ManualResetEventSlim? _disposeSignal;

    public HaCommandPaletteExtension(
        SettingsService settings,
        QuickControlsService quickControls,
        ManualResetEventSlim? disposeSignal = null)
    {
        _provider = new HaCommandProvider(settings, quickControls);
        _disposeSignal = disposeSignal;
    }

    public object? GetProvider(ProviderType providerType) =>
        providerType == ProviderType.Commands ? _provider : null;

    public void Dispose()
    {
        _provider.Dispose();
        _disposeSignal?.Set();
    }
}

internal sealed partial class HaCommandProvider : CommandProvider
{
    private readonly HaCommandPalettePage _page;
    private readonly ICommandItem[] _topLevelCommands;

    public HaCommandProvider(SettingsService settings, QuickControlsService quickControls)
    {
        Id = "Shmuelie.HAWindows";
        DisplayName = "Home Assistant";
        Icon = IconHelpers.FromRelativePath("Assets\\Square44x44Logo.png");

        _page = new HaCommandPalettePage(settings, quickControls);
        _topLevelCommands =
        [
            new CommandItem(_page)
            {
                Title = "Home Assistant",
                Subtitle = "Toggle pinned entities, run scripts, and open Assist",
            },
        ];
    }

    public override ICommandItem[] TopLevelCommands() => _topLevelCommands;
}

internal sealed partial class HaCommandPalettePage : ListPage
{
    private readonly SettingsService _settings;
    private readonly QuickControlsService _quickControls;

    public HaCommandPalettePage(SettingsService settings, QuickControlsService quickControls)
    {
        Id = "Shmuelie.HAWindows.Root";
        Icon = IconHelpers.FromRelativePath("Assets\\Square44x44Logo.png");
        Title = "Home Assistant";
        Name = "Open";
        PlaceholderText = "Search pinned Home Assistant actions or shortcuts...";
        _settings = settings;
        _quickControls = quickControls;
    }

    public override IListItem[] GetItems()
    {
        var items = new List<IListItem>
        {
            new ListItem(new OpenUrlCommand("hawindows://dashboard"))
            {
                Title = "Open Home Assistant Dashboard",
                Subtitle = "Bring HA Windows to the foreground",
                Icon = new IconInfo("\uE80F"),
            },
            new ListItem(new OpenUrlCommand("hawindows://assist"))
            {
                Title = "Ask Home Assistant Assist",
                Subtitle = "Open voice and text Assist popup",
                Icon = new IconInfo("\uE720"),
            },
            new ListItem(new OpenUrlCommand("hawindows://settings"))
            {
                Title = "Companion App Settings",
                Subtitle = "Configure sensors, servers, and notifications",
                Icon = new IconInfo("\uE713"),
            },
        };

        if (_settings.IsAuthenticated && !_settings.Data.AppLockEnabled)
        {
            foreach (var action in _quickControls.GetActions())
            {
                items.Add(new ListItem(new ExecuteQuickActionCommand(_quickControls, action))
                {
                    Title = action.DisplayName,
                    Subtitle = $"{action.Domain}.{action.Service} ({action.EntityId})",
                    Icon = new IconInfo("\uE945"),
                });
            }
        }

        return [.. items];
    }
}

internal sealed partial class ExecuteQuickActionCommand : InvokableCommand
{
    private readonly QuickControlsService _quickControls;
    private readonly QuickActionItem _action;

    public ExecuteQuickActionCommand(QuickControlsService quickControls, QuickActionItem action)
    {
        _quickControls = quickControls;
        _action = action;
        Name = "Run";
        Icon = new IconInfo("\uE945");
    }

    public override ICommandResult Invoke()
    {
        _ = _quickControls.ExecuteByIdAsync(_action.Id);
        return CommandResult.Dismiss();
    }
}
