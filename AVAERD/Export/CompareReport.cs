using System.Text;
using AVAERD.Model;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using WDocument = DocumentFormat.OpenXml.Wordprocessing.Document;
using WTable = DocumentFormat.OpenXml.Wordprocessing.Table;

namespace AVAERD.Export;

/// <summary>
/// A <see cref="Comparison"/> written up for people: as plain text, Markdown, a PDF and a Word document. The four
/// share one shape — a heading, what was compared, the counts, then the differences grouped by table — so the
/// report reads the same whichever form it's saved in.
/// </summary>
public static class CompareReport
{
    static CompareReport() => QuestPDF.Settings.License = LicenseType.Community;

    private const string Title = "Database Comparison";

    /// <summary>The differences grouped by their table, in the order they were sorted.</summary>
    private static IEnumerable<IGrouping<string, Difference>> ByTable(Comparison c) =>
        c.Differences.GroupBy(d => d.Table, StringComparer.OrdinalIgnoreCase);

    private static string Scope(Comparison c)
    {
        var parts = new List<string> { "tables, columns, keys and foreign keys" };
        if (c.Options.Indexes) parts.Add("indexes");
        if (c.Options.Descriptions) parts.Add("descriptions");
        return string.Join(", ", parts);
    }

    private static string KindTag(DiffKind k) => k switch
    {
        DiffKind.OnlyInA => "A only",
        DiffKind.OnlyInB => "B only",
        _ => "changed"
    };

    // ---------- plain text ----------

    public static string PlainText(Comparison c)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Title).AppendLine(new string('=', Title.Length)).AppendLine();
        sb.AppendLine($"A (left):  {c.A.Source}  [{c.A.Engine}]");
        sb.AppendLine($"B (right): {c.B.Source}  [{c.B.Engine}]");
        sb.AppendLine($"Compared:  {Scope(c)}.");
        sb.AppendLine($"Run:       {c.RunAt.ToLocalTime():g}");
        sb.AppendLine().AppendLine(c.Summary).AppendLine();
        if (c.Identical) return sb.ToString();

        foreach (var g in ByTable(c))
        {
            sb.AppendLine(g.Key);
            sb.AppendLine(new string('-', g.Key.Length));
            foreach (var d in g)
                sb.AppendLine($"  [{KindTag(d.Kind)}] {d.Message}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // ---------- Markdown ----------

    public static string Markdown(Comparison c)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {Title}").AppendLine();
        sb.AppendLine($"- **A (left):** `{c.A.Source}` — {c.A.Engine}");
        sb.AppendLine($"- **B (right):** `{c.B.Source}` — {c.B.Engine}");
        sb.AppendLine($"- **Compared:** {Scope(c)}");
        sb.AppendLine($"- **Run:** {c.RunAt.ToLocalTime():g}");
        sb.AppendLine().AppendLine(c.Identical ? $"**{c.Summary}**" : c.Summary).AppendLine();
        if (c.Identical) return sb.ToString();

        foreach (var g in ByTable(c))
        {
            sb.AppendLine($"## {g.Key}").AppendLine();
            sb.AppendLine("| Where | Change | Detail |");
            sb.AppendLine("| --- | --- | --- |");
            foreach (var d in g)
                sb.AppendLine($"| {Md(d.Where)} | {KindTag(d.Kind)} | {Md(d.Message)} |");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Md(string s) => s.Replace("|", "\\|");

    // ---------- PDF ----------

    public static void Pdf(Comparison c, string path)
    {
        QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(t => t.FontSize(10).FontColor(Colors.Grey.Darken4));
                page.Header().Column(col =>
                {
                    col.Item().Text(Title).FontSize(18).Bold();
                    col.Item().PaddingTop(4).Text($"A (left):  {c.A.Source} [{c.A.Engine}]").FontSize(9);
                    col.Item().Text($"B (right): {c.B.Source} [{c.B.Engine}]").FontSize(9);
                    col.Item().Text($"Compared {Scope(c)} · {c.RunAt.ToLocalTime():g}").FontSize(9).FontColor(Colors.Grey.Medium);
                    col.Item().PaddingTop(6).Text(c.Summary).SemiBold();
                });
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(10);
                    foreach (var g in ByTable(c))
                        col.Item().Column(tc =>
                        {
                            tc.Item().PaddingBottom(2).Text(g.Key).Bold().FontColor(Colors.Blue.Darken2);
                            tc.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cd => { cd.ConstantColumn(70); cd.RelativeColumn(); });
                                foreach (var d in g)
                                {
                                    table.Cell().PaddingVertical(2).PaddingRight(6).Text(KindTag(d.Kind))
                                        .FontColor(KindColour(d.Kind)).FontSize(9);
                                    table.Cell().PaddingVertical(2).Text(d.Message);
                                }
                            });
                        });
                });
                page.Footer().AlignRight().Text(t =>
                {
                    t.Span("AVAERD · page ").FontSize(8).FontColor(Colors.Grey.Medium);
                    t.CurrentPageNumber().FontSize(8).FontColor(Colors.Grey.Medium);
                    t.Span(" of ").FontSize(8).FontColor(Colors.Grey.Medium);
                    t.TotalPages().FontSize(8).FontColor(Colors.Grey.Medium);
                });
            });
        }).GeneratePdf(path);
    }

    private static string KindColour(DiffKind k) => k switch
    {
        DiffKind.OnlyInA => Colors.Red.Darken1,
        DiffKind.OnlyInB => Colors.Green.Darken2,
        _ => Colors.Orange.Darken2
    };

    // ---------- Word (DOCX) ----------

    public static void Docx(Comparison c, string path)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        main.Document = new WDocument(new Body());
        var b = main.Document.Body!;

        b.Append(Heading(Title, 1));
        b.Append(Line($"A (left): {c.A.Source} [{c.A.Engine}]"));
        b.Append(Line($"B (right): {c.B.Source} [{c.B.Engine}]"));
        b.Append(Line($"Compared {Scope(c)}. Run {c.RunAt.ToLocalTime():g}."));
        b.Append(Line(c.Summary, bold: true));

        foreach (var g in ByTable(c))
        {
            b.Append(Heading(g.Key, 2));
            var table = new WTable(new TableProperties(
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4 },
                    new LeftBorder { Val = BorderValues.Single, Size = 4 },
                    new BottomBorder { Val = BorderValues.Single, Size = 4 },
                    new RightBorder { Val = BorderValues.Single, Size = 4 },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4 })),
                new TableGrid(new GridColumn { Width = "1200" }, new GridColumn { Width = "2400" }, new GridColumn { Width = "5600" }));
            foreach (var d in g)
                table.Append(new TableRow(
                    Cell(KindTag(d.Kind), 1200), Cell(d.Where, 2400), Cell(d.Message, 5600)));
            b.Append(table);
            b.Append(new Paragraph());
        }
        main.Document.Save();
    }

    private static Paragraph Heading(string text, int level) =>
        new(new ParagraphProperties(new ParagraphStyleId { Val = $"Heading{level}" }),
            new Run(new RunProperties(new Bold(), new FontSize { Val = level == 1 ? "32" : "26" }), new Text(text)));

    private static Paragraph Line(string text, bool bold = false)
    {
        var props = bold ? new RunProperties(new Bold()) : new RunProperties();
        return new Paragraph(new Run(props, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static TableCell Cell(string text, int widthDxa) =>
        new(new TableCellProperties(new TableCellWidth { Width = widthDxa.ToString(), Type = TableWidthUnitValues.Dxa }),
            new Paragraph(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
}
