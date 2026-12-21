using System.Text.Json;

namespace DbQuery.Connections;

public class ProfileStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        "dbquery", "connections.json");

    /// <summary>Set by <see cref="Load"/> when the file was unreadable and has been backed up.</summary>
    public string? Warning { get; private set; }

    public IReadOnlyList<ConnectionProfile> Load()
    {
        Warning = null;
        if (!File.Exists(filePath)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<ConnectionProfile>>(File.ReadAllText(filePath));
            if (list is not null && list.All(p => p is not null)) return list;
        }
        catch (JsonException) { }

        File.Copy(filePath, filePath + ".bak", overwrite: true);
        Warning = $"Plik z połączeniami jest uszkodzony. Kopia: {filePath}.bak";
        return [];
    }

    public void Save(IEnumerable<ConnectionProfile> profiles)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var temp = filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(profiles, Options));
        File.Move(temp, filePath, overwrite: true);
    }
}
