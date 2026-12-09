namespace AVAERD.Model;

/// <summary>
/// Finds relationships a database implies but never declares. Many databases leave foreign keys out on purpose,
/// so rows can be inserted in any order, but their columns still say how they join: MEMBER.ID is the key that
/// CLAIM.MEMBERID, MemberAddress.MemberId and notes.member_id refer to.
/// <para>
/// A column implies a relationship when it isn't already in a declared foreign key, its type fits the other
/// table's key, and either it has the same name as that key (orders.customer_id and customers.customer_id) or it is
/// the table's name with a key ending (CustomerID, customer_id, MEMBERID, member_no), where the table's name may
/// carry a tbl prefix, a plural or a qualifier (memberID and tblMemberMain.ID). A table's key is its
/// one-column primary key; a table that declares none still has one if it has a one-column unique key, or a column
/// named ID or after the table (MEMBERID in MEMBER). Ties between tables are left out rather than guessed.
/// </para>
/// </summary>
public static class Inference
{
    public static List<Relationship> LikelyRelationships(Schema schema)
    {
        var found = new List<Relationship>();
        var targets = schema.Tables
            .Where(t => !t.IsView)
            .Select(t => (Table: t, Key: KeyOf(t)))
            .Where(x => x.Key != null)
            .Select(x => (x.Table, Key: x.Key!))
            .ToList();

        foreach (var table in schema.Tables.Where(t => !t.IsView))
        {
            var declared = schema.ForeignKeyColumns(table.FullName, includeInferred: false);
            var ownKey = KeyOf(table);
            foreach (var column in table.Columns)
            {
                if (declared.Contains(column.Name)) continue;
                // A table's own key refers to nothing (a one-to-one table declares its key).
                if (column == ownKey) continue;
                if (Parse(column.Name) is not { } name) continue;

                var match = targets
                    .Where(x => x.Table != table && SameKind(column.Type, x.Key.Type))
                    .Select(x => (x.Table, x.Key, Score: Score(column.Name, name, x.Table, x.Key)))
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

    /// <summary>
    /// The column other tables would refer to: the one-column primary key; or, when the table declares no primary
    /// key, a one-column unique key, else a column called ID or named after the table (MEMBERID in MEMBER).
    /// </summary>
    internal static Column? KeyOf(Table t)
    {
        var pk = t.Columns.Where(c => c.PrimaryKey).ToList();
        if (pk.Count > 0) return pk.Count == 1 ? pk[0] : null;
        var unique = t.UniqueKeys.Where(k => k.Count == 1).Select(k => t.Column(k[0])).OfType<Column>().ToList();
        if (unique.Count == 1) return unique[0];
        var named = t.Columns.Where(c =>
            Normal(c.Name) == "id" || Parse(c.Name) is { } n && TableMatch(Normal(t.Name), n.Stem) > 0).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>"customer" from customer_id, CustomerId, CustomerID or customer_fk; null when the name isn't a key's.</summary>
    internal static string? Stem(string column) => Parse(column) is { Sure: true } n ? n.Stem : null;

    /// <summary>
    /// A key-like name's stem. Sure names have a clear ending (customer_id, CustomerId, CustomerID, MEMBERID);
    /// unsure ones (memberid, MEMBERNO) only count when a table has the stem's name, since "paid" and "casino" end
    /// the same way.
    /// </summary>
    private static (string Stem, bool Sure)? Parse(string column)
    {
        var n = column.Trim();
        foreach (var suffix in new[] { "id", "fk", "key", "no", "num", "code" })
        {
            if (n.Length < suffix.Length + 2 || !n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            var stem = n[..^suffix.Length];
            var ending = n[^suffix.Length..];
            var before = stem[^1];
            bool sure;
            if (before is '_' or '-' or ' ') sure = true;
            // CustomerId, CustomerNo: a capital starts the ending after a lower-case letter.
            else if (char.IsUpper(ending[0]) && char.IsLower(before)) sure = true;
            // CustomerID, MEMBERID: "ID" in capitals is a key's ending however the rest is written.
            else if (suffix == "id" && ending == "ID") sure = true;
            else if (suffix == "fk" && ending == "FK") sure = true;
            else sure = false;
            var s = Normal(stem);
            if (s.Length == 0) continue;
            return (s, sure);
        }
        return null;
    }

    private static int Score(string column, (string Stem, bool Sure) name, Table target, Column key)
    {
        // The same name as the target's key is the strongest sign, if the name is more than a bare "id"; a table
        // named for the column breaks ties (customers over customer_profiles, which shares its key's name).
        var score = 0;
        if (key.Name.Equals(column, StringComparison.OrdinalIgnoreCase) && Parse(key.Name) != null) score += 3;
        var match = TableMatch(Normal(target.Name), name.Stem);
        score += match;
        // A name without a clear ending needs a table that has its name, or the key's own name.
        if (!name.Sure && match == 0 && score < 3) return 0;
        return score;
    }

    /// <summary>
    /// Words that qualify a table's name without changing what it holds: tblMemberMain, CustomerMaster and
    /// ProductInfo are the member, customer and product tables. (MemberAddress is not the member table.)
    /// </summary>
    private static readonly string[] Qualifiers =
        ["main", "master", "mstr", "mst", "base", "core", "info", "information", "detail", "details", "data",
         "record", "records", "rec", "list", "table", "tbl", "header", "hdr", "primary", "entity", "file"];

    /// <summary>
    /// How well a table's name fits a key's stem: 2 when it is the stem (member: Member, MEMBERS, tblMember),
    /// 1 when it is the stem with a qualifier (tblMemberMain, MembersMaster), 0 otherwise. Only an exact name
    /// beats a qualified one, so a database with both a Member and a MemberMain table joins MemberID to Member.
    /// </summary>
    internal static int TableMatch(string table, string stem)
    {
        var bases = new List<string> { table };
        foreach (var prefix in new[] { "tbl", "tb" })
            if (table.Length > prefix.Length + 2 && table.StartsWith(prefix))
                bases.Add(table[prefix.Length..]);
        if (bases.Any(b => b == stem || Singular(b) == stem)) return 2;
        foreach (var b in bases)
            foreach (var q in Qualifiers)
                if (b.Length > q.Length && b.EndsWith(q) && b[..^q.Length] is var core && (core == stem || Singular(core) == stem))
                    return 1;
        return 0;
    }

    /// <summary>
    /// Whether two column types could hold the same values: both whole numbers, both text, both GUIDs, or the
    /// same type. An empty type (SQLite allows one) fits anything.
    /// </summary>
    internal static bool SameKind(string a, string b)
    {
        var (ka, kb) = (Kind(a), Kind(b));
        return ka == "" || kb == "" || ka == kb;
    }

    private static string Kind(string type)
    {
        var t = type.Trim().ToLowerInvariant();
        var paren = t.IndexOf('(');
        var bare = (paren >= 0 ? t[..paren] : t).Trim();
        if (bare.Length == 0) return "";
        if (bare.Contains("int") || bare.Contains("serial") || bare is "counter" or "autonumber" or "long") return "whole";
        // numeric(10,0) and decimal(18) are whole numbers too; with a scale they aren't keys anyone joins on.
        if (bare is "numeric" or "decimal" or "number")
            return paren < 0 || !t.Contains(',') || t.Contains(",0)") || t.Contains(", 0)") ? "whole" : "decimal";
        if (bare.Contains("char") || bare.Contains("text") || bare.Contains("string") || bare == "clob") return "text";
        if (bare is "uuid" or "uniqueidentifier" or "guid") return "guid";
        return bare;
    }

    private static string Normal(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static string Singular(string s) =>
        s.EndsWith("ies") ? s[..^3] + "y" :
        s.EndsWith("sses") || s.EndsWith("xes") || s.EndsWith("ches") || s.EndsWith("shes") ? s[..^2] :
        s.EndsWith('s') && !s.EndsWith("ss") ? s[..^1] : s;
}
