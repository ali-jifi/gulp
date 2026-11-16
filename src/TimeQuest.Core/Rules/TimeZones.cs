namespace TimeQuest.Core.Rules;

public static class TimeZones
{
    /// <summary>Resolves an IANA id (e.g. "America/Chicago"); .NET on Windows maps it via ICU.</summary>
    public static TimeZoneInfo Find(string ianaId) => TimeZoneInfo.FindSystemTimeZoneById(ianaId);

    /// <summary>IANA id of the machine's local zone, for auto-detecting the time zone at signup.</summary>
    public static string LocalIanaId()
    {
        var local = TimeZoneInfo.Local;
        if (local.HasIanaId) return local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : "Etc/UTC";
    }

    /// <summary>
    /// Converts a local wall-clock date and time to UTC. Times skipped by a DST jump are shifted forward
    /// by the gap (02:30 on spring-forward day becomes 03:30); ambiguous fall-back times use the first occurrence.
    /// </summary>
    public static DateTimeOffset ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo tz)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        TimeSpan offset;
        if (tz.IsInvalidTime(local))
            offset = tz.GetUtcOffset(local.AddDays(-1));
        else if (tz.IsAmbiguousTime(local))
            offset = tz.GetAmbiguousTimeOffsets(local).Max();
        else
            offset = tz.GetUtcOffset(local);
        return new DateTimeOffset(local.Ticks - offset.Ticks, TimeSpan.Zero);
    }

    public static DateTimeOffset ToLocal(DateTimeOffset instant, TimeZoneInfo tz) => TimeZoneInfo.ConvertTime(instant, tz);

    public static DateOnly LocalDate(DateTimeOffset instant, TimeZoneInfo tz) => DateOnly.FromDateTime(ToLocal(instant, tz).DateTime);
}
