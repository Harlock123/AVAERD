using System.Xml.Linq;
using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;

namespace AVAERD.Tests;

/// <summary>Reading samples/shop.db, and everything drawn and written from it.</summary>
public class SchemaTests
{
    internal static string ShopDb => Path.Combine(AppContext.BaseDirectory, "shop.db");

    internal static Schema Shop() => SchemaReader.Read(DbEngine.Sqlite, Db.SqliteFile(ShopDb));

    [Fact]
    public void ReadsTablesViewsAndColumns()
    {
        var s = Shop();
        Assert.Equal("SQLite", s.Engine);
        Assert.Equal("shop.db", s.Source);
        Assert.Equal(18, s.Tables.Count(t => !t.IsView));
        Assert.True(s.Get("order_totals").IsView);
        var orders = s.Get("main.orders");
        Assert.Equal(["order_id", "customer_id", "employee_id", "ship_address_id", "ordered_at", "status"], orders.Columns.Select(c => c.Name));
        Assert.True(orders.Column("order_id")!.PrimaryKey);
        Assert.False(orders.Column("order_id")!.Nullable);
        Assert.True(orders.Column("employee_id")!.Nullable);
        Assert.False(orders.Column("customer_id")!.Nullable);
        Assert.Equal("NUMERIC(10, 2)", s.Get("products").Column("price")!.Type);
    }

    [Fact]
    public void ReadsCompositeAndUniqueKeys()
    {
        var s = Shop();
        Assert.Equal(["order_id", "line_no"], s.Get("order_lines").Columns.Where(c => c.PrimaryKey).Select(c => c.Name));
        Assert.True(s.Get("products").IsUnique(["sku"]));
        Assert.True(s.Get("customers").IsUnique(["email"]));
        Assert.DoesNotContain(s.Get("import_staging").Columns, c => c.PrimaryKey);
    }

    [Fact]
    public void ReadsForeignKeysWithTheirCardinality()
    {
        var s = Shop();
        var declared = s.Relationships.Where(r => !r.Inferred).ToList();
        Assert.Equal(23, declared.Count);

        // A composite key stays one relationship, its columns in order.
        var ret = Assert.Single(declared, r => r.FromTable == "main.returns");
        Assert.Equal("main.order_lines", ret.ToTable);
        Assert.Equal(["order_id", "line_no"], ret.FromColumns);
        Assert.Equal(["order_id", "line_no"], ret.ToColumns);

        // Self-references.
        Assert.Single(declared, r => r.FromTable == "main.employees" && r.ToTable == "main.employees");
        Assert.Single(declared, r => r.FromTable == "main.categories" && r.ToTable == "main.categories");

        var profile = Assert.Single(declared, r => r.FromTable == "main.customer_profiles");
        Assert.True(s.IsOneToOne(profile));
        Assert.False(s.IsOptional(profile));

        var shipTo = Assert.Single(declared, r => r.FromColumns.SequenceEqual(["ship_address_id"]));
        Assert.True(s.IsOptional(shipTo));
        Assert.False(s.IsOneToOne(shipTo));
    }

    [Fact]
    public void FindsTheKeysNobodyDeclared()
    {
        var likely = Shop().Relationships.Where(r => r.Inferred).OrderBy(r => r.ToTable).ToList();
        Assert.Equal(2, likely.Count);
        Assert.All(likely, r => Assert.Equal("main.audit_log", r.FromTable));
        Assert.Equal(["main.customers", "main.orders"], likely.Select(r => r.ToTable));
    }

    [Theory]
    [InlineData("customer_id", "customer")]
    [InlineData("CustomerID", "customer")]
    [InlineData("CustomerId", "customer")]
    [InlineData("order_fk", "order")]
    [InlineData("paid", null)]
    [InlineData("valid", null)]
    [InlineData("id", null)]
    [InlineData("name", null)]
    [InlineData("MEMBERID", "member")]
    [InlineData("member_no", "member")]
    [InlineData("memberid", null)]
    public void KeyNames(string column, string? stem) => Assert.Equal(stem, Inference.Stem(column));

    internal static Schema Legacy() => SchemaReader.Read(DbEngine.Sqlite, Db.SqliteFile(Path.Combine(AppContext.BaseDirectory, "legacy.db")));

    [Fact]
    public void FindsImpliedRelationshipsInADatabaseThatDeclaresNone()
    {
        var s = Legacy();
        Assert.DoesNotContain(s.Relationships, r => !r.Inferred);
        var found = s.Relationships.Select(r => $"{r.FromTable}.{r.FromColumns[0]} -> {r.ToTable}.{r.ToColumns[0]}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            "main.CLAIM.MEMBERID -> main.MEMBER.ID",
            "main.CLAIM.ProviderID -> main.PROVIDER.ProviderID",
            "main.MEMBER.GroupID -> main.tblGroupMain.ID",
            "main.MEMBER.PlanID -> main.tblPlan.PlanID",
            "main.MEMBER_ADDRESS.MemberId -> main.MEMBER.ID",
            "main.NOTE.member_id -> main.MEMBER.ID",
            "main.PAYMENT.claimid -> main.CLAIM.CLAIMID",
            "main.tblGroupContact.groupID -> main.tblGroupMain.ID",
        ], found);
    }

    /// <summary>While the filter has text the diagram is only the listed tables: drawn, arranged, fitted and exported.</summary>
    [Fact]
    public void TheFilterLimitsWhatIsDrawnAndArranged()
    {
        var d = new ErdDiagram(Legacy()) { ShowLikely = true };
        var before = new Dictionary<string, Pt>(d.Positions, StringComparer.OrdinalIgnoreCase);
        d.Hidden.Add("main.MEMBER_PHONE");                                 // unticked, and listed

        d.Filter = new TableFilter("member");
        Assert.Equal(["MEMBER", "MEMBER_ADDRESS"], d.VisibleTables.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(d.VisibleRelationships, r => Assert.True(d.IsVisible(r.FromTable) && d.IsVisible(r.ToTable)));
        Assert.Single(d.VisibleRelationships);                             // MEMBER_ADDRESS.MemberId → MEMBER.ID
        Assert.DoesNotContain("CLAIM", MermaidExport.Write(d));

        AutoLayout.Arrange(d);
        foreach (var t in d.Schema.Tables.Where(t => !d.VisibleTables.Contains(t)))
            Assert.Equal(before[t.FullName], d.Positions[t.FullName]);   // the rest stay where they were
        var placed = d.VisibleTables.Select(d.BoxOf).ToList();
        Assert.False(placed[0].Intersects(placed[1]));
        Assert.True(d.Bounds.W < 1000);                                    // fitting frames the two, not the whole schema

        d.Filter = null;                                                   // cleared: everything ticked comes back
        Assert.Equal(9, d.VisibleTables.Count());
        Assert.Contains("main.MEMBER_PHONE", d.Hidden);
        Assert.DoesNotContain("filter", d.ToJson(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("", "CLAIM MEMBER MEMBER_ADDRESS MEMBER_PHONE NOTE PAYMENT PROVIDER tblGroupContact tblGroupMain tblPlan")]
    [InlineData("member", "MEMBER MEMBER_ADDRESS MEMBER_PHONE")]       // names only: not every table with a MEMBERID
    [InlineData("*member*", "MEMBER MEMBER_ADDRESS MEMBER_PHONE")]
    [InlineData("member_*", "MEMBER_ADDRESS MEMBER_PHONE")]
    [InlineData("tbl*main", "tblGroupMain")]
    [InlineData("tblgroup????", "tblGroupMain")]
    [InlineData("main", "tblGroupMain")]                               // the schema isn't part of the name...
    [InlineData("main.tbl*", "tblGroupContact tblGroupMain tblPlan")]  // ...unless there's a dot
    [InlineData("col:memberid", "CLAIM MEMBER_ADDRESS MEMBER_PHONE")]
    [InlineData("col:member*", "CLAIM MEMBER_ADDRESS MEMBER_PHONE NOTE")]
    [InlineData("COL: claimid", "CLAIM PAYMENT")]
    [InlineData("nothing", "")]
    public void FiltersTheTableList(string filter, string expected)
    {
        var f = new TableFilter(filter);
        var found = Legacy().Tables.Where(f.Matches).Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(expected, string.Join(" ", found));
    }

    [Theory]
    [InlineData("tblMemberMain", "member", 1)]
    [InlineData("MembersMaster", "member", 1)]
    [InlineData("CustomerInfo", "customer", 1)]
    [InlineData("tblMember", "member", 2)]
    [InlineData("MEMBERS", "member", 2)]
    [InlineData("tblMemberAddress", "member", 0)]
    [InlineData("MemberMain", "membermain", 2)]
    public void TableNames(string table, string stem, int fit) => Assert.Equal(fit, Inference.TableMatch(table.ToLowerInvariant(), stem));

    /// <summary>The case from the field: tblMemberMain.ID, referred to as memberID, and an exact name winning over a qualified one.</summary>
    [Fact]
    public void QualifiedTableNames()
    {
        static Table T(string name, params (string Name, string Type, bool Pk)[] cols) => new()
        {
            Schema = "dbo", Name = name,
            Columns = cols.Select(c => new Column { Name = c.Name, Type = c.Type, PrimaryKey = c.Pk }).ToList(),
        };
        var s = new Schema
        {
            Tables =
            [
                T("tblMemberMain", ("ID", "int", true), ("Name", "varchar(50)", false)),
                T("tblMemberAddress", ("ID", "int", true), ("memberID", "int", false), ("City", "varchar(50)", false)),
                T("tblClaim", ("ClaimID", "int", true), ("MemberID", "int", false), ("memberid", "int", false)),
            ]
        };
        var found = Inference.LikelyRelationships(s).Select(r => $"{r.FromTable}.{r.FromColumns[0]} -> {r.ToTable}.{r.ToColumns[0]}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            "dbo.tblClaim.MemberID -> dbo.tblMemberMain.ID",
            "dbo.tblClaim.memberid -> dbo.tblMemberMain.ID",
            "dbo.tblMemberAddress.memberID -> dbo.tblMemberMain.ID",
        ], found);

        // With a tblMember table too, MemberID means that one.
        s.Tables.Add(T("tblMember", ("ID", "int", true)));
        Assert.All(Inference.LikelyRelationships(s), r => Assert.Equal("dbo.tblMember", r.ToTable));
    }

    [Theory]
    [InlineData("INTEGER", "bigint", true)]
    [InlineData("int4", "serial", true)]
    [InlineData("numeric(10,0)", "int", true)]
    [InlineData("TEXT", "INTEGER", false)]
    [InlineData("nvarchar(20)", "varchar(10)", true)]
    [InlineData("uniqueidentifier", "uuid", true)]
    [InlineData("uuid", "int", false)]
    [InlineData("", "int", true)]
    public void KeyTypesMustFit(string a, string b, bool fits) => Assert.Equal(fits, Inference.SameKind(a, b));

    [Fact]
    public void ImpliedRelationshipsShowOnlyWhenSwitchedOn()
    {
        var d = new ErdDiagram(Legacy()) { ShowLikely = false };
        Assert.Empty(d.VisibleRelationships);
        Assert.DoesNotContain(Scene.Build(d).Groups, g => g.Key.StartsWith("rel:"));
        d.ShowLikely = true;
        var lines = Scene.Build(d).Groups.Where(g => g.Key.StartsWith("rel:")).ToList();
        Assert.Equal(8, lines.Count);
        Assert.All(lines, g => Assert.Contains(g.Prims, p => p is LinePrim { Dashed: true, Stroke: Scene.LikelyLine }));
    }

    /// <summary>A legacy-style schema: MEMBER and PLAN, forty tables that refer to MEMBER, and a dozen with no links.</summary>
    internal static Schema Wide()
    {
        static Table T(string name, params string[] cols) => new()
        {
            Schema = "dbo", Name = name,
            Columns = cols.Select((c, i) => new Column { Name = c, Type = "int", PrimaryKey = i == 0 })
                .Concat(Enumerable.Range(1, 3 + name.Length % 5).Select(i => new Column { Name = $"FIELD{i}", Type = "varchar(40)", Nullable = true })).ToList(),
        };
        var s = new Schema { Engine = "SQL Server", Source = "wide" };
        s.Tables.Add(T("tblPlan", "PlanID"));
        s.Tables.Add(T("tblMemberMain", "ID", "PlanID"));
        for (var i = 1; i <= 40; i++) s.Tables.Add(T($"tblMember{(char)('A' + (i - 1) % 26)}{i:00}Detail", "ID", "MemberID"));
        for (var i = 1; i <= 12; i++) s.Tables.Add(T($"tblLookup{i:00}", "ID"));
        s.Relationships.AddRange(Inference.LikelyRelationships(s));
        return s;
    }

    [Fact]
    public void LayoutSpreadsManyTablesAcrossRatherThanDown()
    {
        var d = new ErdDiagram(Wide());
        Assert.Equal(41, d.Schema.Relationships.Count);
        var boxes = d.VisibleTables.Select(t => (t.FullName, Box: d.BoxOf(t))).ToList();
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Box.Intersects(boxes[j].Box), $"{boxes[i].FullName} overlaps {boxes[j].FullName}");
        foreach (var r in d.Schema.Relationships)
            Assert.True(d.BoxOf(d.Schema.Get(r.ToTable)).Right < d.BoxOf(d.Schema.Get(r.FromTable)).X, $"{r.ToTable} isn't left of {r.FromTable}");
        var all = Box.Union(boxes.Select(b => b.Box));
        Assert.True(all.W > all.H, $"The layout is {all.W:0} wide and {all.H:0} tall");
    }

    [Fact]
    public void LayoutHasNoOverlapsAndParentsLeftOfChildren()
    {
        var d = new ErdDiagram(Shop());
        var boxes = d.VisibleTables.Select(t => (t.FullName, Box: d.BoxOf(t))).ToList();
        Assert.Equal(d.Schema.Tables.Count, d.Positions.Count);
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Box.Intersects(boxes[j].Box), $"{boxes[i].FullName} overlaps {boxes[j].FullName}");
        Assert.True(d.BoxOf(d.Schema.Get("regions")).Right < d.BoxOf(d.Schema.Get("customers")).X);
        Assert.True(d.BoxOf(d.Schema.Get("orders")).Right < d.BoxOf(d.Schema.Get("order_lines")).X);
    }

    [Fact]
    public void EveryRelationshipIsRoutedBetweenItsBoxes()
    {
        var d = new ErdDiagram(Shop());
        var routes = Router.Route(d);
        Assert.Equal(d.VisibleRelationships.Count(), routes.Count);
        foreach (var (r, path) in routes)
        {
            Assert.True(path.Count >= 2);
            var child = d.BoxOf(d.Schema.Get(r.FromTable));
            var parent = d.BoxOf(d.Schema.Get(r.ToTable));
            Assert.True(OnEdge(child, path[0]), $"{r} starts off its box");
            Assert.True(OnEdge(parent, path[^1]), $"{r} ends off its box");
            // Square corners: every segment is horizontal or vertical.
            for (var i = 1; i < path.Count; i++)
                Assert.True(Math.Abs(path[i].X - path[i - 1].X) < 0.01 || Math.Abs(path[i].Y - path[i - 1].Y) < 0.01);
        }

        static bool OnEdge(Box b, Pt p) => (Math.Abs(p.X - b.X) < 0.01 || Math.Abs(p.X - b.Right) < 0.01) && p.Y >= b.Y && p.Y <= b.Bottom;
    }

    [Fact]
    public void DetailLevelsChangeTheBoxes()
    {
        var d = new ErdDiagram(Shop());
        var customers = d.Schema.Get("customers");
        var all = d.BoxOf(customers).H;
        d.Detail = Detail.KeysOnly;
        Assert.Equal(["customer_id", "region_id"], d.ShownColumns(customers).Select(c => c.Name));
        Assert.True(d.BoxOf(customers).H < all);
        d.Detail = Detail.NameOnly;
        Assert.Equal(Metrics.HeaderHeight, d.BoxOf(customers).H);
    }

    [Fact]
    public void HiddenTablesAndLikelyLinesAreLeftOut()
    {
        var d = new ErdDiagram(Shop());
        var total = d.VisibleRelationships.Count();
        d.ShowLikely = false;
        Assert.Equal(total - 2, d.VisibleRelationships.Count());
        d.Hidden.Add("main.orders");
        Assert.DoesNotContain(d.VisibleRelationships, r => r.FromTable == "main.orders" || r.ToTable == "main.orders");
        Assert.DoesNotContain(Scene.Build(d).Groups, g => g.Key == "table:main.orders");
    }

    [Fact]
    public void SvgIsWellFormedAndDrawsEveryTable()
    {
        var d = new ErdDiagram(Shop());
        var svg = XDocument.Parse(SvgExport.Write(d));
        XNamespace ns = "http://www.w3.org/2000/svg";
        var keys = svg.Descendants(ns + "g").Select(g => (string?)g.Attribute("data-key")).Where(k => k != null).ToList();
        Assert.Equal(d.Schema.Tables.Count, keys.Count(k => k!.StartsWith("table:")));
        Assert.Equal(d.VisibleRelationships.Count(), keys.Count(k => k!.StartsWith("rel:")));
        Assert.Contains(svg.Descendants(ns + "polyline"), p => (string?)p.Attribute("stroke-dasharray") != null);
    }

    [Fact]
    public void MermaidHasEntitiesAndCardinalities()
    {
        var m = MermaidExport.Write(new ErdDiagram(Shop()));
        Assert.StartsWith("erDiagram\n", m);
        Assert.Contains("    orders ||--o{ order_lines : \"order_id\"", m);
        Assert.Contains("    addresses |o--o{ orders : \"ship_address_id\"", m);
        Assert.Contains("    customers ||--o| customer_profiles : \"customer_id\"", m);
        Assert.Contains("    orders |o..o{ audit_log : \"implied order_id\"", m);
        Assert.Contains("        NUMERIC_10_2 price \"not null; Today's price, before tax; order lines keep the price paid.\"", m);
        Assert.Contains("        TEXT name \"not null\"", m);
        Assert.Contains("        INTEGER order_id PK, FK \"not null\"", m);
    }

    [Fact]
    public void MarkdownDictionaryListsKeysAndReferences()
    {
        var md = MarkdownExport.Write(new ErdDiagram(Shop()));
        Assert.Contains("## main.import_staging\n\n**No primary key.**", md);
        Assert.Contains("| ship_address_id | INTEGER | yes | FK | main.addresses.address_id |", md);
        Assert.Contains("| order_id | INTEGER | yes | FK | main.orders.order_id (implied) |", md);
        Assert.Contains("Unique: sku.", md);
        // Descriptions, row counts (from statistics) and indexes.
        Assert.Contains("## main.orders\n\nOne row per checkout; its lines are in order_lines.\n\nAbout 391,520 rows.", md);
        Assert.Contains("| employee_id | INTEGER | yes | FK | main.employees.employee_id | Who took a phone order; empty for web orders. |", md);
        Assert.Contains("Indexes: PRIMARY KEY (order_id) primary key; ix_orders_customer (customer_id).", md);
    }

    [Fact]
    public void JoinPathsGoBothWaysAndWriteSql()
    {
        var s = Shop();
        var path = JoinPath.Find(s, "shipment_items", "customers", includeInferred: false)!;
        Assert.Equal(["main.order_lines", "main.orders", "main.customers"], path.Select(p => p.Table));
        var sql = JoinPath.Sql(s, "shipment_items", path);
        Assert.Equal("""
            FROM "shipment_items" t0
            JOIN "order_lines" t1 ON t1."order_id" = t0."order_id" AND t1."line_no" = t0."line_no"
            JOIN "orders" t2 ON t2."order_id" = t1."order_id"
            JOIN "customers" t3 ON t3."customer_id" = t2."customer_id"
            """.ReplaceLineEndings("\n"), sql);

        // Parent to child.
        Assert.Equal(["main.products", "main.stock"], JoinPath.Find(s, "categories", "stock")!.Select(p => p.Table));
        Assert.Null(JoinPath.Find(s, "import_staging", "orders"));
        Assert.Null(JoinPath.Find(s, "audit_log", "orders", includeInferred: false));
        Assert.Single(JoinPath.Find(s, "audit_log", "orders")!);
    }

    [Fact]
    public void DiagramFilesRoundTripWithoutPasswords()
    {
        var d = new ErdDiagram(Shop()) { Detail = Detail.KeysOnly, ShowTypes = false };
        d.Hidden.Add("main.import_staging");
        d.Positions["main.orders"] = new Pt(1234, 567);
        var json = d.ToJson(DbEngine.PostgreSql, "Host=db;Database=shop;Username=me;Password=" + "hunter2");
        Assert.DoesNotContain("hunter2", json);
        var (back, connection) = ErdDiagram.FromJson(json);
        Assert.Equal("host=db;database=shop;username=me", connection.ToLowerInvariant());
        Assert.Equal(Detail.KeysOnly, back.Detail);
        Assert.False(back.ShowTypes);
        Assert.Contains("main.import_staging", back.Hidden);
        Assert.Equal(new Pt(1234, 567), back.Positions["main.orders"]);
        Assert.Equal(d.Schema.Relationships.Count, back.Schema.Relationships.Count);
        Assert.True(back.Schema.IsOneToOne(back.Schema.Relationships.Single(r => r.FromTable == "main.customer_profiles")));
    }

    [Fact]
    public void RefreshKeepsPositionsAndPlacesNewTables()
    {
        var d = new ErdDiagram(Shop());
        d.Positions["main.orders"] = new Pt(5000, 5000);
        var schema = Shop();
        schema.Tables.RemoveAll(t => t.Name == "payments");
        schema.Tables.Add(new Table { Schema = "main", Name = "coupons", Columns = [new Column { Name = "coupon_id", Type = "INTEGER", PrimaryKey = true }] });
        d.Refresh(schema);
        Assert.Equal(new Pt(5000, 5000), d.Positions["main.orders"]);
        Assert.False(d.Positions.ContainsKey("main.payments"));
        Assert.True(d.Positions.ContainsKey("main.coupons"));
    }
}
