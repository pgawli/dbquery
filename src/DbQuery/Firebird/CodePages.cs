using System.Runtime.CompilerServices;
using System.Text;

namespace DbQuery.Firebird;

internal static class CodePages
{
    // Must run before the provider builds its charset list, or WIN125x is "Invalid character set".
    [ModuleInitializer]
    internal static void Register() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
}
