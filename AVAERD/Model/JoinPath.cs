using System.Text;

namespace AVAERD.Model;

/// <summary>One step of a join path: across <see cref="Via"/>, from the table before it to <see cref="Table"/>.</summary>
public sealed record JoinStep(string Table, Relationship Via);

/// <summary>Finding how two tables join, by the shortest chain of relationships between them, in either direction.</summary>
public static class JoinPath
{
    /// <summary>The steps from <paramref name="from"/> to <paramref name="to"/>, or null when nothing joins them.</summary>
    public static List<JoinStep>? Find(Schema schema, string from, string to, bool includeInferred = true)
    {
        var start = schema.Get(from).FullName;
        var goal = schema.Get(to).FullName;
        var cmp = StringComparer.OrdinalIgnoreCase;
        if (cmp.Equals(start, goal)) return [];
        var previous = new Dictionary<string, JoinStep>(cmp);
        var queue = new Queue<string>([start]);
        var seen = new HashSet<string>([start], cmp);
        // Declared keys before guessed ones, so a path prefers what the database says.
        var relationships = schema.Relationships.Where(r => includeInferred || !r.Inferred).OrderBy(r => r.Inferred).ThenBy(r => r.Name).ToList();
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            foreach (var r in relationships)
            {
                string? next = cmp.Equals(r.FromTable, at) ? r.ToTable : cmp.Equals(r.ToTable, at) ? r.FromTable : null;
                if (next == null || !seen.Add(next)) continue;
                previous[next] = new JoinStep(next, r);
                if (cmp.Equals(next, goal))
                {
                    var path = new List<JoinStep>();
                    for (var t = goal; !cmp.Equals(t, start); t = Other(previous[t]))
                        path.Insert(0, previous[t]);
                    return path;
                }
                queue.Enqueue(next);
            }
        }
        return null;

        string Other(JoinStep step) => cmp.Equals(step.Via.FromTable, step.Table) ? step.Via.ToTable : step.Via.FromTable;
    }

    /// <summary>The FROM and JOIN clauses for a path, with each table aliased t0, t1…, quoted for the engine.</summary>
    public static string Sql(Schema schema, string from, IReadOnlyList<JoinStep> path)
    {
        var engine = schema.Engine;
        string Q(string name) => engine == "SQL Server" ? $"[{name.Replace("]", "]]")}]" : $"\"{name.Replace("\"", "\"\"")}\"";
        string T(string full)
        {
            var t = schema.Get(full);
            return engine == "SQLite" ? Q(t.Name) : $"{Q(t.Schema)}.{Q(t.Name)}";
        }

        var sb = new StringBuilder();
        var first = schema.Get(from).FullName;
        sb.Append($"FROM {T(first)} t0");
        var aliases = new List<string> { first };
        for (var i = 0; i < path.Count; i++)
        {
            var step = path[i];
            var r = step.Via;
            var here = $"t{i + 1}";
            // The step goes child-to-parent or parent-to-child; either way the key's columns pair up in order.
            var (mine, theirs) = r.FromTable.Equals(step.Table, StringComparison.OrdinalIgnoreCase)
                ? (r.FromColumns, r.ToColumns)
                : (r.ToColumns, r.FromColumns);
            var on = string.Join(" AND ", mine.Select((c, k) => $"{here}.{Q(c)} = t{i}.{Q(theirs[k])}"));
            sb.Append($"\nJOIN {T(step.Table)} {here} ON {on}");
            if (r.Inferred) sb.Append("  -- a likely key, not declared");
            aliases.Add(step.Table);
        }
        return sb.ToString();
    }
}
