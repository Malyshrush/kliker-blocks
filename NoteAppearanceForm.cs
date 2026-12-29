using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KlikerBlocks;

internal sealed class NoteAppearanceForm : Form
{
    private static string L(string ru, string en) => UiLanguage.Code == "ru" ? ru : en;
    private readonly NumericUpDown _windowOpacity = Number(15, 100);
    private readonly NumericUpDown _backgroundOpacity = Number(0, 100);
    private readonly NumericUpDown _borderOpacity = Number(0, 100);
    private readonly NumericUpDown _borderWidth = Number(0, 8);
    private readonly NumericUpDown _edgeTransparency = Number(0, 100);
    private readonly NumericUpDown _cornerTopLeft = CornerNumber();
    private readonly NumericUpDown _cornerTopRight = CornerNumber();
    private readonly NumericUpDown _cornerBottomRight = CornerNumber();
    private readonly NumericUpDown _cornerBottomLeft = CornerNumber();
    private readonly ComboBox _layer = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly CheckBox _clickThrough = new()
    {
        Text = L("Пропускать щелчки сквозь разметку", "Pass clicks through the overlay"),
        AutoSize = true
    };
    private readonly Button _background = ColorButton();
    private readonly Button _border = ColorButton();
    private readonly PictureBox _preview = new()
    {
        Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent
    };
    private readonly Size _previewNoteSize;
    private Color _backgroundColor;
    private Color _borderColor;

    internal int WindowOpacityPercent => (int)_windowOpacity.Value;
    internal int BackgroundOpacityPercent => (int)_backgroundOpacity.Value;
    internal int BorderOpacityPercent => (int)_borderOpacity.Value;
    internal int BorderWidth => (int)_borderWidth.Value;
    internal int EdgeTransparencyPercent => (int)_edgeTransparency.Value;
    internal int CornerTopLeft => (int)_cornerTopLeft.Value;
    internal int CornerTopRight => (int)_cornerTopRight.Value;
    internal int CornerBottomRight => (int)_cornerBottomRight.Value;
    internal int CornerBottomLeft => (int)_cornerBottomLeft.Value;
    internal string LayerMode => _layer.SelectedIndex == 1 ? NoteRenderer.BehindLayer : NoteRenderer.FrontLayer;
    internal bool ClickThroughOverlay => _clickThrough.Checked;
    internal Color BackgroundColor => _backgroundColor;
    internal Color BorderColor => _borderColor;

    private static NumericUpDown Number(int minimum, int maximum) => new()
    {
        Minimum = minimum, Maximum = maximum, Width = 80, Increment = 5
    };

    private static NumericUpDown CornerNumber() => new()
    {
        Minimum = 0, Maximum = 1500, Width = 54, Increment = 5, Margin = new Padding(0, 0, 3, 0)
    };

    private static Button ColorButton() => new()
    {
        FlatStyle = FlatStyle.Flat, Width = 112, Height = 26, TextAlign = ContentAlignment.MiddleLeft
    };

    internal NoteAppearanceForm(ScreenNoteForm note)
    {
        Text = L("Оформление SkyNotes", "SkyNotes appearance");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        TopMost = note.TopMost;
        _previewNoteSize = note.Size;
        ClientSize = new Size(560, 670);
        Font = new Font("Segoe UI", 9f);
        _windowOpacity.Value = Math.Clamp(note.WindowOpacityPercent, 15, 100);
        _backgroundOpacity.Value = Math.Clamp(note.BackgroundOpacityPercent, 0, 100);
        _borderOpacity.Value = Math.Clamp(note.BorderOpacityPercent, 0, 100);
        _borderWidth.Value = Math.Clamp(note.BorderWidth, 0, 8);
        _edgeTransparency.Value = Math.Clamp(note.EdgeTransparencyPercent, 0, 100);
        _cornerTopLeft.Value = Math.Clamp(note.CornerTopLeft, 0, 1500);
        _cornerTopRight.Value = Math.Clamp(note.CornerTopRight, 0, 1500);
        _cornerBottomRight.Value = Math.Clamp(note.CornerBottomRight, 0, 1500);
        _cornerBottomLeft.Value = Math.Clamp(note.CornerBottomLeft, 0, 1500);
        _cornerTopLeft.AccessibleName = L("Радиус верхнего левого угла", "Top-left corner radius");
        _cornerTopRight.AccessibleName = L("Радиус верхнего правого угла", "Top-right corner radius");
        _cornerBottomLeft.AccessibleName = L("Радиус нижнего левого угла", "Bottom-left corner radius");
        _cornerBottomRight.AccessibleName = L("Радиус нижнего правого угла", "Bottom-right corner radius");
        _backgroundColor = note.BackgroundColor;
        _borderColor = note.BorderColor;
        _clickThrough.Checked = note.ClickThroughOverlay;
        _layer.Items.AddRange([L("Перед объектами", "In front of objects"), L("Позади окон", "Behind windows")]);
        _layer.SelectedIndex = note.LayerMode == NoteRenderer.BehindLayer ? 1 : 0;
        UpdateColorButton(_background, _backgroundColor);
        UpdateColorButton(_border, _borderColor);
        _background.Click += (_, _) => PickColor("Фон SkyNotes", _backgroundColor, color =>
        {
            _backgroundColor = color; UpdateColorButton(_background, color); UpdatePreview();
        });
        _border.Click += (_, _) => PickColor("Рамка SkyNotes", _borderColor, color =>
        {
            _borderColor = color; UpdateColorButton(_border, color); UpdatePreview();
        });

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14, 12, 14, 8),
            AutoScroll = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var row = 0;
        void AddRow(string caption, Control control)
        {
            layout.RowCount = row + 1;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label
            {
                Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6)
            }, 0, row);
            control.Anchor = AnchorStyles.Left;
            layout.Controls.Add(control, 1, row);
            row++;
        }
        AddRow(L("Непрозрачность окна, %", "Window opacity, %"), _windowOpacity);
        AddRow(L("Цвет фона", "Background color"), _background);
        AddRow(L("Непрозрачность фона, %", "Background opacity, %"), _backgroundOpacity);
        AddRow(L("Цвет рамки", "Border color"), _border);
        AddRow(L("Толщина рамки, px (0 = нет)", "Border width, px (0 = none)"), _borderWidth);
        AddRow(L("Непрозрачность рамки, %", "Border opacity, %"), _borderOpacity);
        AddRow(L("Прозрачность краёв, % (0 — видны, 100 — скрыты)", "Edge transparency, % (0 = visible, 100 = hidden)"),
            _edgeTransparency);
        var topCorners = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        topCorners.Controls.AddRange([_cornerTopLeft, _cornerTopRight]);
        AddRow(L("Верхние углы: левый / правый, px", "Top corners: left / right, px"), topCorners);
        var bottomCorners = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        bottomCorners.Controls.AddRange([_cornerBottomLeft, _cornerBottomRight]);
        AddRow(L("Нижние углы: левый / правый, px", "Bottom corners: left / right, px"), bottomCorners);
        AddRow(L("Слой в режиме SkyNotes", "Layer in SkyNotes mode"), _layer);
        AddRow("", _clickThrough);
        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(408, 0), ForeColor = Color.FromArgb(78, 91, 108),
            Text = L(
                "Кнопка «SkyNotes» в заголовке скрывает редактор и показывает только содержимое заметки. Фон и рамка могут быть прозрачными; «Прозрачность краёв» плавно растворяет наружную кромку вместе с рамкой, не меняя внутреннюю часть. Радиусы верхнего левого, верхнего правого, нижнего левого и нижнего правого углов задаются отдельно: 0 даёт прямой угол. В режиме «Позади окон» активные окна перекрывают разметку; щелчки можно пропускать в приложение под ней. Наведите курсор на левый верхний угол разметки, чтобы увидеть кнопку ✎ возврата.",
                "The SkyNotes button in the title bar hides the editor and shows only the note content. Background and border can be transparent; Edge transparency fades the outer rim together with the border without changing the interior. Top-left, top-right, bottom-left and bottom-right corner radii are independent: 0 gives a square corner. In Behind windows mode active windows cover the overlay; clicks can pass through to the app beneath. Hover the overlay's top-left corner to reveal the ✎ return button.")
        };
        layout.RowCount = row + 1;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(hint, 0, row);
        layout.SetColumnSpan(hint, 2);
        row++;
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill,
            Padding = new Padding(10, 6, 12, 10)
        };
        var cancel = new Button { Text = L("Отмена", "Cancel"), DialogResult = DialogResult.Cancel, Width = 92, Height = 30 };
        var ok = new Button { Text = L("Применить", "Apply"), DialogResult = DialogResult.OK, Width = 92, Height = 30 };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        var previewHost = new Panel
        {
            Dock = DockStyle.Fill, BackColor = Color.FromArgb(27, 32, 40), Margin = new Padding(0, 0, 0, 4)
        };
        var previewCaption = new Label
        {
            Text = L("Предпросмотр окна", "Window preview"), Dock = DockStyle.Top, Height = 21,
            ForeColor = Color.FromArgb(214, 224, 236), BackColor = Color.FromArgb(27, 32, 40),
            Padding = new Padding(6, 3, 0, 0), Font = new Font("Segoe UI", 8.5f)
        };
        previewHost.Controls.Add(_preview);
        previewHost.Controls.Add(previewCaption);
        layout.Dock = DockStyle.Fill;
        layout.Margin = new Padding(0);
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 10, 10, 6)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 200));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(previewHost, 0, 0);
        root.Controls.Add(layout, 0, 1);
        root.Controls.Add(buttons, 0, 2);
        Controls.Add(root);
        AcceptButton = ok;
        CancelButton = cancel;
        void PickColor(string title, Color current, Action<Color> apply)
        {
            using var dialog = new ColorDialog { Color = current, FullOpen = true, AnyColor = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            apply(dialog.Color);
        }
        foreach (var input in new[]
                 {
                     _windowOpacity, _backgroundOpacity, _borderOpacity, _borderWidth, _edgeTransparency,
                     _cornerTopLeft, _cornerTopRight, _cornerBottomLeft, _cornerBottomRight
                 })
            input.ValueChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        const int width = 520;
        const int height = 176;
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(26, 31, 39));
            using var tile = new SolidBrush(Color.FromArgb(38, 45, 56));
            for (var y = 0; y < height; y += 14)
                for (var x = 0; x < width; x += 14)
                    if (((x / 14) + (y / 14)) % 2 == 0) graphics.FillRectangle(tile, x, y, 14, 14);
            var noteWidth = Math.Max(1, _previewNoteSize.Width);
            var noteHeight = Math.Max(1, _previewNoteSize.Height);
            var ratio = (double)noteWidth / noteHeight;
            var maxWidth = width - 36f;
            var maxHeight = height - 22f;
            double drawWidth = maxWidth;
            double drawHeight = drawWidth / ratio;
            if (drawHeight > maxHeight) { drawHeight = maxHeight; drawWidth = drawHeight * ratio; }
            var drawSize = new Size(Math.Max(48, (int)Math.Round(drawWidth)),
                Math.Max(40, (int)Math.Round(drawHeight)));
            var scale = drawWidth / noteWidth;
            var fontSize = Math.Clamp(drawSize.Height / 10.5f, 7f, 14f);
            var lightText = _backgroundOpacity.Value < 50 || _backgroundColor.GetBrightness() < .55f;
            var model = new NoteRenderModel
            {
                TextRuns =
                [
                    new NoteTextRun
                    {
                        Text = L("SkyNotes\nПредпросмотр окна", "SkyNotes\nWindow preview"),
                        FontFamily = "Segoe UI", FontSize = fontSize, Color = lightText ? "#FFFFFF" : "#172033"
                    }
                ],
                TextVisible = true, ImageVisible = false,
                BackgroundColor = NoteRenderer.ToHex(_backgroundColor),
                BackgroundOpacityPercent = (int)_backgroundOpacity.Value,
                BorderColor = NoteRenderer.ToHex(_borderColor),
                BorderOpacityPercent = (int)_borderOpacity.Value,
                BorderWidth = _borderWidth.Value > 0
                    ? Math.Max(1, (int)Math.Round((double)_borderWidth.Value * scale)) : 0,
                EdgeTransparencyPercent = (int)_edgeTransparency.Value,
                CornerRadiusTopLeft = ScaleRadius(_cornerTopLeft.Value, scale),
                CornerRadiusTopRight = ScaleRadius(_cornerTopRight.Value, scale),
                CornerRadiusBottomRight = ScaleRadius(_cornerBottomRight.Value, scale),
                CornerRadiusBottomLeft = ScaleRadius(_cornerBottomLeft.Value, scale)
            };
            using var rendered = NoteRenderer.Render(model, drawSize);
            MultiplyOpacity(rendered, (int)_windowOpacity.Value);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.DrawImage(rendered, (width - drawSize.Width) / 2f,
                (height - drawSize.Height) / 2f, drawSize.Width, drawSize.Height);
        }
        var previous = _preview.Image;
        _preview.Image = bitmap;
        previous?.Dispose();
    }

    private static int ScaleRadius(decimal value, double scale) =>
        (int)Math.Round((double)value * scale);

    private static void MultiplyOpacity(Bitmap bitmap, int percent)
    {
        var factor = Math.Clamp(percent, 0, 100) / 100f;
        if (factor >= .999f) return;
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadWrite,
            PixelFormat.Format32bppPArgb);
        try
        {
            var length = Math.Abs(data.Stride) * bitmap.Height;
            var bytes = new byte[length];
            Marshal.Copy(data.Scan0, bytes, 0, length);
            for (var index = 0; index + 3 < bytes.Length; index += 4)
            {
                bytes[index] = (byte)Math.Round(bytes[index] * factor);
                bytes[index + 1] = (byte)Math.Round(bytes[index + 1] * factor);
                bytes[index + 2] = (byte)Math.Round(bytes[index + 2] * factor);
                bytes[index + 3] = (byte)Math.Round(bytes[index + 3] * factor);
            }
            Marshal.Copy(bytes, 0, data.Scan0, length);
        }
        finally { bitmap.UnlockBits(data); }
    }

    private static void UpdateColorButton(Button button, Color color)
    {
        button.BackColor = color;
        button.ForeColor = color.GetBrightness() < .55f ? Color.White : Color.Black;
        button.Text = NoteRenderer.ToHex(color);
    }
}
