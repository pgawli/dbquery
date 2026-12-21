using System.Text.RegularExpressions;
using DbQuery.Firebird;

namespace DbQuery.Editor;

public static partial class SqlCompletion
{
    private static readonly string[] Keywords =
        ("ADD ALTER AND AS ASC AVG BEGIN BETWEEN BIGINT BLOB BY CASCADE CASE CAST CHAR COALESCE COLUMN COMMIT CONSTRAINT " +
         "CONTAINING COUNT CREATE CROSS CURRENT_DATE CURRENT_TIMESTAMP DATE DECIMAL DECLARE DEFAULT DELETE DESC DISTINCT " +
         "DOUBLE DROP ELSE END EXCEPTION EXECUTE EXISTS FIRST FOR FOREIGN FROM FULL GENERATOR GRANT GROUP HAVING IN INDEX " +
         "INNER INSERT INTEGER INTO IS JOIN KEY LEFT LIKE LIST MATCHING MAX MERGE MIN NOT NULL NUMERIC ON OR ORDER OUTER " +
         "PRIMARY PROCEDURE RECREATE REFERENCES RETURNING RETURNS REVOKE RIGHT ROLLBACK ROWS SELECT SET SKIP SMALLINT " +
         "STARTING SUBSTRING SUM SUSPEND TABLE TERM THEN TIME TIMESTAMP TRIGGER TRIM UNION UNIQUE UPDATE UPPER VALUES " +
         "VARCHAR VIEW WHEN WHERE WHILE WITH").Split(' ');

    private const string Identifier = @"(?:""(?:[^""]|"""")*""|[\p{L}_][\p{L}\p{N}_$]*)";

    [GeneratedRegex(@"[\p{L}\p{N}_$]*$")]
    private static partial Regex Prefix();

    [GeneratedRegex("(" + Identifier + @")\.$")]
    private static partial Regex Qualifier();

    // ponytail: token matching, not an SQL parser — aliases of subqueries and CTEs are not resolved, and the same
    // alias used in two subqueries resolves to the first. A real parser if that starts to hurt.
    [GeneratedRegex(@"(?=(?:\b(?:from|join|update|into)\s|,)\s*(" + Identifier + @")\s+(?:as\s+)?(" + Identifier + "))",
        RegexOptions.IgnoreCase)]
    private static partial Regex Aliased();

    public static IReadOnlyList<string> Suggest(string text, int caret, IReadOnlyList<DbObject> objects)
    {
        var before = text[..Math.Clamp(caret, 0, text.Length)];
        var prefix = Prefix().Match(before).Value;
        var qualifier = Qualifier().Match(before[..^prefix.Length]);

        bool Starts(string name) => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        if (!qualifier.Success)
            return Keywords.Where(Starts)
                .Concat(objects.Where(o => Starts(o.Name)).Select(o => FbMetadata.Quote(o.Name)))
                .ToList();

        var name = Unquote(qualifier.Groups[1].Value);
        var target = Find(objects, name) ?? Aliased().Matches(text)
            .Where(m => Same(Unquote(m.Groups[2].Value), name))
            .Select(m => Find(objects, Unquote(m.Groups[1].Value)))
            .FirstOrDefault(o => o is not null);

        return target is null
            ? []
            : target.Columns.Where(c => !c.IsOutput || target.Kind == DbObjectKind.Procedure)
                .Where(c => Starts(c.Name)).Select(c => FbMetadata.Quote(c.Name)).ToList();
    }

    private static DbObject? Find(IReadOnlyList<DbObject> objects, string name) =>
        objects.FirstOrDefault(o => Same(o.Name, name));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Unquote(string identifier) =>
        identifier.StartsWith('"') ? identifier[1..^1].Replace("\"\"", "\"") : identifier;
}
