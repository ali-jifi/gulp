using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed record QuestDetailArgs(Guid QuestId, bool StartNow = false);

public sealed partial class QuestDetailPage : Page
{
    public QuestDetailViewModel Vm { get; } = App.Get<QuestDetailViewModel>();

    public QuestDetailPage() => InitializeComponent();

    public static string RatingText(string? summary) => summary ?? "Optional: rate this session so your weekly review can tune your plan.";

    public static string RateButtonText(string? summary) => summary is null ? "Rate session" : "Edit rating";

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is QuestDetailArgs args) await Vm.LoadAsync(args.QuestId, args.StartNow);
    }
}
