using DbQuery.Editor;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace DbQuery.Tests;

public class FirebirdGrammarTests
{
    private static readonly IGrammar Grammar =
        new Registry(new FirebirdRegistryOptions(ThemeName.LightPlus)).LoadGrammar(FirebirdRegistryOptions.Scope);

    private static List<(string Text, string Scope)> Tokenize(string sql)
    {
        var tokens = new List<(string, string)>();
        IStateStack? state = null;
        foreach (var line in sql.Split('\n'))
        {
            var result = Grammar.TokenizeLine(line, state, TimeSpan.MaxValue);
            state = result.RuleStack;
            tokens.AddRange(result.Tokens
                .Where(t => t.StartIndex < line.Length)
                .Select(t => (line[t.StartIndex..Math.Min(t.EndIndex, line.Length)], t.Scopes[^1])));
        }
        return tokens;
    }

    /// <summary>The innermost scope of the first token whose text is exactly <paramref name="token"/>.</summary>
    private static string Scope(string sql, string token) => Tokenize(sql).First(t => t.Text.Trim() == token).Scope;

    [Theory]
    [InlineData("select a from t", "select", "keyword.other")]
    [InlineData("SeLeCt a FrOm t", "FrOm", "keyword.other")]
    [InlineData("for select id from t into :i do suspend;", "suspend", "keyword.control")]
    [InlineData("begin end", "begin", "keyword.control")]
    [InlineData("x decfloat(16)", "decfloat", "storage.type")]
    [InlineData("v varchar(10)", "varchar", "storage.type")]
    [InlineData("select coalesce (a, 0) from t", "coalesce", "support.function")]
    [InlineData("select rdb$get_context('SYSTEM', 'DB_NAME') from t", "rdb$get_context", "support.function")]
    [InlineData("select left(a, 1) from t", "left", "support.function")]
    [InlineData("a left join b", "left", "keyword.other")]
    [InlineData("values (current_timestamp)", "current_timestamp", "constant.language")]
    [InlineData("new.id = 1;", "new", "constant.language")]
    [InlineData("where a is null", "null", "constant.language")]
    [InlineData("where a = 0x1F", "0x1F", "constant.numeric")]
    [InlineData("where a = 1.5e-3", "1.5e-3", "constant.numeric")]
    [InlineData("where id = :ID", ":ID", "variable.parameter")]
    [InlineData("where id = :\"Nazwa\"", ":\"Nazwa\"", "variable.parameter")]
    [InlineData("select * from rdb$relations", "rdb$relations", "support.type")]
    [InlineData("create or alter procedure liczba_dni (a int)", "liczba_dni", "entity.name.function")]
    [InlineData("recreate global temporary table tmp_x (a int)", "tmp_x", "entity.name.function")]
    [InlineData("set term ^ ;", "set term", "keyword.other.directive")]
    [InlineData("end^", "^", "punctuation.terminator")]
    [InlineData("primary key (id)", "key", "keyword.other")]
    [InlineData("foreign key (id)", "key", "keyword.other")]
    [InlineData("isolation level snapshot", "level", "keyword.other")]
    [InlineData("v type of column t.a", "type", "keyword.other")]
    public void Classifies(string sql, string token, string scope) =>
        Assert.StartsWith(scope, Scope(sql, token));

    // Words that merely contain a keyword, or a function name used as a column, stay plain.
    [Theory]
    [InlineData("select selected from t", "selected")]
    [InlineData("select zamówienie_from from t", "zamówienie_from")]
    [InlineData("select x$date from t", "x$date")]
    [InlineData("select upper from t", "upper")]
    [InlineData("new.data = 1;", "data")]
    [InlineData("where k.type = 1", "type")]
    [InlineData("select data from t", "data")]
    [InlineData("select type, key from t", "type")]
    [InlineData("where level = 1", "level")]
    public void LeavesIdentifiersAlone(string sql, string word) =>
        Assert.Contains(Tokenize(sql), t => t.Text.Contains(word) && t.Scope == "source.firebird");

    // "Reserved Words and Keywords" appendix of the Firebird 5.0 Language Reference. They can never be names.
    private const string Reserved =
        "ADD ADMIN ALL ALTER AND ANY AS AT AVG BEGIN BETWEEN BIGINT BINARY BIT_LENGTH BLOB BOOLEAN BOTH BY " +
        "CASE CAST CHAR CHARACTER CHARACTER_LENGTH CHAR_LENGTH CHECK CLOSE COLLATE COLUMN COMMENT COMMIT " +
        "CONNECT CONSTRAINT CORR COUNT COVAR_POP COVAR_SAMP CREATE CROSS CURRENT CURRENT_CONNECTION " +
        "CURRENT_DATE CURRENT_ROLE CURRENT_TIME CURRENT_TIMESTAMP CURRENT_TRANSACTION CURRENT_USER CURSOR " +
        "DATE DAY DEC DECFLOAT DECIMAL DECLARE DEFAULT DELETE DELETING DETERMINISTIC DISCONNECT DISTINCT " +
        "DOUBLE DROP ELSE END ESCAPE EXECUTE EXISTS EXTERNAL EXTRACT FALSE FETCH FILTER FLOAT FOR FOREIGN " +
        "FROM FULL FUNCTION GDSCODE GLOBAL GRANT GROUP HAVING HOUR IN INDEX INNER INSENSITIVE INSERT " +
        "INSERTING INT INT128 INTEGER INTO IS JOIN LATERAL LEADING LEFT LIKE LOCAL LOCALTIME LOCALTIMESTAMP " +
        "LONG LOWER MAX MERGE MIN MINUTE MONTH NATIONAL NATURAL NCHAR NO NOT NULL NUMERIC OCTET_LENGTH OF " +
        "OFFSET ON ONLY OPEN OR ORDER OUTER OVER PARAMETER PLAN POSITION POST_EVENT PRECISION PRIMARY " +
        "PROCEDURE PUBLICATION RDB$DB_KEY RDB$ERROR RDB$GET_CONTEXT RDB$GET_TRANSACTION_CN RDB$RECORD_VERSION " +
        "RDB$ROLE_IN_USE RDB$SET_CONTEXT RDB$SYSTEM_PRIVILEGE REAL RECORD_VERSION RECREATE RECURSIVE " +
        "REFERENCES REGR_AVGX REGR_AVGY REGR_COUNT REGR_INTERCEPT REGR_R2 REGR_SLOPE REGR_SXX REGR_SXY " +
        "REGR_SYY RELEASE RESETTING RETURN RETURNING_VALUES RETURNS REVOKE RIGHT ROLLBACK ROW ROWS ROW_COUNT " +
        "SAVEPOINT SCROLL SECOND SELECT SENSITIVE SET SIMILAR SMALLINT SOME SQLCODE SQLSTATE START STDDEV_POP " +
        "STDDEV_SAMP SUM TABLE THEN TIME TIMESTAMP TIMEZONE_HOUR TIMEZONE_MINUTE TO TRAILING TRIGGER TRIM " +
        "TRUE UNBOUNDED UNION UNIQUE UNKNOWN UPDATE UPDATING UPPER USER USING VALUE VALUES VARBINARY VARCHAR " +
        "VARIABLE VARYING VAR_POP VAR_SAMP VIEW WHEN WHERE WHILE WINDOW WITH WITHOUT YEAR";

    [Fact]
    public void EveryReservedWord_IsHighlighted() => Assert.Empty(
        Reserved.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => Tokenize(word + " (")[0].Scope == "source.firebird"));

    [Theory]
    [InlineData("select 'it''s from' from t", "string.quoted.single")]
    [InlineData("select q'{a ' from}' from t", "string.quoted.other")]
    [InlineData("select q'!a ' from!' from t", "string.quoted.other")]
    [InlineData("select \"from\" from t", "variable.other.quoted")]
    [InlineData("select 1 -- from\nfrom t", "comment.line")]
    [InlineData("select /* a\n from */ 1 from t", "comment.block")]
    [InlineData("select 'a\n from' from t", "string.quoted.single")]
    public void StringsCommentsAndQuotedNames_HideKeywords_ThenEnd(string sql, string scope)
    {
        var froms = Tokenize(sql).Where(t => t.Text.Contains("from", StringComparison.Ordinal)).ToList();
        Assert.StartsWith(scope, froms[0].Scope);   // inside
        Assert.StartsWith("keyword", froms[^1].Scope); // the real FROM after it
    }
}
