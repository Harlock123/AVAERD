using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>
/// Sizes in diagram units (pixels at 100%). Text is a monospaced font, so a box's width is its longest line's
/// length times <see cref="CharWidth"/>: the window, SVG and PNG all lay out the same without measuring text.
/// </summary>
public static class Metrics
{
    public const string FontFamily = "JetBrains Mono, Cascadia Mono, DejaVu Sans Mono, Menlo, Consolas, monospace";
    public const double FontSize = 12;
    public const double TitleSize = 13;
    public const double CharWidth = 7.3;
    public const double TitleCharWidth = 8.1;
    public const double HeaderHeight = 28;
    public const double RowHeight = 19;
    public const double PadX = 10;
    public const double PadBottom = 6;
    public const double KeyMarkWidth = 24;
    public const double TypeGap = 18;
    public const double MinWidth = 150;
    public const double ColumnGap = 110;
    public const double RowGap = 36;

    public static (double W, double H) Size(ErdDiagram d, Table t)
    {
        var columns = d.ShownColumns(t);
        var title = TitleText(t);
        var w = title.Length * TitleCharWidth + 2 * PadX;
        if (columns.Count > 0)
        {
            var name = columns.Max(c => c.Name.Length) * CharWidth;
            var type = d.ShowTypes ? columns.Max(c => c.Type.Length) * CharWidth + TypeGap : 0;
            w = Math.Max(w, KeyMarkWidth + name + type + 2 * PadX);
        }
        var h = HeaderHeight + (columns.Count > 0 ? columns.Count * RowHeight + PadBottom : 0);
        return (Math.Ceiling(Math.Max(MinWidth, w)), h);
    }

    /// <summary>The box's title: the name, with the schema when it isn't the default one.</summary>
    public static string TitleText(Table t) =>
        (t.Schema is "main" or "dbo" or "public" ? t.Name : t.FullName) + (t.IsView ? "  (view)" : "");

    /// <summary>The middle of a column's row, or of the header when the column isn't shown.</summary>
    public static double RowCenterY(ErdDiagram d, Table t, Box box, string column)
    {
        var columns = d.ShownColumns(t);
        for (var i = 0; i < columns.Count; i++)
            if (columns[i].Name.Equals(column, StringComparison.OrdinalIgnoreCase))
                return box.Y + HeaderHeight + i * RowHeight + RowHeight / 2;
        return box.Y + HeaderHeight / 2;
    }
}
