using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.Views;

public sealed partial class ReviewPage : Page
{
    private const double NarrowWidth = 760;

    public ReviewViewModel Vm { get; } = App.Get<ReviewViewModel>();

    public ReviewPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        // Delta and category colors are theme brushes built in code: rebuild them on a theme switch.
        ActualThemeChanged += (_, _) =>
        {
            Vm.Apply();
            CategoryList.ItemsSource = null;
            CategoryList.ItemsSource = Vm.Categories;
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        await Vm.LoadAsync(e.Parameter as DateOnly?);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        SleepButton.IsEnabled = CheckinButton.IsEnabled = EmptySleepButton.IsEnabled = EmptyCheckinButton.IsEnabled = !Vm.IsOffline;
    }

    private void Week_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(WeekPage));

    /// <summary>Two columns of group boxes, stacked into one on narrow windows.</summary>
    private void ApplyLayout(double width)
    {
        var narrow = width < NarrowWidth;
        RightColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(RightStack, narrow ? 0 : 1);
        Grid.SetRow(RightStack, narrow ? 1 : 0);
        Columns.ColumnSpacing = narrow ? 0 : 16;
    }

    /// <summary>Pick a night of the reviewed week (up to today) to log or edit.</summary>
    private void LogSleep_Click(object sender, RoutedEventArgs e)
    {
        var today = TimeZones.LocalDate(DateTimeOffset.UtcNow, App.Get<AppState>().TimeZone);
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        for (var d = Vm.WeekStart.AddDays(6); d >= Vm.WeekStart; d = d.AddDays(-1))
        {
            if (d > today) continue;
            var date = d;
            var item = new MenuFlyoutItem { Text = date == today ? $"Last night ({date:ddd d MMM})" : $"Night before {date:ddd d MMM}" };
            item.Click += async (_, _) =>
            {
                if (await TrackingDialogs.SleepAsync(this, date)) await Vm.ReloadAsync();
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) return;
        menu.ShowAt((FrameworkElement)sender);
    }

    private async void Checkin_Click(object sender, RoutedEventArgs e)
    {
        if (await TrackingDialogs.CheckinAsync(this, Vm.WeekStart)) await Vm.ReloadAsync();
    }
}
