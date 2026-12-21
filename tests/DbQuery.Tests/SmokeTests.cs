using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Tests;

public class SmokeTests
{
    [Theory, InlineData(3050, "2."), InlineData(3055, "5.")]
    public async Task Connects(int port, string versionPart)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        await using var c = new FbConnection(db.ConnectionString);
        await c.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Contains("V" + versionPart, c.ServerVersion);
    }
}
