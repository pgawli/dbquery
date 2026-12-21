using DbQuery.Connections;

namespace DbQuery.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dbquery-").FullName;
    private string File_ => Path.Combine(_dir, "sub", "connections.json");

    public void Dispose() => Directory.Delete(_dir, true);

    private static ConnectionProfile Sample() => new(Guid.NewGuid(), "Test łącze", "localhost", 3050,
        @"C:\dane\baza.fdb", "SYSDBA", "ADMIN", "WIN1250", true);

    [Fact]
    public void RoundTrip_PreservesAllFields()
    {
        var p = Sample();
        new ProfileStore(File_).Save([p]);
        Assert.Equal([p], new ProfileStore(File_).Load());
    }

    [Fact]
    public void SavedJson_HasNoPasswordProperty()
    {
        new ProfileStore(File_).Save([Sample()]);
        Assert.DoesNotContain("\"password\"", File.ReadAllText(File_), StringComparison.OrdinalIgnoreCase);
    }

    [Theory, InlineData("{{{"), InlineData("null"), InlineData("[null]")]
    public void CorruptFile_IsBackedUp_AndReported(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, content);
        var store = new ProfileStore(File_);
        Assert.Empty(store.Load());
        Assert.NotNull(store.Warning);
        Assert.Equal(content, File.ReadAllText(File_ + ".bak"));
    }

    [Fact]
    public void MissingFile_LoadsEmpty_NoWarning()
    {
        var store = new ProfileStore(File_);
        Assert.Empty(store.Load());
        Assert.Null(store.Warning);
    }
}
