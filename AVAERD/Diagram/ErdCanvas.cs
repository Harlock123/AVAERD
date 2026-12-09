using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>Draws a <see cref="Scene"/> on an Avalonia drawing context: the window's canvas and PNG export.</summary>
public static class SceneRenderer
{
    private static readonly Dictionary<string, IBrush> Brushes = [];
    private static readonly FontFamily Font = new(Metrics.FontFamily);

    public static void Draw(DrawingContext ctx, Scene scene, Rect? visible = null)
    {
        foreach (var g in scene.Groups)
        {
            if (visible is { } v && !v.Intersects(new Rect(g.Bounds.X, g.Bounds.Y, g.Bounds.W, g.Bounds.H))) continue;
            foreach (var p in g.Prims) Draw(ctx, p);
        }
    }

    private static void Draw(DrawingContext ctx, Prim p)
    {
        switch (p)
        {
            case RectPrim r:
                ctx.DrawRectangle(r.Fill != null ? Brush(r.Fill) : null, r.Stroke != null ? new Pen(Brush(r.Stroke), r.StrokeWidth) : null,
                    new Rect(r.Box.X, r.Box.Y, r.Box.W, r.Box.H), r.Radius, r.Radius);
                break;
            case TextPrim t:
            {
                var text = new FormattedText(t.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(Font, t.Italic ? FontStyle.Italic : FontStyle.Normal, t.Bold ? FontWeight.Bold : FontWeight.Normal), t.Size, Brush(t.Color));
                var x = t.Anchor switch { "end" => t.X - text.Width, "middle" => t.X - text.Width / 2, _ => t.X };
                ctx.DrawText(text, new Point(x, t.Y - text.Baseline));
                break;
            }
            case LinePrim l:
            {
                var pen = new Pen(Brush(l.Stroke), l.Width, l.Dashed ? new DashStyle([4, 3], 0) : null, PenLineCap.Flat, PenLineJoin.Round);
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(l.Points[0].X, l.Points[0].Y), false);
                    for (var i = 1; i < l.Points.Count; i++) g.LineTo(new Point(l.Points[i].X, l.Points[i].Y));
                    g.EndFigure(false);
                }
                ctx.DrawGeometry(null, pen, geo);
                break;
            }
            case CirclePrim c:
                ctx.DrawEllipse(Brush(c.Fill), new Pen(Brush(c.Stroke), c.Width), new Point(c.Center.X, c.Center.Y), c.R, c.R);
                break;
        }
    }

    private static IBrush Brush(string colour)
    {
        if (!Brushes.TryGetValue(colour, out var b))
            Brushes[colour] = b = new ImmutableSolidColorBrush(Color.Parse(colour));
        return b;
    }

    /// <summary>The whole diagram as a PNG image, at <paramref name="scale"/> pixels per unit.</summary>
    public static void SavePng(ErdDiagram d, string path, double scale = 2, double margin = 24)
    {
        var scene = Scene.Build(d);
        var b = scene.Bounds;
        var size = new PixelSize(Math.Max(1, (int)Math.Ceiling((b.W + 2 * margin) * scale)), Math.Max(1, (int)Math.Ceiling((b.H + 2 * margin) * scale)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brush(Scene.Paper), new Rect(0, 0, size.Width, size.Height));
            using (ctx.PushTransform(Matrix.CreateTranslation(margin - b.X, margin - b.Y) * Matrix.CreateScale(scale, scale)))
                Draw(ctx, scene);
        }
        bitmap.Save(path);
    }
}

/// <summary>
/// The diagram, interactive: drag a table to move it, drag the background (or with the middle button) to pan,
/// the wheel to zoom about the pointer. Clicking a table selects it and lights up its relationships.
/// </summary>
public sealed class ErdCanvas : Control
{
    private ErdDiagram? _diagram;
    private Scene? _scene;
    private string? _selected;
    private double _zoom = 1;
    private Vector _offset = new(20, 20);

    private enum Drag { None, Table, Pan }
    private Drag _drag;
    private Point _dragStart;
    private Pt _tableStart;
    private Vector _offsetStart;
    private bool _moved;

    // Fitted to the view and not zoomed or panned since: keep fitting as the view changes size.
    private bool _fitted;

    /// <summary>The selected table changed (null: none).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>About to move a table: the moment to take an undo snapshot.</summary>
    public event Action? Editing;

    /// <summary>A table was moved.</summary>
    public event Action? Edited;

    /// <summary>The zoom changed: (percent).</summary>
    public event Action<double>? ZoomChanged;

    public ErdCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public ErdDiagram? Diagram
    {
        get => _diagram;
        set
        {
            _diagram = value;
            _selected = null;
            Invalidate();
        }
    }

    public string? Selected
    {
        get => _selected;
        set
        {
            if (string.Equals(_selected, value, StringComparison.OrdinalIgnoreCase)) return;
            _selected = value;
            Invalidate();
            SelectionChanged?.Invoke(value);
        }
    }

    public double Zoom => _zoom;

    /// <summary>The colours the window draws in (the theme's); exports keep the print look.</summary>
    public DiagramColours Colours
    {
        get => _colours;
        set
        {
            _colours = value;
            Invalidate();
        }
    }

    private DiagramColours _colours = DiagramColours.Print;

    /// <summary>Redraws after the diagram changed.</summary>
    public void Invalidate()
    {
        _scene = null;
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fitted) ZoomToFit();
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(new ImmutableSolidColorBrush(Color.Parse(_colours.Canvas)), new Rect(Bounds.Size));
        if (_diagram == null) return;
        DrawGrid(ctx);
        _scene ??= Scene.Build(_diagram, _selected, _colours);
        var view = new Rect(-_offset.X / _zoom, -_offset.Y / _zoom, Bounds.Width / _zoom, Bounds.Height / _zoom);
        using (ctx.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_offset.X, _offset.Y)))
            SceneRenderer.Draw(ctx, _scene, view);
    }

    private void DrawGrid(DrawingContext ctx)
    {
        var step = 40 * _zoom;
        if (step < 12) return;
        var pen = new Pen(new ImmutableSolidColorBrush(Color.Parse(_colours.Grid)), 1);
        for (var x = _offset.X % step; x < Bounds.Width; x += step) ctx.DrawLine(pen, new Point(x, 0), new Point(x, Bounds.Height));
        for (var y = _offset.Y % step; y < Bounds.Height; y += step) ctx.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
    }

    private Point ToDiagram(Point p) => new((p.X - _offset.X) / _zoom, (p.Y - _offset.Y) / _zoom);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (_diagram == null) return;
        var point = e.GetCurrentPoint(this);
        _dragStart = point.Position;
        _moved = false;
        var at = ToDiagram(point.Position);
        var hit = point.Properties.IsLeftButtonPressed ? _diagram.HitTest(at.X, at.Y) : null;
        if (hit != null)
        {
            Selected = hit.FullName;
            _drag = Drag.Table;
            _tableStart = _diagram.Positions.TryGetValue(hit.FullName, out var p) ? p : new Pt(0, 0);
        }
        else
        {
            _drag = Drag.Pan;
            _offsetStart = _offset;
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == Drag.None || _diagram == null) return;
        var delta = e.GetPosition(this) - _dragStart;
        if (!_moved && Math.Abs(delta.X) + Math.Abs(delta.Y) < 3) return;
        if (!_moved && _drag == Drag.Table) Editing?.Invoke();
        _moved = true;
        if (_drag == Drag.Table && _selected != null)
        {
            // Snap to a 10-unit grid, which keeps lines straight when boxes are lined up by hand.
            var x = Math.Round((_tableStart.X + delta.X / _zoom) / 10) * 10;
            var y = Math.Round((_tableStart.Y + delta.Y / _zoom) / 10) * 10;
            _diagram.Positions[_selected] = new Pt(x, y);
            Invalidate();
        }
        else if (_drag == Drag.Pan)
        {
            _offset = _offsetStart + delta;
            _fitted = false;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.Pan && !_moved) Selected = null;
        if (_drag == Drag.Table && _moved) Edited?.Invoke();
        _drag = Drag.None;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomAbout(e.GetPosition(this), Math.Pow(1.15, e.Delta.Y));
        e.Handled = true;
    }

    /// <summary>Zooms by a factor, keeping the diagram point under <paramref name="screen"/> where it is.</summary>
    public void ZoomAbout(Point screen, double factor)
    {
        _fitted = false;
        var zoom = Math.Clamp(_zoom * factor, 0.1, 4);
        var at = ToDiagram(screen);
        _zoom = zoom;
        _offset = new Vector(screen.X - at.X * zoom, screen.Y - at.Y * zoom);
        InvalidateVisual();
        ZoomChanged?.Invoke(_zoom * 100);
    }

    public void ZoomBy(double factor) => ZoomAbout(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);

    public void ResetZoom() => ZoomBy(1 / _zoom);

    /// <summary>Fits the whole diagram in the view (never above 100%).</summary>
    public void ZoomToFit()
    {
        if (_diagram == null || Bounds.Width < 10) return;
        var b = _diagram.Bounds;
        if (b.W <= 0) return;
        const double margin = 30;
        _zoom = Math.Clamp(Math.Min((Bounds.Width - 2 * margin) / b.W, (Bounds.Height - 2 * margin) / b.H), 0.1, 1);
        _offset = new Vector((Bounds.Width - b.W * _zoom) / 2 - b.X * _zoom, (Bounds.Height - b.H * _zoom) / 2 - b.Y * _zoom);
        _fitted = true;
        InvalidateVisual();
        ZoomChanged?.Invoke(_zoom * 100);
    }

    /// <summary>Scrolls a table into the middle of the view.</summary>
    public void CenterOn(string table)
    {
        if (_diagram?.Schema.Find(table) is not { } t) return;
        var b = _diagram.BoxOf(t);
        _offset = new Vector(Bounds.Width / 2 - b.CenterX * _zoom, Bounds.Height / 2 - b.CenterY * _zoom);
        InvalidateVisual();
    }
}
