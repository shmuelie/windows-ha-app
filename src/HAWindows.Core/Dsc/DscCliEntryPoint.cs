using System.Runtime.InteropServices;
using Shmuelie.Dsc.Hosting;

namespace HAWindows.Dsc;

/// <summary>
/// Fast-path CLI entry point for `hawindows.exe dsc ...` invocations.
/// Runs before WinRT/WinUI/single-instance initialization.
/// </summary>
public static partial class DscCliEntryPoint
{
    public const string SubcommandName = "dsc";
    public const string ExecutableAlias = "hawindows.exe";
    public const string ResourceVersion = "1.0.0";

    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static bool IsDscInvocation(string[]? args) =>
        args is { Length: > 0 } &&
        string.Equals(args[0], SubcommandName, StringComparison.OrdinalIgnoreCase);

    public static DscResourceHost CreateHost(string? defaultConfigPath = null) =>
        new DscResourceHostBuilder(ExecutableAlias, ResourceVersion)
        {
            Description = "Microsoft DSC v3 resources for HA Windows.",
        }
        .AddResource(new DscSettingsResourceHandler(defaultConfigPath))
        .AddResource(new DscSensorResourceHandler(defaultConfigPath))
        .Build();

    public static int Run(string[] args)
    {
        if (!Console.IsOutputRedirected && !Console.IsInputRedirected)
        {
            _ = AttachConsole(AttachParentProcess);
        }

        return RunAsync(args, Console.In, Console.Out, Console.Error, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    public static Task<int> RunAsync(
        string[] args,
        TextReader stdin,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        var remaining = ParseGlobalOptions(args, out var configPath, out var error);
        if (error is not null)
        {
            stderr.WriteLine(error);
            return Task.FromResult(DscHostExitCodes.InvalidInput);
        }

        var host = CreateHost(configPath);
        return host.RunAsync(remaining, stdin, stdout, stderr, cancellationToken);
    }

    internal static string[] ParseGlobalOptions(string[] args, out string? configPath, out string? error)
    {
        configPath = null;
        error = null;

        int start = IsDscInvocation(args) ? 1 : 0;
        var forwarded = new List<string>(Math.Max(0, args.Length - start));

        for (int i = start; i < args.Length; i++)
        {
            var token = args[i];
            if (string.Equals(token, "--config", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    error = "Missing value for --config option.";
                    return [];
                }

                configPath = args[++i].Trim();
                continue;
            }

            if (token.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
            {
                var value = token["--config=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    error = "Missing value for --config option.";
                    return [];
                }

                configPath = value;
                continue;
            }

            forwarded.Add(token);
        }

        return forwarded.ToArray();
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);
}
