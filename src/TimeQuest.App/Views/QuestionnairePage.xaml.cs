using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Views;

/// <summary>"Retake questionnaire / regenerate schedule": the whole questionnaire on one page, then the proposal review.</summary>
public sealed partial class QuestionnairePage : Page
{
    private readonly QuestionnaireViewModel _vm = new();
    private readonly AppState _state = App.Get<AppState>();

    public QuestionnairePage()
    {
        InitializeComponent();
        Form.Vm = _vm;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        UpdateOffline();
        Ring.IsActive = true;
        try
        {
            var answers = e.Parameter as OnboardingAnswers ?? await App.Get<IAiScheduleService>().GetSavedAnswersAsync();
            if (answers is not null) _vm.Load(answers);
        }
        catch (Exception ex)
        {
            Log.Error("Loading saved answers failed", ex);
        }
        finally
        {
            Ring.IsActive = false;
            UpdateOffline();
        }
    }

    private void UpdateOffline()
    {
        OfflineBar.IsOpen = _state.IsOffline;
        SubmitButton.IsEnabled = !_state.IsOffline;
    }

    private void Submit_Click(object sender, RoutedEventArgs e)
    {
        var errors = _vm.Validate();
        if (errors.Count > 0)
        {
            ErrorBar.Message = string.Join(" ", errors);
            ErrorBar.IsOpen = true;
            return;
        }
        ErrorBar.IsOpen = false;
        var answers = _vm.Build();
        App.Get<IAnalytics>().Capture(AnalyticsEvents.QuestionnaireCompleted, OnboardingViewModel.QuestionnaireProps(answers, "retake"));
        App.Get<Navigator>().To(typeof(ProposalPage), ProposalArgs.Initial(answers, "retake"));
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Get<Navigator>().GoBack()) App.Get<Navigator>().To(typeof(WeekPage));
    }
}
