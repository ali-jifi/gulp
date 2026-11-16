using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using Windows.ApplicationModel.DataTransfer;

namespace TimeQuest.App.Views;

public sealed partial class SetupPage : Page
{
    public string SampleJson { get; } = """
        {
          "Supabase": { "Url": "https://<project-ref>.supabase.co", "AnonKey": "<anon key>" },
          "PostHog": { "ApiKey": "", "Host": "https://us.i.posthog.com" }
        }
        """;

    public SetupPage()
    {
        InitializeComponent();
        AppDirBox.Text = AppPaths.LocalConfigFile;
        UserDirBox.Text = AppPaths.UserConfigFile;
        LogPathText.Text = $"Log: {AppPaths.LogFile}";
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is string error && error.Length > 0)
        {
            ErrorBar.Message = error;
            ErrorBar.IsOpen = true;
        }
    }

    private void OpenAppFolder_Click(object sender, RoutedEventArgs e) => Open(AppContext.BaseDirectory);

    private void OpenUserFolder_Click(object sender, RoutedEventArgs e) => Open(AppPaths.DataDir);

    private void CopySample_Click(object sender, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(SampleJson);
        Clipboard.SetContent(data);
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        App.ReleaseSingleInstance();
        Process.Start(new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = true });
        App.Window.Quit();
    }

    private static void Open(string folder) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
}
