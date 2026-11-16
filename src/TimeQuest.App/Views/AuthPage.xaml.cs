using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class AuthPage : Page
{
    public AuthViewModel Vm { get; } = App.Get<AuthViewModel>();

    public AuthPage()
    {
        InitializeComponent();
        Vm.SignedIn += async (_, _) => await App.Window.EnterAppAsync();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is string message) Vm.Error = message;
    }

    private void ModeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        Vm.IsSignUp = sender.SelectedItem == SignUpItem;
        SubmitButton.Content = Vm.IsSignUp ? "Create account" : "Sign in";
    }

    private void PasswordInput_PasswordChanged(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => Vm.Password = PasswordInput.Password;

    private void Role_SelectionChanged(object sender, SelectionChangedEventArgs e) => Vm.IsCoach = ((RadioButtons)sender).SelectedIndex == 1;
}
