using System.Drawing.Drawing2D;

namespace KlikerBlocks;

internal sealed partial class ScreenshotEditorForm
{
    private static bool TwoPointArrow(DrawingTool tool) => StyledArrow(tool) || tool is DrawingTool.Arrow or DrawingTool.DoubleArrow;

    private static bool StyledArrow(DrawingTool tool) => tool is DrawingTool.Ribbon or DrawingTool.Swoosh
        or DrawingTool.BlockArrow or DrawingTool.NeonArrow or DrawingTool.DashArrow;

    // Local X follows the drag. Scale the cross-section independently of the length.
    private static Matrix ArrowTransform(Mark mark)
    {
        var start = mark.Points[0];
        var end = mark.Points[^1];
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        float weight = Math.Clamp(MathF.Sqrt(mark.Width / 3), .58f, 2.2f);
        float thickness = Math.Min(length * .02f, Math.Min(length, 300) * weight / 100);
        return new Matrix(dx / 100, dy / 100, -dy / length * thickness, dx / length * thickness, start.X, start.Y);
    }

    private static GraphicsPath ArrowBody(Mark mark)
    {
        var path = new GraphicsPath();
        switch (mark.Tool)
        {
            case DrawingTool.Ribbon:
                path.AddBezier(0, 0, -8, -56, 36, -60, 78, -25);
                path.AddLine(78, -25, 85, -36);
                path.AddBezier(85, -36, 87, -39, 90, -39, 91, -35);
                path.AddLine(91, -35, 100, -3);
                path.AddBezier(100, -3, 101, 0, 100, 1, 97, 1);
                path.AddLine(97, 1, 62, 0);
                path.AddBezier(62, 0, 59, 0, 58, -3, 60, -5);
                path.AddLine(60, -5, 66, -12);
                path.AddBezier(66, -12, 42, -34, 9, -50, 3, 0);
                path.AddBezier(3, 0, 3, 3, 0, 3, 0, 0);
                break;
            case DrawingTool.Swoosh:
                path.AddBezier(0, 0, 14, -12, 53, -17, 82, -8);
                path.AddBezier(82, -8, 79, -12, 75, -16, 72, -20);
                path.AddBezier(72, -20, 69, -26, 75, -27, 78, -23);
                path.AddLine(78, -23, 99, -4);
                path.AddBezier(99, -4, 102, -1, 100, 2, 97, 3);
                path.AddBezier(97, 3, 86, 6, 79, 10, 70, 15);
                path.AddBezier(70, 15, 65, 18, 63, 13, 66, 10);
                path.AddBezier(66, 10, 72, 5, 77, 2, 83, 0);
                path.AddBezier(83, 0, 57, -7, 31, -5, 1, 2);
                break;
            case DrawingTool.DashArrow:
                for (int x = 0; x < 71; x += 16)
                    path.AddRectangle(new RectangleF(x, -2, 10, 4));
                path.AddPolygon(new PointF[] { new(74,-11), new(100,0), new(74,11), new(79,0) });
                break;
            default:
                AddRoundedPolygon(path, [new(0,-5), new(70,-5), new(70,-15), new(100,0),
                    new(70,15), new(70,5), new(0,5)], 1.5f);
                break;
        }
        path.CloseFigure();
        using var transform = ArrowTransform(mark);
        path.Transform(transform);
        return path;
    }

    private static void DrawArrowDesign(Graphics g, Mark mark)
    {
        if (mark.Points[0] == mark.Points[^1]) return;
        using var body = ArrowBody(mark);
        var r = body.GetBounds();
        float unit = Math.Clamp(Math.Max(r.Width, r.Height) / 100, .35f, 4);
        using var ink = new SolidBrush(mark.Color);
        if (mark.Tool == DrawingTool.NeonArrow)
        {
            for (int i = 6; i > 0; i--)
            {
                using var glow = new Pen(Color.FromArgb(35, mark.Color), i * unit * 1.8f) { LineJoin = LineJoin.Round };
                g.DrawPath(glow, body);
            }
            g.FillPath(ink, body);
            using var light = new Pen(Color.White, unit * 1.25f);
            g.DrawPath(light, body);
            return;
        }
        if (mark.Tool is DrawingTool.Ribbon or DrawingTool.Swoosh)
        {
            var state = g.Save();
            using var shadow = new SolidBrush(Color.FromArgb(225, 25, 14, 25));
            int depth = Math.Max(1, (int)Math.Round(unit * 5));
            for (int i = 0; i < depth; i++)
            {
                g.TranslateTransform(-.32f, 1);
                g.FillPath(shadow, body);
            }
            g.Restore(state);
        }
        if (mark.Tool != DrawingTool.Ribbon) { g.FillPath(ink, body); return; }
        using var gloss = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), mark.Color, Color.White, 25f);
        gloss.InterpolationColors = new ColorBlend
        {
            Positions = [0, .28f, .55f, .78f, 1],
            Colors = [ControlPaint.Dark(mark.Color), mark.Color, ControlPaint.LightLight(mark.Color), mark.Color, ControlPaint.Dark(mark.Color)]
        };
        g.FillPath(gloss, body);
        using var shine = new GraphicsPath();
        shine.AddPolygon(new PointF[] { new(95,-2), new(65,-3), new(71,-7) });
        shine.AddBezier(5,-34, 12,-51, 43,-50, 64,-33);
        shine.AddBezier(64,-33, 39,-46, 15,-46, 5,-34);
        shine.CloseFigure();
        using var transform = ArrowTransform(mark);
        shine.Transform(transform);
        using var highlight = new SolidBrush(Color.FromArgb(125, Color.White));
        g.FillPath(highlight, shine);
        using var rim = new Pen(Color.FromArgb(220, 44, 21, 32), unit * 1.3f) { LineJoin = LineJoin.Round };
        g.DrawPath(rim, body);
    }

    private static bool ExtraShape(DrawingTool tool) => tool is DrawingTool.Bolt or DrawingTool.Callout or
        DrawingTool.Burst or DrawingTool.Hexagon or DrawingTool.Shield or DrawingTool.Check or DrawingTool.Cross
        or DrawingTool.Cloud or DrawingTool.Moon;

    private static void AddDesign(GraphicsPath path, DrawingTool tool, Rectangle r, float radius)
    {
        PointF P(float x, float y) => new(r.X + r.Width * x / 100, r.Y + r.Height * y / 100);
        void Curve(float x, float y, float a, float b, float c, float d, float u, float v) =>
            path.AddBezier(P(x,y), P(a,b), P(c,d), P(u,v));
        switch (tool)
        {
            case DrawingTool.Cloud:
                Curve(19,95,-6,95,-5,50,13,46);
                Curve(13,46,10,23,25,15,35,24);
                Curve(35,24,42,-10,73,-4,76,31);
                Curve(76,31,91,25,98,46,92,59);
                Curve(92,59,106,70,100,95,84,95);
                break;
            case DrawingTool.Shield:
                Curve(50,0,65,11,84,16,98,16);
                Curve(98,16,98,65,89,80,50,100);
                Curve(50,100,11,80,2,65,2,16);
                Curve(2,16,16,16,35,11,50,0);
                break;
            case DrawingTool.Moon:
                Curve(64,0,-21,0,-14,119,78,96);
                Curve(78,96,31,82,30,22,64,0);
                break;
            default:
                PointF[] points = tool switch
                {
                    DrawingTool.Callout => [P(0,0),P(100,0),P(100,73),P(48,73),P(20,100),P(25,73),P(0,73)],
                    DrawingTool.Hexagon => [P(25,0),P(75,0),P(100,50),P(75,100),P(25,100),P(0,50)],
                    DrawingTool.Bolt => [P(50,0),P(92,0),P(58,38),P(100,38),P(13,100),P(40,56),P(0,56)],
                    DrawingTool.Check => [P(0,49),P(14,34),P(37,61),P(87,0),P(100,13),P(37,100)],
                    DrawingTool.Cross => [P(0,16),P(16,0),P(50,34),P(84,0),P(100,16),P(66,50),P(100,84),P(84,100),P(50,66),P(16,100),P(0,84),P(34,50)],
                    _ => Enumerable.Range(0, 24).Select(i =>
                    {
                        float a = i * MathF.PI / 12, length = i % 2 == 0 ? 50 : 31;
                        return P(50 + length * MathF.Cos(a), 50 + length * MathF.Sin(a));
                    }).ToArray()
                };
                AddRoundedPolygon(path, points, radius);
                break;
        }
        path.CloseFigure();
    }

    internal enum TextEffect { Plain, Shadow, Outline, Label }
    internal sealed record Lettering(string Family, FontStyle Style, TextEffect Effect);
    private Lettering _letters = new("Segoe UI", FontStyle.Bold, TextEffect.Plain);
    private static Font TextFont(Lettering? face, float width) =>
        new(face?.Family ?? "Segoe UI", Math.Max(10, width * 4), face?.Style ?? FontStyle.Bold, GraphicsUnit.Pixel);

    private void AddTypeMenu()
    {
        var menu = new ContextMenuStrip();
        _toolMenus.Add(menu);
        void Use(Lettering style)
        {
            _letters = style;
            if (_selected >= 0 && _marks[_selected].Tool == DrawingTool.Text)
                ApplyStyle();
            else
            {
                Deselect();
                _tool = DrawingTool.Text;
                UpdateToolButtons();
            }
        }
        menu.Items.Add(L("Выбрать шрифт и размер…", "Choose font and size…"), null, (_, _) =>
        {
            using var font = TextFont(_letters, (float)_width.Value);
            using var picker = new FontDialog
            {
                Font = font, FontMustExist = true, MinSize = 8, MaxSize = 90,
                ShowEffects = true, AllowVerticalFonts = false, ScriptsOnly = false
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            var chosen = picker.Font;
            _loading = true;
            try { _width.Value = Math.Clamp((decimal)chosen.SizeInPoints / 3, 1, 30); }
            finally { _loading = false; }
            Use(_letters with { Family = chosen.Name, Style = chosen.Style });
        });
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (name, effect) in new[] {
            (L("Обычный", "Plain"), TextEffect.Plain), (L("Тень", "Shadow"), TextEffect.Shadow),
            (L("Обводка", "Outline"), TextEffect.Outline), (L("Подложка", "Label"), TextEffect.Label) })
        {
            var item = new ToolStripMenuItem(name);
            item.Click += (_, _) => Use(_letters with { Effect = effect });
            menu.Opening += (_, _) => item.Checked = _letters.Effect == effect;
            menu.Items.Add(item);
        }
        var type = Button("Aa", L("Шрифт, размер и эффекты текста", "Font, size and text effects"), (sender, _) =>
        {
            CommitInlineText();
            FinishPath();
            var control = (Control)sender!;
            menu.Show(control, new Point(0, control.Height));
        });
        _toolbar.Controls.Add(type);
    }

    private static void DrawCaption(Graphics g, Mark mark)
    {
        var previousHint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var origin = mark.Points[0];
        using var font = TextFont(mark.Letters, mark.Width);
        using var ink = new SolidBrush(mark.Color);
        var contrast = mark.Color.GetBrightness() > .6f ? Color.Black : Color.White;
        using var backing = new SolidBrush(Color.FromArgb(235, contrast));
        float offset = Math.Max(1, font.Size * .07f);
        switch (mark.Letters?.Effect)
        {
            case TextEffect.Shadow:
                using (var shadow = new SolidBrush(Color.FromArgb(175, Color.Black)))
                    g.DrawString(mark.Text, font, shadow, origin.X + offset, origin.Y + offset);
                break;
            case TextEffect.Outline:
                for (int i = 0; i < 12; i++)
                {
                    float a = i * MathF.PI / 6;
                    g.DrawString(mark.Text, font, backing, origin.X + offset * MathF.Cos(a), origin.Y + offset * MathF.Sin(a));
                }
                break;
            case TextEffect.Label:
                var box = Rectangle.Inflate(BoundsOf(mark), 4, 2);
                using (var panel = ShapePath(DrawingTool.Rectangle, box, 6)) g.FillPath(backing, panel);
                break;
        }
        g.DrawString(mark.Text, font, ink, origin);
        g.TextRenderingHint = previousHint;
    }

    private static Bitmap DesignIcon(DrawingTool tool)
    {
        var icon = new Bitmap(48, 32);
        using var g = Graphics.FromImage(icon);
        Point[] points = StyledArrow(tool) ? [new(4, 20), new(43, 14)] : [new(9, 3), new(38, 28)];
        if (tool == DrawingTool.Ribbon) points = [new(44, 8), new(5, 8)];
        DrawMark(g, new Mark(tool, StyledArrow(tool) ? Color.Crimson : Color.FromArgb(23, 76, 153),
            1.7f, points, FillColor: Color.LightSkyBlue));
        return icon;
    }
}
