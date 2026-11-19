using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

/// <summary>AI proposal review (initial and adaptive). Cached so Back returns to a finished proposal without regenerating.</summary>
public sealed partial class ProposalPage : Page
{
    public ProposalViewModel Vm { get; } = App.Get<ProposalViewModel>();
    private readonly DispatcherQueueTimer _timer;
    private DateTimeOffset _busySince;

    public ProposalPage()
    {
        InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) =>
        {
            // No real progress is reported: ease toward the end over roughly the expected 20-60 s.
            var seconds = (DateTimeOffset.Now - _busySince).TotalSeconds;
            WaitBar.Value = 95 * (1 - Math.Exp(-seconds / 20));
            ElapsedText.Text = $"{(int)seconds} s";
        };
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ProposalViewModel.IsBusy)) return;
            if (Vm.IsBusy) { _busySince = DateTimeOffset.Now; ElapsedText.Text = "0 s"; WaitBar.Value = 0; _timer.Start(); }
            else _timer.Stop();
        };
        Vm.Done += (_, message) =>
        {
            App.Get<Navigator>().To(typeof(WeekPage));
            ShellPage.Current?.ShowMessage("Schedule updated", message, InfoBarSeverity.Success);
        };
        // Category colors are computed per theme: rebind the lists when the theme switches.
        ActualThemeChanged += (_, _) =>
        {
            DaysList.ItemsSource = null;
            DaysList.ItemsSource = Vm.Days;
            ChangesList.ItemsSource = null;
            ChangesList.ItemsSource = Vm.Changes;
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is not ProposalArgs args) return;
        if (e.NavigationMode == NavigationMode.Back && ReferenceEquals(args, Vm.Args)) return;
        await Vm.StartAsync(args);
    }

    private void Templates_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(TemplatesPage));

    private void Week_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(WeekPage));

    private void Questionnaire_Click(object sender, RoutedEventArgs e) =>
        App.Get<Navigator>().To(typeof(QuestionnairePage), Vm.Args?.Answers);
}
