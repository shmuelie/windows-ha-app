using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using HAWindows.CommandPalette;
using HAWindows.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.Windows.Widgets.Providers;
using WinRT;

namespace HAWindows.Widgets;

/// <summary>
/// Native AOT-safe COM local server host for Windows 11 Widgets Board (-RegisterProcessAsComServer).
/// </summary>
public static partial class WidgetComServer
{
    public const string ComServerArg = "-RegisterProcessAsComServer";
    public static readonly Guid ProviderClsid = new("8C3A7E4B-5D21-4F92-9A63-1E7C4D8B2F10");

    private const uint CLSCTX_LOCAL_SERVER = 0x4;
    private const uint REGCLS_MULTIPLEUSE = 1;
    private const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);

    public static bool IsComServerInvocation(string[] args) =>
        args.Any(a => string.Equals(a, ComServerArg, StringComparison.OrdinalIgnoreCase));

    public static int Run()
    {
        ComWrappersSupport.InitializeComWrappers();

        var settings = new SettingsService(DesktopAppStoragePaths.Default, Helpers.DpapiSecretProtector.Instance);
        settings.LoadAsync().GetAwaiter().GetResult();

        using var tokenService = new TokenService(settings);
        using var api = new HaApiService(settings, tokenService);
        var webhook = new WebhookService(settings, api);
        var quickControls = new QuickControlsService(settings, webhook, api);
        using var emptySignal = new ManualResetEventSlim(false);

        var provider = new HaWidgetProvider(settings, quickControls, emptySignal);
        var factory = new WidgetProviderClassFactory(provider);
        var cmdPalExtension = new HaCommandPaletteExtension(settings, quickControls);
        var cmdPalFactory = new CommandPaletteClassFactory(cmdPalExtension);
        var wrappers = new StrategyBasedComWrappers();
        nint factoryPtr = wrappers.GetOrCreateComInterfaceForObject(factory, CreateComInterfaceFlags.None);
        nint cmdPalFactoryPtr = wrappers.GetOrCreateComInterfaceForObject(cmdPalFactory, CreateComInterfaceFlags.None);

        uint cookie = 0;
        uint cmdPalCookie = 0;
        var clsid = ProviderClsid;
        var cmdPalClsid = HaCommandPaletteExtension.ExtensionClsid;
        int hr = CoRegisterClassObject(in clsid, factoryPtr, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, out cookie);
        int cmdPalHr = CoRegisterClassObject(in cmdPalClsid, cmdPalFactoryPtr, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, out cmdPalCookie);
        Marshal.Release(factoryPtr);
        Marshal.Release(cmdPalFactoryPtr);

        if (hr < 0 && cmdPalHr < 0)
            return hr;

        try
        {
            emptySignal.Wait();
        }
        finally
        {
            if (cookie != 0)
                _ = CoRevokeClassObject(cookie);
            if (cmdPalCookie != 0)
                _ = CoRevokeClassObject(cmdPalCookie);
            cmdPalExtension.Dispose();
        }

        return 0;
    }

    public static async Task PushActiveWidgetsUpdateAsync(SettingsService settings, QuickControlsService quickControls)
    {
        try
        {
            var provider = new HaWidgetProvider(settings, quickControls);
            await provider.UpdateAllActiveWidgetsAsync();
        }
        catch { }
    }

    [GeneratedComInterface]
    [Guid("00000001-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IClassFactory
    {
        [PreserveSig]
        int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject);

        [PreserveSig]
        int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
    }

    [GeneratedComClass]
    internal sealed partial class WidgetProviderClassFactory(HaWidgetProvider provider) : IClassFactory
    {
        public int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject)
        {
            ppvObject = 0;
            if (pUnkOuter != 0)
                return CLASS_E_NOAGGREGATION;

            nint ccw = MarshalInterface<IWidgetProvider>.FromManaged(provider);
            if (ccw == 0)
                return unchecked((int)0x80004005);

            try
            {
                return Marshal.QueryInterface(ccw, in riid, out ppvObject);
            }
            finally
            {
                Marshal.Release(ccw);
            }
        }

        public int LockServer(bool fLock) => 0;
    }

    [GeneratedComClass]
    internal sealed partial class CommandPaletteClassFactory(HaCommandPaletteExtension extension) : IClassFactory
    {
        public int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject)
        {
            ppvObject = 0;
            if (pUnkOuter != 0)
                return CLASS_E_NOAGGREGATION;

            nint ccw = MarshalInterface<IExtension>.FromManaged(extension);
            if (ccw == 0)
                return unchecked((int)0x80004005);

            try
            {
                return Marshal.QueryInterface(ccw, in riid, out ppvObject);
            }
            finally
            {
                Marshal.Release(ccw);
            }
        }

        public int LockServer(bool fLock) => 0;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoRegisterClassObject(
        in Guid rclsid,
        nint pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [LibraryImport("ole32.dll")]
    private static partial int CoRevokeClassObject(uint dwRegister);
}
