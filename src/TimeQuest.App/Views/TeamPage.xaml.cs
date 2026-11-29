using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;
using Windows.ApplicationModel.DataTransfer;

namespace TimeQuest.App.Views;

public sealed partial class TeamPage : Page
{
    public TeamViewModel Vm { get; } = App.Get<TeamViewModel>();

    private void InviteCode_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        Vm.JoinCommand.Execute(null);
    }
    private RosterItem? _roleTarget;

    public TeamPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        // New announcements (Realtime) refresh the list while the page is open.
        if (!WeakReferenceMessenger.Default.IsRegistered<AnnouncementPostedMessage>(this))
            WeakReferenceMessenger.Default.Register<TeamPage, AnnouncementPostedMessage>(this, (page, m) =>
                page.DispatcherQueue.TryEnqueue(async () => await page.ReloadAsync()));
        await ReloadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => WeakReferenceMessenger.Default.UnregisterAll(this);

    private async Task ReloadAsync()
    {
        await Vm.LoadAsync();
        BuildHeader();
    }

    private void BuildHeader()
    {
        GridHeader.Children.Clear();
        GridHeader.ColumnDefinitions.Clear();
        var style = (Style)Application.Current.Resources["LunaHeaderRowTextStyle"];
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(176, 0, 0, 0) };
        foreach (var d in Vm.DayHeaders) panel.Children.Add(new TextBlock { Text = d, Width = 56, TextAlignment = TextAlignment.Center, Style = style });
        panel.Children.Add(new TextBlock { Text = "Week", Width = 70, Margin = new Thickness(4, 0, 0, 0), Style = style });
        panel.Children.Add(new TextBlock { Text = "Streak", Width = 60, Style = style });
        GridHeader.Children.Add(panel);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tab }) Vm.Tab = tab;
    }

    private void Board_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string board }) Vm.Board = board;
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(Vm.InviteCode);
        Clipboard.SetContent(data);
        Vm.Message = "Invite code copied. Paste it in your team's Discord.";
    }

    private void Assign_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(TemplatesPage));

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void DeleteAnnouncement_Click(object sender, RoutedEventArgs e) =>
        await Vm.DeleteAnnouncementAsync((AnnouncementItem)((FrameworkElement)sender).Tag);

    private async void Accept_Click(object sender, RoutedEventArgs e) => await Vm.RespondAsync(Item<ChallengeItem>(sender), accept: true);

    private async void Decline_Click(object sender, RoutedEventArgs e) => await Vm.RespondAsync(Item<ChallengeItem>(sender), accept: false);

    private async void CancelChallenge_Click(object sender, RoutedEventArgs e) => await Vm.CancelChallengeAsync(Item<ChallengeItem>(sender));

    private async void NewChallenge_Click(object sender, RoutedEventArgs e)
    {
        var opponents = Vm.Opponents;
        var opponent = new ComboBox
        {
            Header = "Teammate", ItemsSource = opponents.Select(o => o.DisplayName).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var metric = new ComboBox
        {
            Header = "Metric", ItemsSource = SocialText.Metrics.Select(m => m.Label).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var note = new TextBlock
        {
            Text = "Scores count this week (Monday to Sunday in each player's time zone). They have to accept before it starts.",
            TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["LunaMutedTextStyle"],
        };
        var dialog = Dialog("Challenge a teammate", new StackPanel { Spacing = 10, MaxWidth = 360, Children = { opponent, metric, note } }, "Send challenge");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || opponent.SelectedIndex < 0 || metric.SelectedIndex < 0) return;
        await Vm.CreateChallengeAsync(opponents[opponent.SelectedIndex].UserId, SocialText.Metrics[metric.SelectedIndex].Metric);
    }

    private void RoleMenu_Opening(object sender, object e) => _roleTarget = (sender as FlyoutBase)?.Target is FrameworkElement { Tag: RosterItem item } ? item : null;

    private async void SetRole_Click(object sender, RoutedEventArgs e)
    {
        if (_roleTarget is not { } item || sender is not FrameworkElement { Tag: string tag } || !DbEnum.TryParse<TeamRole>(tag, out var role)) return;
        await Vm.SetRoleAsync(item, role);
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var item = Item<RosterItem>(sender);
        if (await ConfirmAsync($"Remove {item.Card.DisplayName}?",
                "They leave the team, and the blocks you or your assistants assigned to them are removed from their plan. They can rejoin with the invite code.",
                "Remove"))
            await Vm.RemoveMemberAsync(item);
    }

    private async void RegenerateCode_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync("Create a new invite code?", "The current code stops working. Members already on the team stay.", "New code"))
            await Vm.RegenerateCodeAsync();
    }

    private async void Leave_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync($"Leave {Vm.Team?.Name ?? "the team"}?",
                "Blocks your coach assigned to you are removed from your plan. You can rejoin later with an invite code.", "Leave team"))
            await Vm.LeaveAsync();
    }

    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).Tag;

    private async Task<bool> ConfirmAsync(string title, string text, string primary) =>
        await Dialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 }, primary).ShowAsync() == ContentDialogResult.Primary;

    private ContentDialog Dialog(string title, object content, string primary) => new()
    {
        XamlRoot = XamlRoot,
        Title = title,
        Content = content,
        PrimaryButtonText = primary,
        CloseButtonText = "Cancel",
        DefaultButton = ContentDialogButton.Primary,
        RequestedTheme = ActualTheme, // popups don't inherit the root's theme
    };

    /// <summary>C4: edit a coach-assigned block; future quests regenerate server-side.</summary>
    private async void EditBlock_Click(object sender, RoutedEventArgs e)
    {
        var block = (ScheduleBlock)((FrameworkElement)sender).Tag;
        var title = new TextBox { Header = "Title", Text = block.Title, MaxLength = 80 };
        var weekday = new ComboBox
        {
            Header = "Day", ItemsSource = Enumerable.Range(1, 7).Select(d => IsoWeekday.ToDayOfWeek(d).ToString()).ToList(),
            SelectedIndex = block.Weekday - 1, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var start = new TimePicker { Header = "Start", Time = block.StartTime.ToTimeSpan(), MinuteIncrement = 15, ClockIdentifier = "24HourClock" };
        var duration = new NumberBox { Header = "Duration (min)", Value = block.DurationMin, Minimum = 15, Maximum = 240, SmallChange = 15, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var notes = new TextBox { Header = "Coach note", Text = block.Notes ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 80, MaxLength = 2000 };
        var active = new CheckBox { Content = "Keep this block in the plan", IsChecked = block.Active };
        var team = new CheckBox { Content = "Apply to everyone on the team who has this block" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Edit assigned block",
            Content = new StackPanel { Spacing = 10, Width = 360, Children = { title, weekday, start, duration, notes, active, team } },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ActualTheme, // popups don't inherit the root's theme
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var t = start.Time;
        var newStart = new TimeOnly(t.Hours, t.Minutes / 15 * 15);
        var newDuration = double.IsNaN(duration.Value) ? block.DurationMin : (int)duration.Value;
        var changes = new AssignedBlockChanges(
            Title: title.Text.Trim() != block.Title ? title.Text.Trim() : null,
            Weekday: weekday.SelectedIndex + 1 != block.Weekday ? weekday.SelectedIndex + 1 : null,
            StartTime: newStart != block.StartTime ? newStart : null,
            DurationMin: newDuration != block.DurationMin ? newDuration : null,
            Notes: notes.Text != (block.Notes ?? "") ? notes.Text : null,
            Active: active.IsChecked != block.Active ? active.IsChecked : null);
        if (changes == new AssignedBlockChanges()) return;
        await Vm.UpdateAssignedAsync(block, changes, team.IsChecked == true);
    }
}
