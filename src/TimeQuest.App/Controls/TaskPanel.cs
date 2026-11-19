using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TimeQuest.App.Controls;

/// <summary>
/// XP Explorer task-pane panel: a header strip with a round collapse button over a body. Styled in Themes/Luna.xaml
/// (implicit style = blue-on-white header; LunaTaskPanelSpecialStyle = white-on-dark-blue header).
/// </summary>
public sealed class TaskPanel : ContentControl
{
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(TaskPanel), new PropertyMetadata(null));
    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(TaskPanel), new PropertyMetadata(true, (d, _) => ((TaskPanel)d).UpdateState(true)));
    public static readonly DependencyProperty HeaderBackgroundProperty =
        DependencyProperty.Register(nameof(HeaderBackground), typeof(Brush), typeof(TaskPanel), new PropertyMetadata(null));
    public static readonly DependencyProperty HeaderForegroundProperty =
        DependencyProperty.Register(nameof(HeaderForeground), typeof(Brush), typeof(TaskPanel), new PropertyMetadata(null));

    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public bool IsExpanded { get => (bool)GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
    public Brush? HeaderBackground { get => (Brush?)GetValue(HeaderBackgroundProperty); set => SetValue(HeaderBackgroundProperty, value); }
    public Brush? HeaderForeground { get => (Brush?)GetValue(HeaderForegroundProperty); set => SetValue(HeaderForegroundProperty, value); }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdateState(false);
    }

    private void UpdateState(bool useTransitions) => VisualStateManager.GoToState(this, IsExpanded ? "Expanded" : "Collapsed", useTransitions);
}

/// <summary>Classic group box: a thin rounded frame with the header text sitting on the top edge. Styled in Themes/Luna.xaml.</summary>
public sealed class GroupBox : ContentControl
{
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(GroupBox), new PropertyMetadata(null));

    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
}
