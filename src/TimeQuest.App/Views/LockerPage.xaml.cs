using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class LockerPage : Page
{
    public LockerViewModel Vm { get; } = App.Get<LockerViewModel>();

    public LockerPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await Vm.LoadAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Vm.LoadAsync();

    private void Slot_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string slot }) Vm.Slot = slot;
    }

    private async void Equip_Click(object sender, RoutedEventArgs e) => await Vm.ToggleEquipAsync((LockerItem)((FrameworkElement)sender).Tag);

    private async void Buy_Click(object sender, RoutedEventArgs e)
    {
        var item = (LockerItem)((FrameworkElement)sender).Tag;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Buy {item.Name}?",
            Content = new TextBlock { Text = $"It costs {item.Item.Price:N0} coins. You have {Vm.CoinsText}.", TextWrapping = TextWrapping.Wrap, MaxWidth = 360 },
            PrimaryButtonText = "Buy",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ActualTheme, // popups don't inherit the root's theme
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Vm.BuyAsync(item);
    }
}
