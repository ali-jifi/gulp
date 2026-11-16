using System.Text;

namespace TimeQuest.Core.Models;

/// <summary>
/// Converts enums to and from their database values: snake_case (XpKind.BalanceBonus &lt;-&gt; "balance_bonus"),
/// except block_category, whose values are capitalized ("Game", "Mechanics", ...).
/// </summary>
public static class DbEnum
{
    public static string ToDb<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        if (value is Category) return name;
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    public static T Parse<T>(string value) where T : struct, Enum =>
        TryParse<T>(value, out var result) ? result : throw new FormatException($"'{value}' is not a valid {typeof(T).Name}.");

    public static bool TryParse<T>(string? value, out T result) where T : struct, Enum
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsDigit)) return false;
        return Enum.TryParse(value.Replace("_", ""), ignoreCase: true, out result) && Enum.IsDefined(result);
    }
}
