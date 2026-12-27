using GameLauncher.Core.Api;
using GameLauncher.Core.Authentication;
using GameLauncher.DevTool.Checks;
using GameLauncher.DevTool.Credentials;
using GameLauncher.DevTool.Operations;
using GameLauncher.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameLauncher.DevTool;

/// <summary>The launcher's publishing clients, with a developer token in place of a session.</summary>
public sealed class ToolHost : IDisposable
{
    private readonly ServiceProvider? _provider;
    private readonly IServerReachability? _reachability;

    public ToolHost(ToolConnection connection)
    {
        ServiceCollection services = new();
        // No sink: what a client logs is a URL or a header, and the answer goes to stdout.
        services.AddLogging(builder => builder.ClearProviders());
        services.AddSingleton<IAccessTokenSource>(connection);
        services.AddPublishingTools(connection.Server);
        services.AddSingleton<BuildCheck>();
        services.AddSingleton<ToolServices>();
        _provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Services = _provider.GetRequiredService<ToolServices>();
        _reachability = _provider.GetRequiredService<IServerReachability>();
    }

    /// <summary>For tests, which bring their own clients.</summary>
    internal ToolHost(ToolServices services)
    {
        Services = services;
    }

    public ToolServices Services { get; }

    /// <summary>
    /// Forgets that the server was unreachable a moment ago. The launcher waits before it asks
    /// again; here somebody has just asked.
    /// </summary>
    public void RetryNow() => _reachability?.RetryNow();

    public void Dispose() => _provider?.Dispose();
}
