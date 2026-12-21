using Avalonia.Media;
using DbQuery.Connections;

namespace DbQuery.Ui;

internal sealed record ColorChoice(string? Hex, string Label);

internal static class ConnectionColors
{
    // All dark enough for white text.
    public static readonly ColorChoice[] Choices =
    [
        new(null, "Wg typu"), new("#15803D", "Zielony"), new("#B45309", "Pomarańczowy"), new("#B91C1C", "Czerwony"),
        new("#1D4ED8", "Niebieski"), new("#7E22CE", "Fioletowy"), new("#4B5563", "Szary"),
    ];

    /// <summary>The chosen colour, else the kind's: development green, staging orange, production red.</summary>
    public static Color? Of(ConnectionProfile profile)
    {
        if (Color.TryParse(profile.Color, out var chosen)) return chosen;
        return profile.Kind switch
        {
            ConnectionKind.Development => Color.Parse("#15803D"),
            ConnectionKind.Staging => Color.Parse("#B45309"),
            ConnectionKind.Production => Color.Parse("#B91C1C"),
            _ => null,
        };
    }

    public static string Label(ConnectionKind kind) => kind == ConnectionKind.Unspecified ? "Nieokreślony" : kind.ToString();
}
