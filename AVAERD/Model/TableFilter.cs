using System.Text.RegularExpressions;

namespace AVAERD.Model;

/// <summary>
/// The table list's filter. Plain text matches anywhere in a table's name; <c>*</c> (any run of characters) and
/// <c>?</c> (one character) make it a pattern for the whole name; a leading <c>col:</c> matches column names
/// instead. Names are matched without their schema unless the text has a dot. Case is ignored.
/// </summary>
public sealed class TableFilter
{
    private readonly string _text;
    private readonly Regex? _pattern;
    private readonly bool _columns;
    private readonly bool _qualified;

    public TableFilter(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.StartsWith("col:", StringComparison.OrdinalIgnoreCase))
        {
            _columns = true;
            t = t[4..].Trim();
        }
        _text = t;
        _qualified = !_columns && t.Contains('.');
        if (t.IndexOfAny(['*', '?']) >= 0)
            _pattern = new Regex("^" + Regex.Escape(t).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>True when there is nothing to filter by, so every table shows.</summary>
    public bool IsEmpty => _text.Length == 0;

    public bool Matches(Table t)
    {
        if (IsEmpty) return true;
        if (_columns) return t.Columns.Any(c => Fits(c.Name));
        return Fits(_qualified ? t.FullName : t.Name);
    }

    private bool Fits(string name) =>
        _pattern?.IsMatch(name) ?? name.Contains(_text, StringComparison.OrdinalIgnoreCase);
}
