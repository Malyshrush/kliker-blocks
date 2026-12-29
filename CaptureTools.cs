using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

namespace KlikerBlocks;

internal sealed class AppSettings
{
    public string CoordinateHotkey { get; set; } = "Ctrl+Alt+Q";
    public string ScreenshotHotkey { get; set; } = "Ctrl+Alt+P";
    public string ScreenshotFolder { get; set; } = "Screenshots";
    public string ScreenshotPrefix { get; set; } = "capture";
    public string ScreenMenuHotkey { get; set; } = "Ctrl+Alt+T";
    public string CloseAllNotesHotkey { get; set; } = "Ctrl+Alt+*";
    public string CloseLastNoteHotkey { get; set; } = "Ctrl+Alt+/";
    public string ScreenMenuFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kliker Blocks", "Тексты");
    public List<ScreenMenuGraph> ScreenMenuGraphs { get; set; } = [];
    public string UiLanguageCode { get; set; } = "en";
    public bool InitialLanguageChosen { get; set; }
    public bool JournalWordWrap { get; set; } = true;
    public string ArgosPythonPath { get; set; } = "Встроенный";
    public string TranslationEndpoint { get; set; } = "http://127.0.0.1:5000/translate";
    public Dictionary<string, BlockAppearance> BlockAppearanceDefaults { get; set; } = [];
    public bool StartupScenarioEnabled { get; set; }
    public string StartupScenarioPath { get; set; } = "";
    public int StartupScenarioDelaySeconds { get; set; }
    public List<ScenarioSchedule> ScenarioSchedules { get; set; } = [];

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KLIKER Blocks", "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings(); }
        catch { return new AppSettings(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

internal static class HotkeyParser
{
    public static (uint Modifiers, uint Key) Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new ArgumentException("Укажите клавишу, например F8 или Ctrl+Alt+Q.");
        uint modifiers = 0;
        foreach (var part in parts[..^1])
            modifiers |= part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => 0x0002u,
                "ALT" => 0x0001u,
                "SHIFT" => 0x0004u,
                "WIN" or "WINDOWS" => 0x0008u,
                _ => throw new ArgumentException($"Неизвестный модификатор: {part}")
            };
        var keyName = parts[^1].Trim().ToUpperInvariant();
        uint key;
        if (keyName.Length == 1 && keyName[0] is >= 'A' and <= 'Z') key = keyName[0];
        else if (keyName.Length == 1 && keyName[0] is >= '0' and <= '9') key = (uint)(0x30 + keyName[0] - '0');
        else if (keyName.StartsWith('F') && int.TryParse(keyName[1..], out var f) && f is >= 1 and <= 24) key = (uint)(0x6F + f);
        else key = keyName switch
        {
            "SPACE" => 0x20, "ENTER" => 0x0D, "TAB" => 0x09, "ESC" or "ESCAPE" => 0x1B,
            "INSERT" => 0x2D, "DELETE" => 0x2E, "HOME" => 0x24, "END" => 0x23,
            "PAGEUP" => 0x21, "PAGEDOWN" => 0x22, "UP" => 0x26, "DOWN" => 0x28,
            "*" => 0x6A, "/" => 0xBF,
            "LEFT" => 0x25, "RIGHT" => 0x27,
            _ => throw new ArgumentException($"Неизвестная клавиша: {keyName}")
        };
        return (modifiers | 0x4000u, key); // MOD_NOREPEAT
    }

    // "*" and "/" are also available on a keyboard without a numeric keypad:
    // main "*" is Shift+8 and main "/" is VK_OEM_2. Numpad variants are added
    // automatically so both physical keys close notes.
    public static IReadOnlyList<(uint Modifiers, uint Key)> ParseAll(string text)
    {
        var primary = Parse(text);
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var last = parts.Length == 0 ? "" : parts[^1].ToUpperInvariant();
        var result = new List<(uint Modifiers, uint Key)> { primary };
        var baseModifiers = primary.Modifiers & ~0x4000u;
        if (last == "*")
        {
            var alternate = (baseModifiers | 0x0004u | 0x4000u, (uint)0x38);
            if (!result.Contains(alternate)) result.Add(alternate);
        }
        else if (last == "/")
        {
            var alternate = (baseModifiers | 0x4000u, (uint)0x6F);
            if (!result.Contains(alternate)) result.Add(alternate);
        }
        return result;
    }
}

internal sealed class HotkeySettingsForm : Form
{
    private readonly TextBox _coordinates = new() { Width = 320 };
    private readonly TextBox _screenshot = new() { Width = 320 };
    private readonly TextBox _folder = new() { Width = 320 };
    private readonly TextBox _prefix = new() { Width = 320 };
    private readonly TextBox _closeAllNotes = new() { Width = 320 };
    private readonly TextBox _closeLastNote = new() { Width = 320 };
    public AppSettings Settings { get; }

    public HotkeySettingsForm(AppSettings settings)
    {
        Settings = new AppSettings
        {
            CoordinateHotkey = settings.CoordinateHotkey,
            ScreenshotHotkey = settings.ScreenshotHotkey,
            ScreenshotFolder = settings.ScreenshotFolder,
            ScreenshotPrefix = settings.ScreenshotPrefix,
            ScreenMenuHotkey = settings.ScreenMenuHotkey,
            CloseAllNotesHotkey = settings.CloseAllNotesHotkey,
            CloseLastNoteHotkey = settings.CloseLastNoteHotkey,
            ScreenMenuFolder = settings.ScreenMenuFolder,
            ScreenMenuGraphs = settings.ScreenMenuGraphs,
            UiLanguageCode = settings.UiLanguageCode,
            InitialLanguageChosen = settings.InitialLanguageChosen,
            JournalWordWrap = settings.JournalWordWrap,
            ArgosPythonPath = settings.ArgosPythonPath,
            TranslationEndpoint = settings.TranslationEndpoint,
            StartupScenarioEnabled = settings.StartupScenarioEnabled,
            StartupScenarioPath = settings.StartupScenarioPath,
            StartupScenarioDelaySeconds = settings.StartupScenarioDelaySeconds,
            ScenarioSchedules = settings.ScenarioSchedules,
            BlockAppearanceDefaults = settings.BlockAppearanceDefaults
        };
        Text = "Горячие клавиши и снимки";
        Width = 450;
        Height = 445;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16), AutoScroll = true };
        Controls.Add(panel);
        AddField(panel, "Сохранить координаты (например F8, Ctrl+Alt+Q)", _coordinates, settings.CoordinateHotkey);
        AddField(panel, "Снимок области (например F9, Ctrl+Alt+P)", _screenshot, settings.ScreenshotHotkey);
        AddField(panel, "Папка снимков (абсолютная или от проекта)", _folder, settings.ScreenshotFolder);
        AddField(panel, "Автоматический префикс имени", _prefix, settings.ScreenshotPrefix);
        AddField(panel, "Закрыть все заметки (например Ctrl+Alt+*)", _closeAllNotes, settings.CloseAllNotesHotkey);
        AddField(panel, "Закрыть последнюю заметку (например Ctrl+Alt+/)", _closeLastNote, settings.CloseLastNoteHotkey);
        var save = new Button { Text = "Сохранить", Width = 130, Height = 34, Margin = new Padding(0, 12, 0, 0) };
        save.Click += (_, _) => SaveValues();
        panel.Controls.Add(save);
    }

    private static void AddField(FlowLayoutPanel panel, string label, TextBox box, string value)
    {
        panel.Controls.Add(new Label { Text = label, Width = 390, Height = 24 });
        box.Text = value;
        panel.Controls.Add(box);
    }

    private void SaveValues()
    {
        try
        {
            var coordinate = HotkeyParser.Parse(_coordinates.Text);
            var screenshot = HotkeyParser.Parse(_screenshot.Text);
            var closeAll = HotkeyParser.Parse(_closeAllNotes.Text);
            var closeLast = HotkeyParser.Parse(_closeLastNote.Text);
            if (coordinate == screenshot) throw new ArgumentException("Для координат и снимков нужны разные горячие клавиши.");
            if (closeAll == closeLast || closeAll == coordinate || closeAll == screenshot ||
                closeLast == coordinate || closeLast == screenshot)
                throw new ArgumentException("Для закрытия заметок нужны отдельные свободные горячие клавиши.");
            if (string.IsNullOrWhiteSpace(_folder.Text)) throw new ArgumentException("Укажите папку снимков.");
            if (string.IsNullOrWhiteSpace(_prefix.Text)) throw new ArgumentException("Укажите префикс имени.");
            Settings.CoordinateHotkey = _coordinates.Text.Trim();
            Settings.ScreenshotHotkey = _screenshot.Text.Trim();
            Settings.ScreenshotFolder = _folder.Text.Trim();
            Settings.ScreenshotPrefix = _prefix.Text.Trim();
            Settings.CloseAllNotesHotkey = _closeAllNotes.Text.Trim();
            Settings.CloseLastNoteHotkey = _closeLastNote.Text.Trim();
            DialogResult = DialogResult.OK;
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Проверьте настройки"); }
    }
}

internal sealed class CaptureOverlay : Form
{
    private readonly FlowLayoutPanel _bar = new() { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(35, 42, 55) };
    private readonly TextBox _name = new() { Width = 250, PlaceholderText = "Имя (пусто = автоматически)" };
    private readonly Bitmap? _background;
    private Point? _start;
    private Point _end;
    public string Shape { get; private set; } = "Прямоугольник";
    public string RequestedName => _name.Text.Trim();
    public Rectangle SelectedArea { get; private set; }

    private readonly IReadOnlyList<Size> _previousSizes;

    public CaptureOverlay(bool rectangleOnly = false, Bitmap? background = null, IReadOnlyList<Size>? previousSizes = null)
    {
        _previousSizes = previousSizes ?? [];
        _background = background;
        Text = UiLanguage.T("Kliker Blocks — выбор области");
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        TopMost = true;
        ShowInTaskbar = true;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(30, 35, 45);
        Opacity = background is null ? 0.68 : 1;
        Cursor = Cursors.Cross;
        Controls.Add(_bar);
        foreach (var shape in rectangleOnly ? new[] { "Прямоугольник" } : new[] { "Прямоугольник", "Квадрат", "Круг" })
        {
            var button = new Button { Text = shape, AutoSize = true, Height = 34, Margin = new Padding(6, 8, 0, 0) };
            button.Click += (_, _) => { Shape = shape; Invalidate(); };
            _bar.Controls.Add(button);
        }
        _name.Margin = new Padding(18, 12, 0, 0);
        if (!rectangleOnly) _bar.Controls.Add(_name);
        var hint = UiLanguage.Code == "ru" ? "Перетащите область • Esc — отмена" : "Drag to select • Esc to cancel";
        if (_previousSizes.Count > 0)
        {
            hint += UiLanguage.Code == "ru" ? " • Магнит по размерам • Ctrl — без привязки" : " • Snap to size • Hold Ctrl to disable";
            KeyUp += (_, e) => { if (e.KeyCode == Keys.ControlKey) Invalidate(); };
        }
        _bar.Controls.Add(new Label { Text = hint, AutoSize = true, ForeColor = Color.White, Margin = new Padding(16, 17, 0, 0) });
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            if (_name.Focused) return;
            if (e.KeyCode == Keys.R) Shape = "Прямоугольник";
            if (!rectangleOnly && e.KeyCode == Keys.S) Shape = "Квадрат";
            if (!rectangleOnly && e.KeyCode == Keys.C) Shape = "Круг";
            Invalidate();
        };
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.Y < _bar.Height) return;
        _start = e.Location;
        _end = e.Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_start == null) return;
        _end = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_start == null) return;
        _end = e.Location;
        Capture = false;
        var area = Selection().Area;
        _start = null;
        if (area.Width < 5 || area.Height < 5) { Invalidate(); return; }
        SelectedArea = new Rectangle(area.X + Bounds.Left, area.Y + Bounds.Top, area.Width, area.Height);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var snap = Selection();
        if (_background is not null)
        {
            e.Graphics.DrawImageUnscaled(_background, 0, 0);
            using var shade = new SolidBrush(Color.FromArgb(145, Color.Black));
            e.Graphics.FillRectangle(shade, ClientRectangle);
            if (_start is not null)
            {
                var state = e.Graphics.Save();
                var selected = snap.Area;
                if (selected.Width > 0 && selected.Height > 0)
                {
                    if (Shape == "Круг")
                    {
                        using var circle = new GraphicsPath();
                        circle.AddEllipse(selected);
                        e.Graphics.SetClip(circle);
                    }
                    else e.Graphics.SetClip(selected);
                    e.Graphics.DrawImageUnscaled(_background, 0, 0);
                }
                e.Graphics.Restore(state);
            }
        }
        if (_start is not Point start) return;
        var area = snap.Area;
        using var pen = new Pen(PartColor(_previousSizes.Count + 1), 3) { DashStyle = DashStyle.Dash };
        if (Shape == "Круг") e.Graphics.DrawEllipse(pen, area);
        else e.Graphics.DrawRectangle(pen, area);
        using var font = new Font(Font.FontFamily, 12, FontStyle.Bold);
        var name = _previousSizes.Count > 0 ? $"№{_previousSizes.Count + 1}" : Shape;
        e.Graphics.DrawString($"{name}: {area.Width}×{area.Height}", font, Brushes.White, area.X, Math.Max(_bar.Height + 3, area.Y - 26));
        if (snap.WidthPart != 0 || snap.HeightPart != 0) DrawGuides(e.Graphics, snap, start, font, ClientSize, _bar.Bottom);
    }

    // Part numbers remain stable when a frame is resized or reopened.
    internal static Color PartColor(int number)
    {
        // Walk the hue wheel by the golden angle so consecutive frames stay distinct.
        double hue = (195 + (number - 1) * 137.507764) % 360 / 60;
        int low = 60 + ((number - 1) / 12 % 5) * 10;
        int mid = low + (int)Math.Round((255 - low) * (1 - Math.Abs(hue % 2 - 1)));
        return (int)hue switch
        {
            0 => Color.FromArgb(255, mid, low),
            1 => Color.FromArgb(mid, 255, low),
            2 => Color.FromArgb(low, 255, mid),
            3 => Color.FromArgb(low, mid, 255),
            4 => Color.FromArgb(mid, low, 255),
            _ => Color.FromArgb(255, low, mid)
        };
    }

    internal static Color PartInk(Color color) =>
        299 * color.R + 587 * color.G + 114 * color.B < 145000 ? Color.White : Color.FromArgb(13, 22, 35);

    internal readonly record struct Snap(Rectangle Area, int WidthPart = 0, int HeightPart = 0);

    internal static Snap SnapSelection(Point start, Point end, Size screen, IReadOnlyList<Size> sizes,
        bool snapWidth = true, bool snapHeight = true, bool square = false)
    {
        // Nearest dimension wins. Visit newest first to break ties, including duplicates.
        (int Delta, int Part) Match(int origin, int cursor, int limit, bool horizontal)
        {
            int delta = Math.Clamp(cursor, 0, limit) - origin;
            int length = Math.Abs(delta);
            if (length < 5 || !(horizontal ? snapWidth : snapHeight)) return (delta, 0);
            int available = delta > 0 ? limit - origin : origin;
            const int tolerance = 20;
            int best = tolerance + 1, part = 0, result = delta;
            for (int i = sizes.Count - 1; i >= 0; i--)
            {
                int target = horizontal ? sizes[i].Width : sizes[i].Height;
                int distance = Math.Abs(target - length);
                if (target < 5 || target > available || distance >= best) continue;
                best = distance;
                part = i + 1;
                result = Math.Sign(delta) * target;
                if (best == 0) break;
            }
            return (result, part);
        }

        var x = Match(start.X, end.X, screen.Width, true);
        var y = Match(start.Y, end.Y, screen.Height, false);
        if (square)
        {
            int maxSide = Math.Min(end.X < start.X ? start.X : screen.Width - start.X,
                end.Y < start.Y ? start.Y : screen.Height - start.Y);
            int side = Math.Abs(end.X - start.X);
            int dx = x.Part != 0 && Math.Abs(x.Delta) <= maxSide ? Math.Abs(Math.Abs(x.Delta) - side) : int.MaxValue;
            int dy = y.Part != 0 && Math.Abs(y.Delta) <= maxSide ? Math.Abs(Math.Abs(y.Delta) - side) : int.MaxValue;
            if (dx != int.MaxValue || dy != int.MaxValue)
                side = Math.Abs(dx < dy || (dx == dy && x.Part > y.Part) ? x.Delta : y.Delta);
            x = (Math.Sign(x.Delta) * side, Math.Abs(x.Delta) == side ? x.Part : 0);
            y = (Math.Sign(y.Delta) * side, Math.Abs(y.Delta) == side ? y.Part : 0);
        }
        var area = new Rectangle(start.X + Math.Min(x.Delta, 0), start.Y + Math.Min(y.Delta, 0),
            Math.Abs(x.Delta), Math.Abs(y.Delta));
        // Prefer the last complete match over two independent axis matches.
        if (x.Part != 0 && y.Part != 0 && x.Part != y.Part)
            for (int i = sizes.Count - 1; i >= 0; i--)
                if (sizes[i] == area.Size) return new Snap(area, i + 1, i + 1);
        return new Snap(area, x.Part, y.Part);
    }

    internal static void DrawGuides(Graphics g, Snap snap, Point start, Font font, Size client, int minY = 0)
    {
        var area = snap.Area;
        int x = start.X == area.Left ? area.Right : area.Left;
        int y = start.Y == area.Top ? area.Bottom : area.Top;
        Rectangle last = Rectangle.Empty;
        void LabelAt(string text, int cx, int cy, Color color)
        {
            var size = TextRenderer.MeasureText(text, font);
            int w = size.Width + 12, h = size.Height + 6;
            int top = Math.Clamp(cy - h / 2, minY, Math.Max(minY, client.Height - h));
            var box = new Rectangle(Math.Clamp(cx - w / 2, 0, Math.Max(0, client.Width - w)), top, w, h);
            if (box.IntersectsWith(last))
                box.Y = last.Bottom + h + 3 <= client.Height ? last.Bottom + 3 : last.Top - h - 3;
            using var badge = new SolidBrush(color);
            g.FillRectangle(badge, box);
            TextRenderer.DrawText(g, text, font, box, PartInk(color), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            last = box;
        }
        if (snap.WidthPart != 0)
        {
            using var edge = new Pen(PartColor(snap.WidthPart), 3);
            g.DrawLine(edge, x, area.Top, x, area.Bottom);
            LabelAt($"№{snap.WidthPart}  ↔ {area.Width}", x, area.Top + area.Height / 2, edge.Color);
        }
        if (snap.HeightPart != 0)
        {
            using var edge = new Pen(PartColor(snap.HeightPart), 3);
            g.DrawLine(edge, area.Left, y, area.Right, y);
            LabelAt($"№{snap.HeightPart}  ↕ {area.Height}", area.Left + area.Width / 2, y, edge.Color);
        }
    }

    private Snap Selection()
    {
        if (_start is not Point start) return default;
        if (_previousSizes.Count > 0)
            return SnapSelection(start, _end, ClientSize, (ModifierKeys & Keys.Control) == 0 ? _previousSizes : Array.Empty<Size>());
        var dx = _end.X - start.X;
        var dy = _end.Y - start.Y;
        if (Shape != "Прямоугольник")
        {
            var side = Math.Min(Math.Abs(dx), Math.Abs(dy));
            dx = Math.Sign(dx) * side;
            dy = Math.Sign(dy) * side;
        }
        return new Snap(Rectangle.FromLTRB(Math.Min(start.X, start.X + dx), Math.Min(start.Y, start.Y + dy),
            Math.Max(start.X, start.X + dx), Math.Max(start.Y, start.Y + dy)));
    }
}

internal static class CaptureService
{
    public static CaptureAsset Save(Rectangle area, string shape, string name, AppSettings settings, string baseDirectory)
    {
        using var screenshot = ScreenTools.Capture(area);
        if (shape != "Круг") return SaveEdited(area, shape, name, settings, baseDirectory, screenshot);
        using var mask = new Bitmap(screenshot.Width, screenshot.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(mask))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var region = new GraphicsPath();
            region.AddEllipse(0, 0, screenshot.Width - 1, screenshot.Height - 1);
            graphics.SetClip(region);
            graphics.DrawImageUnscaled(screenshot, 0, 0);
        }
        return SaveEdited(area, shape, name, settings, baseDirectory, mask);
    }

    public static CaptureAsset SaveEdited(Rectangle area, string shape, string name, AppSettings settings,
        string baseDirectory, Bitmap screenshot)
    {
        if (screenshot.Width != area.Width || screenshot.Height != area.Height)
            throw new ArgumentException(UiLanguage.Code == "ru" ? "Размер снимка не совпадает с областью." : "Screenshot dimensions do not match the selected area.");
        var folder = ExternalTools.ResolvePath(settings.ScreenshotFolder, baseDirectory);
        Directory.CreateDirectory(folder);
        var stem = string.IsNullOrWhiteSpace(name)
            ? settings.ScreenshotPrefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")
            : Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(stem) || stem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException(UiLanguage.Code == "ru" ? "Недопустимое имя снимка." : "Invalid screenshot name.");
        var temporary = Path.Combine(folder, ".kliker-capture-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                screenshot.Save(output, ImageFormat.Png);
                output.Flush(true);
            }
            for (var index = 1; ; index++)
            {
                var path = Path.Combine(folder, stem + (index == 1 ? "" : $"_{index}") + ".png");
                try
                {
                    File.Move(temporary, path);
                    return new CaptureAsset { Name = Path.GetFileNameWithoutExtension(path), Path = path, Shape = shape,
                        X = area.X, Y = area.Y, Width = area.Width, Height = area.Height };
                }
                catch (IOException) when (File.Exists(path)) { }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
