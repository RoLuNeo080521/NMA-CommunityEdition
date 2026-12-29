using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NexusMods.Hashing.xxHash3;
using NexusMods.Sdk.FileStore;

namespace NexusMods.Games.CreationEngine.Plugins;

/// <summary>
/// Reads the plugins of the game and of the mods. Each one is only read once.
/// </summary>
internal sealed class PluginReader(IStreamSourceDispatcher streamSource, ILogger<PluginReader> logger)
{
    /// <summary>
    /// The plugins already read. Null for a damaged one.
    /// </summary>
    private readonly ConcurrentDictionary<(Hash Hash, bool OnlyHeader), PluginRecords?> _plugins = new();

    /// <param name="Plugin">Null when the plugin is damaged, or not available, like a file of the game that isn't backed up yet.</param>
    public readonly record struct Result(PluginRecords? Plugin, bool IsDamaged);

    /// <param name="onlyHeader">Whether to only read the header, which has the masters. Enough for the large plugins of the game.</param>
    public async ValueTask<Result> Read(Hash hash, bool onlyHeader, CancellationToken cancellationToken = default)
    {
        if (_plugins.TryGetValue((hash, onlyHeader), out var plugin)) return new Result(plugin, IsDamaged: plugin is null);

        await using var stream = await streamSource.OpenAsync(hash, cancellationToken);
        if (stream is null) return new Result(Plugin: null, IsDamaged: false);

        try
        {
            plugin = PluginRecords.Read(stream, onlyHeader);
        }
        catch (InvalidDataException e)
        {
            logger.LogWarning(e, "The plugin with the hash {Hash} is damaged", hash);
        }

        _plugins[(hash, onlyHeader)] = plugin;
        return new Result(plugin, IsDamaged: plugin is null);
    }
}
