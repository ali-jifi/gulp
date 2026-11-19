using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TimeQuest.App.ViewModels;

namespace TimeQuest.App.Views;

/// <summary>The questionnaire form. <see cref="Section"/> 0..3 shows one page (onboarding), -1 all of them, -2 none.</summary>
public sealed partial class QuestionnaireView : UserControl
{
    public const string PrivacyText =
        "Privacy: your answers, including sleep times and discomfort areas, are sent to our AI provider (Cerebras) to build your " +
        "schedule. Your name and email are not sent. Coaches can't see your answers.";

    public static readonly DependencyProperty VmProperty = DependencyProperty.Register(nameof(Vm), typeof(QuestionnaireViewModel),
        typeof(QuestionnaireView), new PropertyMetadata(null, (d, _) => ((QuestionnaireView)d).Bindings.Update()));

    public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(nameof(Section), typeof(int),
        typeof(QuestionnaireView), new PropertyMetadata(-1, (d, _) => ((QuestionnaireView)d).UpdateSections()));

    public QuestionnaireViewModel Vm
    {
        get => (QuestionnaireViewModel)GetValue(VmProperty) ?? Fallback;
        set => SetValue(VmProperty, value);
    }

    public int Section { get => (int)GetValue(SectionProperty); set => SetValue(SectionProperty, value); }

    private static readonly QuestionnaireViewModel Fallback = new();

    public QuestionnaireView()
    {
        InitializeComponent();
        UpdateSections();
    }

    private void UpdateSections()
    {
        var sections = new FrameworkElement[] { GameSection, TimeSection, BusySection, HealthSection };
        for (var i = 0; i < sections.Length; i++)
            sections[i].Visibility = Section == -1 || Section == i ? Visibility.Visible : Visibility.Collapsed;
        PrivacyNote.Visibility = Section is -1 or 0 or 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearEvent_Click(object sender, RoutedEventArgs e) => Vm.EventDate = null;

    private void AddBusy_Click(object sender, RoutedEventArgs e) => Vm.AddBusy(0);

    private void AddWeekdays_Click(object sender, RoutedEventArgs e) => Vm.AddWeekdayHours();

    private void RemoveBusy_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is BusyRow row) Vm.Busy.Remove(row);
    }
}
