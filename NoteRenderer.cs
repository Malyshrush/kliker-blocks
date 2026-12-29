using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace KlikerBlocks;

internal enum NoteInkTool { Pointer, Pen, Eraser }

internal sealed class NoteStroke
{
    public string Color { get; set; } = "#E5484D";
    public float Width { get; set; } = 3f;
    // Normalized coordinates (0..1) relative to the note content area: x0, y0, x1, y1, ...
    public List<float> Points { get; set; } = [];
}

internal sealed class NoteTextRun
{
    public string Text { get; set; } = "";
    public string FontFamily { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 9f;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strikeout { get; set; }
    public string Color { get; set; } = "#000000";
}

internal sealed class NoteRenderModel
{
    public List<NoteTextRun> TextRuns { get; set; } = [];
    public bool TextVisible { get; set; } = true;
    public Image? Image { get; set; }
    public bool ImageVisible { get; set; } = true;
    public float ImageZoom { get; set; } = 1f;
    public float ImageOffsetX { get; set; }
    public float ImageOffsetY { get; set; }
    public bool PreserveImageAspect { get; set; }
    public double SplitRatio { get; set; } = 0.55;
    public List<NoteStroke> Strokes { get; set; } = [];
    public string BackgroundColor { get; set; } = "#FFFFFF";
    public int BackgroundOpacityPercent { get; set; } = 100;
    public string BorderColor { get; set; } = "#AEBBD0";
    public int BorderOpacityPercent { get; set; } = 100;
    public int BorderWidth { get; set; } = 1;
    public int EdgeTransparencyPercent { get; set; }
    public int CornerRadiusTopLeft { get; set; } = NoteRenderer.DefaultCornerRadius;
    public int CornerRadiusTopRight { get; set; } = NoteRenderer.DefaultCornerRadius;
    public int CornerRadiusBottomRight { get; set; } = NoteRenderer.DefaultCornerRadius;
    public int CornerRadiusBottomLeft { get; set; } = NoteRenderer.DefaultCornerRadius;
}

internal static class NoteRenderer
{
    internal const string FrontLayer = "Перед объектами";
    internal const string BehindLayer = "Позади окон";
    internal const int DefaultPenWidth = 3;
    internal const string DefaultPenColor = "#E5484D";
    internal const string DefaultBackgroundColor = "#FFFFFF";
    internal const string DefaultBorderColor = "#AEBBD0";
    internal const int DefaultCornerRadius = 12;

    internal static Color ParseColor(string? value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        try
        {
            var text = value.Trim();
            if (text.Length == 7 && text[0] == '#') return ColorTranslator.FromHtml(text);
            if (text.Length == 9 && text[0] == '#' &&
                int.TryParse(text[1..], System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var argb))
                return Color.FromArgb(argb);
        }
        catch (Exception error) when (error is ArgumentException or FormatException) { }
        return fallback;
    }

    internal static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal static bool IsColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' &&
        value[1..].All(Uri.IsHexDigit);

    internal static List<NoteStroke> CloneStrokes(IEnumerable<NoteStroke> strokes) => strokes
        .Select(stroke => new NoteStroke
        {
            Color = stroke.Color,
            Width = Math.Clamp(stroke.Width, 1f, 48f),
            Points = [.. stroke.Points]
        }).ToList();

    internal static Bitmap Render(NoteRenderModel model, Size size)
    {
        var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap)) Draw(graphics, model, size);
        ApplyEdgeFade(bitmap, Math.Clamp(model.BorderWidth, 0, 8), model.EdgeTransparencyPercent);
        return bitmap;
    }

    // Fades the whole outer rim, including the border, toward transparent. The
    // transition is short and only touches the outer band, so large overlays do
    // not pay for a full-bitmap pass on every redraw.
    private static void ApplyEdgeFade(Bitmap bitmap, int borderWidth, int transparencyPercent)
    {
        var transparency = Math.Clamp(transparencyPercent, 0, 100) / 100f;
        if (transparency <= 0) return;
        var width = bitmap.Width;
        var height = bitmap.Height;
        if (width < 2 || height < 2) return;
        const float feather = 20f;
        var inner = borderWidth + 1f;
        var band = inner + feather;
        var bandWidth = (int)Math.Ceiling(band);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite,
            PixelFormat.Format32bppPArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var row = new byte[stride];
            void ProcessRow(int y, int from, int to, int rowDistance)
            {
                if (from >= to) return;
                var length = (to - from) * 4;
                var start = IntPtr.Add(data.Scan0, y * data.Stride + from * 4);
                Marshal.Copy(start, row, 0, length);
                for (var x = from; x < to; x++)
                {
                    var distance = Math.Min(rowDistance, Math.Min(x, width - 1 - x));
                    float factor;
                    if (distance <= inner) factor = 1f - transparency;
                    else if (distance < band) factor = 1f - transparency + transparency * (distance - inner) / feather;
                    else continue;
                    var offset = (x - from) * 4;
                    row[offset] = (byte)Math.Round(row[offset] * factor);
                    row[offset + 1] = (byte)Math.Round(row[offset + 1] * factor);
                    row[offset + 2] = (byte)Math.Round(row[offset + 2] * factor);
                    row[offset + 3] = (byte)Math.Round(row[offset + 3] * factor);
                }
                Marshal.Copy(row, 0, start, length);
            }
            for (var y = 0; y < height; y++)
            {
                var rowDistance = Math.Min(y, height - 1 - y);
                if (rowDistance < band)
                {
                    ProcessRow(y, 0, width, rowDistance);
                }
                else
                {
                    var left = Math.Min(width, bandWidth);
                    if (left > 0) ProcessRow(y, 0, left, rowDistance);
                    var right = Math.Max(0, width - bandWidth);
                    if (right < width) ProcessRow(y, right, width, rowDistance);
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
    }

    internal static void Draw(Graphics graphics, NoteRenderModel model, Size size)
    {
        graphics.Clear(Color.Transparent);
        if (size.Width < 1 || size.Height < 1) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.CompositingMode = CompositingMode.SourceOver;
        graphics.TextRenderingHint = TextRenderingHint.AntiAlias;

        var bounds = new RectangleF(.5f, .5f, Math.Max(1, size.Width - 1), Math.Max(1, size.Height - 1));
        var topLeft = Math.Clamp(model.CornerRadiusTopLeft, 0, 1500);
        var topRight = Math.Clamp(model.CornerRadiusTopRight, 0, 1500);
        var bottomRight = Math.Clamp(model.CornerRadiusBottomRight, 0, 1500);
        var bottomLeft = Math.Clamp(model.CornerRadiusBottomLeft, 0, 1500);
        using var shape = Rounded(bounds, topLeft, topRight, bottomRight, bottomLeft);
        if (model.BackgroundOpacityPercent > 0)
        {
            using var background = new SolidBrush(WithAlpha(ParseColor(model.BackgroundColor, Color.White),
                model.BackgroundOpacityPercent));
            graphics.FillPath(background, shape);
        }
        if (model.BorderWidth > 0 && model.BorderOpacityPercent > 0)
        {
            var width = Math.Clamp(model.BorderWidth, 1, 8);
            var inset = width / 2f;
            using var borderShape = Rounded(new RectangleF(bounds.X + inset, bounds.Y + inset,
                Math.Max(1, bounds.Width - width), Math.Max(1, bounds.Height - width)),
                Math.Max(0, topLeft - inset), Math.Max(0, topRight - inset),
                Math.Max(0, bottomRight - inset), Math.Max(0, bottomLeft - inset));
            using var border = new Pen(WithAlpha(ParseColor(model.BorderColor, Color.FromArgb(174, 187, 208)),
                model.BorderOpacityPercent), width);
            graphics.DrawPath(border, borderShape);
        }

        var state = graphics.Save();
        graphics.SetClip(shape, CombineMode.Intersect);
        var content = new RectangleF(0, 0, size.Width, size.Height);
        var textVisible = model.TextVisible && model.TextRuns.Any(run => run.Text.Length > 0);
        var imageVisible = model.ImageVisible && model.Image is not null;
        const float splitter = 6f;
        if (textVisible && imageVisible)
        {
            var usable = Math.Max(1, content.Height - splitter);
            var ratio = double.IsFinite(model.SplitRatio) ? Math.Clamp(model.SplitRatio, 0.1, 0.9) : 0.55;
            var textHeight = (float)(usable * ratio);
            DrawText(graphics, model.TextRuns, new RectangleF(0, 0, content.Width, textHeight));
            DrawImage(graphics, model, new RectangleF(0, textHeight + splitter, content.Width,
                Math.Max(1, content.Height - textHeight - splitter)));
        }
        else if (textVisible)
            DrawText(graphics, model.TextRuns, content);
        else if (imageVisible)
            DrawImage(graphics, model, content);
        DrawInk(graphics, model.Strokes, new RectangleF(0, 0, size.Width, size.Height));
        graphics.Restore(state);
    }

    private static Color WithAlpha(Color color, int percent) =>
        Color.FromArgb((int)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100d), color.R, color.G, color.B);

    private static GraphicsPath Rounded(RectangleF bounds, float topLeft, float topRight,
        float bottomRight, float bottomLeft)
    {
        var path = new GraphicsPath();
        var half = Math.Min(bounds.Width, bounds.Height) / 2f;
        topLeft = Math.Clamp(topLeft, 0, half);
        topRight = Math.Clamp(topRight, 0, half);
        bottomRight = Math.Clamp(bottomRight, 0, half);
        bottomLeft = Math.Clamp(bottomLeft, 0, half);
        var scale = 1f;
        if (topLeft + topRight > bounds.Width && topLeft + topRight > 0)
            scale = Math.Min(scale, bounds.Width / (topLeft + topRight));
        if (bottomLeft + bottomRight > bounds.Width && bottomLeft + bottomRight > 0)
            scale = Math.Min(scale, bounds.Width / (bottomLeft + bottomRight));
        if (topLeft + bottomLeft > bounds.Height && topLeft + bottomLeft > 0)
            scale = Math.Min(scale, bounds.Height / (topLeft + bottomLeft));
        if (topRight + bottomRight > bounds.Height && topRight + bottomRight > 0)
            scale = Math.Min(scale, bounds.Height / (topRight + bottomRight));
        topLeft *= scale; topRight *= scale; bottomRight *= scale; bottomLeft *= scale;
        if (topLeft + topRight + bottomRight + bottomLeft < .01f)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.StartFigure();
        if (topLeft > .01f) path.AddArc(bounds.X, bounds.Y, topLeft * 2, topLeft * 2, 180, 90);
        else path.AddLine(bounds.X, bounds.Y, bounds.X, bounds.Y);
        path.AddLine(bounds.X + topLeft, bounds.Y, bounds.Right - topRight, bounds.Y);
        if (topRight > .01f)
            path.AddArc(bounds.Right - topRight * 2, bounds.Y, topRight * 2, topRight * 2, 270, 90);
        path.AddLine(bounds.Right, bounds.Y + topRight, bounds.Right, bounds.Bottom - bottomRight);
        if (bottomRight > .01f)
            path.AddArc(bounds.Right - bottomRight * 2, bounds.Bottom - bottomRight * 2,
                bottomRight * 2, bottomRight * 2, 0, 90);
        path.AddLine(bounds.Right - bottomRight, bounds.Bottom, bounds.X + bottomLeft, bounds.Bottom);
        if (bottomLeft > .01f)
            path.AddArc(bounds.X, bounds.Bottom - bottomLeft * 2, bottomLeft * 2, bottomLeft * 2, 90, 90);
        path.AddLine(bounds.X, bounds.Bottom - bottomLeft, bounds.X, bounds.Y + topLeft);
        path.CloseFigure();
        return path;
    }

    internal static void DrawInk(Graphics graphics, IReadOnlyList<NoteStroke> strokes, RectangleF target,
        int opacityPercent = 100)
    {
        if (target.Width < 1 || target.Height < 1) return;
        var state = graphics.Save();
        graphics.SetClip(target, CombineMode.Intersect);
        var opacity = Math.Clamp(opacityPercent, 0, 100) / 100f;
        foreach (var stroke in strokes)
        {
            var rawWidth = float.IsFinite(stroke.Width) ? stroke.Width : DefaultPenWidth;
            var width = Math.Clamp(rawWidth, 1, 48);
            var strokeColor = ParseColor(stroke.Color, Color.FromArgb(229, 72, 77));
            strokeColor = Color.FromArgb((int)Math.Round(strokeColor.A * opacity), strokeColor.R, strokeColor.G,
                strokeColor.B);
            using var pen = new Pen(strokeColor, width)
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
            PointF? previous = null;
            var count = Math.Min(stroke.Points.Count - 1, 20000);
            for (var index = 0; index + 1 < stroke.Points.Count && index < count; index += 2)
            {
                var x = float.IsFinite(stroke.Points[index]) ? Math.Clamp(stroke.Points[index], 0f, 1f) : 0f;
                var y = float.IsFinite(stroke.Points[index + 1]) ? Math.Clamp(stroke.Points[index + 1], 0f, 1f) : 0f;
                var point = new PointF(target.Left + x * target.Width, target.Top + y * target.Height);
                if (previous is PointF start)
                {
                    if (start != point) graphics.DrawLine(pen, start, point);
                }
                else
                {
                    using var dot = new SolidBrush(pen.Color);
                    graphics.FillEllipse(dot, point.X - width / 2f, point.Y - width / 2f, width, width);
                }
                previous = point;
            }
        }
        graphics.Restore(state);
    }

    private static void DrawImage(Graphics graphics, NoteRenderModel model, RectangleF area)
    {
        if (model.Image is not { } image || area.Width < 1 || area.Height < 1) return;
        float width = area.Width, height = area.Height;
        if (model.PreserveImageAspect)
        {
            var fit = Math.Min(area.Width / image.Width, area.Height / image.Height);
            width = image.Width * fit;
            height = image.Height * fit;
        }
        var zoom = float.IsFinite(model.ImageZoom) ? Math.Clamp(model.ImageZoom, 0.1f, 10f) : 1f;
        width *= zoom; height *= zoom;
        var offsetX = float.IsFinite(model.ImageOffsetX) ? Math.Clamp(model.ImageOffsetX, -10000, 10000) : 0;
        var offsetY = float.IsFinite(model.ImageOffsetY) ? Math.Clamp(model.ImageOffsetY, -10000, 10000) : 0;
        var state = graphics.Save();
        graphics.SetClip(area, CombineMode.Intersect);
        graphics.DrawImage(image, area.Left + (area.Width - width) / 2f + offsetX,
            area.Top + (area.Height - height) / 2f + offsetY, width, height);
        graphics.Restore(state);
    }

    private sealed class RenderPiece
    {
        public string Text = "";
        public Font Font = null!;
        public Color Color;
        public float Width;
        public float Ascent;
        public float Descent;
    }

    private sealed class RenderToken
    {
        public bool Whitespace;
        public List<RenderPiece> Pieces = [];
        public float Width;
    }

    private sealed class PlacedPiece
    {
        public RenderPiece Piece = null!;
        public float X;
    }

    private static void DrawText(Graphics graphics, IReadOnlyList<NoteTextRun> runs, RectangleF area)
    {
        if (runs.Count == 0 || area.Width < 4 || area.Height < 4) return;
        using var typographic = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces
        };
        var fonts = new Dictionary<string, Font>(StringComparer.Ordinal);
        var brushes = new Dictionary<int, SolidBrush>();
        try
        {
            Font GetFont(NoteTextRun run)
            {
                var style = (run.Bold ? FontStyle.Bold : FontStyle.Regular) |
                    (run.Italic ? FontStyle.Italic : FontStyle.Regular) |
                    (run.Underline ? FontStyle.Underline : FontStyle.Regular) |
                    (run.Strikeout ? FontStyle.Strikeout : FontStyle.Regular);
                var size = float.IsFinite(run.FontSize) ? Math.Clamp(run.FontSize, 4, 200) : 9f;
                var family = string.IsNullOrWhiteSpace(run.FontFamily) ? "Segoe UI" : run.FontFamily.Trim();
                var key = $"{family}|{size:F2}|{style}";
                if (!fonts.TryGetValue(key, out var font))
                {
                    try { font = new Font(family, size, style, GraphicsUnit.Point); }
                    catch (ArgumentException) { font = new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point); }
                    fonts[key] = font;
                }
                return font;
            }

            RenderPiece MakePiece(string text, Font font, Color color)
            {
                var family = font.FontFamily;
                var style = font.Style;
                var em = Math.Max(1, family.GetEmHeight(style));
                var pixelSize = font.Size * graphics.DpiY / 72f;
                return new RenderPiece
                {
                    Text = text, Font = font, Color = color,
                    Width = graphics.MeasureString(text, font, PointF.Empty, typographic).Width,
                    Ascent = pixelSize * family.GetCellAscent(style) / em,
                    Descent = pixelSize * family.GetCellDescent(style) / em
                };
            }

            var paragraphs = new List<List<RenderToken>>();
            var paragraph = new List<RenderToken>();
            RenderToken? token = null;
            var tokenWhitespace = false;
            void PushToken()
            {
                if (token is { Pieces.Count: > 0 }) paragraph.Add(token);
                token = null;
            }
            void EndParagraph()
            {
                PushToken();
                paragraphs.Add(paragraph);
                paragraph = [];
            }
            foreach (var run in runs)
            {
                if (string.IsNullOrEmpty(run.Text)) continue;
                var font = GetFont(run);
                var color = ParseColor(run.Color, Color.Black);
                var text = run.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
                    .Replace("\t", "    ", StringComparison.Ordinal);
                var parts = text.Split('\n');
                for (var partIndex = 0; partIndex < parts.Length; partIndex++)
                {
                    var part = parts[partIndex];
                    var index = 0;
                    while (index < part.Length)
                    {
                        var whitespace = char.IsWhiteSpace(part[index]);
                        var end = index + 1;
                        while (end < part.Length && char.IsWhiteSpace(part[end]) == whitespace) end++;
                        var chunk = part[index..end];
                        if (token is null || tokenWhitespace != whitespace)
                        {
                            PushToken();
                            token = new RenderToken { Whitespace = whitespace };
                            tokenWhitespace = whitespace;
                        }
                        var piece = MakePiece(chunk, font, color);
                        token.Pieces.Add(piece);
                        token.Width += piece.Width;
                        index = end;
                    }
                    if (partIndex < parts.Length - 1) EndParagraph();
                }
            }
            EndParagraph();
            if (!paragraphs.Any(paragraph => paragraph.Count > 0)) return;

            var firstFont = GetFont(runs.FirstOrDefault(run => !string.IsNullOrEmpty(run.Text)) ?? runs[0]);
            var defaultLineHeight = Math.Max(6, firstFont.GetHeight(graphics));
            const float padding = 9f;
            var left = area.Left + padding;
            var right = area.Right - padding;
            var bottom = area.Bottom - padding;
            var y = area.Top + padding;
            if (right <= left || bottom <= y) return;
            var line = new List<PlacedPiece>();
            var cursor = left;
            float lineAscent = 0, lineDescent = 0;
            var hasContent = false;
            var overflow = false;

            void FlushLine(bool forceEmpty = false)
            {
                if (overflow) return;
                if (line.Count > 0)
                {
                    var lineHeight = lineAscent + lineDescent;
                    if (y + lineHeight > bottom + .5f) { overflow = true; return; }
                    var baseline = y + lineAscent;
                    foreach (var placed in line)
                    {
                        var piece = placed.Piece;
                        if (!brushes.TryGetValue(piece.Color.ToArgb(), out var brush))
                        {
                            brush = new SolidBrush(piece.Color);
                            brushes[piece.Color.ToArgb()] = brush;
                        }
                        graphics.DrawString(piece.Text, piece.Font, brush, placed.X, baseline - piece.Ascent,
                            typographic);
                    }
                    y += lineHeight + Math.Max(1.5f, lineHeight * .08f);
                }
                else if (forceEmpty) y += defaultLineHeight;
                line.Clear();
                cursor = left;
                lineAscent = 0; lineDescent = 0; hasContent = false;
            }

            foreach (var currentParagraph in paragraphs)
            {
                if (overflow) break;
                foreach (var currentToken in currentParagraph)
                {
                    if (overflow) break;
                    if (currentToken.Whitespace)
                    {
                        if (!hasContent) continue;
                        if (cursor + currentToken.Width > right + .5f) { FlushLine(); continue; }
                        cursor += currentToken.Width;
                        continue;
                    }
                    var available = right - left;
                    if (currentToken.Width <= available + .5f)
                    {
                        if (hasContent && cursor + currentToken.Width > right + .5f) FlushLine();
                        if (overflow) break;
                        foreach (var piece in currentToken.Pieces)
                        {
                            line.Add(new PlacedPiece { Piece = piece, X = cursor });
                            cursor += piece.Width;
                            lineAscent = Math.Max(lineAscent, piece.Ascent);
                            lineDescent = Math.Max(lineDescent, piece.Descent);
                        }
                        hasContent = true;
                        continue;
                    }
                    if (hasContent) FlushLine();
                    if (overflow) break;
                    foreach (var piece in currentToken.Pieces)
                    {
                        var index = 0;
                        while (index < piece.Text.Length)
                        {
                            var start = index;
                            var width = 0f;
                            while (index < piece.Text.Length)
                            {
                                var charWidth = graphics.MeasureString(piece.Text[index].ToString(), piece.Font,
                                    PointF.Empty, typographic).Width;
                                if (cursor + width + charWidth > right + .5f && hasContent) break;
                                width += charWidth;
                                index++;
                            }
                            if (index == start)
                            {
                                width = graphics.MeasureString(piece.Text[index].ToString(), piece.Font, PointF.Empty,
                                    typographic).Width;
                                index++;
                            }
                            var sub = MakePiece(piece.Text[start..index], piece.Font, piece.Color);
                            line.Add(new PlacedPiece { Piece = sub, X = cursor });
                            cursor += sub.Width;
                            lineAscent = Math.Max(lineAscent, sub.Ascent);
                            lineDescent = Math.Max(lineDescent, sub.Descent);
                            hasContent = true;
                            if (index < piece.Text.Length) FlushLine();
                            if (overflow) break;
                        }
                        if (overflow) break;
                    }
                }
                if (overflow) break;
                if (line.Count > 0 || hasContent) FlushLine();
                else FlushLine(forceEmpty: true);
            }
        }
        finally
        {
            foreach (var font in fonts.Values) font.Dispose();
            foreach (var brush in brushes.Values) brush.Dispose();
        }
    }
}
