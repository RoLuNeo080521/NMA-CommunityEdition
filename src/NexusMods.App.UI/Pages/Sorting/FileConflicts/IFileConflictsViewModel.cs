using System.ComponentModel;
using NexusMods.UI.Sdk;
using R3;

namespace NexusMods.App.UI.Pages.Sorting;

public interface IFileConflictsViewModel : IViewModelInterface
{
    R3.ReactiveCommand SwitchSortDirectionCommand { get; }
    
    FileConflictsTreeDataGridAdapter TreeDataGridAdapter { get; }

    IReadOnlyBindableReactiveProperty<ListSortDirection> SortDirectionCurrent { get; }

    IReadOnlyBindableReactiveProperty<bool> IsAscending { get; }

    /// <summary>
    /// Suggests changes to the order of the mods, and applies the ones that the player accepts.
    /// </summary>
    R3.ReactiveCommand<Unit> RecommendOrderCommand { get; }

    /// <summary>
    /// Restores the order from before the last recommended changes.
    /// </summary>
    R3.ReactiveCommand<Unit> UndoRecommendedOrderCommand { get; }
}
