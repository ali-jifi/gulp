using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class ShellPage : Page
{
    private readonly Navigator _nav = App.Get<Navigator>();
    private readonly ReminderService _reminders = App.Get<ReminderService>();
    private PlannedReminder? _banner;
    private bool _syncingSelection;

    public static ShellPage? Current { get; private set; }
    public AppState State { get; } = App.Get<AppState>();

    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["Week"] = typeof(WeekPage),
        ["Team"] = typeof(TeamPage),
        ["Templates"] = typeof(TemplatesPage),
        ["Profile"] = typeof(ProfilePage),
    };

    public ShellPage()
    {
        InitializeComponent();
        _nav.Content = ContentFrame;
        _nav.ContentNavigated += (_, page) => SyncSelection(page);
        Current = this;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _nav.To(e.Parameter as Type ?? typeof(WeekPage));
        RefreshMissed();
    }

    public void ShowReminder(PlannedReminder r)
    {
        _banner = r;
        ReminderBar.Title = r.Reminder.Title;
        ReminderBar.Message = r.Reminder.Body;
        ReminderPrimary.Content = r.IsBreak ? "Done" : "Start";
        ReminderBar.IsOpen = true;
        RefreshMissed();
    }

    public void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        MessageBar.Title = title;
        MessageBar.Message = message;
        MessageBar.Severity = severity;
        MessageBar.IsOpen = true;
    }

    public void RefreshMissed()
    {
        var missed = _reminders.Missed(DateTimeOffset.UtcNow).Where(m => m.Id != _banner?.Id || !ReminderBar.IsOpen).ToList();
        MissedList.ItemsSource = missed;
        MissedCount.Text = missed.Count.ToString();
        NoMissedText.Visibility = missed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ReminderPrimary_Click(object sender, RoutedEventArgs e)
    {
        ReminderBar.IsOpen = false;
        if (_banner is null) return;
        await App.Window.PerformReminderActionAsync(_banner.IsBreak ? ReminderAction.Ack : ReminderAction.Start, _banner, null);
    }

    private async void ReminderSnooze_Click(object sender, RoutedEventArgs e)
    {
        ReminderBar.IsOpen = false;
        if (_banner is null) return;
        await App.Window.PerformReminderActionAsync(ReminderAction.Snooze, _banner, null);
    }

    private async void MissedOpen_Click(object sender, RoutedEventArgs e)
    {
        var r = (PlannedReminder)((FrameworkElement)sender).Tag;
        MissedButton.Flyout.Hide();
        if (r.IsBreak) await App.Window.PerformReminderActionAsync(ReminderAction.Ack, r, null);
        else await App.Window.PerformReminderActionAsync(ReminderAction.Open, r, null);
    }

    private async void MissedDismiss_Click(object sender, RoutedEventArgs e) =>
        await App.Window.PerformReminderActionAsync(ReminderAction.Dismiss, (PlannedReminder)((FrameworkElement)sender).Tag, null);

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingSelection) return;
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && Pages.TryGetValue(tag, out var page)) _nav.To(page);
    }

    private void Nav_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => _nav.GoBack();

    private void SyncSelection(Type page)
    {
        var tag = Pages.FirstOrDefault(p => p.Value == page).Key;
        _syncingSelection = true;
        Nav.SelectedItem = tag switch
        {
            "Week" => WeekItem,
            "Team" => TeamItem,
            "Templates" => TemplatesItem,
            "Profile" => ProfileItem,
            _ => Nav.SelectedItem,
        };
        _syncingSelection = false;
    }
}
