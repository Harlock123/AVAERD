namespace AVAERD.Model;

/// <summary>
/// Finds foreign keys a database never declared, from column names: legacy systems often join on
/// <c>customer_id</c> without saying so. A column is a likely key when it isn't already in a declared one and
/// either has the same name as another table's one-column primary key (orders.customer_id and
/// customers.customer_id) or is a table's name with "id" on the end (CustomerID, customer_id) and that table has
/// a one-column primary key.
/// </summary>
public static class Inference
{
    public static List<Relationship> LikelyRelationships(Schema schema)
    {
        var found = new List<Relationship>();
        var targets = schema.Tables
            .Where(t => !t.IsView)
            .Select(t => (Table: t, Key: t.Columns.Where(c => c.PrimaryKey).ToList()))
            .Where(x => x.Key.Count == 1)
            .Select(x => (x.Table, Key: x.Key[0]))
            .ToList();

        foreach (var table in schema.Tables.Where(t => !t.IsView))
        {
            var declared = schema.ForeignKeyColumns(table.FullName, includeInferred: false);
            var ownKey = table.Columns.Where(c => c.PrimaryKey).ToList();
            foreach (var column in table.Columns)
            {
                if (declared.Contains(column.Name)) continue;
                // A table's own one-column key refers to nothing (a one-to-one table declares its key).
                if (ownKey.Count == 1 && ownKey[0] == column) continue;
                var stem = Stem(column.Name);
                if (stem == null) continue;

                var match = targets
                    .Where(x => x.Table != table)
                    .Select(x => (x.Table, x.Key, Score: Score(column.Name, stem, x.Table, x.Key)))
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .ThenBy(x => x.Table.Schema.Equals(table.Schema, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ToList();
                if (match.Count == 0 || (match.Count > 1 && match[1].Score == match[0].Score && match[1].Table.Schema == match[0].Table.Schema)) continue;
                var (target, key, _) = match[0];
                found.Add(new Relationship
                {
                    Name = $"likely_{table.Name}_{column.Name}",
                    FromTable = table.FullName,
                    FromColumns = [column.Name],
                    ToTable = target.FullName,
                    ToColumns = [key.Name],
                    Inferred = true
                });
            }
        }
        return found;
    }

    /// <summary>"customer" from customer_id, CustomerId, CustomerID or customer_fk; null when the name isn't a key's.</summary>
    internal static string? Stem(string column)
    {
        var n = column.Trim();
        foreach (var suffix in new[] { "_id", "_fk", "_key", "id", "fk" })
            if (n.Length > suffix.Length + 1 && n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                // "Paid" or "valid" end in "id" but aren't keys: a bare "id" suffix needs a capital I or an underscore.
                if (suffix == "id" && !(n[^2] == 'I' && char.IsLower(n[^3]) || n.EndsWith("ID", StringComparison.Ordinal))) continue;
                if (suffix == "fk" && n[^2] != 'F') continue;
                return Normal(n[..^suffix.Length]);
            }
        return null;
    }

    private static int Score(string column, string stem, Table target, Column key)
    {
        // The same name as the target's key is the strongest sign, if the name is more than a bare "id"; a table
        // named for the column breaks ties (customers over customer_profiles, which shares its key's name).
        var score = 0;
        if (key.Name.Equals(column, StringComparison.OrdinalIgnoreCase) && Stem(key.Name) != null) score += 3;
        var name = Normal(target.Name);
        if (name == stem || Singular(name) == stem) score += 2;
        return score;
    }

    private static string Normal(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static string Singular(string s) =>
        s.EndsWith("ies") ? s[..^3] + "y" :
        s.EndsWith("sses") || s.EndsWith("xes") || s.EndsWith("ches") || s.EndsWith("shes") ? s[..^2] :
        s.EndsWith('s') && !s.EndsWith("ss") ? s[..^1] : s;
}
