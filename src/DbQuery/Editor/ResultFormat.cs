using System.Globalization;

namespace DbQuery.Editor;

public static class ResultFormat
{
    /// <summary>Invariant text, so copied values paste back into SQL. Null stays null.</summary>
    public static string? Text(object? value) => value switch
    {
        null => null,
        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFF",
            CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    public static string Tsv(IEnumerable<object?[]> rows) =>
        string.Join("\r\n", rows.Select(row => string.Join('\t', row.Select(v => OneLine(Text(v) ?? "")))));

    public static string OneLine(string text) => text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
}
