using HAWindows.Dsc;
using HAWindows.Helpers;
using HAWindows.Widgets;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace HAWindows;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (DscCliEntryPoint.IsDscInvocation(args))
        {
            return DscCliEntryPoint.Run(args);
        }

        if (WidgetComServer.IsComServerInvocation(args))
        {
            return WidgetComServer.Run();
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();

        var mainInstance = AppInstance.FindOrRegisterForKey(LaunchArguments.SingleInstanceKey);
        if (!mainInstance.IsCurrent)
        {
            var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            Task.Run(() => mainInstance.RedirectActivationToAsync(activationArgs).AsTask())
                .GetAwaiter()
                .GetResult();
            return 0;
        }

        var startMinimized = LaunchArguments.HasMinimizedFlag(args) ||
                             LaunchArguments.HasMinimizedFlag(Environment.GetCommandLineArgs().Skip(1));
        var kioskMode = LaunchArguments.HasKioskFlag(args) ||
                        LaunchArguments.HasKioskFlag(Environment.GetCommandLineArgs().Skip(1));

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(mainInstance, startMinimized, kioskMode);
        });

        return 0;
    }
}
