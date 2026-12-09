using Avalonia.Media;
using AVAERD.Diagram;

namespace AVAERD.Tests;

/// <summary>View › Theme's palettes (the window's choosing and remembering is in RenderTests, on the UI thread).</summary>
public sealed class ThemeTests
{
    [Fact]
    public void EveryPaletteIsReadable()
    {
        Assert.Equal(Palette.All.Count, Palette.All.Select(p => p.Name).Distinct().Count());
        var unreadable = new List<string>();
        foreach (var p in Palette.All)
        {
            void Readable(string what, Color fore, Color back, double at)
            {
                var c = Palette.Contrast(fore, back);
                if (c < at) unreadable.Add($"{p.Name}: {what} contrast is {c:0.00}, under {at}.");
            }
            foreach (var (name, back) in new[] { ("window", p.Window), ("bar", p.Bar), ("card", p.Card) })
            {
                Readable($"text on {name}", p.Text, back, 7);
                Readable($"dim text on {name}", p.Dim, back, 3.5);
                foreach (var (colour, c) in new[] { ("accent", p.Accent), ("value", p.Value), ("link", p.Link), ("warning", p.Warning) })
                    Readable($"{colour} on {name}", c, back, 3);
            }
            // The diagram: column names and types on rows and stripes, lines on the canvas.
            var k = DiagramColours.From(p);
            Readable("column names on a row", Color.Parse(k.Ink), Color.Parse(k.Paper), 7);
            Readable("column names on a stripe", Color.Parse(k.Ink), Color.Parse(k.RowStripe), 7);
            Readable("types on a stripe", Color.Parse(k.Faint), Color.Parse(k.RowStripe), 3);
            Readable("lines on the canvas", Color.Parse(k.Line), Color.Parse(k.Canvas), 3);
            Readable("key marks on a row", Color.Parse(k.PkMark), Color.Parse(k.Paper), 3);
            Readable("foreign key marks on a row", Color.Parse(k.FkMark), Color.Parse(k.Paper), 3);
        }
        Assert.True(unreadable.Count == 0, string.Join("\n", unreadable));
    }

    [Fact]
    public void ThemeChoicesAreSystemThenEveryPalette()
    {
        Assert.Equal([AppTheme.FollowSystem, .. Palette.All.Select(p => p.Name)], AppTheme.Choices);
        Assert.Equal(AppTheme.FollowSystem, new Settings().Theme);
    }
}
