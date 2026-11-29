using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class ProfilePage : Page
{
    public ProfileViewModel Vm { get; } = App.Get<ProfileViewModel>();

    public ProfilePage()
    {
        InitializeComponent();
        AvatarPicker.ItemsSource = Enumerable.Range(1, 6).ToList();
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

    private async void SignOut_Click(object sender, RoutedEventArgs e) => await App.Window.SignOutAsync();

    private void Locker_Click(object sender, RoutedEventArgs e) => App.Get<Services.Navigator>().To(typeof(LockerPage));

    private void Retake_Click(object sender, RoutedEventArgs e) => App.Get<Services.Navigator>().To(typeof(QuestionnairePage));
}
