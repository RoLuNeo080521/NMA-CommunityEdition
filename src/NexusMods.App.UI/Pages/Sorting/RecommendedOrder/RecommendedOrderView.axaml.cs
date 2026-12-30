using NexusMods.UI.Sdk;
using R3;
using ReactiveUI;

namespace NexusMods.App.UI.Pages.Sorting;

public partial class RecommendedOrderView : R3UserControl<IRecommendedOrderViewModel>
{
    public RecommendedOrderView()
    {
        InitializeComponent();

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(view => view.ViewModel)
                .ToObservable()
                .WhereNotNull()
                .Subscribe(this, static (viewModel, view) =>
                {
                    view.IntroductionGrid.IsVisible = viewModel.Sections.Count > 0;
                    view.ToggleAllButton.IsVisible = viewModel.HasRecommendations;

                    // The suggestions below shouldn't move when the player ticks one and this text gets longer
                    view.ConsequencesText.MinHeight = viewModel.CanRenameFiles ? 72 : 0;
                    view.NotesPanel.IsVisible = viewModel.Notes.Count > 0;
                })
                .AddTo(disposables);
        });
    }
}
