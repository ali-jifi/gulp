using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;
using Windows.ApplicationModel.DataTransfer;

namespace TimeQuest.App.Views;

public sealed partial class TeamPage : Page
{
    public TeamViewModel Vm { get; } = App.Get<TeamViewModel>();

    public TeamPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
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

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(Vm.InviteCode);
        Clipboard.SetContent(data);
        Vm.Message = "Invite code copied. Paste it in your team's Discord.";
    }

    private void Assign_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(TemplatesPage));

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await Vm.LoadAsync();
        BuildHeader();
    }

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
