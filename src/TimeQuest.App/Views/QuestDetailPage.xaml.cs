using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed record QuestDetailArgs(Guid QuestId, bool StartNow = false);

public sealed partial class QuestDetailPage : Page
{
    public QuestDetailViewModel Vm { get; } = App.Get<QuestDetailViewModel>();

    public QuestDetailPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is QuestDetailArgs args) await Vm.LoadAsync(args.QuestId, args.StartNow);
    }
}
