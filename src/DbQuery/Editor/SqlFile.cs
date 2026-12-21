using System.Text;

namespace DbQuery.Editor;

/// <summary>Reads UTF-8 or (legacy Polish scripts) Windows-1250, and writes back in the same encoding.</summary>
public static class SqlFile
{
    public static (string Text, Encoding Encoding) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), Encoding.UTF8);
        try
        {
            var utf8 = new UTF8Encoding(false, true);
            return (utf8.GetString(bytes), utf8);
        }
        catch (DecoderFallbackException)
        {
            var ansi = CodePagesEncodingProvider.Instance.GetEncoding(1250,
                EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;
            return (ansi.GetString(bytes), ansi);
        }
    }

    public static void Write(string path, string text, Encoding encoding)
    {
        var temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, text, encoding);
        }
        catch (EncoderFallbackException)
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
        }
        File.Move(temp, path, overwrite: true);
    }
}
