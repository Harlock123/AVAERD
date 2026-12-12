using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace AVAERD;

/// <summary>The database engines AVAERD reads.</summary>
public enum DbEngine
{
    SqlServer,
    PostgreSql,
    Sqlite
}

/// <summary>
/// Opening connections, listing databases and testing a connection: the only code that knows which ADO.NET
/// provider goes with which engine. The same as AVAQueryBuilder's, cut down to what a diagram needs.
/// </summary>
public static class Db
{
    public const int CommandTimeoutSeconds = 60;

    public static string DisplayName(DbEngine engine) => engine switch
    {
        DbEngine.PostgreSql => "PostgreSQL",
        DbEngine.Sqlite => "SQLite",
        _ => "SQL Server"
    };

    public static DbConnection Open(DbEngine engine, string connectionString)
    {
        DbConnection conn = engine switch
        {
            DbEngine.PostgreSql => new NpgsqlConnection(connectionString),
            DbEngine.Sqlite => new SqliteConnection(connectionString),
            _ => new SqlConnection(connectionString)
        };
        try
        {
            conn.Open();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>An engine from its name as people write it: "SQL Server", "mssql", "postgres", "sqlite"…</summary>
    public static DbEngine ParseEngine(string? name)
    {
        var n = new string((name ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return n switch
        {
            "sqlserver" or "mssql" or "tsql" or "microsoftsqlserver" or "azuresql" => DbEngine.SqlServer,
            "postgresql" or "postgres" or "pg" or "npgsql" => DbEngine.PostgreSql,
            "sqlite" or "sqlite3" => DbEngine.Sqlite,
            _ => throw new ArgumentException($"\"{name}\" isn't an engine AVAERD knows: SQL Server, PostgreSQL or SQLite.")
        };
    }

    /// <summary>
    /// The databases on the server the connection string points at. SQL Server asks master and PostgreSQL the
    /// postgres database (falling back to the one named); SQLite has none, the file is the database.
    /// </summary>
    public static List<string> ListDatabases(DbEngine engine, string connectionString)
    {
        var list = new List<string>();
        switch (engine)
        {
            case DbEngine.SqlServer:
            {
                var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", ConnectTimeout = 10 };
                using var conn = Open(engine, builder.ConnectionString);
                ReadNames(conn, "SELECT name FROM sys.databases WHERE state_desc = 'ONLINE' ORDER BY name", list);
                break;
            }
            case DbEngine.PostgreSql:
            {
                const string sql = "SELECT datname FROM pg_database WHERE datallowconn AND NOT datistemplate ORDER BY datname";
                var builder = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 10 };
                var named = builder.Database;
                builder.Database = "postgres";
                try
                {
                    using var conn = Open(engine, builder.ConnectionString);
                    ReadNames(conn, sql, list);
                }
                catch (PostgresException) when (!string.IsNullOrWhiteSpace(named))
                {
                    builder.Database = named;
                    using var conn = Open(engine, builder.ConnectionString);
                    ReadNames(conn, sql, list);
                }
                break;
            }
        }
        return list;
    }

    /// <summary>Opens and closes a connection, throwing whatever the provider throws.</summary>
    public static void Test(DbEngine engine, string connectionString)
    {
        using var conn = Open(engine, WithTimeout(engine, connectionString, 10));
    }

    /// <summary>
    /// A connection string from the parts a person fills in. SQLite takes the file path as <paramref name="server"/>
    /// and opens it read-only; SQL Server with <paramref name="integratedSecurity"/> ignores the username and
    /// password. Returns "" when there's no server (or file) yet. The same shape the connection dialog builds.
    /// </summary>
    public static string BuildConnectionString(DbEngine engine, string server, string database,
        string username, string password, bool integratedSecurity)
    {
        server = server.Trim();
        database = database.Trim();
        if (string.IsNullOrWhiteSpace(server)) return "";
        switch (engine)
        {
            case DbEngine.Sqlite:
                // ReadOnly: a mistyped path fails instead of making an empty file, and rows can never change.
                return new SqliteConnectionStringBuilder { DataSource = server, Mode = SqliteOpenMode.ReadOnly }.ConnectionString;

            case DbEngine.PostgreSql:
            {
                var b = new NpgsqlConnectionStringBuilder();
                var colon = server.LastIndexOf(':');
                if (colon > 0 && int.TryParse(server[(colon + 1)..], out var port)) { b.Host = server[..colon]; b.Port = port; }
                else b.Host = server;
                if (!string.IsNullOrWhiteSpace(database)) b.Database = database;
                b.Username = username;
                b.Password = password;
                return b.ConnectionString;
            }

            default:
            {
                var b = new SqlConnectionStringBuilder { DataSource = server, TrustServerCertificate = true };
                if (!string.IsNullOrWhiteSpace(database)) b.InitialCatalog = database;
                if (integratedSecurity) b.IntegratedSecurity = true;
                else { b.IntegratedSecurity = false; b.UserID = username; b.Password = password; }
                return b.ConnectionString;
            }
        }
    }

    /// <summary>A SQLite connection string for a file, read-only so nothing AVAERD does can change it.</summary>
    public static string SqliteFile(string path) =>
        new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ConnectionString;

    /// <summary>Where a connection string points, for people: "server / database" or the file. Never the password.</summary>
    public static string Describe(DbEngine engine, string connectionString)
    {
        try
        {
            return engine switch
            {
                DbEngine.Sqlite => Path.GetFileName(new SqliteConnectionStringBuilder(connectionString).DataSource),
                DbEngine.PostgreSql => new NpgsqlConnectionStringBuilder(connectionString) is var p ? $"{p.Host} / {p.Database}" : "",
                _ => new SqlConnectionStringBuilder(connectionString) is var s ? $"{s.DataSource} / {s.InitialCatalog}" : ""
            };
        }
        catch (ArgumentException)
        {
            return Db.DisplayName(engine);
        }
    }

    /// <summary>The connection string without a password, for saving in a diagram file.</summary>
    public static string WithoutPassword(string connectionString)
    {
        try
        {
            var b = new DbConnectionStringBuilder { ConnectionString = connectionString };
            foreach (var key in new[] { "Password", "Pwd" })
                if (b.ContainsKey(key)) b.Remove(key);
            return b.ConnectionString;
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    /// <summary>Whether a file starts with SQLite's header.</summary>
    public static bool IsSqliteFile(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            var head = new byte[16];
            return f.Read(head, 0, 16) == 16 && System.Text.Encoding.ASCII.GetString(head) == "SQLite format 3\0";
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string WithTimeout(DbEngine engine, string connectionString, int seconds) => engine switch
    {
        DbEngine.SqlServer => new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = seconds }.ConnectionString,
        DbEngine.PostgreSql => new NpgsqlConnectionStringBuilder(connectionString) { Timeout = seconds }.ConnectionString,
        _ => connectionString
    };

    private static void ReadNames(DbConnection conn, string sql, List<string> list)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add(reader.GetString(0));
    }

    internal static void AddParameter(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
