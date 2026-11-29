using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Converters;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;

namespace TimeQuest.App.ViewModels;

public sealed record CategoryHours(Category Category, double Hours, double Fraction)
{
    public SolidColorBrush Brush => CategoryColors.Brush(Category);
    public string Text => $"{Category} {Hours:0.#} h";
    public double BarWidth => Math.Max(4, Fraction * 220);
}

public sealed record TemplateCard(TemplateInfo Info, bool CanAssign)
{
    public string Name => Info.Template.Name;
    public string Description => Info.Template.Description;
    public string Summary => $"{Info.Template.TargetHoursWeek:0.#} h/week · {Info.Blocks.Count} blocks";
    public IReadOnlyList<CategoryHours> Hours
    {
        get
        {
            var total = Math.Max(1, Info.HoursByCategory.Values.Sum());
            return Info.HoursByCategory.Where(kv => kv.Value > 0).Select(kv => new CategoryHours(kv.Key, kv.Value, kv.Value / total)).ToList();
        }
    }
}

public sealed record AssignTarget(Guid? UserId, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class TemplatesViewModel(ITemplateService templates, ITeamService teams, IScheduleService schedule, AppState state, IAnalytics analytics) : ObservableObject
{
    public ObservableCollection<TemplateCard> Templates { get; } = [];
    public ObservableCollection<AssignTarget> Targets { get; } = [];

    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool IsCoach => state.IsCoach;
    /// <summary>The team owner (coach) and assistants can assign templates.</summary>
    private bool CanManageTeam => state.IsCoach || state.TeamRole == TeamRole.Assistant;
    public bool CanAssign => CanManageTeam && state.Team is not null;

    public async Task LoadAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            Targets.Clear();
            if (CanManageTeam)
            {
                state.Team ??= await teams.GetMyTeamAsync();
                if (state.Team is not null)
                {
                    Targets.Add(new AssignTarget(null, "Whole team"));
                    foreach (var m in (await teams.GetDirectoryAsync()).Where(m => !m.IsCoach)) Targets.Add(new AssignTarget(m.UserId, m.DisplayName));
                }
            }
            OnPropertyChanged(nameof(CanAssign));
            Templates.Clear();
            foreach (var t in await templates.GetTemplatesAsync()) Templates.Add(new TemplateCard(t, CanAssign));
        }
        catch (Exception ex)
        {
            Log.Error("Loading templates failed", ex);
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> ApplyAsync(TemplateCard card, bool replaceExisting)
    {
        Error = Message = null;
        IsBusy = true;
        try
        {
            var hadBlocks = (await schedule.GetBlocksAsync()).Count > 0;
            var blocks = await templates.ApplyAsync(card.Info.Template.Id, replaceExisting);
            if (!hadBlocks || replaceExisting)
                analytics.Capture(AnalyticsEvents.WeekPopulated, new Dictionary<string, object?> { ["source"] = "template", ["template"] = card.Name, ["blocks"] = blocks.Count });
            await schedule.GetBlocksAsync(); // refresh the cache
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            Message = $"{card.Name} added {blocks.Count} blocks to your week. Everything is editable.";
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> AssignAsync(TemplateCard card, AssignTarget target, bool replaceExisting)
    {
        Error = Message = null;
        IsBusy = true;
        try
        {
            var res = await templates.AssignAsync(card.Info.Template.Id, target.UserId, replaceExisting);
            analytics.Capture(AnalyticsEvents.TemplateAssigned, new Dictionary<string, object?>
            {
                ["template"] = card.Name, ["target"] = target.UserId is null ? "team" : "athlete", ["athletes"] = res.Assigned.Count, ["blocks"] = res.BlocksCreated,
            });
            Message = $"Assigned {card.Name} to {target.Name}: {res.BlocksCreated} locked blocks across {res.Assigned.Count} athlete(s).";
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
