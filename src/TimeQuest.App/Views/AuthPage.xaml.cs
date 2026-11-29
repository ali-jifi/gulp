using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Data;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

public sealed partial class AuthPage : Page
{
    public AuthViewModel Vm { get; } = App.Get<AuthViewModel>();

    public AuthPage()
    {
        InitializeComponent();
        // Decorative sample cards showing what can be unlocked.
        SampleA.Card = new PlayerCard(Guid.Empty, "", 1, 6, Frame: Item("laurel", "#C9A227", "#8A6D12"), Badge: Item("star", "#F2C230", "#A3740B"));
        SampleB.Card = new PlayerCard(Guid.Empty, "", 3, 4, Frame: Item("gem", "#3F7FD9", "#1E4E9A", "#7FE0F0"), Banner: Item("pennant", "#5B8FDA", "#20448F"));
        SampleC.Card = new PlayerCard(Guid.Empty, "", 5, 2, Frame: Item("flame", "#E46A0C", "#9C2A06", "#FFD34D"));
        Vm.SignedIn += async (_, _) => await App.Window.EnterAppAsync();
    }

    private static EquippedItem Item(string style, params string[] colors) => new(style, new ItemArt(style, colors));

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
