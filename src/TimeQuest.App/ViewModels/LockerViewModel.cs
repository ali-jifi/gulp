using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed record LockerItem(CatalogItem Item, PlayerCard? Preview, bool Equipped, string StatusText, bool CanAct, bool CanAfford)
{
    public string Name => Item.Name;
    public string Description => Item.Description;
    public ItemArt Art => Item.Art;
    public bool IsTitle => Item.Slot == "title";
    public bool IsVisual => !IsTitle;
    public bool ShowEquip => Item.Owned;
    public string EquipText => Equipped ? "Unequip" : "Equip";
    public bool ShowBuy => !Item.Owned && Item.Source == "shop" && Item.Price is not null;
    public bool CanBuy => CanAct && CanAfford;
    public string BuyText => $"Buy for {Item.Price:N0}";
    public double Opacity => Item.Owned ? 1 : 0.55;
}

public sealed record AchievementItem(AchievementInfo Achievement, string RewardText, string ProgressText)
{
    public string Name => Achievement.Name;
    public string Description => Achievement.Description;
    public bool Earned => Achievement.EarnedAt is not null;
    public double Percent => Earned ? 100 : Achievement.Progress is { Target: > 0 } p ? Math.Clamp(100.0 * p.Current / p.Target, 0, 100) : 0;
    public double Opacity => Earned ? 1 : 0.8;
}

/// <summary>Locker: coins, equipped preview, cosmetics by slot (buy / equip), achievements and the monthly season.</summary>
public sealed partial class LockerViewModel(ISocialService social, AppState state, SupabaseProvider supabase) : ObservableObject
{
    public AppState State => state;
    public ObservableCollection<LockerItem> Items { get; } = [];
    public ObservableCollection<AchievementItem> Achievements { get; } = [];
    public ObservableCollection<string> PastSeasons { get; } = [];
    public ObservableCollection<string> Notices { get; } = [];

    [ObservableProperty] public partial CosmeticsResponse? Data { get; set; }
    [ObservableProperty] public partial string Slot { get; set; } = "frame";
    [ObservableProperty] public partial string? Note { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool HasData => Data is not null;
    public bool NoPastSeasons => PastSeasons.Count == 0;
    public bool CanAct => HasData && !supabase.IsOffline;
    public string CoinsText => Data is { } d ? $"{d.Coins:N0} coins" : "-";

    public SeasonTier? Tier => DbEnum.TryParse<SeasonTier>(Data?.Season?.Tier, out var t) ? t : null;
    public string TierText => Tier?.ToString() ?? "-";
    public string QualifyingText => Data?.Season is { } s
        ? $"{s.QualifyingDays} qualifying day{(s.QualifyingDays == 1 ? "" : "s")} this month (days with quests and 70%+ completed)" : "";
    public double SeasonPercent => Data?.Season is { } s ? SeasonRules.ProgressToNext(s.QualifyingDays) * 100 : 0;
    public string NextTierText => Data?.Season is not { } s ? ""
        : DbEnum.TryParse<SeasonTier>(s.NextTier, out var next) && s.DaysToNext is { } n
            ? $"{n} more qualifying day{(n == 1 ? "" : "s")} to reach {next} (+{SeasonRules.CoinReward(next)} coins and the {next} frame at month end)"
            : "Top tier reached! Keep it up until the month ends.";
    public string EndsText => DateOnly.TryParse(Data?.Season?.EndsOn, CultureInfo.InvariantCulture, out var d) ? $"Season ends {d:ddd MMM d}" : "";

    partial void OnDataChanged(CosmeticsResponse? value) => OnPropertyChanged(string.Empty);
    partial void OnSlotChanged(string value) => FillItems();

    public async Task LoadAsync()
    {
        IsBusy = true;
        Error = null;
        Note = null;
        try
        {
            var data = await social.GetCosmeticsAsync();
            if (data?.Card is not null) state.ServerCard = data.Card;
            Notices.Clear();
            foreach (var n in data?.Notices ?? []) Notices.Add(n);
            Data = data;
            Apply();
        }
        catch (Exception ex) when (SocialErrors.IsUnavailable(ex))
        {
            Note = "The Locker isn't available on the server yet. Try again later.";
        }
        catch (Exception ex)
        {
            Log.Error("Loading locker failed", ex);
            Error = SocialErrors.Friendly(ex);
        }
        finally
        {
            state.IsOffline = supabase.IsOffline;
            if (supabase.IsOffline)
                Note = Data is null ? "You're offline and your locker hasn't been synced on this device yet."
                    : "You're offline. Showing your last synced locker; buying and equipping are disabled.";
            OnPropertyChanged(string.Empty);
            IsBusy = false;
        }
    }

    private void Apply()
    {
        FillItems();
        Achievements.Clear();
        PastSeasons.Clear();
        if (Data is not { } d) return;
        foreach (var a in (d.Achievements ?? []).OrderBy(a => a.EarnedAt is null).ThenBy(a => a.Name))
        {
            var reward = (d.Items ?? []).FirstOrDefault(i => i.Id == a.RewardItemId);
            var rewardText = $"+{a.Coins} coins" + (reward is null ? "" : $" and {reward.Name} ({reward.Slot})");
            var progress = a.EarnedAt is { } at ? $"Earned {TimeZones.ToLocal(at, state.TimeZone):MMM d, yyyy}"
                : a.Progress is { } p ? $"{p.Current:N0} / {p.Target:N0}" : "";
            Achievements.Add(new AchievementItem(a, rewardText, progress));
        }
        foreach (var s in d.PastSeasons ?? [])
        {
            var month = DateOnly.TryParseExact(s.Id + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m.ToString("MMMM yyyy") : s.Id;
            var tier = DbEnum.TryParse<SeasonTier>(s.Tier, out var t) ? t.ToString() : s.Tier;
            PastSeasons.Add($"{month}: {tier} ({s.QualifyingDays} qualifying days)");
        }
    }

    private void FillItems()
    {
        Items.Clear();
        if (Data is not { } d) return;
        var me = state.MyCard;
        var slot = DbEnum.TryParse<ItemSlot>(Slot, out var sl) ? sl : ItemSlot.Frame;
        var equipped = d.Equipped?.Get(slot);
        var items = (d.Items ?? []).Where(i => i.Slot == Slot)
            .OrderByDescending(i => i.Id == equipped).ThenByDescending(i => i.Owned).ThenBy(i => i.UnlockLevel ?? 0).ThenBy(i => i.Price ?? 0).ThenBy(i => i.Name);
        foreach (var i in items)
        {
            var isEquipped = i.Id == equipped;
            var afford = i.Price is { } price && CoinRules.CanAfford(d.Coins, price);
            Items.Add(new LockerItem(i, me?.WithSlot(slot, new EquippedItem(i.Id, i.Art)), isEquipped, Status(i, isEquipped, d), CanAct, afford));
        }
    }

    private static string Status(CatalogItem i, bool equipped, CosmeticsResponse d)
    {
        if (equipped) return "Equipped";
        if (i.Owned) return "Owned";
        return i.Source switch
        {
            "level" when i.UnlockLevel is { } lv => $"Locked: reach level {lv}",
            "achievement" => $"Locked: earn \"{(d.Achievements ?? []).FirstOrDefault(a => a.Id == i.AchievementId)?.Name ?? i.AchievementId}\"",
            "shop" when i.Price is { } p => p > d.Coins ? $"{p:N0} coins (you need {p - d.Coins:N0} more)" : $"{p:N0} coins",
            "season" => DbEnum.TryParse<SeasonTier>(i.Id.Replace("season_", ""), out var t)
                ? $"Season reward: finish a month in {t}" : "Season reward",
            _ => "Locked",
        };
    }

    public Task BuyAsync(LockerItem item) =>
        ActAsync(new { action = "buy", item_id = item.Item.Id }, $"You bought {item.Name}.");

    public Task ToggleEquipAsync(LockerItem item) => item.Equipped
        ? ActAsync(new { action = "equip", slot = item.Item.Slot, item_id = (string?)null }, $"{item.Name} unequipped.")
        : ActAsync(new { action = "equip", slot = item.Item.Slot, item_id = item.Item.Id }, $"{item.Name} equipped.");

    private async Task ActAsync(object body, string success)
    {
        Error = Message = null;
        IsBusy = true;
        try
        {
            await social.CosmeticsActionAsync(body);
            await LoadAsync();
            Message = success;
        }
        catch (Exception ex)
        {
            Log.Error("cosmetics-action failed", ex);
            Error = SocialErrors.Friendly(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
