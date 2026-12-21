using System.Text;
using DbQuery.Editor;

namespace DbQuery.Tests;

public sealed class TextFormatTests : IDisposable
{
    private readonly string _file = Path.GetTempFileName();

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Results_FormatsValuesForCopying()
    {
        Assert.Equal("2026-12-21", ResultFormat.Text(new DateTime(2026, 12, 21)));
        Assert.Equal("2026-12-21 06:05:04", ResultFormat.Text(new DateTime(2026, 12, 21, 6, 5, 4)));
        Assert.Equal("12.50", ResultFormat.Text(12.50m));
        Assert.Null(ResultFormat.Text(null));
        Assert.Equal("1\t\ta b c\r\n2\t\tx",
            ResultFormat.Tsv([[1, null, "a\tb\r\nc"], [2, "", "x"]]).Replace("\r\n", "\r\n"));
    }

    [Theory, InlineData("utf-8"), InlineData("windows-1250")]
    public void SqlFile_KeepsTheEncodingOfTheOpenedFile(string encodingName)
    {
        var encoding = encodingName == "utf-8" ? new UTF8Encoding(false) : CodePagesEncodingProvider.Instance.GetEncoding(1250)!;
        var original = encoding.GetBytes("select 'Zażółć' from rdb$database");
        File.WriteAllBytes(_file, original);

        var (text, detected) = SqlFile.Read(_file);
        Assert.Contains("Zażółć", text);
        SqlFile.Write(_file, text, detected);

        Assert.Equal(original, File.ReadAllBytes(_file));
    }

    [Fact]
    public void SqlFile_FallsBackToUtf8_WhenTextNoLongerFits1250()
    {
        File.WriteAllBytes(_file, CodePagesEncodingProvider.Instance.GetEncoding(1250)!.GetBytes("ż"));
        var (_, detected) = SqlFile.Read(_file);
        SqlFile.Write(_file, "ż 漢", detected);
        Assert.Equal("ż 漢", File.ReadAllText(_file, Encoding.UTF8));
    }
}
