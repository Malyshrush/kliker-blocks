using System.Drawing.Drawing2D;

namespace KlikerBlocks;

internal sealed partial class ScreenshotEditorForm
{
    private readonly List<Bitmap> _pictures = [];
    internal Func<Image?> ClipboardReader = Clipboard.GetImage;

    internal void PasteClipboard()
    {
        try
        {
            using var source = ClipboardReader();
            if (source == null)
            {
                MessageBox.Show(this, L("В буфере нет изображения.", "No image in the clipboard."), Text);
                return;
            }
            long pixels = _pictures.Sum(p => (long)p.Width * p.Height) + (long)source.Width * source.Height;
            if (pixels > 30_000_000)
            {
                MessageBox.Show(this, L("Для вставок доступно 30 млн пикселей.", "Pasted images are limited to 30 million pixels in total."), Text);
                return;
            }
            CommitInlineText();
            FinishPath();
            ClearCopyRegion();
            var scale = Math.Min(1d, Math.Min((double)_selection.Width / source.Width, (double)_selection.Height / source.Height));
            int w = Math.Max(1, (int)Math.Round(source.Width * scale));
            int h = Math.Max(1, (int)Math.Round(source.Height * scale));
            int x = _selection.Left + (_selection.Width - w) / 2;
            int y = _selection.Top + (_selection.Height - h) / 2;
            var picture = new Bitmap(source);
            _pictures.Add(picture);
            AddMark(new Mark(DrawingTool.Picture, _color, (float)_width.Value,
                [new Point(x, y), new Point(x + w, y + h)], Picture: picture));
            _tool = DrawingTool.Objects;
            SelectMark(_marks.Count - 1);
            UpdateToolButtons();
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(this, L("Не удалось вставить изображение.", "Could not paste the image."), Text);
        }
    }

    private int _selected = -1;
    private int _handle = -1;
    private Mark? _original;
    private bool _loading;
    private Button _outlineButton = null!;
    private Button _fillButton = null!;

    private void AddMark(Mark mark)
    {
        Active.Undo.Push((_marks.Count, null, false));
        _marks.Add(mark);
    }

    private void Replace(Mark mark)
    {
        if (_marks[_selected] == mark) return;
        Active.Undo.Push((_selected, _marks[_selected], false));
        _marks[_selected] = mark;
        Invalidate();
    }

    private void Deselect()
    {
        _original = null;
        _selected = -1;
        Invalidate();
    }

    private void SelectMark(int index)
    {
        Deselect();
        if (index < 0) return;
        var mark = _marks[index];
        _loading = true;
        try
        {
            _selected = index;
            _outlineButton.ForeColor = _color = mark.Color;
            _outlineButton.BackColor = _color.GetBrightness() > .8f ? Color.DimGray : Color.WhiteSmoke;
            _width.Value = (decimal)mark.Width;
            if (mark.Letters != null) _letters = mark.Letters;
            if (IsShape(mark.Tool))
            {
                _cornerRadius.Value = (decimal)mark.CornerRadius;
                _fillOpacity.Value = (int)Math.Round(mark.FillColor.A * 100d / 255);
                _fillButton.ForeColor = _fillColor = Color.FromArgb(255, mark.FillColor);
            }
        }
        finally { _loading = false; }
    }

    private void ApplyStyle()
    {
        if (_loading || _selected < 0) return;
        var mark = _marks[_selected];
        if (mark.Picture != null) return;
        var changed = mark with { Color = _color, Width = (float)_width.Value };
        if (mark.Tool == DrawingTool.Text) changed = changed with { Letters = _letters };
        if (IsShape(mark.Tool)) changed = changed with { FillColor = CurrentFill, CornerRadius = (float)_cornerRadius.Value };
        Replace(changed);
    }

    private static bool IsShape(DrawingTool tool) => ExtraShape(tool) || tool is DrawingTool.Rectangle or DrawingTool.Ellipse or
        DrawingTool.Triangle or DrawingTool.Star or DrawingTool.Heart or DrawingTool.Diamond;

    private static Rectangle BoundsOf(Mark mark)
    {
        var points = mark.Points;
        if (StyledArrow(mark.Tool) && points[0] != points[^1])
        {
            using var arrow = ArrowBody(mark);
            return Rectangle.Ceiling(arrow.GetBounds());
        }
        if (mark.Tool == DrawingTool.Text)
        {
            using var font = TextFont(mark.Letters, mark.Width);
            return new Rectangle(points[0], TextRenderer.MeasureText(mark.Text, font));
        }
        return Rectangle.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    private static bool ContainsPoint(Mark mark, Point point)
    {
        var bounds = BoundsOf(mark);
        if (mark.Tool is DrawingTool.Text or DrawingTool.Picture) return bounds.Contains(point);
        using var pen = new Pen(Color.Black, mark.Width + 9);
        if (StyledArrow(mark.Tool))
        {
            using var arrow = ArrowBody(mark);
            return arrow.IsVisible(point) || arrow.IsOutlineVisible(point, pen);
        }
        if (IsShape(mark.Tool) && bounds.Width > 0 && bounds.Height > 0)
        {
            if (mark.Tool == DrawingTool.Ellipse)
            {
                using var ellipse = new GraphicsPath();
                ellipse.AddEllipse(bounds);
                return ellipse.IsVisible(point) || ellipse.IsOutlineVisible(point, pen);
            }
            using var shape = ShapePath(mark.Tool, bounds, mark.CornerRadius);
            return shape.IsVisible(point) || shape.IsOutlineVisible(point, pen);
        }
        using var path = new GraphicsPath();
        if (mark.Tool is (DrawingTool.Curve or DrawingTool.CurveArrow) && mark.Points.Length >= 3)
            path.AddCurve(mark.Points);
        else path.AddLines(mark.Points);
        return path.IsOutlineVisible(point, pen);
    }

    private static Point[] Grips(Mark mark) => mark.Tool switch
    {
        DrawingTool.Text => [],
        DrawingTool.Pen or DrawingTool.Picture => Handles(BoundsOf(mark)).Take(4).ToArray(),
        _ when IsShape(mark.Tool) => Handles(BoundsOf(mark)).Take(4).ToArray(),
        _ => mark.Points
    };

    private void BeginObject(MouseEventArgs e)
    {
        _handle = _selected < 0 ? -1 : Array.FindIndex(Grips(_marks[_selected]),
            p => Math.Abs(p.X - e.X) <= 6 && Math.Abs(p.Y - e.Y) <= 6);
        if (_handle < 0)
        {
            var hits = Enumerable.Range(0, _marks.Count).Reverse().Where(i => ContainsPoint(_marks[i], e.Location)).ToList();
            int hit = hits.Count == 0 ? -1 : hits[0];
            if (hits.Count > 1 && ModifierKeys.HasFlag(Keys.Alt)) hit = hits[(hits.IndexOf(_selected) + 1) % hits.Count];
            SelectMark(hit);
        }
        if (_selected < 0) return;
        var mark = _marks[_selected];
        if (e.Clicks >= 2 && mark.Tool == DrawingTool.Text)
        {
            BeginInlineText(mark.Points[0]);
            _inlineText!.Text = mark.Text;
            _inlineText.SelectAll();
            return;
        }
        _original = mark;
        _dragStart = e.Location;
        Capture = true;
    }

    private void MoveObject(Point point)
    {
        if (_original is not Mark mark) return;
        point.X = Math.Clamp(point.X, _selection.Left, _selection.Right);
        point.Y = Math.Clamp(point.Y, _selection.Top, _selection.Bottom);
        int dx = point.X - _dragStart.X, dy = point.Y - _dragStart.Y;
        var points = mark.Points.ToArray();
        if (_handle < 0)
        {
            var b = BoundsOf(mark);
            dx = Math.Clamp(dx, Math.Min(0, _selection.Left - b.Left), Math.Max(0, _selection.Right - b.Right));
            dy = Math.Clamp(dy, Math.Min(0, _selection.Top - b.Top), Math.Max(0, _selection.Bottom - b.Bottom));
            for (int i = 0; i < points.Length; i++) points[i].Offset(dx, dy);
        }
        else if (IsShape(mark.Tool) || mark.Tool is DrawingTool.Pen or DrawingTool.Picture)
        {
            var grips = Grips(mark);
            var anchor = grips[3 - _handle];
            var grip = grips[_handle];
            static int Scale(int x, int a, int b, int delta) => a == b ? x : x + (int)Math.Round((x - a) * (double)delta / (b - a));
            for (int i = 0; i < points.Length; i++)
                points[i] = new Point(Scale(points[i].X, anchor.X, grip.X, dx), Scale(points[i].Y, anchor.Y, grip.Y, dy));
        }
        else points[_handle].Offset(dx, dy);
        if (IsShape(mark.Tool) || mark.Picture != null)
        {
            if (points[0].X == points[1].X || points[0].Y == points[1].Y) return;
        }
        if (TwoPointArrow(mark.Tool) && points[0] == points[1]) return;
        _marks[_selected] = mark with { Points = points };
        Invalidate();
    }

    private void DrawSelection(Graphics g)
    {
        if (_selected < 0) return;
        var mark = _marks[_selected];
        using var pen = new Pen(Color.DodgerBlue) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, Rectangle.Inflate(BoundsOf(mark), 3, 3));
        foreach (var p in Grips(mark))
        {
            g.FillRectangle(Brushes.White, p.X - 4, p.Y - 4, 8, 8);
            g.DrawRectangle(Pens.DodgerBlue, p.X - 4, p.Y - 4, 8, 8);
        }
    }
}
