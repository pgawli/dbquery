using FirebirdSql.Data.Isql;

namespace DbQuery.Firebird;

public record ScriptResult(int Executed, int Total, string? Error, string? FailedStatement);

/// <summary>Runs an isql-style script inside the session's transaction; stops at the first error.</summary>
public static class FbScriptRunner
{
    public static async Task<ScriptResult> RunAsync(FbSession session, string script, CancellationToken ct = default)
    {
        FbScript parsed;
        try
        {
            parsed = new FbScript(script);
            parsed.Parse();
        }
        catch (Exception e)
        {
            return new ScriptResult(0, 0, "Nie można rozpoznać skryptu: " + e.Message, null);
        }

        var executed = 0;
        var total = parsed.Results.Count;
        foreach (var statement in parsed.Results)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                switch (statement.StatementType)
                {
                    case SqlStatementType.SetSQLDialect:
                    case SqlStatementType.SetNames:
                    case SqlStatementType.SetAutoDDL:
                        break; // isql client settings; the connection profile decides these
                    case SqlStatementType.Connect:
                    case SqlStatementType.Disconnect:
                    case SqlStatementType.CreateDatabase:
                    case SqlStatementType.DropDatabase:
                    case SqlStatementType.SetTransaction:
                        throw new NotSupportedException("To polecenie nie jest obsługiwane w skrypcie.");
                    case SqlStatementType.Commit:
                        await session.CommitAsync();
                        break;
                    case SqlStatementType.Rollback when !statement.Text.Contains("SAVEPOINT", StringComparison.OrdinalIgnoreCase)
                                                        && !statement.Text.Contains(" TO ", StringComparison.OrdinalIgnoreCase):
                        await session.RollbackAsync();
                        break;
                    default:
                        await session.ExecuteAsync(statement.Text, ct);
                        break;
                }
                executed++;
            }
            catch (Exception e)
            {
                return new ScriptResult(executed, total, e.Message, statement.Text);
            }
        }
        return new ScriptResult(executed, total, null, null);
    }
}
