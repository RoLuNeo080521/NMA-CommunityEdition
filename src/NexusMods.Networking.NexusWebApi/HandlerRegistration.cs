using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusMods.Sdk;

namespace NexusMods.Networking.NexusWebApi;

internal class HandlerRegistration : BackgroundService
{
    private readonly ILogger _logger;
    private readonly IOSInterop _osInterop;

    public HandlerRegistration(
        ILogger<HandlerRegistration> logger,
        IOSInterop osInterop)
    {
        _logger = logger;
        _osInterop = osInterop;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Test hosts start this service too; registering from them points nxm:// links at the test binary.
        var entryAssembly = Assembly.GetEntryAssembly()?.GetName().Name;
        if (entryAssembly != "NMAcommunity.App")
        {
            _logger.LogInformation("Not registering the nxm handler from `{EntryAssembly}`, it isn't the app", entryAssembly);
            return;
        }

        try
        {
            await _osInterop.RegisterUriSchemeHandler(scheme: "nxm", cancellationToken: stoppingToken);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Exception while registering handler for nxm links");
        }
    }
}
