using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace DbQuery.Editor;

/// <summary>Our Firebird grammar (firebird.tmLanguage.json) with the themes shipped by TextMateSharp.</summary>
public sealed class FirebirdRegistryOptions(ThemeName theme) : IRegistryOptions
{
    public const string Scope = "source.firebird";

    private readonly RegistryOptions _bundled = new(theme);

    public IRawTheme GetDefaultTheme() => _bundled.GetDefaultTheme();
    public IRawTheme GetTheme(string scopeName) => _bundled.GetTheme(scopeName);
    public ICollection<string> GetInjections(string scopeName) => _bundled.GetInjections(scopeName);

    public IRawGrammar GetGrammar(string scopeName)
    {
        if (scopeName != Scope) return _bundled.GetGrammar(scopeName);
        using var reader = new StreamReader(
            typeof(FirebirdRegistryOptions).Assembly.GetManifestResourceStream("firebird.tmLanguage.json")!);
        return GrammarReader.ReadGrammarSync(reader);
    }
}
