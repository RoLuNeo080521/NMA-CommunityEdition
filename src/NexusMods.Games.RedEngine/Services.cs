using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NexusMods.Abstractions.Games;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers.Conflicts;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Settings;
using NexusMods.Games.RedEngine.Cyberpunk2077;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Games.RedEngine.Cyberpunk2077.Models;
using NexusMods.Games.RedEngine.Cyberpunk2077.SortOrder;
using NexusMods.Games.RedEngine.Witcher3;
using NexusMods.Games.RedEngine.Witcher3.Emitters;

namespace NexusMods.Games.RedEngine;

public static class Services
{
    public static IServiceCollection AddRedEngineGames(this IServiceCollection services)
    {
        services.AddGame<Cyberpunk2077Game>()
            .AddRedModInfoFileModel()
            .AddRedModSortOrderModel()
            .AddRedModLoadoutGroupModel()
            .AddRedModSortOrderItemModel()
            .AddRedModQueriesSql()
            .AddSingleton<RedModSortOrderVariety, RedModSortOrderVariety>()
            .AddSingleton<ITool, RunCyberpunk2077Game>()
            .AddSingleton<ITool, RedModDeployTool>()
            .AddSingleton<ArchiveConflictsEmitter>()
            .AddSettings<Cyberpunk2077Settings>();
        services.AddGame<Witcher3Game>()
            .AddSingleton<ITool, RunWitcher3Game>()
            .AddSingleton<ModFolderConflictsEmitter>();

        services.TryAddEnumerable([
            ServiceDescriptor.Singleton<IModOrderProvider, ArchiveOrderProvider>(),
            ServiceDescriptor.Singleton<IModOrderProvider, ModFolderOrderProvider>(),
        ]);
        return services;
    }
}
