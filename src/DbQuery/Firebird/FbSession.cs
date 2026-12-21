using System.Diagnostics;
using System.Text.RegularExpressions;
using DbQuery.Connections;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Firebird;

public record ExecuteResult(IReadOnlyList<string> Columns, List<object?[]> Rows, bool HasMore,
    int RecordsAffected, TimeSpan Elapsed);

/// <summary>One connection with one manually controlled transaction. Not thread safe: run one call
/// at a time; only <see cref="Cancel"/> may be called while another call is running.</summary>
public sealed partial class FbSession : IAsyncDisposable
{
    public const int PageSize = 500;

    private readonly FbConnection _connection;
    private FbTransaction? _transaction;
    private FbCommand? _command;
    private FbDataReader? _reader;
    private object?[]? _nextRow;

    private FbSession(FbConnection connection)
    {
        _connection = connection;
        var version = Regex.Match(connection.ServerVersion, @"V(\d+)\.(\d+)");
        CanCancel = version.Success &&
            new Version(int.Parse(version.Groups[1].Value), int.Parse(version.Groups[2].Value)) >= new Version(2, 5);
    }

    public bool InTransaction => _transaction is not null;
    public bool IsBroken { get; private set; }
    public bool CanCancel { get; }

    /// <summary>The connection died during a commit: the server may or may not have committed.</summary>
    public bool CommitInDoubt { get; private set; }
    public bool HasMore => _nextRow is not null;

    internal static string ConnectionString(ConnectionProfile p, string password)
    {
        var builder = new FbConnectionStringBuilder
        {
            DataSource = p.Host, Port = p.Port, Database = p.Database,
            UserID = p.User, Password = password, Charset = p.Charset, Pooling = false,
        };
        if (!string.IsNullOrWhiteSpace(p.Role)) builder.Role = p.Role;
        return builder.ToString();
    }

    public static async Task<FbSession> OpenAsync(ConnectionProfile p, string password, CancellationToken ct = default)
    {
        var connection = new FbConnection(ConnectionString(p, password));
        try
        {
            await connection.OpenAsync(ct);
            return new FbSession(connection) { Profile = p, Password = password };
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    // Kept to open the short-lived metadata connection; never persisted or logged.
    private ConnectionProfile Profile { get; init; } = null!;
    private string Password { get; init; } = "";

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"^\s*(commit|rollback)(\s+work)?(\s+retain(\s+snapshot)?)?[\s;]*$", RegexOptions.IgnoreCase)]
    private static partial Regex EndsTransaction();

    [GeneratedRegex(@"^\s*set\s+transaction\b", RegexOptions.IgnoreCase)]
    private static partial Regex SetsTransaction();

    /// <summary>Runs one statement. <paramref name="ct"/> is only checked between provider calls;
    /// <see cref="Cancel"/> is what interrupts the server.</summary>
    public async Task<ExecuteResult> ExecuteAsync(string sql, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();

        // Sent as DSQL these would end the transaction behind our back and leave a dead handle.
        var bare = Comments().Replace(sql, " ");
        if (SetsTransaction().IsMatch(bare))
            throw new NotSupportedException("SET TRANSACTION nie jest obsługiwane: transakcją zarządza program.");
        if (EndsTransaction().Match(bare) is { Success: true } end)
        {
            await (end.Groups[1].Value.Equals("commit", StringComparison.OrdinalIgnoreCase) ? CommitAsync() : RollbackAsync());
            return new ExecuteResult([], [], false, -1, watch.Elapsed);
        }

        await CloseReaderAsync();
        return await Guarded(async () =>
        {
            _transaction ??= await _connection.BeginTransactionAsync(new FbTransactionOptions
            {
                TransactionBehavior = FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion |
                                      FbTransactionBehavior.NoWait | FbTransactionBehavior.Write,
            });
            _command = new FbCommand(sql.TrimEnd(';', ' ', '\t', '\r', '\n'), _connection, _transaction);
            _reader = await _command.ExecuteReaderAsync();

            var columns = Enumerable.Range(0, _reader.FieldCount).Select(_reader.GetName).ToList();
            var rows = new List<object?[]>();
            if (columns.Count > 0)
            {
                _nextRow = await ReadRowAsync(ct);
                rows = await NextPageAsync(ct);
            }
            var affected = _reader?.RecordsAffected ?? -1;
            if (columns.Count == 0) await CloseReaderAsync();
            return new ExecuteResult(columns, rows, HasMore, affected, watch.Elapsed);
        });
    }

    public Task<List<object?[]>> FetchMoreAsync(CancellationToken ct = default) =>
        Guarded(() => NextPageAsync(ct));

    private async Task<List<object?[]>> NextPageAsync(CancellationToken ct)
    {
        var rows = new List<object?[]>();
        while (_nextRow is not null && rows.Count < PageSize)
        {
            rows.Add(_nextRow);
            _nextRow = await ReadRowAsync(ct);
        }
        return rows;
    }

    private async Task<object?[]?> ReadRowAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_reader is null || !await _reader.ReadAsync()) return null;
        var row = new object?[_reader.FieldCount];
        for (var i = 0; i < row.Length; i++) row[i] = DisplayValue(_reader.GetValue(i));
        return row;
    }

    public static object? DisplayValue(object? value) => value switch
    {
        DBNull => null,
        byte[] bytes => $"<BLOB {bytes.Length} B>",
        _ => value,
    };

    public async Task CommitAsync()
    {
        try { await EndAsync(t => t.CommitAsync()); }
        catch when (IsBroken)
        {
            CommitInDoubt = true;
            throw;
        }
    }

    public Task RollbackAsync() => EndAsync(t => t.RollbackAsync());

    // The transaction is forgotten only after the server accepted the command.
    private async Task EndAsync(Func<FbTransaction, Task> end)
    {
        if (_transaction is null) return;
        await CloseReaderAsync();
        await Guarded(async () =>
        {
            await end(_transaction);
            await _transaction.DisposeAsync();
            _transaction = null;
            return true;
        });
    }

    public void Cancel()
    {
        if (CanCancel) _command?.Cancel();
    }

    private async Task<T> Guarded<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception e)
        {
            if (IsConnectionLoss(e))
            {
                IsBroken = true;
                _transaction = null;
                _nextRow = null;
            }
            else await CloseReaderAsync();
            throw;
        }
    }

    private bool IsConnectionLoss(Exception e)
    {
        if (_connection.State != System.Data.ConnectionState.Open) return true;
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            if (x is IOException or System.Net.Sockets.SocketException) return true;
            // isc_network_error, net_read_err, net_write_err, lost_db_connection, att_shutdown
            if (x is FbException fb && fb.ErrorCode is 335544721 or 335544726 or 335544727 or 335544741 or 335544856)
                return true;
        }
        return false;
    }

    private async Task CloseReaderAsync()
    {
        _nextRow = null;
        var (reader, command) = (_reader, _command);
        (_reader, _command) = (null, null);
        try
        {
            if (reader is not null) await reader.DisposeAsync();
            if (command is not null) await command.DisposeAsync();
        }
        catch (Exception) when (IsBroken || _connection.State != System.Data.ConnectionState.Open) { }
    }

    public async ValueTask DisposeAsync()
    {
        // Failures are ignored: there is nothing left to save, and detaching makes the server roll back.
        try
        {
            await CloseReaderAsync();
            if (_transaction is not null) await _transaction.RollbackAsync();
        }
        catch (Exception) { }
        finally
        {
            try { await _connection.DisposeAsync(); }
            catch (Exception) { }
        }
    }
}
