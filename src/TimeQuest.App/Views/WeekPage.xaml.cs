using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Controls;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Views;

public sealed partial class WeekPage : Page
{
    public WeekViewModel Vm { get; } = App.Get<WeekViewModel>();
    private bool _dialogOpen;

    public WeekPage()
    {
        InitializeComponent();
        Legend.ItemsSource = LegendItem.All;
        Calendar.CreateRequested += async (_, slot) => await EditAsync(Vm.NewBlock(slot.Weekday, slot.StartMinute), isNew: true);
        Calendar.BlockClicked += async (_, block) => await EditAsync(block, isNew: false);
        Calendar.BlockChanged += async (_, block) =>
        {
            await Vm.SaveAsync(block, isNew: false);
            Render();
        };
        SizeChanged += (_, e) =>
        {
            ApplyLayout(e.NewSize.Width);
            if (_narrow == true) FitCalendar(e.NewSize.Height);
        };
    }

    /// <summary>Narrow layout: the calendar fills the visible height; today's quests are one scroll below.</summary>
    private void FitCalendar(double pageHeight)
    {
        if (!Calendar.IsLoaded) return;
        CalendarRow.Height = new GridLength(Math.Max(360, pageHeight - Calendar.TransformToVisual(Layout).TransformPoint(default).Y - 8));
    }

    private const double NarrowWidth = 980;
    private bool? _narrow;

    /// <summary>
    /// Narrow pages (e.g. 1360x860 at 150%) give the calendar the full width and move today's quests below it; the page
    /// then scrolls and the calendar keeps a fixed height.
    /// </summary>
    private void ApplyLayout(double width)
    {
        var narrow = width < NarrowWidth;
        if (_narrow == narrow) return;
        _narrow = narrow;
        SideColumn.Width = new GridLength(narrow ? 0 : 260);
        Layout.ColumnSpacing = narrow ? 0 : 16;
        CalendarRow.Height = narrow ? new GridLength(Math.Max(360, ActualHeight - 120)) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(SidePanel, narrow ? 0 : 1);
        Grid.SetRow(SidePanel, narrow ? 3 : 1);
        Grid.SetRowSpan(SidePanel, narrow ? 1 : 2);
        SidePanel.Margin = new Thickness(0, narrow ? 4 : 0, 0, 0);
        SidePanel.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        PageScroll.VerticalScrollMode = narrow ? ScrollMode.Enabled : ScrollMode.Disabled;
        PageScroll.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        Vm.State.QuestsChanged += OnQuestsChanged;
        await ReloadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => Vm.State.QuestsChanged -= OnQuestsChanged;

    private async void OnQuestsChanged(object? sender, EventArgs e) => await ReloadAsync();

    private async Task ReloadAsync()
    {
        await Vm.LoadAsync();
        Render();
    }

    private void Render()
    {
        Calendar.IsReadOnly = Vm.IsReadOnly;
        Calendar.SetData(Vm.Blocks, Vm.WeekStart, Vm.NowLocal, Vm.OverlappingIds);
        NoQuestsText.Visibility = Vm.Today.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Quest_Click(object sender, RoutedEventArgs e)
    {
        var item = (QuestItem)((FrameworkElement)sender).Tag;
        App.Get<Navigator>().To(typeof(QuestDetailPage), new QuestDetailArgs(item.Quest.Id));
    }

    private void Templates_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(TemplatesPage));

    private void Questionnaire_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(QuestionnairePage));

    private async Task EditAsync(ScheduleBlock block, bool isNew)
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            var locked = block.IsAssigned || Vm.IsReadOnly;
            var title = new TextBox { Header = "Title", Text = block.Title, MaxLength = 80, IsReadOnly = locked, PlaceholderText = "e.g. Ranked queue" };
            var category = new ComboBox { Header = "Category", ItemsSource = Enum.GetValues<Category>(), SelectedItem = block.Category, IsEnabled = !locked, HorizontalAlignment = HorizontalAlignment.Stretch };
            var weekday = new ComboBox
            {
                Header = "Day",
                ItemsSource = Enumerable.Range(1, 7).Select(d => IsoWeekday.ToDayOfWeek(d).ToString()).ToList(),
                SelectedIndex = block.Weekday - 1,
                IsEnabled = !locked,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var start = new TimePicker { Header = "Start", Time = block.StartTime.ToTimeSpan(), MinuteIncrement = 15, ClockIdentifier = "24HourClock", IsEnabled = !locked };
            var duration = new NumberBox
            {
                Header = "Duration (min)", Value = block.DurationMin, Minimum = Defaults.MinBlockDurationMin, Maximum = Defaults.MaxBlockDurationMin,
                SmallChange = 15, LargeChange = 60, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, IsEnabled = !locked,
            };
            var notes = new TextBox
            {
                Header = block.IsAssigned ? "Coach note" : "Notes (optional)", Text = block.Notes ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                MaxLength = 2000, Height = 90, IsReadOnly = locked,
            };
            var panel = new StackPanel { Spacing = 10, Width = 380 };
            if (block.IsAssigned)
                panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = "Assigned by your coach", Message = "This block is locked. Add your own blocks around it." });
            panel.Children.Add(title);
            panel.Children.Add(category);
            panel.Children.Add(weekday);
            panel.Children.Add(start);
            panel.Children.Add(duration);
            panel.Children.Add(notes);

            var quest = isNew ? null : Vm.QuestFor(block);
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = isNew ? "New block" : block.Title,
                Content = new ScrollViewer { Content = panel },
                PrimaryButtonText = locked ? "" : "Save",
                SecondaryButtonText = quest is not null ? "Open quest" : "",
                CloseButtonText = locked ? "Close" : "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = ActualTheme, // popups don't inherit the root's theme
            };
            var deleteRequested = false;
            if (!isNew && !locked)
            {
                var delete = new Button { Content = "Delete block", Foreground = Themes.LunaTheme.Brush("LunaDangerBrush") };
                delete.Click += (_, _) => { deleteRequested = true; dialog.Hide(); };
                panel.Children.Add(delete);
            }

            var result = await dialog.ShowAsync();
            if (deleteRequested)
            {
                await Vm.DeleteAsync(block);
                Render();
                return;
            }
            if (result == ContentDialogResult.Secondary && quest is not null)
            {
                App.Get<Navigator>().To(typeof(QuestDetailPage), new QuestDetailArgs(quest.Id));
                return;
            }
            if (result != ContentDialogResult.Primary || locked) return;

            var t = start.Time;
            var edited = block with
            {
                Title = title.Text.Trim(),
                Category = (Category)category.SelectedItem,
                Weekday = weekday.SelectedIndex + 1,
                StartTime = new TimeOnly(t.Hours, t.Minutes / 15 * 15),
                DurationMin = double.IsNaN(duration.Value) ? 60 : (int)Math.Round(duration.Value),
                Notes = string.IsNullOrWhiteSpace(notes.Text) ? null : notes.Text.Trim(),
            };
            if (await Vm.SaveAsync(edited, isNew)) Render();
        }
        finally
        {
            _dialogOpen = false;
        }
    }
}
