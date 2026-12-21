using DbQuery.Connections;

namespace DbQuery.Tests;

public class SecretStoreTests
{
    [Fact]
    public void SetGetDelete_RoundTripsUnicode()
    {
        var store = SecretStores.ForCurrentOs();
        if (!store.IsAvailable) Assert.Skip("No OS secret store on this machine.");
        var id = Guid.NewGuid();
        try
        {
            Assert.Null(store.Get(id));
            store.Set(id, "zażółć !@# \"q\"");
            Assert.Equal("zażółć !@# \"q\"", store.Get(id));
        }
        finally { store.Delete(id); }
        Assert.Null(store.Get(id));
        store.Delete(id); // deleting a missing secret is not an error
    }

    [Fact]
    public void SecretTool_Missing_IsReportedUnavailable()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Needs a system without secret-tool.");
        Assert.False(new SecretToolStore().IsAvailable);
    }
}
