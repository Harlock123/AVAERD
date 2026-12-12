using AVAERD.Export;
using AVAERD.Model;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace AVAERD.Tests;

/// <summary>Comparing two schemas, and writing the comparison up as text, Markdown, PDF and Word.</summary>
public class CompareTests
{
    private static Column Col(string name, string type, bool nullable = true, bool pk = false) =>
        new() { Name = name, Type = type, Nullable = nullable, PrimaryKey = pk };

    private static Schema SchemaA()
    {
        var s = new Schema { Engine = "SQLite", Source = "a.db" };
        var customers = new Table
        {
            Schema = "main", Name = "customers",
            Columns = { Col("id", "INTEGER", false, true), Col("email", "TEXT", false), Col("name", "TEXT") },
            UniqueKeys = { new() { "id" }, new() { "email" } },
            Indexes = [new TableIndex { Name = "ix_cust_email", Columns = ["email"], Unique = true }],
            Description = "People who buy things."
        };
        var orders = new Table
        {
            Schema = "main", Name = "orders",
            Columns = { Col("id", "INTEGER", false, true), Col("customer_id", "INTEGER", false), Col("total", "NUMERIC") },
            UniqueKeys = { new() { "id" } }
        };
        s.Tables.Add(customers);
        s.Tables.Add(orders);
        s.Relationships.Add(new Relationship { Name = "fk_orders_customer", FromTable = "main.orders", FromColumns = ["customer_id"], ToTable = "main.customers", ToColumns = ["id"] });
        return s;
    }

    /// <summary>B: orders.total widened and made nullable, a new audit table, the FK gone, customers' comment changed.</summary>
    private static Schema SchemaB()
    {
        var s = new Schema { Engine = "SQLite", Source = "b.db" };
        var customers = new Table
        {
            Schema = "main", Name = "customers",
            Columns = { Col("id", "INTEGER", false, true), Col("email", "TEXT", false), Col("name", "TEXT") },
            UniqueKeys = { new() { "id" }, new() { "email" } },
            Indexes = [new TableIndex { Name = "ix_cust_email", Columns = ["email"], Unique = true }],
            Description = "Customers of the shop."
        };
        var orders = new Table
        {
            Schema = "main", Name = "orders",
            Columns = { Col("id", "INTEGER", false, true), Col("customer_id", "INTEGER", false), Col("total", "TEXT") },
            UniqueKeys = { new() { "id" } }
        };
        var audit = new Table
        {
            Schema = "main", Name = "audit",
            Columns = { Col("id", "INTEGER", false, true), Col("at", "TEXT") },
            UniqueKeys = { new() { "id" } }
        };
        s.Tables.Add(audit);
        s.Tables.Add(customers);
        s.Tables.Add(orders);
        return s;
    }

    [Fact]
    public void FindsAddedRemovedAndChangedElements()
    {
        var c = SchemaCompare.Compare(SchemaA(), SchemaB());

        // The audit table is only in B; no table is only in A.
        Assert.Contains(c.Differences, d => d.Area == DiffArea.Table && d.Kind == DiffKind.OnlyInB && d.Table == "main.audit");
        Assert.DoesNotContain(c.Differences, d => d.Area == DiffArea.Table && d.Kind == DiffKind.OnlyInA);

        // orders.total changed type.
        Assert.Contains(c.Differences, d => d.Area == DiffArea.Column && d.Kind == DiffKind.Changed
            && d.Table == "main.orders" && d.Column == "total" && d is { ValueA: "NUMERIC", ValueB: "TEXT" });

        // The foreign key is only in A.
        Assert.Contains(c.Differences, d => d.Area == DiffArea.ForeignKey && d.Kind == DiffKind.OnlyInA && d.Table == "main.orders");

        // The description of customers changed.
        Assert.Contains(c.Differences, d => d.Area == DiffArea.Description && d.Kind == DiffKind.Changed && d.Table == "main.customers");

        Assert.False(c.Identical);
        Assert.True(c.OnlyInB >= 1 && c.OnlyInA >= 1 && c.Changed >= 1);
    }

    [Fact]
    public void IdenticalSchemasHaveNoDifferences()
    {
        var c = SchemaCompare.Compare(SchemaA(), SchemaA());
        Assert.True(c.Identical);
        Assert.Empty(c.Differences);
        Assert.Contains("match", c.Summary);
    }

    [Fact]
    public void OptionsTurnOffIndexesAndDescriptions()
    {
        var a = SchemaA();
        var b = SchemaB();
        var with = SchemaCompare.Compare(a, b, new CompareOptions { Indexes = true, Descriptions = true });
        var without = SchemaCompare.Compare(a, b, new CompareOptions { Indexes = false, Descriptions = false });
        Assert.Contains(with.Differences, d => d.Area == DiffArea.Description);
        Assert.DoesNotContain(without.Differences, d => d.Area == DiffArea.Description);
    }

    [Fact]
    public void InferredRelationshipsAreNotCompared()
    {
        var a = SchemaA();
        var b = SchemaB();
        // An inferred FK present only in B must not show up as a difference.
        b.Relationships.Add(new Relationship { FromTable = "main.orders", FromColumns = ["customer_id"], ToTable = "main.customers", ToColumns = ["id"], Inferred = true });
        var c = SchemaCompare.Compare(a, b);
        Assert.DoesNotContain(c.Differences, d => d.Area == DiffArea.ForeignKey && d.Kind == DiffKind.OnlyInB);
    }

    [Fact]
    public void MatchesTablesAcrossSchemaNames()
    {
        var a = SchemaA();
        var b = SchemaB();
        // Rename B's customers schema (dbo vs main): it should still line up by bare name.
        b.Get("customers").Schema = "dbo";
        var c = SchemaCompare.Compare(a, b);
        Assert.DoesNotContain(c.Differences, d => d.Table.EndsWith("customers") && d.Area == DiffArea.Table
            && d.Kind is DiffKind.OnlyInA or DiffKind.OnlyInB);
    }

    [Fact]
    public void WritesEveryReportFormat()
    {
        var c = SchemaCompare.Compare(SchemaA(), SchemaB());
        var text = CompareReport.PlainText(c);
        var md = CompareReport.Markdown(c);
        Assert.Contains("Database Comparison", text);
        Assert.Contains("main.orders", text);
        Assert.Contains("| Where | Change | Detail |", md);

        var dir = Directory.CreateTempSubdirectory("avaerd-report-").FullName;
        var pdf = Path.Combine(dir, "c.pdf");
        var docx = Path.Combine(dir, "c.docx");
        CompareReport.Pdf(c, pdf);
        CompareReport.Docx(c, docx);

        // A real PDF starts "%PDF"; a real .docx is a zip ("PK").
        Assert.Equal("%PDF", File.ReadAllText(pdf)[..4]);
        using (var fs = File.OpenRead(docx))
        {
            Assert.Equal((byte)'P', fs.ReadByte());
            Assert.Equal((byte)'K', fs.ReadByte());
        }

        // The Word document is valid OpenXML.
        using var doc = WordprocessingDocument.Open(docx, false);
        var errors = new OpenXmlValidator().Validate(doc).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(e => $"{e.Description} @ {e.Path?.XPath}")));

        Directory.Delete(dir, true);
    }
}
