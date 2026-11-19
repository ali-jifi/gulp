using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class TemplatesPage : Page
{
    public TemplatesViewModel Vm { get; } = App.Get<TemplatesViewModel>();

    public TemplatesPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await Vm.LoadAsync();

    private void OpenWeek_Click(object sender, RoutedEventArgs e) => App.Get<Navigator>().To(typeof(WeekPage));

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var card = (TemplateCard)((FrameworkElement)sender).Tag;
        var replace = new CheckBox { Content = "Replace my own blocks (coach-assigned blocks are kept)" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Apply {card.Name}?",
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { new TextBlock { Text = $"{card.Summary}. The blocks become your own and stay editable.", TextWrapping = TextWrapping.Wrap }, replace },
            },
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ActualTheme, // popups don't inherit the root's theme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Vm.ApplyAsync(card, replace.IsChecked == true);
    }

    private async void Assign_Click(object sender, RoutedEventArgs e)
    {
        var card = (TemplateCard)((FrameworkElement)sender).Tag;
        var target = new ComboBox { Header = "Assign to", ItemsSource = Vm.Targets, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var replace = new CheckBox { Content = "Replace previously assigned blocks", IsChecked = true };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Assign {card.Name}",
            Content = new StackPanel
            {
                Spacing = 10, Width = 340,
                Children =
                {
                    target, replace,
                    new TextBlock { Text = "Assigned blocks are locked on athletes' calendars. Completed quests are never changed.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7 },
                },
            },
            PrimaryButtonText = "Assign",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ActualTheme, // popups don't inherit the root's theme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && target.SelectedItem is AssignTarget t)
            await Vm.AssignAsync(card, t, replace.IsChecked == true);
    }
}
