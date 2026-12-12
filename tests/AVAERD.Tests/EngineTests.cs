using AVAERD.Export;
using AVAERD.Model;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace AVAERD.Tests;

/// <summary>
/// Reading PostgreSQL and SQL Server catalogues, on a real server: set AVAERD_TEST_POSTGRES and
/// AVAERD_TEST_SQLSERVER to connection strings (a login that may create a schema or a database). Each run makes its
/// own schema (PostgreSQL) or database (SQL Server) and drops it at the end; without the variables the tests skip.
/// </summary>
public class EngineTests
{
    private static readonly string Suffix = Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public void PostgreSql()
    {
        var cs = Environment.GetEnvironmentVariable("AVAERD_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(cs)) Assert.Skip("AVAERD_TEST_POSTGRES isn't set.");
        var s = $"erd_{Suffix}";
        var hr = $"erd_{Suffix}_hr";
        Exec(DbEngine.PostgreSql, cs, [
            $"CREATE SCHEMA {s}", $"CREATE SCHEMA {hr}",
            $"CREATE TABLE {s}.customers (customer_id serial PRIMARY KEY, email varchar(200) NOT NULL UNIQUE, name text NOT NULL)",
            $"CREATE TABLE {s}.customer_profiles (customer_id int PRIMARY KEY REFERENCES {s}.customers, tier varchar(20))",
            $"CREATE TABLE {hr}.reps (rep_id int PRIMARY KEY, name text)",
            $"CREATE TABLE {s}.orders (order_id int PRIMARY KEY, customer_id int NOT NULL REFERENCES {s}.customers, rep_id int CONSTRAINT fk_orders_rep REFERENCES {hr}.reps, total numeric(10, 2))",
            $"CREATE TABLE {s}.order_lines (order_id int REFERENCES {s}.orders, line_no int, qty int NOT NULL, PRIMARY KEY (order_id, line_no))",
            $"CREATE TABLE {s}.returns (return_id int PRIMARY KEY, line_no int NOT NULL, order_id int NOT NULL, CONSTRAINT fk_return_line FOREIGN KEY (order_id, line_no) REFERENCES {s}.order_lines (order_id, line_no))",
            $"CREATE TABLE {s}.notes (note_id int PRIMARY KEY, order_id int)",
            $"CREATE VIEW {s}.order_view AS SELECT order_id FROM {s}.orders",
            $"COMMENT ON TABLE {s}.customers IS 'People who order.'",
            $"COMMENT ON COLUMN {s}.customers.email IS 'Where receipts go.'",
            $"CREATE INDEX ix_orders_customer ON {s}.orders (customer_id)",
            $"INSERT INTO {s}.customers (email, name) VALUES ('a@example.com', 'A'), ('b@example.com', 'B'), ('c@example.com', 'C')",
            $"ANALYZE {s}.customers",
        ]);
        try
        {
            Check(SchemaReader.Read(DbEngine.PostgreSql, cs), s, hr, "numeric(10, 2)", "character varying(200)");
            ScriptsRealKeys(DbEngine.PostgreSql, cs, s);
        }
        finally
        {
            Exec(DbEngine.PostgreSql, cs, [$"DROP SCHEMA {s} CASCADE", $"DROP SCHEMA {hr} CASCADE"]);
        }
    }

    [Fact]
    public void SqlServer()
    {
        var server = Environment.GetEnvironmentVariable("AVAERD_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(server)) Assert.Skip("AVAERD_TEST_SQLSERVER isn't set.");
        var name = $"erd_{Suffix}";
        Exec(DbEngine.SqlServer, server, [$"CREATE DATABASE [{name}]"]);
        var cs = new SqlConnectionStringBuilder(server) { InitialCatalog = name }.ConnectionString;
        try
        {
            Exec(DbEngine.SqlServer, cs, [
                "CREATE SCHEMA hr",
                "CREATE TABLE dbo.customers (customer_id int IDENTITY PRIMARY KEY, email nvarchar(200) NOT NULL UNIQUE, name nvarchar(max) NOT NULL)",
                "CREATE TABLE dbo.customer_profiles (customer_id int PRIMARY KEY REFERENCES dbo.customers, tier varchar(20))",
                "CREATE TABLE hr.reps (rep_id int PRIMARY KEY, name nvarchar(100))",
                "CREATE TABLE dbo.orders (order_id int PRIMARY KEY, customer_id int NOT NULL REFERENCES dbo.customers, rep_id int CONSTRAINT fk_orders_rep REFERENCES hr.reps, total decimal(10, 2))",
                "CREATE TABLE dbo.order_lines (order_id int REFERENCES dbo.orders, line_no int, qty int NOT NULL, PRIMARY KEY (order_id, line_no))",
                "CREATE TABLE dbo.returns (return_id int PRIMARY KEY, line_no int NOT NULL, order_id int NOT NULL, CONSTRAINT fk_return_line FOREIGN KEY (order_id, line_no) REFERENCES dbo.order_lines (order_id, line_no))",
                "CREATE TABLE dbo.notes (note_id int PRIMARY KEY, order_id int)",
                "CREATE VIEW dbo.order_view AS SELECT order_id FROM dbo.orders",
                "EXEC sp_addextendedproperty 'MS_Description', 'People who order.', 'SCHEMA', 'dbo', 'TABLE', 'customers'",
                "EXEC sp_addextendedproperty 'MS_Description', 'Where receipts go.', 'SCHEMA', 'dbo', 'TABLE', 'customers', 'COLUMN', 'email'",
                "CREATE INDEX ix_orders_customer ON dbo.orders (customer_id)",
                "INSERT INTO dbo.customers (email, name) VALUES ('a@example.com', 'A'), ('b@example.com', 'B'), ('c@example.com', 'C')",
            ]);
            Check(SchemaReader.Read(DbEngine.SqlServer, cs), "dbo", "hr", "decimal(10, 2)", "nvarchar(200)");
            ScriptsRealKeys(DbEngine.SqlServer, cs, "dbo");
        }
        finally
        {
            SqlConnection.ClearAllPools();
            Exec(DbEngine.SqlServer, server, [$"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE", $"DROP DATABASE [{name}]"]);
        }
    }

    /// <summary>The same schema on either engine reads the same way.</summary>
    private static void Check(Schema all, string s, string hr, string decimalType, string emailType)
    {
        var mine = all.Tables.Where(t => t.Schema == s || t.Schema == hr).Select(t => t.FullName).Order().ToList();
        Assert.Equal(new[] { $"{hr}.reps", $"{s}.customer_profiles", $"{s}.customers", $"{s}.notes", $"{s}.order_lines", $"{s}.order_view", $"{s}.orders", $"{s}.returns" }.Order(), mine);
        Assert.True(all.Get($"{s}.order_view").IsView);

        var customers = all.Get($"{s}.customers");
        Assert.True(customers.Column("customer_id")!.PrimaryKey);
        Assert.True(customers.IsUnique(["email"]));
        Assert.Equal(emailType, customers.Column("email")!.Type);
        Assert.Equal(decimalType, all.Get($"{s}.orders").Column("total")!.Type);
        Assert.Equal(["order_id", "line_no"], all.Get($"{s}.order_lines").Columns.Where(c => c.PrimaryKey).Select(c => c.Name));

        var rels = all.Relationships.Where(r => r.FromTable.StartsWith(s + ".")).ToList();
        // The composite key is one relationship, its columns in the key's order, not the table's.
        var ret = Assert.Single(rels, r => r.Name == "fk_return_line");
        Assert.Equal(["order_id", "line_no"], ret.FromColumns);
        Assert.Equal(["order_id", "line_no"], ret.ToColumns);
        Assert.Equal($"{s}.order_lines", ret.ToTable);

        var rep = Assert.Single(rels, r => r.Name == "fk_orders_rep");
        Assert.Equal($"{hr}.reps", rep.ToTable);
        Assert.True(all.IsOptional(rep));

        Assert.True(all.IsOneToOne(Assert.Single(rels, r => r.FromTable == $"{s}.customer_profiles")));
        Assert.Equal(5, rels.Count(r => !r.Inferred));

        var likely = Assert.Single(rels, r => r.Inferred);
        Assert.Equal($"{s}.notes", likely.FromTable);
        Assert.Equal($"{s}.orders", likely.ToTable);

        // Descriptions, indexes and row counts (from statistics).
        Assert.Equal("People who order.", customers.Description);
        Assert.Equal("Where receipts go.", customers.Column("email")!.Description);
        Assert.Null(customers.Column("name")!.Description);
        Assert.Equal(3, customers.RowCount);
        var orders = all.Get($"{s}.orders");
        Assert.Contains(orders.Indexes!, i => i.Name == "ix_orders_customer" && i.Columns.SequenceEqual(["customer_id"]) && !i.Unique);
        Assert.Contains(orders.Indexes!, i => i.Primary && i.Columns.SequenceEqual(["order_id"]));
        Assert.Contains(customers.Indexes!, i => i.Unique && !i.Primary && i.Columns.SequenceEqual(["email"]));
        Assert.Contains(all.Get($"{s}.order_lines").Indexes!, i => i.Primary && i.Columns.SequenceEqual(["order_id", "line_no"]));
        Assert.Null(all.Get($"{s}.order_view").Indexes);
        var health = HealthCheck.Run(all, all.Relationships.Where(r => r.FromTable.StartsWith(s + ".")));
        Assert.Contains(health, f => f.Code == "AV002" && f.Table == $"{s}.orders" && f.Column == "rep_id");
        Assert.DoesNotContain(health, f => f.Code == "AV002" && f.Table == $"{s}.orders" && f.Column == "customer_id");
        Assert.DoesNotContain(health, f => f.Code == "AV002" && f.Table == $"{s}.order_lines");
    }

    /// <summary>
    /// Script Real Keys from Implied, run for real: a parent with no declared key (so the script adds a unique one) and
    /// a child row whose parent isn't there (which the default, unchecked keys let stay). Read again, every implied
    /// relationship is a declared foreign key.
    /// </summary>
    private static void ScriptsRealKeys(DbEngine engine, string cs, string s)
    {
        Exec(engine, cs, [
            $"CREATE TABLE {s}.vendors (vendor_id int NOT NULL, name varchar(50))",
            $"CREATE TABLE {s}.parts (part_id int PRIMARY KEY, vendor_id int)",
            $"INSERT INTO {s}.vendors VALUES (1, 'Acme')",
            $"INSERT INTO {s}.parts VALUES (10, 1), (11, 99)",
        ]);
        var before = SchemaReader.Read(engine, cs);
        var implied = before.Relationships.Where(r => r.Inferred && r.FromTable.StartsWith(s + ".")).ToList();
        Assert.Contains(implied, r => r.FromTable == $"{s}.parts" && r.ToTable == $"{s}.vendors");
        Assert.Contains(implied, r => r.FromTable == $"{s}.notes" && r.ToTable == $"{s}.orders");

        var script = KeyScript.Write(before, implied);
        Assert.Contains("UNIQUE", script);
        Exec(engine, cs, [script]);

        var after = SchemaReader.Read(engine, cs);
        foreach (var r in implied)
            Assert.Contains(after.Relationships, d => !d.Inferred && d.FromTable == r.FromTable && d.ToTable == r.ToTable &&
                                                     d.FromColumns.SequenceEqual(r.FromColumns, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(after.Relationships, r => r.Inferred && r.FromTable.StartsWith(s + "."));
    }

    private static void Exec(DbEngine engine, string cs, string[] statements)
    {
        using var conn = Db.Open(engine, cs);
        foreach (var sql in statements)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }
}
