using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KlikerBlocks;

internal sealed partial class ScreenshotEditorForm : Form
{
    internal enum DrawingTool { Selection, CopyRegion, Pen, Line, Arrow, DoubleArrow, PolylineArrow, CurveArrow, Rectangle, Ellipse, Text, Star, Heart, Triangle, Diamond, Polyline, Curve, Objects, Picture,
        Ribbon, Swoosh, BlockArrow, NeonArrow, DashArrow, Bolt, Callout, Burst, Hexagon, Shield, Check, Cross, Cloud, Moon }
    internal sealed record Mark(DrawingTool Tool, Color Color, float Width, Point[] Points, string Text = "", Color FillColor = default, float CornerRadius = 0, Bitmap? Picture = null, Lettering? Letters = null);
    private enum DragMode { None, CopyRegion, Move, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight, Draw }

    private static string L(string ru, string en) => UiLanguage.Code == "ru" ? ru : en;
    private sealed class Part(Bitmap background, Rectangle area, string shape)
    {
        public readonly Bitmap Background = background;
        public Rectangle Area = area;
        public readonly string Shape = shape;
        public readonly List<Mark> Marks = [];
        public readonly Stack<(int Index, Mark? Before, bool Deleted)> Undo = [];
    }

    private readonly List<Part> _parts = [];
    private int _index;
    private Part Active => _parts[_index];
    private Bitmap _background => Active.Background;
    private Rectangle _selection { get => Active.Area; set => Active.Area = value; }
    private string _shape => Active.Shape;
    private List<Mark> _marks => Active.Marks;
    private readonly Button _preview;
    private readonly Button _navigate;
    internal string OutputShape => _parts.Count == 1 ? _shape : "Прямоугольник";
    private readonly Rectangle _desktop;
    private readonly List<Point> _drawing = [];
    private readonly List<Point> _pathPoints = [];
    private readonly Dictionary<DrawingTool, Button> _toolButtons = [];
    private readonly List<Bitmap> _icons = [];
    private readonly List<ContextMenuStrip> _toolMenus = [];
    private readonly FlowLayoutPanel _toolbar;
    private readonly FlowLayoutPanel _actions;
    private readonly Button _copyRegionButton;
    private Rectangle? _copyRegion;
    private readonly ToolTip _tips = new();
    private readonly Label _pathHint = new() { AutoSize = true, ForeColor = Color.White, Margin = new Padding(4, 5, 4, 3) };
    internal Func<bool> ShiftPressed = () => (ModifierKeys & Keys.Shift) != 0 || NativeMouse.IsKeyDown(0x10);
    private bool _shapeConstrained;
    private readonly NumericUpDown _width = new() { Minimum = 1, Maximum = 30, Value = 3, Width = 48 };
    private DrawingTool _tool;
    private Color _color = Color.Red;
    private Color _fillColor = Color.Yellow;
    private readonly NumericUpDown _cornerRadius = new() { Minimum = 0, Maximum = 100, Value = 0, Width = 48 };
    private readonly NumericUpDown _fillOpacity = new() { Minimum = 0, Maximum = 100, Value = 0, Width = 48 };
    private Color CurrentFill => Color.FromArgb((int)_fillOpacity.Value * 255 / 100, _fillColor);
    private TextBox? _inlineText;
    private Point _textOrigin;
    private Color _textColor;
    private float _textWidth;
    private Point _pathHover;
    private Color _pathColor;
    private float _pathWidth;
    private DrawingTool _pathTool;
    private Rectangle _dragBounds;
    private Size[] _snapSizes = [];
    private CaptureOverlay.Snap _guide;
    private Point _fixedCorner;
    private Point _resizePointer;
    private Point _dragStart;
    private DragMode _drag;

    internal Rectangle SelectedArea => new(_selection.X + _desktop.X, _selection.Y + _desktop.Y, _selection.Width, _selection.Height);
    internal IReadOnlyList<Mark> Marks => _marks;
    internal Rectangle? CopyRegion => _copyRegion;
    internal Action<Image> ClipboardWriter = image => Clipboard.SetImage(image);

    internal ScreenshotEditorForm(Bitmap background, Rectangle desktop, Rectangle selection, string shape)
    {
        _desktop = desktop;
        if (background.Size != desktop.Size || !desktop.Contains(selection) || selection.Width < 5 || selection.Height < 5)
            throw new ArgumentException(L("Недопустимая область снимка.", "Invalid screenshot area."));
        _parts.Add(new Part(background, new Rectangle(selection.X - desktop.X, selection.Y - desktop.Y, selection.Width, selection.Height), shape));
        Text = L("Редактор снимка — Kliker Blocks", "Screenshot editor — Kliker Blocks");
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = desktop;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        _toolbar = new FlowLayoutPanel
        {
            WrapContents = true, AutoScroll = true, BackColor = Color.FromArgb(35, 42, 55),
            Padding = new Padding(3), Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Cursor = Cursors.Arrow
        };
        _actions = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            BackColor = _toolbar.BackColor, Padding = _toolbar.Padding, Cursor = Cursors.Arrow
        };
        Controls.Add(_toolbar);
        Controls.Add(_actions);
        _copyRegionButton = Button("⧉", L("Копировать выбранную область", "Copy selected area"), (sender, _) =>
        {
            if (CopyCurrentImage() && sender is Control control && control.IsHandleCreated)
                _tips.Show(L("Область скопирована", "Area copied"), control, 0, control.Height, 1800);
        }, background: Color.LightSkyBlue);
        _copyRegionButton.Visible = false;
        Controls.Add(_copyRegionButton);
        AddTool(L("↔ Границы", "↔ Resize"), L("Переместить область и изменить границы", "Move selection and resize its edges"), DrawingTool.Selection);
        AddTool(L("Объекты", "Objects"), L("Выбрать и переместить объект. Alt+щелчок — под ним. Двойной щелчок — текст. Delete — удалить.",
            "Select and move. Alt+click to cycle overlaps. Double-click to edit text. Delete to remove."), DrawingTool.Objects);
        AddTool("▧", L("Выбрать область для копирования", "Select an area to copy"), DrawingTool.CopyRegion);
        _toolbar.Controls.Add(Button("▤", L("Вставить из буфера (Ctrl+V)", "Paste from clipboard (Ctrl+V)"), (_, _) => PasteClipboard()));
        AddTool("✎", L("Карандаш", "Pen"), DrawingTool.Pen);
        AddToolMenu("╱", L("Линии", "Lines"),
            (DrawingTool.Line, "╱", L("Прямая линия", "Straight line")),
            (DrawingTool.Polyline, "⌁", L("Ломаная линия", "Polyline")),
            (DrawingTool.Curve, "∿", L("Плавная линия", "Smooth curve")));
        AddToolMenu("➜", L("Стрелки", "Arrows"),
            (DrawingTool.Arrow, "➜", L("Прямая стрелка", "Straight arrow")),
            (DrawingTool.Ribbon, "↶", L("Объёмная лента", "Glossy ribbon")),
            (DrawingTool.Swoosh, "➚", L("Кисть с тенью", "Brush and shadow")),
            (DrawingTool.BlockArrow, "➨", L("Широкая", "Block arrow")),
            (DrawingTool.NeonArrow, "➤", L("Неоновая", "Neon arrow")),
            (DrawingTool.DashArrow, "⇢", L("Пунктирная", "Dashed arrow")),
            (DrawingTool.DoubleArrow, "↔", L("Двусторонняя стрелка", "Double-headed arrow")),
            (DrawingTool.PolylineArrow, "↗", L("Ломаная стрелка", "Polyline arrow")),
            (DrawingTool.CurveArrow, "↝", L("Плавная стрелка", "Curved arrow")));
        AddToolMenu("▭", L("Фигуры", "Shapes"),
            (DrawingTool.Rectangle, "▭", L("Прямоугольник", "Rectangle")),
            (DrawingTool.Ellipse, "◯", L("Эллипс", "Ellipse")),
            (DrawingTool.Star, "☆", L("Звезда", "Star")),
            (DrawingTool.Heart, "♥", L("Сердце", "Heart")),
            (DrawingTool.Triangle, "△", L("Треугольник", "Triangle")),
            (DrawingTool.Callout, "▢", L("Выноска", "Speech bubble")),
            (DrawingTool.Bolt, "ϟ", L("Молния", "Lightning")),
            (DrawingTool.Burst, "✹", L("Вспышка", "Starburst")),
            (DrawingTool.Cloud, "☁", L("Облако", "Cloud")),
            (DrawingTool.Check, "✓", L("Галочка", "Check mark")),
            (DrawingTool.Cross, "✕", L("Крестик", "Cross")),
            (DrawingTool.Hexagon, "⬡", L("Шестиугольник", "Hexagon")),
            (DrawingTool.Shield, "♢", L("Щит", "Shield")),
            (DrawingTool.Moon, "☾", L("Полумесяц", "Crescent")),
            (DrawingTool.Diamond, "◇", L("Ромб", "Diamond")));
        AddTool("T", L("Текст", "Text"), DrawingTool.Text);
        AddTypeMenu();
        var toggle = Button("", L("Заливка фигур: 100 % или только контур", "Shape fill: 100% or outline only"),
            (_, _) => _fillOpacity.Value = _fillOpacity.Value == 0 ? 100 : 0, 84);
        void ShowFillState()
        {
            toggle.Text = _fillOpacity.Value == 0 ? L("□ Контур", "□ Outline") : L("■ Заливка", "■ Filled");
            toggle.BackColor = _fillOpacity.Value == 0 ? Color.WhiteSmoke : Color.PaleGreen;
        }
        _fillOpacity.ValueChanged += (_, _) => ShowFillState();
        ShowFillState();
        _toolbar.Controls.Add(toggle);
        var color = Button("●", L("Цвет контура и разметки", "Outline and annotation color"), (sender, _) =>
        {
            CommitInlineText();
            FinishPath();
            using var picker = new ColorDialog { Color = _color, FullOpen = true };
            if (picker.ShowDialog(this) == DialogResult.OK) { _color = picker.Color; ApplyStyle(); }
            if (sender is Button button)
            {
                button.ForeColor = _color;
                button.BackColor = _color.GetBrightness() > 0.8f ? Color.FromArgb(45, 50, 60) : Color.WhiteSmoke;
            }
        });
        color.ForeColor = _color;
        _toolbar.Controls.Add(color);
        var fill = Button("▣", L("Цвет заливки фигур", "Shape fill color"), (sender, _) =>
        {
            using var picker = new ColorDialog { Color = _fillColor, FullOpen = true };
            if (picker.ShowDialog(this) == DialogResult.OK) { _fillColor = picker.Color; ApplyStyle(); }
            if (sender is Button button) button.ForeColor = _fillColor;
        });
        fill.ForeColor = _fillColor;
        _outlineButton = color;
        _fillButton = fill;
        _width.ValueChanged += (_, _) => ApplyStyle();
        _cornerRadius.ValueChanged += (_, _) => ApplyStyle();
        _fillOpacity.ValueChanged += (_, _) => ApplyStyle();
        _toolbar.Controls.Add(fill);
        _fillOpacity.Margin = new Padding(3, 7, 5, 3);
        _fillOpacity.AccessibleName = L("Непрозрачность заливки, %", "Fill opacity, %");
        _tips.SetToolTip(_fillOpacity, _fillOpacity.AccessibleName);
        _toolbar.Controls.Add(_fillOpacity);
        var radiusLabel = new Label { Text = "⌒", ForeColor = Color.White, AutoSize = true, Margin = new Padding(3, 9, 0, 0) };
        _tips.SetToolTip(radiusLabel, L("Радиус скругления углов, пиксели", "Corner rounding radius, pixels"));
        _toolbar.Controls.Add(radiusLabel);
        _cornerRadius.Margin = new Padding(3, 7, 5, 3);
        _cornerRadius.AccessibleName = L("Радиус скругления углов, пиксели", "Corner rounding radius, pixels");
        _tips.SetToolTip(_cornerRadius, _cornerRadius.AccessibleName);
        _toolbar.Controls.Add(_cornerRadius);
        _width.Margin = new Padding(3, 7, 5, 3);
        _tips.SetToolTip(_width, L("Толщина линии и размер текста", "Line width and text size"));
        _toolbar.Controls.Add(_width);
        _actions.Controls.Add(Button("↶", L("Отменить последнюю отметку", "Undo last annotation"), (_, _) =>
        {
            CommitInlineText();
            FinishPath();
            UndoLast();
        }, background: Color.PeachPuff));
        _actions.Controls.Add(Button("⇅", L("Переместить панель инструментов", "Move the toolbar"), (_, _) =>
        {
            var screen = ToolbarBounds();
            _toolbar.Top = _toolbar.Top < screen.Top + screen.Height / 2
                ? screen.Bottom - _toolbar.Height : screen.Top;
        }, background: Color.LightCyan));
        _actions.Controls.Add(Button("📌", L("Открыть снимок как заметку поверх окон", "Open screenshot as a note above other windows"), (_, _) => { CommitInlineText(); FinishPath(); DialogResult = DialogResult.Retry; Close(); }, background: Color.Thistle));
        _actions.Controls.Add(Button("⧉", L("Копировать изображение", "Copy image"), (sender, _) =>
        {
            if (CopyCurrentImage() && sender is Control control && control.IsHandleCreated)
                _tips.Show(L("Изображение скопировано", "Image copied"), control, 0, control.Height, 1800);
        }, background: Color.LightSkyBlue));
        _actions.Controls.Add(Button("💾", L("Сохранить снимок", "Save screenshot"), (_, _) => { CommitInlineText(); FinishPath(); DialogResult = DialogResult.OK; Close(); }, background: Color.PaleGreen));
        _actions.Controls.Add(Button("✕", L("Отменить снимок (Esc)", "Cancel screenshot (Esc)"), (_, _) => { DialogResult = DialogResult.Cancel; Close(); }, background: Color.MistyRose));
        _toolbar.Controls.Add(Button(L("+ Область", "+ Area"), L("Добавить новую область снимка", "Add a screenshot area"),
            (_, _) => { CommitInlineText(); FinishPath(); DialogResult = DialogResult.Yes; }, 78, Color.LightCyan));
        // WinForms still uses the menu handle after Closed. Keep it for the editor lifetime.
        _toolMenus.Add(_partMenu);
        _navigate = Button("", L("Перейти к фрагменту", "Go to part"), (sender, _) =>
        {
            var button = (Button)sender!;
            PreparePartMenu();
            _partMenu.Show(button, new Point(0, button.Height));
        }, 76);
        _navigate.Visible = false;
        _toolbar.Controls.Add(_navigate);
        _preview = Button(L("Весь снимок", "Preview"), L("Расположить области на снимке", "Arrange screenshot areas"), (_, _) => Preview(), 110);
        _preview.Visible = false;
        _toolbar.Controls.Add(_preview);
        _toolbar.SetFlowBreak(_preview, true);
        _pathHint.Text = L("Точки: щелчок. Завершить: Shift+щелчок или Enter. Отмена: Esc.", "Points: click. Finish: Shift+click or Enter. Cancel: Esc.");
        _toolbar.Controls.Add(_pathHint);
        UpdateToolButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var icon in _icons) icon.Dispose();
        if (disposing) foreach (var picture in _pictures) picture.Dispose();
        if (disposing) foreach (var part in _parts.Skip(1)) part.Background.Dispose();
        if (disposing) { CommitInlineText(false); foreach (var menu in _toolMenus) menu.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }

    private Button Button(string text, string tip, EventHandler click, int width = 38, Color? background = null)
    {
        var result = new Button
        {
            Text = text, Width = width, Height = 32, Margin = new Padding(1, 2, 1, 2), AccessibleName = tip,
            BackColor = background ?? Color.WhiteSmoke, ForeColor = Color.FromArgb(25, 35, 48),
            UseVisualStyleBackColor = false, FlatStyle = FlatStyle.Flat
        };
        if (text is "📌" or "💾") result.Font = new Font("Segoe UI Emoji", 10);
        _tips.SetToolTip(result, tip);
        result.Click += click;
        return result;
    }

    private void AddTool(string text, string tip, DrawingTool tool)
    {
        var button = Button(text, tip, (_, _) =>
        {
            CommitInlineText();
            FinishPath();
            Deselect();
            if (tool is DrawingTool.Selection or DrawingTool.Objects) ClearCopyRegion();
            _tool = tool;
            Cursor = tool == DrawingTool.Selection ? Cursors.SizeAll : Cursors.Cross;
            UpdateToolButtons();
        });
        if (tool is DrawingTool.Selection or DrawingTool.Objects) button.Width = 86;
        _toolButtons.Add(tool, button);
        _toolbar.Controls.Add(button);
    }

    private void AddToolMenu(string icon, string title, params (DrawingTool Tool, string Icon, string Label)[] choices)
    {
        var menu = new ContextMenuStrip();
        _toolMenus.Add(menu);
        Button? button = null;
        button = Button(icon + " ▾", title, (_, _) =>
        {
            CommitInlineText();
            FinishPath();
            menu.Show(button!, new Point(0, button!.Height));
        }, 48);
        button.ContextMenuStrip = menu;
        foreach (var choice in choices)
        {
            _toolButtons.Add(choice.Tool, button);
            Bitmap? preview = null;
            if (StyledArrow(choice.Tool) || IsShape(choice.Tool))
            {
                preview = DesignIcon(choice.Tool);
                menu.ImageScalingSize = preview.Size;
                _icons.Add(preview);
            }
            menu.Items.Add(preview == null ? choice.Icon + "  " + choice.Label : choice.Label, preview, (_, _) =>
            {
                if (_selected >= 0 &&
                    ((IsShape(_marks[_selected].Tool) && IsShape(choice.Tool)) ||
                     (TwoPointArrow(_marks[_selected].Tool) && TwoPointArrow(choice.Tool))))
                {
                    Replace(_marks[_selected] with { Tool = choice.Tool });
                }
                else
                {
                    Deselect();
                    _tool = choice.Tool;
                }
                button.Text = choice.Icon + " ▾";
                button.AccessibleName = title + ": " + choice.Label;
                _tips.SetToolTip(button, title + ": " + choice.Label);
                Cursor = Cursors.Cross;
                UpdateToolButtons();
            });
        }
        _toolbar.Controls.Add(button);
    }

    private void UpdateToolButtons()
    {
        bool path = _tool is DrawingTool.Polyline or DrawingTool.Curve or DrawingTool.PolylineArrow or DrawingTool.CurveArrow;
        _pathHint.Visible = path;
        PositionToolbars();
        foreach (var group in _toolButtons.GroupBy(item => item.Value))
        {
            var button = group.Key;
            button.BackColor = group.First().Key switch
            {
                DrawingTool.Selection => Color.LightSkyBlue,
                DrawingTool.Pen => Color.PaleTurquoise,
                DrawingTool.Line => Color.LightSteelBlue,
                DrawingTool.Arrow => Color.PeachPuff,
                DrawingTool.Rectangle => Color.PaleGreen,
                DrawingTool.Text => Color.Thistle,
                _ => Color.WhiteSmoke
            };
            bool selected = group.Any(item => item.Key == _tool);
            button.FlatAppearance.BorderSize = selected ? 3 : 1;
            button.FlatAppearance.BorderColor = selected ? Color.FromArgb(29, 76, 150) : Color.FromArgb(85, 105, 129);
        }
    }

    private Rectangle ToolbarBounds()
    {
        if (_desktop != SystemInformation.VirtualScreen || Screen.AllScreens.Length == 1)
            return ClientRectangle;
        var corner = new Point(_desktop.X + _selection.Right - 1, _desktop.Y + _selection.Bottom - 1);
        var screen = Screen.FromPoint(corner).Bounds;
        screen.Offset(-_desktop.X, -_desktop.Y);
        return Rectangle.Intersect(ClientRectangle, screen);
    }

    private void PositionToolbars()
    {
        const int gap = 8;
        var screen = ToolbarBounds();
        _actions.Size = _actions.GetPreferredSize(Size.Empty);
        int left = _selection.Left - gap - _actions.Width;
        int right = _selection.Right + gap;
        // Fall back to the monitor edge when the selection reaches both sides.
        int actionX = right + _actions.Width <= screen.Right ? right
            : left >= screen.Left ? left : screen.Right - _actions.Width;
        _actions.Location = new Point(Math.Max(screen.Left, actionX),
            Math.Clamp(_selection.Bottom - _actions.Height, screen.Top, Math.Max(screen.Top, screen.Bottom - _actions.Height)));

        int maxWidth = Math.Max(1, screen.Width - _actions.Width - gap);
        _pathHint.MaximumSize = new Size(Math.Max(1, maxWidth - _toolbar.Padding.Horizontal - _pathHint.Margin.Horizontal), 0);
        _toolbar.Size = _toolbar.GetPreferredSize(new Size(maxWidth, 0));
        int x = Math.Clamp(_selection.Left, screen.Left, Math.Max(screen.Left, screen.Right - _toolbar.Width - _actions.Width - gap));
        int y = _selection.Bottom + gap + _toolbar.Height <= screen.Bottom
            ? _selection.Bottom + gap : _selection.Top - gap - _toolbar.Height;
        _toolbar.Location = new Point(x,
            Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - _toolbar.Height)));
        _toolbar.BringToFront();
        _actions.BringToFront();
    }

    internal void UndoLast()
    {
        if (_copyRegion is not null) { ClearCopyRegion(); return; }
        if (_original != null || !Active.Undo.TryPop(out var edit)) return;
        Deselect();
        if (edit.Before == null)
        {
            if (_marks[edit.Index].Picture is Bitmap picture && _pictures.Remove(picture)) picture.Dispose();
            _marks.RemoveAt(edit.Index);
        }
        else if (edit.Deleted) _marks.Insert(edit.Index, edit.Before);
        else _marks[edit.Index] = edit.Before;
    }

    private void ClearCopyRegion()
    {
        _copyRegion = null;
        _copyRegionButton.Visible = false;
        Invalidate();
    }

    private void PositionCopyRegionButton()
    {
        if (_copyRegion is not Rectangle region || region.Width < 2 || region.Height < 2) { _copyRegionButton.Visible = false; return; }
        var x = Math.Clamp(region.Right + 4, 0, Math.Max(0, ClientSize.Width - _copyRegionButton.Width));
        var y = Math.Clamp(region.Bottom - _copyRegionButton.Height, 0, Math.Max(0, ClientSize.Height - _copyRegionButton.Height));
        _copyRegionButton.Location = new Point(x, y);
        _copyRegionButton.Visible = true;
        _copyRegionButton.BringToFront();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_snapSizes.Length > 0 && e.KeyCode == Keys.ControlKey) { UpdateFrame(_resizePointer); Invalidate(); }
        if (_inlineText is not null)
        {
            if (e.KeyCode == Keys.Enter) { CommitInlineText(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { CommitInlineText(false); e.SuppressKeyPress = true; }
            return;
        }
        if (_selected >= 0 && _original == null && e.KeyCode is Keys.Delete or Keys.Escape)
        {
            if (e.KeyCode == Keys.Delete)
            {
                Active.Undo.Push((_selected, _marks[_selected], true));
                _marks.RemoveAt(_selected);
            }
            Deselect();
            e.SuppressKeyPress = true;
            return;
        }
        if (_pathPoints.Count > 0)
        {
            if (e.KeyCode == Keys.Enter) { FinishPath(); e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Escape) { _pathPoints.Clear(); Invalidate(); e.SuppressKeyPress = true; return; }
        }
        if (e.KeyCode == Keys.Escape && _copyRegion is not null) { ClearCopyRegion(); e.Handled = true; return; }
        if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); e.Handled = true; }
        if (e.Control && e.KeyCode == Keys.Z) { UndoLast(); e.Handled = true; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_inlineText is null && _drag == DragMode.None && _original == null)
        {
            if (keyData == (Keys.Control | Keys.V)) { PasteClipboard(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { CopyCurrentImage(); return true; }
        }
        if (_inlineText is not null && keyData == Keys.Enter) { CommitInlineText(); return true; }
        if (_inlineText is not null && keyData == Keys.Escape) { CommitInlineText(false); return true; }
        if (_pathPoints.Count > 0 && keyData == Keys.Enter) { FinishPath(); return true; }
        if (_pathPoints.Count > 0 && keyData == Keys.Escape) { _pathPoints.Clear(); Invalidate(); return true; }
        if (keyData == Keys.Escape && _copyRegion is not null) { ClearCopyRegion(); return true; }
        if (_inlineText is null && keyData == (Keys.Control | Keys.Z)) { UndoLast(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private DragMode Hit(Point p)
    {
        const int tolerance = 8;
        bool left = Math.Abs(p.X - _selection.Left) <= tolerance;
        bool right = Math.Abs(p.X - _selection.Right) <= tolerance;
        bool top = Math.Abs(p.Y - _selection.Top) <= tolerance;
        bool bottom = Math.Abs(p.Y - _selection.Bottom) <= tolerance;
        bool horizontal = p.X >= _selection.Left - tolerance && p.X <= _selection.Right + tolerance;
        bool vertical = p.Y >= _selection.Top - tolerance && p.Y <= _selection.Bottom + tolerance;
        if (left && top) return DragMode.TopLeft;
        if (right && top) return DragMode.TopRight;
        if (left && bottom) return DragMode.BottomLeft;
        if (right && bottom) return DragMode.BottomRight;
        if (left && vertical) return DragMode.Left;
        if (right && vertical) return DragMode.Right;
        if (top && horizontal) return DragMode.Top;
        if (bottom && horizontal) return DragMode.Bottom;
        return _selection.Contains(p) ? DragMode.Move : DragMode.None;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        CommitInlineText();
        if (_tool == DrawingTool.Objects) { BeginObject(e); return; }
        if (_tool is DrawingTool.Polyline or DrawingTool.Curve or DrawingTool.PolylineArrow or DrawingTool.CurveArrow)
        {
            if (!_selection.Contains(e.Location)) return;
            if (_pathPoints.Count == 0) { _pathColor = _color; _pathWidth = (float)_width.Value; _pathTool = _tool; }
            if (_pathPoints.Count == 0 || _pathPoints[^1] != e.Location) _pathPoints.Add(e.Location);
            _pathHover = e.Location;
            if (e.Clicks >= 2 || (ShiftPressed() && _pathPoints.Count >= 2)) FinishPath(); else Invalidate();
            return;
        }
        if (_tool == DrawingTool.Text)
        {
            if (!_selection.Contains(e.Location)) return;
            BeginInlineText(e.Location);
            return;
        }
        if (_tool == DrawingTool.CopyRegion)
        {
            if (!_selection.Contains(e.Location)) return;
            _drag = DragMode.CopyRegion;
            _dragStart = e.Location;
            _copyRegion = Rectangle.Empty;
            _copyRegionButton.Visible = false;
            Capture = true;
            return;
        }
        _drag = _tool == DrawingTool.Selection ? Hit(e.Location) : _selection.Contains(e.Location) ? DragMode.Draw : DragMode.None;
        if (_tool == DrawingTool.Selection && _drag != DragMode.None && _copyRegion is not null) ClearCopyRegion();
        if (_drag == DragMode.None) return;
        _dragStart = e.Location;
        _dragBounds = _selection;
        if (_drag is not (DragMode.Draw or DragMode.Move) && _parts.Count > 1)
        {
            // Preserve part numbers while excluding the active frame.
            _snapSizes = _parts.Select((p, i) => i == _index ? Size.Empty : p.Area.Size).ToArray();
            _resizePointer = _dragStart;
            _toolbar.Visible = _actions.Visible = false;
        }
        _drawing.Clear();
        _shapeConstrained = ShiftPressed();
        if (_drag == DragMode.Draw) _drawing.Add(e.Location);
        Capture = true;
    }

    private void FinishPath()
    {
        if (_pathPoints.Count >= 2)
            AddMark(new Mark(_pathTool, _pathColor, _pathWidth, _pathPoints.ToArray()));
        _pathPoints.Clear();
        Invalidate();
    }

    private void BeginInlineText(Point point)
    {
        _textOrigin = point;
        _textColor = _color;
        _textWidth = (float)_width.Value;
        var font = TextFont(_letters, _textWidth);
        var input = new TextBox
        {
            Location = point, Width = Math.Max(12, Math.Min(200, _selection.Right - point.X)),
            Font = font, ForeColor = _textColor,
            BackColor = _textColor.GetBrightness() > 0.8f ? Color.FromArgb(45, 50, 60) : Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            AccessibleName = L("Текст на снимке. Enter — применить, Esc — отменить ввод", "Screenshot text. Enter applies, Esc cancels input")
        };
        _inlineText = input;
        input.TextChanged += (_, _) =>
        {
            var desired = TextRenderer.MeasureText(input.Text + "  ", input.Font).Width + 8;
            input.Width = Math.Max(12, Math.Min(Math.Max(80, desired), _selection.Right - point.X));
        };
        input.LostFocus += (_, _) => CommitInlineText();
        Controls.Add(input);
        input.BringToFront();
        input.Focus();
    }

    private void CommitInlineText(bool apply = true)
    {
        if (_inlineText is not { } input) return;
        _inlineText = null;
        var text = input.Text;
        var font = input.Font;
        Controls.Remove(input);
        input.Dispose();
        font.Dispose();
        if (apply && text.Length > 0)
        {
            if (_selected >= 0) Replace(_marks[_selected] with { Text = text });
            else AddMark(new Mark(DrawingTool.Text, _textColor, _textWidth, [_textOrigin], text, Letters: _letters));
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_original != null) { MoveObject(e.Location); return; }
        if (_pathPoints.Count > 0 && _tool is (DrawingTool.Polyline or DrawingTool.Curve or DrawingTool.PolylineArrow or DrawingTool.CurveArrow))
        {
            _pathHover = new Point(Math.Clamp(e.X, _selection.Left, _selection.Right), Math.Clamp(e.Y, _selection.Top, _selection.Bottom));
            Invalidate();
            return;
        }
        if (_drag == DragMode.None)
        {
            if (_tool == DrawingTool.Selection)
                Cursor = Hit(e.Location) switch
                {
                    DragMode.Left or DragMode.Right => Cursors.SizeWE,
                    DragMode.Top or DragMode.Bottom => Cursors.SizeNS,
                    DragMode.TopLeft or DragMode.BottomRight => Cursors.SizeNWSE,
                    DragMode.TopRight or DragMode.BottomLeft => Cursors.SizeNESW,
                    DragMode.Move => Cursors.SizeAll,
                    _ => Cursors.Default
                };
            return;
        }
        var point = new Point(Math.Clamp(e.X, 0, ClientSize.Width), Math.Clamp(e.Y, 0, ClientSize.Height));
        if (_drag == DragMode.CopyRegion)
        {
            var end = new Point(Math.Clamp(point.X, _selection.Left, _selection.Right), Math.Clamp(point.Y, _selection.Top, _selection.Bottom));
            _copyRegion = Rectangle.FromLTRB(Math.Min(_dragStart.X, end.X), Math.Min(_dragStart.Y, end.Y), Math.Max(_dragStart.X, end.X), Math.Max(_dragStart.Y, end.Y));
        }
        else if (_drag == DragMode.Draw)
        {
            if (IsShape(_tool))
            {
                _shapeConstrained = ShiftPressed();
                point = ConstrainShape(_dragStart, point, _shapeConstrained);
            }
            if (_tool == DrawingTool.Pen) _drawing.Add(point);
            else if (_drawing.Count == 1) _drawing.Add(point);
            else _drawing[1] = point;
        }
        else
        {
            UpdateFrame(point);
        }
        Invalidate();
    }

    private void UpdateFrame(Point point)
    {
        _resizePointer = point;
        var old = _selection;
        bool square = _shape != "Прямоугольник";
        var area = ResizeSelection(_dragBounds, _dragStart, point, _drag, ClientSize, square);
        _guide = default;
        if (_snapSizes.Length > 0 && point != _dragStart && (ModifierKeys & Keys.Control) == 0)
        {
            bool left = _drag is DragMode.Left or DragMode.TopLeft or DragMode.BottomLeft;
            bool top = _drag is DragMode.Top or DragMode.TopLeft or DragMode.TopRight;
            _fixedCorner = new Point(left ? area.Right : area.Left, top ? area.Bottom : area.Top);
            var moving = new Point(left ? area.Left : area.Right, top ? area.Top : area.Bottom);
            _guide = CaptureOverlay.SnapSelection(_fixedCorner, moving, ClientSize, _snapSizes,
                _drag is not (DragMode.Top or DragMode.Bottom), _drag is not (DragMode.Left or DragMode.Right), square);
            area = _guide.Area;
        }
        _selection = area;
        if (!Fits(CombinedSize)) { _selection = old; _guide = default; }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_snapSizes.Length > 0 && e.KeyCode == Keys.ControlKey) { UpdateFrame(_resizePointer); Invalidate(); }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture || _snapSizes.Length == 0) return;
        _snapSizes = [];
        _guide = default;
        _drag = DragMode.None;
        _toolbar.Visible = _actions.Visible = true;
        PositionToolbars();
        Invalidate();
    }

    internal static Point ConstrainShape(Point start, Point end, bool shift)
    {
        if (!shift) return end;
        int dx = end.X - start.X, dy = end.Y - start.Y;
        int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
        return new Point(start.X + Math.Sign(dx) * side, start.Y + Math.Sign(dy) * side);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_original is Mark before)
        {
            MoveObject(e.Location);
            if (!before.Points.SequenceEqual(_marks[_selected].Points))
                Active.Undo.Push((_selected, before, false));
            _original = null;
            Capture = false;
            return;
        }
        if (_drag == DragMode.None) return;
        bool preserveConstraint = _shapeConstrained;
        OnMouseMove(e);
        if (_drag == DragMode.CopyRegion)
        {
            if (_copyRegion is not Rectangle region || region.Width < 2 || region.Height < 2) ClearCopyRegion();
            _drag = DragMode.None; Capture = false; PositionCopyRegionButton(); Invalidate(); return;
        }
        if (_drag == DragMode.Draw && preserveConstraint && _drawing.Count >= 2 &&
            IsShape(_tool))
            _drawing[1] = ConstrainShape(_dragStart, _drawing[1], true);
        if (_drag == DragMode.Draw && _drawing.Count >= 2 && _drawing.Any(point => point != _drawing[0]))
            AddMark(new Mark(_tool, _color, (float)_width.Value, _drawing.ToArray(), FillColor: CurrentFill, CornerRadius: (float)_cornerRadius.Value));
        _drawing.Clear(); _drag = DragMode.None; Capture = false;
        PositionToolbars(); Invalidate();
    }

    private static Rectangle ResizeSelection(Rectangle old, Point start, Point end, DragMode mode, Size desktop, bool square)
    {
        int dx = end.X - start.X, dy = end.Y - start.Y;
        if (mode == DragMode.Move)
        {
            int x = Math.Clamp(old.X + dx, 0, desktop.Width - old.Width);
            int y = Math.Clamp(old.Y + dy, 0, desktop.Height - old.Height);
            return new Rectangle(x, y, old.Width, old.Height);
        }
        int left = old.Left, right = old.Right, top = old.Top, bottom = old.Bottom;
        if (mode is DragMode.Left or DragMode.TopLeft or DragMode.BottomLeft) left = Math.Clamp(left + dx, 0, right - 5);
        if (mode is DragMode.Right or DragMode.TopRight or DragMode.BottomRight) right = Math.Clamp(right + dx, left + 5, desktop.Width);
        if (mode is DragMode.Top or DragMode.TopLeft or DragMode.TopRight) top = Math.Clamp(top + dy, 0, bottom - 5);
        if (mode is DragMode.Bottom or DragMode.BottomLeft or DragMode.BottomRight) bottom = Math.Clamp(bottom + dy, top + 5, desktop.Height);
        if (square)
        {
            bool horizontalOnly = mode is DragMode.Left or DragMode.Right;
            int side = horizontalOnly ? right - left : bottom - top;
            side = Math.Min(side, Math.Min(desktop.Width, desktop.Height));
            if (mode is DragMode.Left or DragMode.TopLeft or DragMode.BottomLeft) left = Math.Max(0, right - side);
            else right = Math.Min(desktop.Width, left + side);
            side = right - left;
            if (mode is DragMode.Top or DragMode.TopLeft or DragMode.TopRight) top = Math.Max(0, bottom - side);
            else bottom = Math.Min(desktop.Height, top + side);
            side = Math.Min(right - left, bottom - top);
            if (mode is DragMode.Left or DragMode.TopLeft or DragMode.BottomLeft) left = right - side; else right = left + side;
            if (mode is DragMode.Top or DragMode.TopLeft or DragMode.TopRight) top = bottom - side; else bottom = top + side;
        }
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.DrawImageUnscaled(_background, 0, 0);
        using var circle = new GraphicsPath();
        if (_shape == "Круг") circle.AddEllipse(_selection);
        using (var shade = new SolidBrush(Color.FromArgb(145, Color.Black)))
        {
            var oldClip = g.Save();
            if (_shape == "Круг")
            {
                using var region = new Region(circle);
                g.ExcludeClip(region);
            }
            else g.ExcludeClip(_selection);
            g.FillRectangle(shade, ClientRectangle);
            g.Restore(oldClip);
        }
        var state = g.Save();
        if (_shape == "Круг") g.SetClip(circle); else g.SetClip(_selection);
        foreach (var mark in _marks) DrawMark(g, mark);
        if (_copyRegion is Rectangle selectedCopyRegion && selectedCopyRegion.Width > 0 && selectedCopyRegion.Height > 0)
        {
            using var highlight = new SolidBrush(Color.FromArgb(38, Color.DeepSkyBlue));
            using var dashed = new Pen(Color.DeepSkyBlue, 2) { DashStyle = DashStyle.Dash };
            g.FillRectangle(highlight, selectedCopyRegion);
            g.DrawRectangle(dashed, selectedCopyRegion);
        }
        if (_pathPoints.Count > 0)
        {
            var preview = _pathPoints.Append(_pathHover).ToArray();
            if (preview.Length >= 2) DrawMark(g, new Mark(_pathTool, _pathColor, _pathWidth, preview));
        }
        if (_drag == DragMode.Draw && _drawing.Count >= 2) DrawMark(g, new Mark(_tool, _color, (float)_width.Value, _drawing.ToArray(), FillColor: CurrentFill, CornerRadius: (float)_cornerRadius.Value));
        g.Restore(state);
        DrawSelection(g);
        using var handles = new SolidBrush(CaptureOverlay.PartColor(_index + 1));
        using var border = new Pen(handles, 2);
        if (_shape == "Круг") g.DrawEllipse(border, _selection); else g.DrawRectangle(border, _selection);
        foreach (var point in Handles(_selection))
            g.FillRectangle(handles, point.X - 4, point.Y - 4, 8, 8);
        if (_guide.WidthPart != 0 || _guide.HeightPart != 0)
        {
            using var font = new Font(Font.FontFamily, 12, FontStyle.Bold);
            CaptureOverlay.DrawGuides(g, _guide, _fixedCorner, font, ClientSize);
        }
    }

    private static IEnumerable<Point> Handles(Rectangle r) =>
        [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Left, r.Bottom), new(r.Right, r.Bottom),
         new(r.Left + r.Width / 2, r.Top), new(r.Left + r.Width / 2, r.Bottom),
         new(r.Left, r.Top + r.Height / 2), new(r.Right, r.Top + r.Height / 2)];

    private static void DrawMark(Graphics g, Mark mark)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(mark.Color, mark.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var first = mark.Points[0];
        if (mark.Tool == DrawingTool.Text)
        {
            DrawCaption(g, mark);
            return;
        }
        if (mark.Points.Length < 2) return;
        var last = mark.Points[^1];
        var bounds = Rectangle.FromLTRB(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Max(first.X, last.X), Math.Max(first.Y, last.Y));
        if (mark.Picture is Bitmap picture)
        {
            if (bounds.Size == picture.Size) g.DrawImageUnscaled(picture, bounds.Location);
            else if (bounds.Width > 0 && bounds.Height > 0) g.DrawImage(picture, bounds);
            return;
        }
        if (StyledArrow(mark.Tool)) { DrawArrowDesign(g, mark); return; }
        using var fill = new SolidBrush(mark.FillColor);
        switch (mark.Tool)
        {
            case DrawingTool.Pen: g.DrawLines(pen, mark.Points); break;
            case DrawingTool.Line: g.DrawLine(pen, first, last); break;
            case DrawingTool.Arrow:
                using (var cap = new AdjustableArrowCap(4, 5, true)) { pen.CustomEndCap = cap; g.DrawLine(pen, first, last); }
                break;
            case DrawingTool.DoubleArrow:
                using (var cap = new AdjustableArrowCap(4, 5, true)) { pen.CustomStartCap = cap; pen.CustomEndCap = cap; g.DrawLine(pen, first, last); }
                break;
            case DrawingTool.Rectangle:
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    using var path = ShapePath(mark.Tool, bounds, mark.CornerRadius);
                    g.FillPath(fill, path); g.DrawPath(pen, path);
                }
                break;
            case DrawingTool.Ellipse:
                if (bounds.Width > 0 && bounds.Height > 0) { g.FillEllipse(fill, bounds); g.DrawEllipse(pen, bounds); }
                break;
            case DrawingTool.Polyline: g.DrawLines(pen, mark.Points); break;
            case DrawingTool.Curve:
                if (mark.Points.Length >= 3) g.DrawCurve(pen, mark.Points);
                else g.DrawLines(pen, mark.Points);
                break;
            case DrawingTool.PolylineArrow:
            case DrawingTool.CurveArrow:
                using (var cap = new AdjustableArrowCap(4, 5, true))
                {
                    pen.CustomEndCap = cap;
                    if (mark.Tool == DrawingTool.CurveArrow && mark.Points.Length >= 3) g.DrawCurve(pen, mark.Points);
                    else g.DrawLines(pen, mark.Points);
                }
                break;
            case var design when ExtraShape(design):
            case DrawingTool.Star:
            case DrawingTool.Heart:
            case DrawingTool.Triangle:
            case DrawingTool.Diamond:
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    using var path = ShapePath(mark.Tool, bounds, mark.CornerRadius);
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
                break;
        }
    }

    internal static GraphicsPath ShapePath(DrawingTool tool, Rectangle r, float cornerRadius = 0)
    {
        var path = new GraphicsPath();
        float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
        if (ExtraShape(tool)) AddDesign(path, tool, r, cornerRadius);
        else if (tool == DrawingTool.Star)
        {
            var points = new PointF[10];
            for (int i = 0; i < points.Length; i++)
            {
                double angle = -Math.PI / 2 + i * Math.PI / 5;
                float radius = i % 2 == 0 ? 1f : 0.4f;
                points[i] = new PointF(cx + (float)Math.Cos(angle) * r.Width / 2 * radius,
                    cy + (float)Math.Sin(angle) * r.Height / 2 * radius);
            }
            AddRoundedPolygon(path, points, cornerRadius);
        }
        else if (tool == DrawingTool.Heart)
        {
            PointF top = new(cx, r.Top + r.Height * .25f), bottom = new(cx, r.Bottom);
            PointF[] left = [top, new(r.Left + r.Width * .05f, r.Top - r.Height * .15f),
                new(r.Left - r.Width * .15f, r.Top + r.Height * .5f), bottom];
            PointF[] right = [bottom, new(r.Right + r.Width * .15f, r.Top + r.Height * .5f),
                new(r.Right - r.Width * .05f, r.Top - r.Height * .15f), top];
            if (cornerRadius <= 0)
            {
                path.AddBezier(left[0], left[1], left[2], left[3]);
                path.AddBezier(right[0], right[1], right[2], right[3]);
            }
            else
            {
                var t = Math.Clamp(cornerRadius / Math.Max(1f, Math.Min(r.Width, r.Height)), 0, .24f);
                var l = SliceBezier(left, t, 1 - t); var rr = SliceBezier(right, t, 1 - t);
                path.AddBezier(l[0], l[1], l[2], l[3]);
                AddQuadratic(path, l[3], bottom, rr[0]);
                path.AddBezier(rr[0], rr[1], rr[2], rr[3]);
                AddQuadratic(path, rr[3], top, l[0]);
            }
            path.CloseFigure();
        }
        else if (tool == DrawingTool.Triangle)
            AddRoundedPolygon(path, [new PointF(cx, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom)], cornerRadius);
        else if (tool == DrawingTool.Rectangle)
            AddRoundedPolygon(path, [new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom)], cornerRadius);
        else
            AddRoundedPolygon(path, [new PointF(cx, r.Top), new PointF(r.Right, cy), new PointF(cx, r.Bottom), new PointF(r.Left, cy)], cornerRadius);
        return path;
    }

    private static PointF Lerp(PointF a, PointF b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    private static void AddQuadratic(GraphicsPath path, PointF start, PointF control, PointF end) =>
        path.AddBezier(start, Lerp(start, control, 2f / 3), Lerp(end, control, 2f / 3), end);
    private static void AddRoundedPolygon(GraphicsPath path, PointF[] points, float radius)
    {
        if (radius <= 0) { path.AddPolygon(points); return; }
        var entries = new PointF[points.Length]; var exits = new PointF[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var vertex = points[i]; var before = points[(i + points.Length - 1) % points.Length]; var after = points[(i + 1) % points.Length];
            float beforeLength = MathF.Sqrt(MathF.Pow(before.X - vertex.X, 2) + MathF.Pow(before.Y - vertex.Y, 2));
            float afterLength = MathF.Sqrt(MathF.Pow(after.X - vertex.X, 2) + MathF.Pow(after.Y - vertex.Y, 2));
            entries[i] = Lerp(vertex, before, Math.Min(.45f, radius / Math.Max(1, beforeLength)));
            exits[i] = Lerp(vertex, after, Math.Min(.45f, radius / Math.Max(1, afterLength)));
        }
        path.StartFigure();
        for (var i = 0; i < points.Length; i++)
        {
            if (i > 0) path.AddLine(exits[i - 1], entries[i]);
            AddQuadratic(path, entries[i], points[i], exits[i]);
        }
        path.AddLine(exits[^1], entries[0]); path.CloseFigure();
    }
    private static PointF[] SliceBezier(PointF[] p, float start, float end)
    {
        static (PointF[] Left, PointF[] Right) Split(PointF[] c, float t)
        {
            var a = Lerp(c[0], c[1], t); var b = Lerp(c[1], c[2], t); var d = Lerp(c[2], c[3], t);
            var e = Lerp(a, b, t); var f = Lerp(b, d, t); var m = Lerp(e, f, t);
            return ([c[0], a, e, m], [m, f, d, c[3]]);
        }
        var left = Split(p, end).Left;
        return Split(left, end == 0 ? 0 : start / end).Right;
    }

    internal bool CopyCurrentImage()
    {
        try
        {
            CommitInlineText();
            FinishPath();
            using var image = _copyRegion is null ? RenderImage() : RenderPart(Active);
            if (_copyRegion is Rectangle region)
            {
                var crop = Rectangle.Intersect(new Rectangle(region.X - _selection.X, region.Y - _selection.Y, region.Width, region.Height), new Rectangle(Point.Empty, image.Size));
                if (crop.Width < 1 || crop.Height < 1) throw new InvalidOperationException();
                using var selected = image.Clone(crop, PixelFormat.Format32bppArgb);
                ClipboardWriter(selected);
            }
            else ClipboardWriter(image);
            return true;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            MessageBox.Show(this, L("Не удалось скопировать изображение в буфер обмена.", "Could not copy the image to the clipboard."),
                L("Буфер обмена", "Clipboard"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    internal async Task<DialogResult> EditAsync()
    {
        while (true)
        {
            var result = ShowDialog();
            if (result != DialogResult.Yes) return result;
            using var prompt = new Form
            {
                Text = L("Прокрутите страницу или смените окно", "Scroll or switch windows"),
                TopMost = true, StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedToolWindow, ClientSize = new Size(390, 52)
            };
            var capture = new Button { Text = L("Выбрать следующий фрагмент", "Select next area"),
                Bounds = new Rectangle(8, 8, 248, 36), DialogResult = DialogResult.OK };
            var back = new Button { Text = L("Вернуться", "Back"),
                Bounds = new Rectangle(264, 8, 118, 36), DialogResult = DialogResult.Cancel };
            prompt.Controls.AddRange([capture, back]);
            prompt.AcceptButton = capture;
            prompt.CancelButton = back;
            if (prompt.ShowDialog() != DialogResult.OK) continue;
            await Task.Delay(180);
            try
            {
                if (SystemInformation.VirtualScreen != _desktop)
                    throw new InvalidOperationException(L("Изменились размеры рабочего стола.", "Desktop dimensions changed."));
                using var next = ScreenTools.Capture(_desktop);
                using var overlay = new CaptureOverlay(rectangleOnly: true, background: next,
                    previousSizes: _parts.Select(part => part.Area.Size).ToArray());
                if (overlay.ShowDialog() == DialogResult.OK) Append(next, overlay.SelectedArea);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    internal Rectangle OutputArea => new(new Point(_desktop.X + _parts[0].Area.X, _desktop.Y + _parts[0].Area.Y), CombinedSize);

    private Size CombinedSize => LayoutBounds(CurrentLayout()).Size;

    private static bool Fits(Size size) => (long)size.Width * size.Height <= 30_000_000 && size.Height <= 65535 && size.Width <= 65535;

    internal void Append(Bitmap next, Rectangle area)
    {
        if (next.Size != _desktop.Size || !_desktop.Contains(area) || area.Width < 5 || area.Height < 5)
            throw new ArgumentException(L("Недопустимая область снимка.", "Invalid screenshot area."));
        var bounds = LayoutBounds(CurrentLayout());
        if (!Fits(new Size(Math.Max(bounds.Width, area.Width), bounds.Height + area.Height)))
            throw new InvalidOperationException(L("Уменьшите фрагмент. Максимум 30 млн пикселей и 65 535 пикселей по каждой стороне.",
                "Reduce the selection. Maximum 30 million pixels and 65,535 pixels per side."));
        if ((long)next.Width * next.Height * (_parts.Count + 1) > 150_000_000)
            throw new InvalidOperationException(L("Достигнут предел памяти для фрагментов.", "Frame memory limit reached."));
        area.Offset(-_desktop.X, -_desktop.Y);
        _parts.Add(new Part((Bitmap)next.Clone(), area, "Прямоугольник"));
        _layout?.Add(new Layer(_parts.Count - 1, new Point(bounds.Left, bounds.Bottom)));
        SwitchPart(_parts.Count - 1);
    }

    private readonly ContextMenuStrip _partMenu = new();

    internal ContextMenuStrip PreparePartMenu()
    {
        while (_partMenu.Items.Count < _parts.Count)
        {
            int index = _partMenu.Items.Count;
            var swatch = new Bitmap(16, 16);
            using (var graphics = Graphics.FromImage(swatch))
            using (var brush = new SolidBrush(CaptureOverlay.PartColor(index + 1)))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.FillEllipse(brush, 1, 1, 13, 13);
                graphics.DrawEllipse(Pens.DimGray, 1, 1, 13, 13);
            }
            _icons.Add(swatch);
            _partMenu.Items.Add(new ToolStripMenuItem("", swatch, (_, _) => SwitchPart(index)));
        }
        for (int i = 0; i < _parts.Count; i++)
        {
            var item = (ToolStripMenuItem)_partMenu.Items[i];
            var area = _parts[i].Area;
            item.Text = $"{i + 1}   {area.Width} × {area.Height}";
            item.Checked = i == _index;
        }
        return _partMenu;
    }

    internal void SwitchPart(int index)
    {
        CommitInlineText();
        FinishPath();
        Deselect();
        _index = index;
        ClearCopyRegion();
        _tool = _marks.Count == 0 ? DrawingTool.Selection : DrawingTool.Objects;
        Cursor = _tool == DrawingTool.Selection ? Cursors.SizeAll : Cursors.Arrow;
        _navigate.BackColor = CaptureOverlay.PartColor(index + 1);
        _navigate.ForeColor = CaptureOverlay.PartInk(_navigate.BackColor);
        _navigate.Text = $"{index + 1} / {_parts.Count} ▾";
        _navigate.Visible = _preview.Visible = _parts.Count > 1;
        UpdateToolButtons();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        PositionToolbars();
    }

    internal Bitmap RenderImage()
    {
        if (_parts.Count == 1) return RenderPart(Active);
        var layout = CurrentLayout();
        var bounds = LayoutBounds(layout);
        var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(image);
            g.Clear(Color.Transparent);
            foreach (var layer in layout)
            {
                using var frame = RenderPart(_parts[layer.Index]);
                g.DrawImageUnscaled(frame, layer.At.X - bounds.Left, layer.At.Y - bounds.Top);
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    private static Bitmap RenderPart(Part part)
    {
        if ((long)part.Area.Width * part.Area.Height > 30_000_000)
            throw new InvalidOperationException(L("Область снимка слишком велика (максимум 30 млн пикселей).", "The screenshot area is too large (30 million pixels maximum)."));
        var result = new Bitmap(part.Area.Width, part.Area.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(result);
            graphics.Clear(Color.Transparent);
            if (part.Shape == "Круг")
            {
                using var path = new GraphicsPath();
                path.AddEllipse(0, 0, result.Width - 1, result.Height - 1);
                graphics.SetClip(path);
            }
            graphics.DrawImage(part.Background, new Rectangle(0, 0, result.Width, result.Height), part.Area, GraphicsUnit.Pixel);
            graphics.TranslateTransform(-part.Area.X, -part.Area.Y);
            foreach (var mark in part.Marks) DrawMark(graphics, mark);
            return result;
        }
        catch { result.Dispose(); throw; }
    }
}

