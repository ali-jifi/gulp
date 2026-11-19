using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.App.ViewModels;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.Views;

/// <summary>Sleep log and weekly check-in dialogs (daily/weekly prompts and the Review page). Return true when saved.</summary>
public static class TrackingDialogs
{
    public static RadioButtons Scale(string header, int? value, string? low = null, string? high = null)
    {
        var r = new RadioButtons { Header = low is null ? header : $"{header} (1 = {low}, 5 = {high})", MaxColumns = 5 };
        // Compact items so 1..5 stay on one row.
        for (var i = 1; i <= 5; i++) r.Items.Add(new RadioButton { Content = i.ToString(), MinWidth = 0, Margin = new Thickness(0, 0, 16, 0) });
        r.SelectedIndex = value is { } v ? v - 1 : -1;
        return r;
    }

    public static int? Value(RadioButtons r) => r.SelectedIndex >= 0 ? r.SelectedIndex + 1 : null;

    private static readonly IReadOnlyList<string> FiveMinuteTimes = Enumerable.Range(0, 288).Select(i => AnswersValidator.FormatHm(i * 5)).ToList();

    /// <summary>Compact 24-hour time list in 5-minute steps (the stock TimePicker is too wide for these dialogs).</summary>
    private static ComboBox TimeBox(string header, TimeOnly value) => new()
    {
        Header = header, ItemsSource = FiveMinuteTimes, SelectedIndex = (value.Hour * 60 + value.Minute) / 5, Width = 110,
    };

    private static TimeOnly FromSlot(int index) => new TimeOnly(0, 0).AddMinutes(Math.Max(0, index) * 5);

    private static ContentDialog Dialog(FrameworkElement owner, string title, UIElement content) => new()
    {
        XamlRoot = owner.XamlRoot,
        Title = title,
        Content = new ScrollViewer { Content = content },
        PrimaryButtonText = "Save",
        CloseButtonText = "Not now",
        DefaultButton = ContentDialogButton.Primary,
        RequestedTheme = owner.ActualTheme, // popups don't inherit the root's theme
    };

    /// <summary>Last night's sleep, saved for the local date of waking up.</summary>
    public static async Task<bool> SleepAsync(FrameworkElement owner, DateOnly wakeDate)
    {
        var state = App.Get<AppState>();
        var tracking = App.Get<ITrackingService>();
        SleepLog? existing = null;
        OnboardingAnswers? answers = null;
        try
        {
            existing = await tracking.GetSleepLogAsync(wakeDate);
            if (existing is null) answers = await App.Get<IAiScheduleService>().GetSavedAnswersAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Loading sleep log failed", ex);
        }
        var zone = state.TimeZone;
        var bed = existing is not null ? TimeOnly.FromDateTime(TimeZones.ToLocal(existing.BedAt, zone).DateTime)
            : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(AnswersValidator.ParseHm(answers?.Sleep.Bed) ?? 23 * 60 + 30));
        var wake = existing is not null ? TimeOnly.FromDateTime(TimeZones.ToLocal(existing.WakeAt, zone).DateTime)
            : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(AnswersValidator.ParseHm(answers?.Sleep.Wake) ?? 7 * 60 + 30));

        var bedPicker = TimeBox("Went to bed", bed);
        var wakePicker = TimeBox("Woke up", wake);
        var quality = Scale("Sleep quality, optional", existing?.Quality, "poor", "great");
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var panel = new StackPanel
        {
            Spacing = 12, Width = 380,
            Children =
            {
                new TextBlock { Text = $"Night ending {wakeDate:dddd d MMM}. Helps TimeQuest spot when you need more recovery.", TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { bedPicker, wakePicker } },
                quality, error,
            },
        };
        var dialog = Dialog(owner, "How did you sleep?", panel);
        var saved = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var t1 = FromSlot(bedPicker.SelectedIndex);
                var t2 = FromSlot(wakePicker.SelectedIndex);
                if (SleepMath.ToInstants(wakeDate, t1, t2, zone) is not { } s)
                {
                    Fail("Bed and wake time must be different and at most 16 hours apart.");
                    return;
                }
                await tracking.SaveSleepLogAsync(new SleepLog(wakeDate, s.BedAt, s.WakeAt, Value(quality)));
                App.Get<IAnalytics>().Capture(AnalyticsEvents.SleepLogged, new Dictionary<string, object?>
                {
                    ["duration_min"] = (int)s.Duration.TotalMinutes, ["quality"] = Value(quality), ["edit"] = existing is not null,
                });
                saved = true;
            }
            catch (Exception ex)
            {
                Log.Error("Saving sleep log failed", ex);
                Fail(ex.Message);
            }
            finally
            {
                deferral.Complete();
            }

            void Fail(string message)
            {
                error.Message = message;
                error.IsOpen = true;
                args.Cancel = true;
            }
        };
        await dialog.ShowAsync();
        return saved;
    }

    /// <summary>Weekly check-in for the week starting <paramref name="weekStart"/> (local Monday).</summary>
    public static async Task<bool> CheckinAsync(FrameworkElement owner, DateOnly weekStart)
    {
        var tracking = App.Get<ITrackingService>();
        WeeklyCheckin? existing = null;
        try { existing = await tracking.GetCheckinAsync(weekStart); }
        catch (Exception ex) { Log.Error("Loading check-in failed", ex); }

        var fatigue = Scale("Fatigue", existing?.Fatigue ?? 3, "fresh", "exhausted");
        var soreness = Scale("Soreness or pain", existing?.Soreness ?? 1, "none", "a lot");
        var areaBoxes = AnswerOptions.SorenessAreas.Select(a => new CheckBox
        {
            Content = AnswerOptions.Label(a), Tag = a, MinWidth = 0, IsChecked = existing?.SorenessAreas.Contains(a) == true,
        }).ToList();
        var areaGrid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 96 };
        foreach (var b in areaBoxes) areaGrid.Children.Add(b);
        var satisfaction = Scale("Happy with your training", existing?.Satisfaction ?? 3, "not at all", "very");
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var panel = new StackPanel
        {
            Spacing = 12, Width = 420,
            Children =
            {
                new TextBlock { Text = $"Week of {weekStart:MMM d} - {weekStart.AddDays(6):MMM d}. Takes 20 seconds; only you can see it.", TextWrapping = TextWrapping.Wrap },
                fatigue, soreness,
                new TextBlock { Text = "Where? (optional)" }, areaGrid,
                satisfaction, error,
            },
        };
        var dialog = Dialog(owner, "Weekly check-in", panel);
        var saved = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                if (Value(fatigue) is not { } f || Value(soreness) is not { } s || Value(satisfaction) is not { } sat)
                {
                    error.Message = "Pick a value for fatigue, soreness and satisfaction.";
                    error.IsOpen = true;
                    args.Cancel = true;
                    return;
                }
                var picked = areaBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
                await tracking.SaveCheckinAsync(new WeeklyCheckin(weekStart, f, s, picked, sat));
                App.Get<IAnalytics>().Capture(AnalyticsEvents.CheckinSubmitted, new Dictionary<string, object?>
                {
                    ["fatigue"] = f, ["soreness"] = s, ["satisfaction"] = sat, ["areas"] = picked.Count, ["edit"] = existing is not null,
                });
                saved = true;
            }
            catch (Exception ex)
            {
                Log.Error("Saving check-in failed", ex);
                error.Message = ex.Message;
                error.IsOpen = true;
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
        return saved;
    }
}
