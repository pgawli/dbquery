using System.Text.RegularExpressions;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Firebird;

public enum DbObjectKind { Table, View, Procedure }

/// <summary>A table or view column, or a procedure parameter (<c>IsOutput</c> for RETURNS).</summary>
public record DbColumn(string Name, string Type, bool IsOutput, bool IsKey = false, bool IsComputed = false);

public enum SqlTemplate { Select, Insert, Update, Delete, Execute }

public record DbObject(DbObjectKind Kind, string Name, IReadOnlyList<DbColumn> Columns);

public static partial class FbMetadata
{
    private static readonly HashSet<string> Reserved = new(
        ("ADD ADMIN ALL ALTER AND ANY AS AT AVG BEGIN BETWEEN BIGINT BINARY BIT_LENGTH BLOB BOOLEAN BOTH BY CASE CAST " +
         "CHAR CHARACTER CHARACTER_LENGTH CHAR_LENGTH CHECK CLOSE COLLATE COLUMN COMMENT COMMIT CONNECT CONSTRAINT CORR " +
         "COUNT CREATE CROSS CURRENT CURSOR DATE DAY DEC DECFLOAT DECIMAL DECLARE DEFAULT DELETE DELETING DETERMINISTIC " +
         "DISCONNECT DISTINCT DOUBLE DROP ELSE END ESCAPE EXECUTE EXISTS EXTERNAL EXTRACT FALSE FETCH FILTER FLOAT FOR " +
         "FOREIGN FROM FULL FUNCTION GDSCODE GLOBAL GRANT GROUP HAVING HOUR IN INDEX INNER INSENSITIVE INSERT INSERTING " +
         "INT INT128 INTEGER INTO IS JOIN LATERAL LEADING LEFT LIKE LOCAL LOCALTIME LOCALTIMESTAMP LONG LOWER MAX MERGE " +
         "MIN MINUTE MONTH NATIONAL NATURAL NCHAR NO NOT NULL NUMERIC OCTET_LENGTH OF OFFSET ON ONLY OPEN OR ORDER OUTER " +
         "OVER PARAMETER PLAN POSITION POST_EVENT PRECISION PRIMARY PROCEDURE PUBLICATION RDB$DB_KEY REAL RECORD_VERSION " +
         "RECREATE RECURSIVE REFERENCES RELEASE RESETTING RETURN RETURNING_VALUES RETURNS REVOKE RIGHT ROLLBACK ROW ROWS " +
         "SAVEPOINT SCROLL SECOND SELECT SENSITIVE SET SIMILAR SMALLINT SOME SQLCODE SQLSTATE START SUM TABLE THEN TIME " +
         "TIMESTAMP TIMEZONE_HOUR TIMEZONE_MINUTE TO TRAILING TRIGGER TRIM TRUE UNION UNIQUE UNKNOWN UPDATE UPDATING " +
         "UPPER USER USING VALUE VALUES VARBINARY VARCHAR VARIABLE VARYING VIEW WHEN WHERE WHILE WINDOW WITH WITHOUT YEAR")
        .Split(' '));

    [GeneratedRegex(@"^[A-Z][A-Z0-9_$]*$")]
    private static partial Regex PlainName();

    public static string Quote(string name) =>
        PlainName().IsMatch(name) && !Reserved.Contains(name) ? name : $"\"{name.Replace("\"", "\"\"")}\"";

    public static string SelectFor(DbObject o) => "SELECT * FROM " + Quote(o.Name);

    /// <summary>A statement to edit. Values are <c>:NAME</c> markers the server rejects, so an unedited
    /// INSERT, UPDATE or DELETE cannot run by accident; UPDATE and DELETE always have a WHERE.</summary>
    public static string Script(DbObject o, SqlTemplate template)
    {
        var table = Quote(o.Name);
        var writable = o.Columns.Where(c => !c.IsComputed).ToList();
        var keys = o.Columns.Where(c => c.IsKey).ToList();

        static string Name(DbColumn c) => Quote(c.Name);
        static string Assign(DbColumn c) => $"{Name(c)} = :{Name(c)}";

        if (o.Kind == DbObjectKind.Procedure)
        {
            var inputs = o.Columns.Where(c => !c.IsOutput).Select(c => ":" + Name(c)).ToList();
            var call = inputs.Count == 0 ? table : $"{table}({string.Join(", ", inputs)})";
            return template == SqlTemplate.Select
                ? $"SELECT {string.Join(", ", o.Columns.Where(c => c.IsOutput).Select(Name))}\nFROM {call}"
                : $"EXECUTE PROCEDURE {call}";
        }

        var match = keys.Count > 0 ? keys : writable.Where(c => !c.Type.StartsWith("BLOB")).ToList();
        var where = "WHERE " + (match.Count > 0 ? string.Join("\n  AND ", match.Select(Assign)) : ":WARUNEK");
        var set = writable.Where(c => !c.IsKey).ToList();
        if (set.Count == 0) set = writable;

        return template switch
        {
            SqlTemplate.Select => $"SELECT {string.Join(", ", o.Columns.Select(Name))}\nFROM {table}",
            SqlTemplate.Insert => $"INSERT INTO {table} ({string.Join(", ", writable.Select(Name))})\n" +
                                  $"VALUES ({string.Join(", ", writable.Select(c => ":" + Name(c)))})",
            SqlTemplate.Update => $"UPDATE {table}\nSET {string.Join(",\n    ", set.Select(Assign))}\n{where}",
            SqlTemplate.Delete => $"DELETE FROM {table}\n{where}",
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Tylko dla procedur."),
        };
    }

    internal static string TypeName(int type, int subType, int length, int precision, int scale) => type switch
    {
        7 or 8 or 16 or 26 when subType is 1 or 2 || scale < 0 =>
            $"{(subType == 2 ? "DECIMAL" : "NUMERIC")}({(precision > 0 ? precision : type == 7 ? 4 : type == 8 ? 9 : 18)},{-scale})",
        7 => "SMALLINT",
        8 => "INTEGER",
        16 => "BIGINT",
        26 => "INT128",
        10 => "FLOAT",
        27 => scale < 0 ? $"NUMERIC(15,{-scale})" : "DOUBLE PRECISION", // dialect 1 stores big NUMERICs as double
        12 => "DATE",
        13 => "TIME",
        35 => "TIMESTAMP",
        28 => "TIME WITH TIME ZONE",
        29 => "TIMESTAMP WITH TIME ZONE",
        14 => $"CHAR({length})",
        37 => $"VARCHAR({length})",
        23 => "BOOLEAN",
        24 => "DECFLOAT(16)",
        25 => "DECFLOAT(34)",
        261 => subType == 1 ? "BLOB SUB_TYPE TEXT" : "BLOB",
        _ => $"TYPE {type}",
    };
}

public sealed partial class FbSession
{
    private const string TypeColumns =
        "f.rdb$field_type, coalesce(f.rdb$field_sub_type, 0), coalesce(f.rdb$character_length, f.rdb$field_length), " +
        "coalesce(f.rdb$field_precision, 0), coalesce(f.rdb$field_scale, 0)";

    /// <summary>The database's default character set; NONE means bytes are stored as the client sends them.</summary>
    public async Task<string> DatabaseCharsetAsync(CancellationToken ct = default)
    {
        await using var connection = new FbConnection(ConnectionString(Profile, Password));
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var rows = await ReadAsync(connection, transaction,
            "select coalesce(trim(rdb$character_set_name), 'NONE') from rdb$database", ct);
        return (string)rows[0][0];
    }

    /// <summary>User tables, views and procedures. Read through its own short-lived connection, because the
    /// provider allows one transaction per connection and the user's may be open.</summary>
    public async Task<IReadOnlyList<DbObject>> LoadMetadataAsync(CancellationToken ct = default)
    {
        await using var connection = new FbConnection(ConnectionString(Profile, Password));
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted |
                                  FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait,
        }, ct);

        // Packages exist from Firebird 3; their procedures are not listed.
        var packages = !Regex.IsMatch(connection.ServerVersion, @"V[12]\.");

        var relations = await ReadAsync(connection, transaction, $"""
            select trim(r.rdb$relation_name), iif(r.rdb$view_blr is null, 0, 1),
                   trim(rf.rdb$field_name), 0, {TypeColumns},
                   iif(f.rdb$computed_blr is null, 0, 1),
                   iif(exists(select 1 from rdb$relation_constraints c
                              join rdb$index_segments s on s.rdb$index_name = c.rdb$index_name
                              where c.rdb$constraint_type = 'PRIMARY KEY' and c.rdb$relation_name = r.rdb$relation_name
                                and s.rdb$field_name = rf.rdb$field_name), 1, 0)
            from rdb$relations r
            join rdb$relation_fields rf on rf.rdb$relation_name = r.rdb$relation_name
            join rdb$fields f on f.rdb$field_name = rf.rdb$field_source
            where coalesce(r.rdb$system_flag, 0) = 0
            order by 2, 1, rf.rdb$field_position
            """, ct);

        var procedures = await ReadAsync(connection, transaction, $"""
            select trim(p.rdb$procedure_name), 2,
                   trim(pp.rdb$parameter_name), pp.rdb$parameter_type, {TypeColumns}
            from rdb$procedures p
            left join rdb$procedure_parameters pp on pp.rdb$procedure_name = p.rdb$procedure_name
                 {(packages ? "and pp.rdb$package_name is null" : "")}
            left join rdb$fields f on f.rdb$field_name = pp.rdb$field_source
            where coalesce(p.rdb$system_flag, 0) = 0 {(packages ? "and p.rdb$package_name is null" : "")}
            order by 1, pp.rdb$parameter_type, pp.rdb$parameter_number
            """, ct);

        return relations.Concat(procedures)
            .GroupBy(r => (Kind: (DbObjectKind)Convert.ToInt32(r[1]), Name: (string)r[0]))
            .Select(g => new DbObject(g.Key.Kind, g.Key.Name, g
                .Where(r => r[2] is string) // a procedure without parameters has one all-null row
                .Select(r => new DbColumn((string)r[2], FbMetadata.TypeName(Convert.ToInt32(r[4]), Convert.ToInt32(r[5]),
                    Convert.ToInt32(r[6]), Convert.ToInt32(r[7]), Convert.ToInt32(r[8])), Convert.ToInt32(r[3]) == 1,
                    IsKey: r.Length > 9 && Convert.ToInt32(r[10]) == 1,
                    IsComputed: r.Length > 9 && Convert.ToInt32(r[9]) == 1))
                .ToList()))
            .ToList();
    }

    private static async Task<List<object[]>> ReadAsync(FbConnection connection, FbTransaction transaction,
        string sql, CancellationToken ct)
    {
        await using var command = new FbCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<object[]>();
        while (await reader.ReadAsync(ct))
        {
            var row = new object[reader.FieldCount];
            reader.GetValues(row);
            rows.Add(row);
        }
        return rows;
    }
}
