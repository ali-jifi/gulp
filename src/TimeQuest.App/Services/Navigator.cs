using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace TimeQuest.App.Services;

/// <summary>Shell navigation parameter: the content page to open first, with its own parameter.</summary>
public sealed record ShellRoute(Type Page, object? Parameter = null);

/// <summary>Root frame (setup/auth/onboarding/shell) and the shell's content frame.</summary>
public sealed class Navigator
{
    public Frame? Root { get; set; }
    public Frame? Content { get; set; }

    /// <summary>Raised when the shell's content page changes, so the NavigationView selection can follow.</summary>
    public event EventHandler<Type>? ContentNavigated;

    public void ToRoot(Type page, object? parameter = null)
    {
        Root?.Navigate(page, parameter, new DrillInNavigationTransitionInfo());
        Root?.BackStack.Clear();
    }

    public void To(Type page, object? parameter = null)
    {
        if (Content is null) return;
        if (Content.CurrentSourcePageType == page && parameter is null) return;
        Content.Navigate(page, parameter, new EntranceNavigationTransitionInfo());
        ContentNavigated?.Invoke(this, page);
    }

    public bool GoBack()
    {
        if (Content?.CanGoBack != true) return false;
        Content.GoBack();
        ContentNavigated?.Invoke(this, Content.CurrentSourcePageType);
        return true;
    }
}
