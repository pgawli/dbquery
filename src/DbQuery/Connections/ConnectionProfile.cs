using System.Text.Json.Serialization;

namespace DbQuery.Connections;

public enum ConnectionKind { Unspecified, Development, Staging, Production }

/// <summary>Saved connection parameters. The password is deliberately not part of it.</summary>
public record ConnectionProfile(Guid Id, string Name, string Host, int Port, string Database,
    string User, string Role, string Charset, bool SavePassword)
{
    [JsonConverter(typeof(JsonStringEnumConverter<ConnectionKind>))]
    public ConnectionKind Kind { get; init; }

    /// <summary>Tab colour as #RRGGBB; null means the colour of <see cref="Kind"/>.</summary>
    public string? Color { get; init; }

    /// <summary>A stored password is only ever sent to the address it was saved for.</summary>
    public bool SameServerAs(ConnectionProfile other) =>
        Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);
}
