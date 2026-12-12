namespace AVAERD.Model;

/// <summary>
/// SQLite keeps no comments catalogue, but it keeps each table's CREATE statement as written, comments included.
/// This reads descriptions from it:
/// <list type="bullet">
/// <item>a comment at the end of a column's line describes that column;</item>
/// <item>comment lines between columns describe the column that follows;</item>
/// <item>a comment on the CREATE line, or comment lines before the first column, describe the table.</item>
/// </list>
/// </summary>
public static class SqliteComments
{
    private static readonly string[] ConstraintWords = ["CONSTRAINT", "PRIMARY", "UNIQUE", "FOREIGN", "CHECK"];

    public static void Apply(Table t, string sql)
    {
        var open = sql.IndexOf('(');
        if (open < 0) return;
        // A comment on the CREATE line itself, after the opening bracket.
        var lines = sql[(open + 1)..].Split('\n');
        var tableText = new List<string>();
        var pending = new List<string>();
        var seenColumn = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var (code, comment) = Split(lines[i]);
            code = code.Trim();
            if (code.Length == 0)
            {
                if (comment == null) continue;
                if (i == 0 || !seenColumn) tableText.Add(comment);
                else pending.Add(comment);
                continue;
            }
            var word = FirstWord(code);
            var column = t.Column(word);
            if (column == null || ConstraintWords.Contains(word.ToUpperInvariant()) && !code.StartsWith('"') && !code.StartsWith('[') && !code.StartsWith('`'))
            {
                // A table constraint or the closing bracket: what was pending was about neither.
                pending.Clear();
                if (comment != null && code.StartsWith(')')) tableText.Add(comment);
                continue;
            }
            seenColumn = true;
            if (comment != null) pending.Add(comment);
            if (pending.Count > 0 && column.Description == null) column.Description = string.Join(" ", pending);
            pending.Clear();
        }
        if (tableText.Count > 0 && t.Description == null) t.Description = string.Join(" ", tableText);
    }

    /// <summary>A line's code and its "--" comment (null when it has none), ignoring "--" inside quotes.</summary>
    private static (string Code, string? Comment) Split(string line)
    {
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote != null)
            {
                if (c == quote) quote = null;
                continue;
            }
            if (c is '\'' or '"' or '`') quote = c;
            else if (c == '[') quote = ']';
            else if (c == '-' && i + 1 < line.Length && line[i + 1] == '-')
            {
                var text = line[(i + 2)..].Trim();
                return (line[..i], text.Length > 0 ? text : null);
            }
        }
        return (line, null);
    }

    private static string FirstWord(string code)
    {
        if (code[0] is '"' or '`' or '[')
        {
            var close = code[0] == '[' ? ']' : code[0];
            var end = code.IndexOf(close, 1);
            return end > 0 ? code[1..end] : code[1..];
        }
        var n = 0;
        while (n < code.Length && (char.IsLetterOrDigit(code[n]) || code[n] == '_')) n++;
        return code[..n];
    }
}
