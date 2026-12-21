namespace DbQuery.Connections;

/// <summary>Saved connection parameters. The password is deliberately not part of it.</summary>
public record ConnectionProfile(Guid Id, string Name, string Host, int Port, string Database,
    string User, string Role, string Charset, bool SavePassword);
