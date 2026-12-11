using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;

namespace AVAERD.Tests;

/// <summary>The tip shown when the pointer rests on a relationship line, and finding the line under the pointer.</summary>
public class LinkTipTests
{
    private static Relationship Rel(Schema s, string from, string to) =>
        s.Relationships.Single(r => r.FromTable == from && r.ToTable == to);

    [Fact]
    public void SaysWhichColumnsADeclaredKeyJoins()
    {
        var s = SchemaTests.Shop();
        var tip = LinkTip.For(s, Rel(s, "main.orders", "main.customers"));
        Assert.Equal("orders  →  customers", tip.Heading);
        Assert.Equal(["orders.customer_id  →  customers.customer_id"], tip.Columns);
        Assert.StartsWith("Foreign key", tip.Kind);
        Assert.Equal("Many-to-one: each customers row can have many orders rows; customer_id is required", tip.Cardinality);
        Assert.Null(tip.Warning);

        // Optional and one-to-one keys say so.
        Assert.EndsWith("employee_id may be empty", LinkTip.For(s, Rel(s, "main.orders", "main.employees")).Cardinality);
        Assert.StartsWith("One-to-one", LinkTip.For(s, Rel(s, "main.customer_profiles", "main.customers")).Cardinality);
    }

    [Fact]
    public void PairsTheColumnsOfACompositeKey()
    {
        var s = SchemaTests.Shop();
        var tip = LinkTip.For(s, Rel(s, "main.shipment_items", "main.order_lines"));
        Assert.Equal(["shipment_items.order_id  →  order_lines.order_id", "shipment_items.line_no  →  order_lines.line_no"], tip.Columns);
    }

    [Fact]
    public void SaysAnImpliedRelationshipIsOnlyImplied()
    {
        var s = SchemaTests.Legacy();
        var r = s.Relationships.First(r => r.Inferred && r.ToTable == "main.MEMBER");
        var tip = LinkTip.For(s, r);
        Assert.StartsWith("Implied", tip.Kind);
        Assert.EndsWith("  →  MEMBER.ID", Assert.Single(tip.Columns));
        Assert.Contains(tip.Kind, tip.ToString());
    }

    [Fact]
    public void FindsTheLineUnderThePointer()
    {
        var d = new ErdDiagram(SchemaTests.Shop());
        var scene = Scene.Build(d);
        var (rel, path) = scene.Links.Single(l => l.Rel.FromTable == "main.orders" && l.Rel.ToTable == "main.customers");
        var mid = new Pt((path[0].X + path[1].X) / 2, (path[0].Y + path[1].Y) / 2);
        Assert.Same(rel, scene.LinkAt(mid.X, mid.Y + 3, 5));
        Assert.Null(scene.LinkAt(mid.X, mid.Y + 30, 5));
        // Not through a box, which is drawn over the lines.
        var box = d.BoxOf(d.Schema.Get("orders"));
        Assert.Null(scene.LinkAt(box.CenterX, box.CenterY, 1000));

        // The lit-up line is drawn thicker; the SVG gives every line its tip as a title.
        var lit = Scene.Build(d, hover: rel).Groups.Single(g => g.Title == LinkTip.For(d.Schema, rel).ToString());
        Assert.Equal(2.2, lit.Prims.OfType<LinePrim>().First().Width);
        Assert.Contains("<title>orders  →  customers\norders.customer_id  →  customers.customer_id", SvgExport.Write(d));
    }
}
