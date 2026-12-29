using NexusMods.Abstractions.Games;
using NexusMods.Sdk.Games;

namespace NexusMods.Games.CreationEngine.Abstractions;

/// <summary>
/// A common interface for all games that use the creation engine.
/// </summary>
public interface ICreationEngineGame : IGame
{
    public GamePath PluginsFile { get; }

    /// <summary>
    /// The name that LOOT, a community tool that sorts plugins, gives to the game in https://github.com/loot.
    /// </summary>
    public string LootName { get; }
}
