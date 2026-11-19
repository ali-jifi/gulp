using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class OnboardingPage : Page
{
    public OnboardingViewModel Vm { get; } = App.Get<OnboardingViewModel>();

    public OnboardingPage()
    {
        InitializeComponent();
        AvatarPicker.ItemsSource = Enumerable.Range(1, 6).ToList();
        Vm.Finished += (_, route) => App.Get<Navigator>().ToRoot(typeof(ShellPage), route);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        await Vm.LoadAsync();
        AvatarPicker.SelectedIndex = Vm.AvatarBase - 1;
    }

    private void AvatarPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AvatarPicker.SelectedItem is int id) Vm.AvatarBase = id;
    }

    private async void OpenNotificationSettings_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
}
