using System.Text;

namespace AVAERD.Model;

public enum Severity { Warning, Note }

/// <summary>One thing the health check found: a code (AV001…), the table it's about, and what to do.</summary>
public sealed record Finding(Severity Severity, string Code, string Table, string? Column, string Message)
{
    public override string ToString() => $"{(Severity == Severity.Warning ? "Warning" : "Note")} {Code} {Table}{(Column != null ? "." + Column : "")}: {Message}";
}

/// <summary>
/// Checks a schema for the problems that make databases slow, inconsistent or hard to understand. Reads only what
/// the schema already holds; checks that need indexes are skipped for tables whose indexes weren't read.
/// </summary>
public static class HealthCheck
{
    /// <summary>The checks, for the report's legend and the guide.</summary>
    public static readonly IReadOnlyList<(string Code, Severity Severity, string Title)> Checks =
    [
        ("AV001", Severity.Warning, "Table has no primary key"),
        ("AV002", Severity.Warning, "Foreign key has no index"),
        ("AV003", Severity.Warning, "Key and the column it refers to have different types"),
        ("AV004", Severity.Warning, "Implied relationship's parent column isn't unique"),
        ("AV005", Severity.Note, "Duplicate index"),
        ("AV006", Severity.Note, "Foreign key may be empty"),
        ("AV007", Severity.Note, "Table has no relationships"),
        ("AV008", Severity.Note, "Same column, different spellings"),
    ];

    /// <param name="relationships">The relationships to check: declared ones, and implied ones when they're shown.</param>
    public static List<Finding> Run(Schema s, IEnumerable<Relationship> relationships)
    {
        var rels = relationships.ToList();
        var cmp = StringComparer.OrdinalIgnoreCase;
        var found = new List<Finding>();
        var tables = s.Tables.Where(t => !t.IsView).ToList();

        foreach (var t in tables)
        {
            if (!t.Columns.Any(c => c.PrimaryKey))
                found.Add(new(Severity.Warning, "AV001", t.FullName, null,
                    t.UniqueKeys.Count > 0
                        ? $"No primary key, though {string.Join(", ", t.UniqueKeys[0])} is unique: declare it the primary key."
                        : "No primary key: rows can't be told apart reliably, and replication and many tools need one."));

            if (t.Indexes is { } indexes)
                foreach (var group in indexes.Where(i => !i.Partial).GroupBy(i => string.Join(",", i.Columns).ToLowerInvariant()).Where(g => g.Count() > 1))
                    found.Add(new(Severity.Note, "AV005", t.FullName, null,
                        $"Indexes {string.Join(" and ", group.Select(i => i.Name))} have the same columns ({string.Join(", ", group.First().Columns)}): one is enough, and each slows writes."));
        }

        foreach (var r in rels)
        {
            if (s.Find(r.FromTable) is not { } child || s.Find(r.ToTable) is not { } parent) continue;
            var cols = string.Join(", ", r.FromColumns);
            var kind = r.Inferred ? "Implied relationship" : "Foreign key";
            if (!child.IsView && child.Indexes != null && !child.HasIndexOn(r.FromColumns))
                found.Add(new(Severity.Warning, "AV002", child.FullName, cols,
                    $"{kind} to {parent.FullName} has no index on {cols}: joins from {parent.Name} and deletes there must scan {child.Name}."));

            for (var i = 0; i < Math.Min(r.FromColumns.Count, r.ToColumns.Count); i++)
                if (child.Column(r.FromColumns[i]) is { } a && parent.Column(r.ToColumns[i]) is { } b &&
                    a.Type.Length > 0 && b.Type.Length > 0 && !a.Type.Equals(b.Type, StringComparison.OrdinalIgnoreCase))
                    found.Add(new(Severity.Warning, "AV003", child.FullName, a.Name,
                        $"{a.Name} is {a.Type} but {parent.Name}.{b.Name} is {b.Type}: joins convert one side, which can stop an index being used."));

            if (r.Inferred && !parent.IsUnique(r.ToColumns))
                found.Add(new(Severity.Warning, "AV004", parent.FullName, string.Join(", ", r.ToColumns),
                    $"{child.Name}.{cols} looks like it refers to {parent.Name}.{string.Join(", ", r.ToColumns)}, which isn't declared unique: a real key needs it to be."));

            if (!r.Inferred && s.IsOptional(r))
                found.Add(new(Severity.Note, "AV006", child.FullName, cols,
                    $"{cols} may be empty, so a {child.Name} row needn't have a {parent.Name}. Fine if intended; otherwise make it NOT NULL."));
        }

        foreach (var t in tables.Where(t => !rels.Any(r => cmp.Equals(r.FromTable, t.FullName) || cmp.Equals(r.ToTable, t.FullName))))
            found.Add(new(Severity.Note, "AV007", t.FullName, null, "Nothing refers to it and it refers to nothing: a lookup kept elsewhere, a log, or left over?"));

        // The same name spelt differently (MemberId, member_id, MEMBERID): usually one idea, written by different hands.
        foreach (var group in tables.SelectMany(t => t.Columns.Select(c => (Table: t, Column: c)))
                     .GroupBy(x => x.Column.Name.Replace("_", "").ToLowerInvariant())
                     .Where(g => g.Select(x => x.Column.Name).Distinct(StringComparer.Ordinal).Count() > 1))
        {
            var spellings = group.GroupBy(x => x.Column.Name, StringComparer.Ordinal)
                .Select(g => $"{g.Key} ({string.Join(", ", g.Select(x => x.Table.Name))})").ToList();
            var first = group.First();
            found.Add(new(Severity.Note, "AV008", first.Table.FullName, first.Column.Name,
                $"Spelt {spellings.Count} ways: {string.Join("; ", spellings)}. One spelling makes the schema easier to search and to join by name."));
        }

        return found.OrderBy(f => f.Severity).ThenBy(f => f.Code, StringComparer.Ordinal).ThenBy(f => f.Table, cmp).ThenBy(f => f.Column, cmp).ToList();
    }

    /// <summary>The findings as a Markdown report.</summary>
    public static string Markdown(Schema s, IReadOnlyList<Finding> findings)
    {
        var sb = new StringBuilder($"# Schema health: {s.Source}\n\n");
        var warnings = findings.Count(f => f.Severity == Severity.Warning);
        sb.Append($"{s.Engine}, read {s.ReadAt.ToLocalTime():yyyy-MM-dd HH:mm}. {warnings} warning{(warnings == 1 ? "" : "s")} and {findings.Count - warnings} note{(findings.Count - warnings == 1 ? "" : "s")}.\n\n");
        if (s.Tables.Any(t => !t.IsView && t.Indexes == null))
            sb.Append("Some tables' indexes weren't read (a diagram saved by an older AVAERD): refresh to check them for unindexed keys.\n\n");
        foreach (var (code, _, title) in Checks)
        {
            var these = findings.Where(f => f.Code == code).ToList();
            if (these.Count == 0) continue;
            sb.Append($"## {code}: {title} ({these.Count})\n\n");
            foreach (var f in these) sb.Append($"- **{f.Table}{(f.Column != null ? "." + f.Column : "")}**: {f.Message}\n");
            sb.Append('\n');
        }
        if (findings.Count == 0) sb.Append("Nothing found.\n");
        return sb.ToString();
    }
}
