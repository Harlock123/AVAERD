using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;
using SyntaxColorizer.Linting;

namespace AVAERD.Tests;

/// <summary>Reviewing implied relationships (keep some, turn down others) and scripting the kept ones as real keys.</summary>
public class ImpliedReviewTests
{
    private static ErdDiagram Legacy() => new(SchemaTests.Legacy()) { ShowLikely = true };

    private static string Key(string from, string fromColumn, string to, string toColumn) =>
        ErdDiagram.KeyOf(new Relationship { FromTable = from, FromColumns = [fromColumn], ToTable = to, ToColumns = [toColumn] });

    private static readonly string NoteToMember = Key("main.NOTE", "member_id", "main.MEMBER", "ID");

    private static HashSet<string> AllBut(ErdDiagram d, params string[] keys) =>
        d.ImpliedCandidates().Select(ErdDiagram.KeyOf).Except(keys).ToHashSet();

    [Fact]
    public void TakingWhatWasFoundKeepsEveryImpliedRelationship()
    {
        var d = Legacy();
        Assert.Empty(d.Rejected);
        Assert.Equal(8, d.ImpliedCandidates().Count);
        Assert.Equal(8, d.AcceptedImplied().Count);
        Assert.Equal(8, d.VisibleRelationships.Count(r => r.Inferred));
    }

    /// <summary>
    /// Keys Only shows both ends of every line. PROVIDER declares no key, so ProviderID, which CLAIM.ProviderID is
    /// implied to refer to, is marked IK in the implied colour; without implied relationships it isn't a key at all.
    /// </summary>
    [Fact]
    public void KeysOnlyShowsTheColumnAnImpliedRelationshipPointsAt()
    {
        var d = Legacy();
        d.Detail = Detail.KeysOnly;
        var provider = d.Schema.Get("PROVIDER");
        Assert.Equal(("IK", KeyKind.Implied), d.KeyMarks(provider)["ProviderID"]);
        Assert.Equal(["ProviderID"], d.ShownColumns(provider).Select(c => c.Name));
        Assert.Equal(("PK", KeyKind.Primary), d.KeyMarks(d.Schema.Get("MEMBER"))["ID"]);
        Assert.Equal(("FK", KeyKind.Implied), d.KeyMarks(d.Schema.Get("CLAIM"))["ProviderID"]);

        // Every line's two columns are in their boxes.
        foreach (var r in d.VisibleRelationships)
        {
            Assert.All(r.FromColumns, c => Assert.Contains(c, d.ShownColumns(d.Schema.Get(r.FromTable)).Select(x => x.Name)));
            Assert.All(r.ToColumns, c => Assert.Contains(c, d.ShownColumns(d.Schema.Get(r.ToTable)).Select(x => x.Name)));
        }
        // Drawn, too, in the implied colour.
        var scene = Scene.Build(d);
        var marks = scene.Groups.Single(g => g.Key == "table:main.PROVIDER").Prims.OfType<TextPrim>().Where(p => p.Text == "IK").ToList();
        Assert.Equal(d.ImpliedColour, Assert.Single(marks).Color);

        d.ShowLikely = false;
        Assert.Empty(d.KeyMarks(provider));
        Assert.Empty(d.ShownColumns(provider));
    }

    [Fact]
    public void ATurnedDownRelationshipIsLeftOutEverywhereButTheReview()
    {
        var d = Legacy();
        d.Review(AllBut(d, NoteToMember));

        Assert.Equal(8, d.ImpliedCandidates().Count);                  // the review still lists it, unticked
        Assert.Equal(7, d.AcceptedImplied().Count);
        Assert.Single(d.Rejected);
        Assert.DoesNotContain(d.VisibleRelationships, r => ErdDiagram.KeyOf(r) == NoteToMember);
        Assert.DoesNotContain("member_id", d.Schema.ForeignKeyColumns("main.NOTE"));
        Assert.DoesNotContain(MermaidExport.Write(d).Split('\n'), l => l.Contains("NOTE") && l.Contains("member_id"));
        Assert.DoesNotContain("NOTE (member_id)", MarkdownExport.Write(d));

        // Ticked again, it comes back.
        d.Review(d.ImpliedCandidates().Select(ErdDiagram.KeyOf));
        Assert.Empty(d.Rejected);
        Assert.Equal(8, d.VisibleRelationships.Count(r => r.Inferred));
    }

    [Fact]
    public void TheChoiceIsSavedAndSurvivesARefresh()
    {
        var d = Legacy();
        d.Review(AllBut(d, NoteToMember));

        var (loaded, _) = ErdDiagram.FromJson(d.ToJson());
        Assert.Equal(7, loaded.AcceptedImplied().Count);
        Assert.Equal(NoteToMember, ErdDiagram.KeyOf(Assert.Single(loaded.Rejected)));
        Assert.DoesNotContain(loaded.Schema.Relationships, r => ErdDiagram.KeyOf(r) == NoteToMember);

        // A refresh reads the schema again, and the inference finds the relationship again: it stays turned down.
        loaded.Refresh(SchemaTests.Legacy());
        Assert.Single(loaded.Rejected);
        Assert.Equal(7, loaded.Schema.Relationships.Count(r => r.Inferred));

        // A diagram that turned nothing down saves no list, so older files and new ones look the same.
        Assert.DoesNotContain("rejected", Legacy().ToJson());
    }

    [Fact]
    public void UndoPutsAReviewBack()
    {
        var d = Legacy();
        var before = d.Snapshot();
        d.Review([]);
        Assert.Equal(8, d.Rejected.Count);
        Assert.DoesNotContain(d.Schema.Relationships, r => r.Inferred);
        d.Restore(before);
        Assert.Empty(d.Rejected);
        Assert.Equal(8, d.Schema.Relationships.Count(r => r.Inferred));
    }

    private static Schema As(string engine)
    {
        var s = SchemaTests.Legacy();
        s.Engine = engine;
        foreach (var t in s.Tables) t.Schema = "dbo";
        foreach (var r in s.Relationships)
        {
            r.FromTable = "dbo." + r.FromTable[5..];
            r.ToTable = "dbo." + r.ToTable[5..];
        }
        return s;
    }

    private static readonly DateTime At = new(2026, 12, 10, 9, 30, 0);

    [Fact]
    public void ScriptsSqlServerKeysWithoutCheckingOldRows()
    {
        var s = As("SQL Server");
        var sql = KeyScript.Write(s, s.Relationships.Where(r => r.Inferred).ToList(), at: At);

        Assert.Contains("-- Written by AVAERD on 2026-12-10 09:30 for SQL Server.", sql);
        Assert.Contains("SET XACT_ABORT ON;\nBEGIN TRANSACTION;", sql.ReplaceLineEndings("\n"));
        Assert.Contains(
            "ALTER TABLE [dbo].[CLAIM] WITH NOCHECK\n    ADD CONSTRAINT [FK_CLAIM_MEMBER] FOREIGN KEY ([MEMBERID])\n    REFERENCES [dbo].[MEMBER] ([ID]);",
            sql.ReplaceLineEndings("\n"));
        Assert.Equal(8, Count(sql, "FOREIGN KEY ("));
        Assert.Equal(8, Count(sql.ReplaceLineEndings("\n"), " WITH NOCHECK\n"));
        Assert.EndsWith("COMMIT TRANSACTION;", sql.TrimEnd());

        // PROVIDER declares no key, so ProviderID gets a unique key to point at, before the key that needs it.
        var uq = sql.IndexOf("ADD CONSTRAINT [UQ_PROVIDER_ProviderID] UNIQUE ([ProviderID]);", StringComparison.Ordinal);
        Assert.True(uq > 0);
        Assert.True(uq < sql.IndexOf("REFERENCES [dbo].[PROVIDER]", StringComparison.Ordinal));
        Assert.Equal(1, Count(sql, "UNIQUE ("));

        var checking = KeyScript.Write(s, s.Relationships, new KeyScriptOptions(CheckExisting: true, Transaction: false), At);
        Assert.Equal(8, Count(checking.ReplaceLineEndings("\n"), " WITH CHECK\n"));
        Assert.DoesNotContain("TRANSACTION", checking);
    }

    [Fact]
    public void ScriptsPostgreSqlKeysAsNotValid()
    {
        var s = As("PostgreSQL");
        var sql = KeyScript.Write(s, s.Relationships, at: At).ReplaceLineEndings("\n");
        Assert.StartsWith("BEGIN;", sql.Split("\n\n", 2)[1].TrimStart());
        Assert.Contains("ALTER TABLE \"dbo\".\"NOTE\"\n    ADD CONSTRAINT \"FK_NOTE_MEMBER\" FOREIGN KEY (\"member_id\")\n    REFERENCES \"dbo\".\"MEMBER\" (\"ID\") NOT VALID;", sql);
        Assert.Equal(8, Count(sql, " NOT VALID;"));
        Assert.EndsWith("COMMIT;", sql.TrimEnd());
        Assert.DoesNotContain(" NOT VALID", KeyScript.Write(s, s.Relationships, new KeyScriptOptions(CheckExisting: true), At));
    }

    [Fact]
    public void SqliteGetsTheClausesToRebuildWith()
    {
        var s = SchemaTests.Legacy();
        var sql = KeyScript.Write(s, s.Relationships, at: At);
        Assert.DoesNotContain("ALTER TABLE \"", sql);
        Assert.Contains("--     FOREIGN KEY (\"MEMBERID\") REFERENCES \"MEMBER\" (\"ID\")", sql);
        Assert.Contains("-- Check: PROVIDER.ProviderID isn't declared a key", sql);
        Assert.All(sql.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries), l => Assert.StartsWith("--", l));
    }

    [Fact]
    public void NothingKeptMeansNothingToScript()
    {
        var sql = KeyScript.Write(As("SQL Server"), [], at: At);
        Assert.Contains("nothing to declare", sql);
        Assert.DoesNotContain("ALTER", sql);
    }

    [Fact]
    public void TheLinterPointsAtTheLinesThatNeedReading()
    {
        var s = As("SQL Server");
        var sql = KeyScript.Write(s, s.Relationships, at: At);
        var hints = KeyScriptLinter.Analyze(sql);
        var lines = sql.Split('\n');

        var nocheck = Assert.Single(hints, h => h.Code == "ERD004");  // WITH NOCHECK, once for all eight
        Assert.Equal(8, nocheck.Message.Split("(lines ")[1].Split(',').Length);
        var unique = Assert.Single(hints, h => h.Code == "ERD003");    // the unique key PROVIDER needs
        Assert.Equal(LintingSeverity.Warning, unique.Severity);
        Assert.Contains("UNIQUE", lines[unique.Line - 1]);
        Assert.Contains(hints, h => h.Code == "ERD001" && h.Message.StartsWith("PROVIDER.ProviderID isn't declared a key"));
        Assert.All(hints, h => Assert.Equal(sql.Substring(h.StartIndex, h.Length), lines[h.Line - 1].Substring(h.Column - 1, h.Length)));
        Assert.Equal(hints.OrderBy(h => h.Line).Select(h => h.Line), hints.Select(h => h.Line));

        Assert.Contains(KeyScriptLinter.Analyze(KeyScript.Write(s, s.Relationships, new KeyScriptOptions(CheckExisting: true), At)), h => h.Code == "ERD005");
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
