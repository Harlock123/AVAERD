using AVAERD.Diagram;
using AVAERD.Model;

namespace AVAERD.Tests;

/// <summary>Descriptions, indexes and row counts as read from the catalogue, and the health check built on them.</summary>
public class HealthTests
{
    [Fact]
    public void ReadsSqliteCommentsAsDescriptions()
    {
        var t = new Table { Name = "t", Columns = [new() { Name = "id" }, new() { Name = "name" }, new() { Name = "code" }, new() { Name = "plain" }] };
        SqliteComments.Apply(t, """
            CREATE TABLE t ( -- What t holds.
                -- Not this: a line before the first column also describes the table.
                id   INTEGER PRIMARY KEY, -- The key.
                -- Shown to people;
                -- never blank.
                name TEXT NOT NULL,
                "code" TEXT DEFAULT '--not a comment',
                plain TEXT,
                CONSTRAINT u UNIQUE (code) -- Not about a column.
            )
            """);
        Assert.Equal("What t holds. Not this: a line before the first column also describes the table.", t.Description);
        Assert.Equal("The key.", t.Column("id")!.Description);
        Assert.Equal("Shown to people; never blank.", t.Column("name")!.Description);
        Assert.Null(t.Column("code")!.Description);
        Assert.Null(t.Column("plain")!.Description);
    }

    [Fact]
    public void ReadsDescriptionsIndexesAndRowCounts()
    {
        var s = SchemaTests.Shop();
        var orders = s.Get("orders");
        Assert.Equal("One row per checkout; its lines are in order_lines.", orders.Description);
        Assert.Equal("Who took a phone order; empty for web orders.", orders.Column("employee_id")!.Description);
        Assert.Null(orders.Column("order_id")!.Description);
        Assert.Equal(391_520, orders.RowCount);
        Assert.Equal(["PRIMARY KEY", "ix_orders_customer"], orders.Indexes!.Select(i => i.Name));
        Assert.True(orders.HasIndexOn(["customer_id"]));
        Assert.False(orders.HasIndexOn(["employee_id"]));
        // A composite primary key's index covers its first column, and both in either order, but not the second alone.
        var lines = s.Get("order_lines");
        Assert.True(lines.HasIndexOn(["order_id"]));
        Assert.True(lines.HasIndexOn(["line_no", "order_id"]));
        Assert.False(lines.HasIndexOn(["line_no"]));
        Assert.Contains(s.Get("products").Indexes!, i => i.Unique && i.Columns.SequenceEqual(["sku"]));
        Assert.Null(s.Get("order_totals").Indexes);
        Assert.Null(s.Get("order_totals").RowCount);

        // Saved in the .erd and read back; a diagram saved before them has none, which the check allows for.
        var back = ErdDiagram.FromJson(new ErdDiagram(s).ToJson()).Diagram.Schema.Get("orders");
        Assert.Equal(orders.Description, back.Description);
        Assert.Equal(orders.RowCount, back.RowCount);
        Assert.Equal(2, back.Indexes!.Count);
    }

    [Theory]
    [InlineData(0, "0"), InlineData(999, "999"), InlineData(1_000, "1K"), InlineData(1_250, "1.3K"), InlineData(48_210, "48K"),
     InlineData(999_499, "999K"), InlineData(999_500, "1M"), InlineData(2_416_902, "2.4M"), InlineData(3_000_000_000, "3B")]
    public void ShortensCounts(long n, string text) => Assert.Equal(text, Metrics.Count(n));

    [Fact]
    public void ShowsRowCountsInTheHeaderUnlessTurnedOff()
    {
        var d = new ErdDiagram(SchemaTests.Shop());
        var orders = d.Schema.Get("orders");
        Assert.Equal("~392K rows", Metrics.RowsText(orders));
        Assert.Contains(Scene.Build(d).Groups.Single(g => g.Key == "table:main.orders").Prims.OfType<TextPrim>(), p => p.Text == "~392K rows");
        // The box widens for the count when the name and count wouldn't otherwise fit.
        var wide = new ErdDiagram(new Schema { Tables = [new Table { Schema = "main", Name = "member_eligibility_history", RowCount = 12_345_678, Columns = [new() { Name = "id" }] }] });
        var t = wide.Schema.Tables[0];
        var with = Metrics.Size(wide, t).W;
        wide.ShowRowCounts = false;
        Assert.True(Metrics.Size(wide, t).W < with);
        d.ShowRowCounts = false;
        Assert.DoesNotContain(Scene.Build(d).Groups.Single(g => g.Key == "table:main.orders").Prims.OfType<TextPrim>(), p => p.Text.EndsWith(" rows"));
        Assert.False(ErdDiagram.FromJson(d.ToJson()).Diagram.ShowRowCounts);
    }

    [Fact]
    public void FindsTheColumnUnderAPoint()
    {
        var d = new ErdDiagram(SchemaTests.Shop());
        var orders = d.Schema.Get("orders");
        var box = d.BoxOf(orders);
        Assert.Equal((orders, (Column?)null), d.ItemAt(box.X + 5, box.Y + 5));
        var third = d.ItemAt(box.X + 5, box.Y + Metrics.HeaderHeight + 2.5 * Metrics.RowHeight);
        Assert.Equal("employee_id", third!.Value.Column!.Name);
        Assert.Null(d.ItemAt(box.X - 5, box.Y + 5));
    }

    private static List<Finding> Check(Schema s, bool implied = true) => HealthCheck.Run(s, s.Relationships.Where(r => implied || !r.Inferred));

    [Fact]
    public void ChecksTheShop()
    {
        var found = Check(SchemaTests.Shop(), implied: false);
        Assert.Equal(Severity.Warning, found[0].Severity);                                   // warnings first
        Assert.Contains(found, f => f is { Code: "AV001", Table: "main.import_staging" });
        // Unindexed foreign keys, but not the indexed ones nor those a primary key starts with.
        Assert.Contains(found, f => f is { Code: "AV002", Table: "main.orders", Column: "employee_id" });
        Assert.Contains(found, f => f is { Code: "AV002", Table: "main.shipments", Column: "order_id" });
        Assert.DoesNotContain(found, f => f is { Code: "AV002", Table: "main.orders", Column: "customer_id" });
        Assert.DoesNotContain(found, f => f is { Code: "AV002", Table: "main.order_lines", Column: "order_id" });
        Assert.DoesNotContain(found, f => f is { Code: "AV002", Table: "main.customer_profiles" });
        Assert.Contains(found, f => f is { Code: "AV005", Table: "main.products" } && f.Message.Contains("ix_products_sku"));
        Assert.Contains(found, f => f is { Code: "AV006", Table: "main.orders", Column: "employee_id" });
        Assert.Contains(found, f => f is { Code: "AV007", Table: "main.import_staging" });
        Assert.DoesNotContain(found, f => f.Code is "AV003" or "AV004" or "AV008");

        // With the implied ones, audit_log joins in: its keys have no index, and it's no longer on its own.
        var all = Check(SchemaTests.Shop());
        Assert.Contains(all, f => f is { Code: "AV002", Table: "main.audit_log", Column: "order_id" });
        Assert.DoesNotContain(all, f => f is { Code: "AV007", Table: "main.audit_log" });
        Assert.Contains(found, f => f is { Code: "AV007", Table: "main.audit_log" });
    }

    [Fact]
    public void ChecksALegacyDatabase()
    {
        var found = Check(SchemaTests.Legacy());
        // One idea spelt four ways.
        var spelt = Assert.Single(found, f => f.Code == "AV008" && f.Message.Contains("MemberId"));
        Assert.Contains("MEMBERID (CLAIM, MEMBER_PHONE)", spelt.Message);
        Assert.Contains("member_id (NOTE)", spelt.Message);
        Assert.Contains(found, f => f is { Code: "AV004", Table: "main.PROVIDER", Column: "ProviderID" });
        Assert.Contains(found, f => f is { Code: "AV001", Table: "main.PROVIDER" });
        Assert.Contains(found, f => f is { Code: "AV002", Table: "main.MEMBER_ADDRESS", Column: "MemberId" });
        Assert.DoesNotContain(found, f => f is { Code: "AV002", Table: "main.CLAIM", Column: "MEMBERID" });
        // MEMBER_PHONE.MEMBERID is text, a phone system's own code: rightly not joined to MEMBER, so it stands alone.
        Assert.Equal(["main.MEMBER_PHONE"], found.Where(f => f.Code == "AV007").Select(f => f.Table));

        // Declared keys only: legacy declares none, so every table stands alone.
        Assert.Equal(10, Check(SchemaTests.Legacy(), implied: false).Count(f => f.Code == "AV007"));

        // Types that differ, on an implied relationship (made here: legacy's types agree).
        var s = SchemaTests.Legacy();
        s.Get("NOTE").Column("member_id")!.Type = "TEXT";
        Assert.Contains(Check(s), f => f is { Code: "AV003", Table: "main.NOTE", Column: "member_id" } && f.Message.Contains("TEXT") && f.Message.Contains("INTEGER"));
    }

    [Fact]
    public void LeavesOutIndexChecksWhenIndexesWerentRead()
    {
        var s = SchemaTests.Shop();
        foreach (var t in s.Tables) t.Indexes = null;
        var found = Check(s);
        Assert.DoesNotContain(found, f => f.Code is "AV002" or "AV005");
        Assert.Contains("indexes weren't read", HealthCheck.Markdown(s, found));
    }

    [Fact]
    public void WritesAMarkdownReport()
    {
        var s = SchemaTests.Shop();
        var md = HealthCheck.Markdown(s, Check(s));
        Assert.StartsWith("# Schema health: shop.db\n", md);
        Assert.Contains("## AV001: Table has no primary key (1)\n\n- **main.import_staging**: No primary key", md);
        Assert.True(md.IndexOf("## AV002", StringComparison.Ordinal) < md.IndexOf("## AV005", StringComparison.Ordinal));
    }
}
