using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Controls;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Views;

/// <summary>Static formatting functions for x:Bind.</summary>
public static class ViewFormat
{
    public static string BreakEveryHeader(double v) => $"Break every {v:0} min of play";
    public static string BreakLenHeader(double v) => $"Break length {v:0} min";
    public static string CapHeader(double v) => $"Daily screen-time limit {v / 60:0.#} h";
    public static string LeadHeader(double v) => v == 0 ? "Remind me when a quest starts" : $"Remind me {v:0} min before a quest";
    public static string TeamTitle(TeamInfo? team) => team?.Name ?? "Team";
    public static string AssignedTitle(GridRow? row) => row is null ? "" : $"{row.Name}'s assigned plan";
    public static bool Not(bool value) => !value;
    public static Brush TierBrush(SeasonTier? tier) =>
        tier is { } t ? new SolidColorBrush(PlayerCardView.TierColor(t)) : Themes.LunaTheme.Brush("LunaMutedTextBrush");
}
