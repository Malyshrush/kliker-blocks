using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace KlikerBlocks;

internal sealed class ScreenNoteForm : Form
{
    internal sealed class NoteData
    {
        public string Text { get; set; } = "";
        public string RichText { get; set; } = "";
        public float ImageZoom { get; set; } = 1f;
        public float ImageOffsetX { get; set; }
        public float ImageOffsetY { get; set; }
        public string ImageBase64 { get; set; } = "";
        public bool TextVisible { get; set; } = true;
        public bool ImageVisible { get; set; } = true;
        public bool PreserveImageAspect { get; set; }
        public double SplitRatio { get; set; } = 0.55;
        public int? X { get; set; }
        public int? Y { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public List<NoteStroke> Strokes { get; set; } = [];
        public int WindowOpacityPercent { get; set; } = 100;
        public int BackgroundOpacityPercent { get; set; } = 100;
        public int BorderOpacityPercent { get; set; } = 100;
        public int BorderWidth { get; set; } = 1;
        public string BackgroundColor { get; set; } = NoteRenderer.DefaultBackgroundColor;
        public string BorderColor { get; set; } = NoteRenderer.DefaultBorderColor;
        public string LayerMode { get; set; } = NoteRenderer.FrontLayer;
        public bool ClickThrough { get; set; }
        public string PenColor { get; set; } = NoteRenderer.DefaultPenColor;
        public int PenWidth { get; set; } = NoteRenderer.DefaultPenWidth;
        public int EdgeTransparencyPercent { get; set; }
        public int CornerTopLeft { get; set; } = NoteRenderer.DefaultCornerRadius;
        public int CornerTopRight { get; set; } = NoteRenderer.DefaultCornerRadius;
        public int CornerBottomRight { get; set; } = NoteRenderer.DefaultCornerRadius;
        public int CornerBottomLeft { get; set; } = NoteRenderer.DefaultCornerRadius;
    }

    private const int EmGetCharFormat = 0x043A;
    private const uint CfeBold = 0x00000001;
    private const uint CfeItalic = 0x00000002;
    private const uint CfeUnderline = 0x00000004;
    private const uint CfeStrikeout = 0x00000008;
    private const uint CfeAutoColor = 0x40000000;
    private static readonly Lazy<string[]> FontFamilies = new(() =>
    {
        using var installed = new InstalledFontCollection();
        return installed.Families.Select(family => family.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    });
    private static readonly string[] FontSizes =
    [
        "6", "7", "8", "9", "10", "11", "12", "13", "14", "16", "18", "20", "22", "24", "28", "32", "36", "48", "72"
    ];
    private static string L(string ru, string en) => UiLanguage.Code == "ru" ? ru : en;
    private static readonly Color HeaderColor = Color.FromArgb(239, 243, 249);
    private static readonly Color FrameColor = Color.FromArgb(188, 201, 217);

    private readonly RichTextBox _text = new()
    {
        Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
        ScrollBars = RichTextBoxScrollBars.Vertical, AcceptsTab = true, BackColor = Color.White
    };
    private readonly NotePictureBox _picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.StretchImage };
    private readonly SplitContainer _split = new()
    {
        Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6, BackColor = FrameColor,
        Panel1MinSize = 40, Panel2MinSize = 40
    };
    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 94, BackColor = HeaderColor };
    private readonly Panel _titleBar = new() { Height = 34, BackColor = HeaderColor };
    private readonly ToolStrip _inkTools;
    private readonly ToolStrip _textTools;
    private readonly Label _caption = new()
    {
        Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(9, 0, 0, 0), Cursor = Cursors.SizeAll,
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = Color.FromArgb(35, 50, 70)
    };
    private readonly Button _overlayButton;
    private readonly ToolStripButton _saveButton, _deleteButton, _pointerButton, _penButton, _eraserButton;
    private readonly ToolStripButton _penColorButton, _undoButton, _redoButton, _clearButton;
    private readonly ToolStripButton _boldButton, _italicButton, _underlineButton, _textColorButton;
    private readonly ToolStripButton _addTextButton, _removeTextButton, _addImageButton, _removeImageButton;
    private readonly ToolStripButton _fitButton, _markIconsButton;
    private readonly ToolStripComboBox _penWidthBox, _fontBox, _sizeBox;
    private readonly ToolTip _tips = new();
    private readonly ContextMenuStrip _pictureMenu = new();
    private bool _textEnabled = true;
    private bool _imageEnabled;
    private Rectangle _boundsBeforeMove;
    private bool _applyingSections;
    private bool _splitterDragging;
    private double _splitRatio = 0.55;
    private string? _path;
    private readonly string _folder;
    private bool _dirty;
    private string? _savedState;
    private List<NoteStroke> _strokes = [];
    private readonly List<List<NoteStroke>> _strokeUndo = [];
    private readonly List<List<NoteStroke>> _strokeRedo = [];
    private List<NoteStroke>? _inkBeforeGesture;
    private NoteStroke? _activeStroke;
    private bool _inkGestureChanged;
    private PointF? _lastInkPoint;
    private NoteInkTool _inkTool = NoteInkTool.Pointer;
    private Color _penColor = NoteRenderer.ParseColor(NoteRenderer.DefaultPenColor, Color.FromArgb(229, 72, 77));
    private int _penWidth = NoteRenderer.DefaultPenWidth;
    private int _windowOpacity = 100;
    private int _backgroundOpacity = 100;
    private int _borderOpacity = 100;
    private int _borderWidth = 1;
    private int _edgeTransparency;
    private int _cornerTopLeft = NoteRenderer.DefaultCornerRadius;
    private int _cornerTopRight = NoteRenderer.DefaultCornerRadius;
    private int _cornerBottomRight = NoteRenderer.DefaultCornerRadius;
    private int _cornerBottomLeft = NoteRenderer.DefaultCornerRadius;
    private Color _backgroundColor = Color.White;
    private Color _borderColor = Color.FromArgb(174, 187, 208);
    private string _layerMode = NoteRenderer.FrontLayer;
    private bool _clickThrough = true;
    private bool _syncingTools;
    private bool _capturingRuns;
    private NoteInkOverlayForm? _inkOverlay;
    private NotePresentationForm? _presentation;

    internal string? SavedPath => _path;
    internal string NoteId = "";
    internal int WindowOpacityPercent => _windowOpacity;
    internal int BackgroundOpacityPercent => _backgroundOpacity;
    internal int BorderOpacityPercent => _borderOpacity;
    internal int BorderWidth => _borderWidth;
    internal int EdgeTransparencyPercent => _edgeTransparency;
    internal int CornerTopLeft => _cornerTopLeft;
    internal int CornerTopRight => _cornerTopRight;
    internal int CornerBottomRight => _cornerBottomRight;
    internal int CornerBottomLeft => _cornerBottomLeft;
    internal Color BackgroundColor => _backgroundColor;
    internal Color BorderColor => _borderColor;
    internal string LayerMode => _layerMode;
    internal bool ClickThroughOverlay => _clickThrough;
    internal Color PenColor => _penColor;
    internal int PenWidth => _penWidth;
    internal NoteInkTool CurrentInkTool => _inkTool;
    internal Rectangle ContentRectInClient => _split.Bounds;
    internal IReadOnlyList<NoteStroke> StrokesSnapshot => _strokes;
    internal int StrokeCount => _strokes.Count;
    internal bool CanUndoInk => _strokeUndo.Count > 0;
    internal bool CanRedoInk => _strokeRedo.Count > 0;
    internal bool OverlayActive => _presentation is { IsDisposed: false };
    internal string GetNoteText() => _text.Text;

    internal void RefreshTitle()
    {
        Text = (_path is null ? L("Заметка", "Note") : Path.GetFileNameWithoutExtension(_path)) +
            (NoteId.Length == 0 ? "" : " [" + NoteId + "]");
        _caption.Text = Text;
        if (_path is not null) _tips.SetToolTip(_caption, _path);
    }

    internal ScreenNoteForm(string text = "", string imagePath = "", string? folder = null)
    {
        _folder = folder ?? ProjectCompatibility.UserProjectDirectory;
        SuspendLayout();
        Text = L("Заметка — Kliker Blocks", "Note — Kliker Blocks");
        Width = 680; Height = 500; MinimumSize = new Size(270, 200);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        Padding = new Padding(6); BackColor = FrameColor;
        TopMost = true; ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9f);

        _saveButton = ToolButton("💾", L("Сохранить заметку (Ctrl+S)", "Save note (Ctrl+S)"), (_, _) => SaveNote());
        _deleteButton = ToolButton("🗑", L("Удалить заметку", "Delete note"), (_, _) => DeleteNote());
        _pointerButton = ToolButton("✥ Указатель", L(
            "Указатель: редактировать текст и изображение", "Pointer: edit text and image"),
            (_, _) => SetInkTool(NoteInkTool.Pointer));
        _penButton = ToolButton("✏ Карандаш", L("Карандаш: рисовать поверх заметки", "Pen: draw over the note"),
            (_, _) => SetInkTool(NoteInkTool.Pen));
        _eraserButton = ToolButton("⌫ Ластик", L(
            "Ластик: убрать штрих под курсором", "Eraser: remove the stroke under the cursor"),
            (_, _) => SetInkTool(NoteInkTool.Eraser));
        _penColorButton = ToolButton("●", L("Цвет карандаша", "Pen color"), (_, _) => ChoosePenColor());
        _penColorButton.AutoSize = false; _penColorButton.Width = 26; _penColorButton.Font = new Font("Segoe UI", 12f);
        _penColorButton.ForeColor = _penColor;
        _penWidthBox = new ToolStripComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 42,
            ToolTipText = L("Толщина карандаша, px", "Pen width, px")
        };
        foreach (var width in new[] { "1", "2", "3", "4", "6", "8", "12", "16", "24" }) _penWidthBox.Items.Add(width);
        _penWidthBox.SelectedItem = _penWidth.ToString(CultureInfo.InvariantCulture);
        _penWidthBox.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingTools) return;
            if (int.TryParse(_penWidthBox.SelectedItem?.ToString(), out var width))
            {
                _penWidth = Math.Clamp(width, 1, 48);
                _dirty = true;
            }
        };
        _undoButton = ToolButton("↶", L("Отменить последний штрих", "Undo last stroke"), (_, _) => UndoInk());
        _redoButton = ToolButton("↷", L("Повторить отменённый штрих", "Redo stroke"), (_, _) => RedoInk());
        _clearButton = ToolButton(L("Очистить", "Clear"), L("Удалить весь рисунок заметки", "Remove all ink from the note"),
            (_, _) => ClearInk());
        _boldButton = ToolButton("B", L("Жирный текст (выделение)", "Bold text (selection)"),
            (_, _) => ToggleTextStyle(FontStyle.Bold));
        _italicButton = ToolButton("I", L("Курсив текста (выделение)", "Italic text (selection)"),
            (_, _) => ToggleTextStyle(FontStyle.Italic));
        _underlineButton = ToolButton("U", L("Подчёркнутый текст (выделение)", "Underline text (selection)"),
            (_, _) => ToggleTextStyle(FontStyle.Underline));
        _boldButton.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        _italicButton.Font = new Font("Segoe UI", 9f, FontStyle.Italic);
        _underlineButton.Font = new Font("Segoe UI", 9f, FontStyle.Underline);
        _textColorButton = ToolButton("A", L("Цвет текста (выделение)", "Text color (selection)"),
            (_, _) => ChooseTextColor());
        _textColorButton.AutoSize = false; _textColorButton.Width = 26;
        _textColorButton.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        _fontBox = new ToolStripComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 128,
            ToolTipText = L("Шрифт выделенного текста", "Font of selected text")
        };
        foreach (var family in FontFamilies.Value) _fontBox.Items.Add(family);
        _sizeBox = new ToolStripComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 46,
            ToolTipText = L("Размер выделенного текста, пт", "Font size of selected text, pt")
        };
        foreach (var size in FontSizes) _sizeBox.Items.Add(size);
        _fontBox.SelectedIndexChanged += (_, _) => ApplyFontFromToolbar();
        _sizeBox.SelectedIndexChanged += (_, _) => ApplyFontFromToolbar();
        _addTextButton = ToolButton("📝+", L("Добавить текстовую часть", "Add text section"),
            (_, _) => { _textEnabled = true; UpdateSections(); _dirty = true; _text.Focus(); });
        _removeTextButton = ToolButton("📝−", L("Удалить текстовую часть", "Remove text section"), (_, _) =>
        {
            if (!_textEnabled) return;
            if (_text.TextLength > 0 && MessageBox.Show(this, L("Удалить текст из заметки?", "Remove the note text?"),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RemoveTextSection();
        });
        _addImageButton = ToolButton("🖼+", L("Добавить изображение", "Add image"), (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Filter = L("Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
                    "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif")
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { SetImage(dialog.FileName); _dirty = true; }
            catch (Exception error) { MessageBox.Show(this, error.Message); }
        });
        _removeImageButton = ToolButton("🖼−", L("Удалить изображение", "Remove image"), (_, _) =>
        {
            if (!_imageEnabled) return;
            if (MessageBox.Show(this, L("Удалить изображение из заметки?", "Remove the note image?"),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RemoveImage(); _dirty = true;
        });
        _fitButton = ToolButton("⤢", L("Вписать изображение с пропорциями или растянуть",
            "Fit image with its proportions or stretch it"), (_, _) =>
            SetImagePreserveAspect(_picture.SizeMode != PictureBoxSizeMode.Zoom));
        _markIconsButton = ToolButton("🖥", L("Обвести видимые значки рабочего стола в области заметки",
            "Outline desktop icons overlapping the note"), (_, _) => MarkDesktopIcons(announce: true));

        _overlayButton = new Button
        {
            Text = "◉ SkyNotes", Width = 102, Height = 28, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(225, 235, 249), ForeColor = Color.FromArgb(31, 58, 92),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Margin = new Padding(1), TabStop = true,
            AccessibleName = L("Открыть прозрачную разметку SkyNotes", "Open the transparent SkyNotes overlay")
        };
        _overlayButton.FlatAppearance.BorderColor = Color.FromArgb(165, 183, 206);
        _tips.SetToolTip(_overlayButton, L(
            "Скрыть редактор и показать прозрачную разметку SkyNotes", "Hide the editor and show the transparent SkyNotes overlay"));
        _overlayButton.Click += (_, _) => EnterOverlay();
        var settingsButton = IconButton("⚙", L("Оформление SkyNotes: прозрачность, рамка и слой",
            "SkyNotes appearance: opacity, border and layer"));
        settingsButton.Click += (_, _) => OpenAppearanceDialog();
        var minimize = IconButton("−", L("Свернуть", "Minimize"));
        var maximize = IconButton("□", L("Развернуть или восстановить размер", "Maximize or restore size"));
        var close = IconButton("✕", L("Закрыть заметку", "Close note"));
        minimize.Click += (_, _) => MinimizeNote();
        maximize.Click += (_, _) => WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal : FormWindowState.Maximized;
        close.Click += (_, _) => CloseNote();

        var windowButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, Width = 238, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 2, 0, 0)
        };
        windowButtons.Controls.AddRange([_overlayButton, settingsButton, minimize, maximize, close]);
        _titleBar.Controls.Add(_caption);
        _titleBar.Controls.Add(windowButtons);
        _titleBar.MouseDown += StartDrag;
        _caption.MouseDown += StartDrag;

        _inkTools = CreateToolbar();
        _inkTools.Items.AddRange(new ToolStripItem[]
        {
            _saveButton, _deleteButton, new ToolStripSeparator(),
            _pointerButton, _penButton, _eraserButton,
            _penColorButton, _penWidthBox, new ToolStripSeparator(),
            _undoButton, _redoButton, _clearButton
        });
        _textTools = CreateToolbar();
        _textTools.Items.AddRange(new ToolStripItem[]
        {
            _fontBox, _sizeBox, new ToolStripSeparator(),
            _boldButton, _italicButton, _underlineButton, _textColorButton, new ToolStripSeparator(),
            _addTextButton, _removeTextButton, _addImageButton, _removeImageButton, _fitButton,
            new ToolStripSeparator(), _markIconsButton
        });
        _header.Controls.Add(_titleBar);
        _header.Controls.Add(_inkTools);
        _header.Controls.Add(_textTools);
        void LayoutHeader()
        {
            var width = _header.ClientSize.Width;
            _titleBar.SetBounds(0, 0, width, 34);
            _inkTools.SetBounds(0, 34, width, 30);
            _textTools.SetBounds(0, 64, width, 30);
        }
        _header.Resize += (_, _) => LayoutHeader();
        LayoutHeader();

        _split.Panel1.BackColor = Color.White; _split.Panel2.BackColor = Color.White;
        _split.Panel1.Controls.Add(_text); _split.Panel2.Controls.Add(_picture);
        Controls.Add(_split); Controls.Add(_header);
        _picture.ViewChanged += (_, _) => _dirty = true;
        _tips.SetToolTip(_picture, L("Ctrl + плюс/минус — масштаб; перетаскивание — положение изображения",
            "Ctrl + plus/minus zooms; drag to position the image"));
        _pictureMenu.Items.Add(L("Сбросить масштаб и положение", "Reset zoom and position"), null,
            (_, _) => { _picture.SetView(1f, 0f, 0f); _dirty = true; });
        _picture.ContextMenuStrip = _pictureMenu;

        var resizeGrip = new Label
        {
            Text = "◢", AutoSize = false, Width = 18, Height = 18,
            Location = new Point(ClientSize.Width - 18, ClientSize.Height - 18),
            Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
            BackColor = Color.FromArgb(225, 233, 243), ForeColor = Color.FromArgb(77, 100, 129),
            TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.SizeNWSE,
            AccessibleName = L("Изменить размер заметки", "Resize note")
        };
        _tips.SetToolTip(resizeGrip, L("Потяните, чтобы изменить размер заметки", "Drag to resize the note"));
        resizeGrip.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || WindowState != FormWindowState.Normal) return;
            ReleaseCapture(); SendMessage(Handle, 0x00A1, (IntPtr)17, IntPtr.Zero);
        };
        Controls.Add(resizeGrip); resizeGrip.BringToFront();

        _split.SplitterMoving += (_, _) => _splitterDragging = true;
        _split.SplitterMoved += (_, _) =>
        {
            if (_applyingSections || !_splitterDragging) return;
            _splitterDragging = false;
            if (_textEnabled && _imageEnabled && _split.Height > _split.SplitterWidth)
            {
                _splitRatio = (double)_split.SplitterDistance / (_split.Height - _split.SplitterWidth);
                _dirty = true;
            }
        };
        _text.TextChanged += (_, _) => { _dirty = true; };
        _text.SelectionChanged += (_, _) => { if (!_capturingRuns) UpdateTextToolUi(); };
        _text.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; SaveNote(); }
        };
        FormClosed += (_, _) =>
        {
            _pictureMenu.Dispose();
            _tips.Dispose();
            _inkOverlay?.Dispose();
            _presentation?.Dispose();
        };

        _text.Text = text;
        if (!string.IsNullOrEmpty(imagePath)) SetImage(imagePath);
        _textEnabled = text.Length > 0 || !_imageEnabled;
        UpdateSections();
        _dirty = text.Length > 0 || _picture.Image is not null;
        _text.Select(0, 0);
        UpdateInkToolUi();
        UpdateTextToolUi();
        ApplyFormAppearance();
        Move += (_, _) => SyncInkOverlay();
        Resize += (_, _) => SyncInkOverlay();
        VisibleChanged += (_, _) => SyncInkOverlay();
        FormClosing += (_, e) =>
        {
            if (_presentation is not null)
            {
                e.Cancel = true;
                ExitOverlay(_presentation);
                return;
            }
            if (!HasUnsavedChanges()) return;
            var answer = MessageBox.Show(this, L("Сохранить изменения заметки перед закрытием?",
                    "Save changes to the note before closing?"), Text, MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !SaveNote())) e.Cancel = true;
        };
        ResumeLayout(true);
    }

    private ToolStrip CreateToolbar() => new()
    {
        Dock = DockStyle.None, AutoSize = false, Height = 30, GripStyle = ToolStripGripStyle.Hidden, CanOverflow = true,
        BackColor = HeaderColor, Padding = new Padding(2, 2, 2, 2), RenderMode = ToolStripRenderMode.System,
        Visible = true
    };

    private ToolStripButton ToolButton(string text, string tip, EventHandler click)
    {
        var button = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text, AutoSize = true, CheckOnClick = false,
            ToolTipText = tip, AccessibleName = tip, Padding = new Padding(4, 0, 4, 0)
        };
        button.Click += click;
        return button;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _header.Visible = true;
        EnsureInkOverlay();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_imageEnabled && keyData is (Keys.Control | Keys.Oemplus) or (Keys.Control | Keys.Shift | Keys.Oemplus)
            or (Keys.Control | Keys.Add))
        {
            _picture.ZoomBy(1.2f); return true;
        }
        if (_imageEnabled && keyData is (Keys.Control | Keys.OemMinus) or (Keys.Control | Keys.Subtract))
        {
            _picture.ZoomBy(1f / 1.2f); return true;
        }
        if (keyData == (Keys.Control | Keys.S)) { SaveNote(); return true; }
        if (!_text.Focused && keyData == (Keys.Control | Keys.Z))
        {
            UndoInk(); return true;
        }
        if (!_text.Focused && keyData == (Keys.Control | Keys.Y))
        {
            RedoInk(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private Button IconButton(string icon, string description)
    {
        var button = new Button
        {
            Text = icon, Width = 28, Height = 30, Margin = new Padding(1), FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Emoji", 9f), AccessibleName = description, TabStop = true
        };
        _tips.SetToolTip(button, description);
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _tips.Dispose();
            var image = _picture.Image; _picture.Image = null; image?.Dispose();
            if (_presentation is not null && !_presentation.IsDisposed)
            {
                _presentation.Dispose();
                _presentation = null;
            }
            if (_inkOverlay is not null && !_inkOverlay.IsDisposed) _inkOverlay.Dispose();
        }
        base.Dispose(disposing);
    }

    internal bool HasTextSection() => _textEnabled;
    internal bool HasImageSection() => _imageEnabled;
    internal bool PreservesImageAspect() => _picture.SizeMode == PictureBoxSizeMode.Zoom;

    internal void SetImagePreserveAspect(bool preserve)
    {
        _picture.SizeMode = preserve ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.StretchImage;
        _dirty = true;
    }

    internal void RemoveTextSection()
    {
        _text.Clear(); _textEnabled = false; UpdateSections(); _dirty = true;
    }

    internal void SetPlacement(int? x, int? y, int? width, int? height)
    {
        var before = Bounds;
        if (x.HasValue || y.HasValue)
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(x ?? Left, y ?? Top);
        }
        if (width.HasValue || height.HasValue) Size = new Size(width ?? Width, height ?? Height);
        if (Bounds != before) _dirty = true;
        SyncInkOverlay();
    }

    internal void ApplyAppearance(int? windowOpacity = null, int? backgroundOpacity = null,
        int? borderOpacity = null, int? borderWidth = null, string backgroundHex = "", string borderHex = "",
        string layerMode = "Не менять", string clickThrough = "Не менять", string penColor = "", int? penWidth = null,
        int? edgeTransparency = null, int? cornerTopLeft = null, int? cornerTopRight = null,
        int? cornerBottomRight = null, int? cornerBottomLeft = null)
    {
        if (windowOpacity is < 15 or > 100)
            throw new ArgumentOutOfRangeException(nameof(windowOpacity), L("Непрозрачность окна: 15–100 %.",
                "Window opacity: 15–100%."));
        if (backgroundOpacity is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(backgroundOpacity), L("Непрозрачность фона: 0–100 %.",
                "Background opacity: 0–100%."));
        if (borderOpacity is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(borderOpacity), L("Непрозрачность рамки: 0–100 %.",
                "Border opacity: 0–100%."));
        if (borderWidth is < 0 or > 8)
            throw new ArgumentOutOfRangeException(nameof(borderWidth), L("Толщина рамки: 0–8 px.", "Border width: 0–8 px."));
        if (!string.IsNullOrWhiteSpace(backgroundHex) && !NoteRenderer.IsColor(backgroundHex.Trim()))
            throw new ArgumentException(L("Цвет фона задаётся как #RRGGBB.", "Background color must be #RRGGBB."));
        if (!string.IsNullOrWhiteSpace(borderHex) && !NoteRenderer.IsColor(borderHex.Trim()))
            throw new ArgumentException(L("Цвет рамки задаётся как #RRGGBB.", "Border color must be #RRGGBB."));
        if (layerMode is not ("Не менять" or NoteRenderer.FrontLayer or NoteRenderer.BehindLayer))
            throw new ArgumentException(L("Неизвестный слой заметки.", "Unknown note layer."));
        if (clickThrough is not ("Не менять" or "Нет" or "Да"))
            throw new ArgumentException(L("Неизвестный режим сквозных щелчков.", "Unknown click-through mode."));
        if (!string.IsNullOrWhiteSpace(penColor) && !NoteRenderer.IsColor(penColor.Trim()))
            throw new ArgumentException(L("Цвет карандаша задаётся как #RRGGBB.", "Pen color must be #RRGGBB."));
        if (penWidth is < 1 or > 48)
            throw new ArgumentOutOfRangeException(nameof(penWidth), L("Толщина карандаша: 1–48 px.", "Pen width: 1–48 px."));
        if (edgeTransparency is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(edgeTransparency), L("Прозрачность краёв: 0–100 %.",
                "Edge transparency: 0–100%."));
        if (cornerTopLeft is < 0 or > 1500 || cornerTopRight is < 0 or > 1500 ||
            cornerBottomRight is < 0 or > 1500 || cornerBottomLeft is < 0 or > 1500)
            throw new ArgumentOutOfRangeException(nameof(cornerTopLeft), L("Радиус угла: 0–1500 px.",
                "Corner radius: 0–1500 px."));

        var changed = false;
        if (windowOpacity.HasValue && _windowOpacity != windowOpacity.Value)
        { _windowOpacity = windowOpacity.Value; changed = true; }
        if (backgroundOpacity.HasValue && _backgroundOpacity != backgroundOpacity.Value)
        { _backgroundOpacity = backgroundOpacity.Value; changed = true; }
        if (borderOpacity.HasValue && _borderOpacity != borderOpacity.Value)
        { _borderOpacity = borderOpacity.Value; changed = true; }
        if (borderWidth.HasValue && _borderWidth != borderWidth.Value)
        { _borderWidth = borderWidth.Value; changed = true; }
        if (!string.IsNullOrWhiteSpace(backgroundHex))
        {
            var color = NoteRenderer.ParseColor(backgroundHex, _backgroundColor);
            if (color != _backgroundColor) { _backgroundColor = color; changed = true; }
        }
        if (!string.IsNullOrWhiteSpace(borderHex))
        {
            var color = NoteRenderer.ParseColor(borderHex, _borderColor);
            if (color != _borderColor) { _borderColor = color; changed = true; }
        }
        if (layerMode != "Не менять" && _layerMode != layerMode) { _layerMode = layerMode; changed = true; }
        if (clickThrough != "Не менять")
        {
            var value = clickThrough == "Да";
            if (_clickThrough != value) { _clickThrough = value; changed = true; }
        }
        if (!string.IsNullOrWhiteSpace(penColor))
        {
            var color = NoteRenderer.ParseColor(penColor, _penColor);
            if (color != _penColor) { _penColor = color; changed = true; }
        }
        if (penWidth.HasValue && _penWidth != penWidth.Value) { _penWidth = penWidth.Value; changed = true; }
        if (edgeTransparency.HasValue && _edgeTransparency != edgeTransparency.Value)
        { _edgeTransparency = edgeTransparency.Value; changed = true; }
        if (cornerTopLeft.HasValue && _cornerTopLeft != cornerTopLeft.Value)
        { _cornerTopLeft = cornerTopLeft.Value; changed = true; }
        if (cornerTopRight.HasValue && _cornerTopRight != cornerTopRight.Value)
        { _cornerTopRight = cornerTopRight.Value; changed = true; }
        if (cornerBottomRight.HasValue && _cornerBottomRight != cornerBottomRight.Value)
        { _cornerBottomRight = cornerBottomRight.Value; changed = true; }
        if (cornerBottomLeft.HasValue && _cornerBottomLeft != cornerBottomLeft.Value)
        { _cornerBottomLeft = cornerBottomLeft.Value; changed = true; }
        if (!changed) return;
        _dirty = true;
        ApplyFormAppearance();
        UpdateInkToolUi();
        _presentation?.SetAppearance(_windowOpacity, _layerMode, _clickThrough, _edgeTransparency,
            _cornerTopLeft, _cornerTopRight, _cornerBottomRight, _cornerBottomLeft);
        SyncInkOverlay();
    }

    private void ApplyFormAppearance()
    {
        Opacity = Math.Clamp(_windowOpacity, 15, 100) / 100d;
        TopMost = _layerMode == NoteRenderer.FrontLayer;
    }

    private void OpenAppearanceDialog()
    {
        using var dialog = new NoteAppearanceForm(this);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ApplyAppearance(dialog.WindowOpacityPercent, dialog.BackgroundOpacityPercent, dialog.BorderOpacityPercent,
                dialog.BorderWidth, NoteRenderer.ToHex(dialog.BackgroundColor), NoteRenderer.ToHex(dialog.BorderColor),
                dialog.LayerMode, dialog.ClickThroughOverlay ? "Да" : "Нет",
                edgeTransparency: dialog.EdgeTransparencyPercent, cornerTopLeft: dialog.CornerTopLeft,
                cornerTopRight: dialog.CornerTopRight, cornerBottomRight: dialog.CornerBottomRight,
                cornerBottomLeft: dialog.CornerBottomLeft);
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ChoosePenColor()
    {
        using var dialog = new ColorDialog { Color = _penColor, FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _penColor = dialog.Color;
        _penColorButton.ForeColor = _penColor;
        _dirty = true;
    }

    private void ChooseTextColor()
    {
        var initial = _text.SelectionColor.IsEmpty ? _text.ForeColor : _text.SelectionColor;
        using var dialog = new ColorDialog { Color = initial, FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _text.SelectionColor = dialog.Color;
        _dirty = true;
        UpdateTextToolUi();
        _text.Focus();
    }

    private void ApplyFontFromToolbar()
    {
        if (_syncingTools) return;
        var family = _fontBox.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(family)) return;
        if (!float.TryParse(_sizeBox.SelectedItem?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var size)) return;
        ApplyTextFont(family, size);
    }

    private void ApplyTextFont(string family, float size)
    {
        using var current = _text.SelectionFont;
        var style = current?.Style ?? _text.Font.Style;
        try
        {
            using var font = new Font(family, Math.Clamp(size, 4, 200), style);
            _text.SelectionFont = font;
            _dirty = true;
        }
        catch (ArgumentException) { }
        _text.Focus();
        UpdateTextToolUi();
    }

    private void ToggleTextStyle(FontStyle style)
    {
        var currentStyle = _text.SelectionFont?.Style ?? _text.Font.Style;
        var family = _text.SelectionFont?.FontFamily.Name ?? _text.Font.FontFamily.Name;
        var size = _text.SelectionFont?.Size ?? _text.Font.SizeInPoints;
        var toggled = currentStyle.HasFlag(style) ? currentStyle & ~style : currentStyle | style;
        try
        {
            using var font = new Font(family, size, toggled);
            _text.SelectionFont = font;
            _dirty = true;
        }
        catch (ArgumentException) { }
        _text.Focus();
        UpdateTextToolUi();
    }

    private void UpdateTextToolUi()
    {
        if (_syncingTools) return;
        _syncingTools = true;
        try
        {
            Font? selectionFont = _text.SelectionFont;
            try
            {
                var font = selectionFont ?? _text.Font;
                var family = font.FontFamily.Name;
                if (_fontBox.Items.Contains(family)) _fontBox.SelectedItem = family;
                var size = (int)Math.Round(font.SizeInPoints);
                var sizeText = size.ToString(CultureInfo.InvariantCulture);
                if (_sizeBox.Items.Contains(sizeText)) _sizeBox.SelectedItem = sizeText;
                _boldButton.Checked = selectionFont is not null && selectionFont.Style.HasFlag(FontStyle.Bold);
                _italicButton.Checked = selectionFont is not null && selectionFont.Style.HasFlag(FontStyle.Italic);
                _underlineButton.Checked = selectionFont is not null && selectionFont.Style.HasFlag(FontStyle.Underline);
            }
            finally { selectionFont?.Dispose(); }
            var color = _text.SelectionColor;
            _textColorButton.ForeColor = color.IsEmpty ? _text.ForeColor : color;
        }
        finally { _syncingTools = false; }
    }

    private void UpdateInkToolUi()
    {
        _syncingTools = true;
        try
        {
            _pointerButton.Checked = _inkTool == NoteInkTool.Pointer;
            _penButton.Checked = _inkTool == NoteInkTool.Pen;
            _eraserButton.Checked = _inkTool == NoteInkTool.Eraser;
            _penColorButton.ForeColor = _penColor;
            var widthText = _penWidth.ToString(CultureInfo.InvariantCulture);
            if (_penWidthBox.Items.Contains(widthText)) _penWidthBox.SelectedItem = widthText;
            _undoButton.Enabled = _strokeUndo.Count > 0;
            _redoButton.Enabled = _strokeRedo.Count > 0;
            _clearButton.Enabled = _strokes.Count > 0;
        }
        finally { _syncingTools = false; }
    }

    internal void SetInkTool(NoteInkTool tool)
    {
        if (_inkTool == tool) return;
        _inkTool = tool;
        UpdateInkToolUi();
        SyncInkOverlay();
        if (tool == NoteInkTool.Pointer) _text.Focus();
    }

    private void EnsureInkOverlay()
    {
        if (!IsHandleCreated || IsDisposed) return;
        if (_inkOverlay is null || _inkOverlay.IsDisposed)
        {
            _inkOverlay = new NoteInkOverlayForm(this);
            _inkOverlay.Show(this);
        }
        _inkOverlay.SyncBounds();
    }

    private void SyncInkOverlay()
    {
        if (_inkOverlay is null || _inkOverlay.IsDisposed) return;
        _inkOverlay.SyncBounds();
    }

    internal void InkPointerDown(PointF localPoint, Size contentSize)
    {
        if (contentSize.Width < 1 || contentSize.Height < 1) return;
        BeginInkGesture();
        if (_inkTool == NoteInkTool.Eraser)
        {
            EraseAt(localPoint, contentSize);
            return;
        }
        if (_inkTool != NoteInkTool.Pen) return;
        var normalized = Normalize(localPoint, contentSize);
        _activeStroke = new NoteStroke { Color = NoteRenderer.ToHex(_penColor), Width = _penWidth };
        _activeStroke.Points.Add(normalized.X); _activeStroke.Points.Add(normalized.Y);
        _lastInkPoint = normalized;
        _strokes.Add(_activeStroke);
        _inkGestureChanged = true;
        _dirty = true;
        _inkOverlay?.RefreshInk();
        UpdateInkToolUi();
    }

    internal void InkPointerMove(PointF localPoint, Size contentSize)
    {
        if (contentSize.Width < 1 || contentSize.Height < 1) return;
        if (_inkTool == NoteInkTool.Eraser) { EraseAt(localPoint, contentSize); return; }
        if (_inkTool != NoteInkTool.Pen || _activeStroke is null) return;
        var normalized = Normalize(localPoint, contentSize);
        if (_lastInkPoint is PointF previous)
        {
            var dx = (normalized.X - previous.X) * contentSize.Width;
            var dy = (normalized.Y - previous.Y) * contentSize.Height;
            if (dx * dx + dy * dy < 1.5f * 1.5f) return;
        }
        _activeStroke.Points.Add(normalized.X); _activeStroke.Points.Add(normalized.Y);
        if (_activeStroke.Points.Count > 20000) _activeStroke.Points.RemoveRange(19000, _activeStroke.Points.Count - 19000);
        _lastInkPoint = normalized;
        _inkGestureChanged = true;
        _dirty = true;
        _inkOverlay?.RefreshInk();
    }

    internal void InkPointerUp()
    {
        if (_inkTool == NoteInkTool.Eraser)
        {
            EndInkGesture();
            return;
        }
        if (_inkTool != NoteInkTool.Pen) { EndInkGesture(); return; }
        if (_activeStroke is { Points.Count: 2 })
        {
            // A click without movement still leaves a dot. Nothing else to do.
        }
        _activeStroke = null;
        _lastInkPoint = null;
        EndInkGesture();
    }

    private static PointF Normalize(PointF point, Size size) => new(
        Math.Clamp(point.X / Math.Max(1, size.Width), 0f, 1f),
        Math.Clamp(point.Y / Math.Max(1, size.Height), 0f, 1f));

    private void BeginInkGesture()
    {
        _inkBeforeGesture = NoteRenderer.CloneStrokes(_strokes);
        _inkGestureChanged = false;
    }

    private void EndInkGesture()
    {
        _activeStroke = null;
        _lastInkPoint = null;
        if (_inkBeforeGesture is not null && _inkGestureChanged)
        {
            _strokeUndo.Add(_inkBeforeGesture);
            _strokeRedo.Clear();
            if (_strokeUndo.Count > 100) _strokeUndo.RemoveAt(0);
            _dirty = true;
            UpdateInkToolUi();
            _inkOverlay?.RefreshInk();
        }
        _inkBeforeGesture = null;
        _inkGestureChanged = false;
    }

    private void EraseAt(PointF localPoint, Size contentSize)
    {
        var radius = Math.Max(8f, _penWidth * 2f);
        var removed = false;
        for (var index = _strokes.Count - 1; index >= 0; index--)
        {
            var stroke = _strokes[index];
            if (!StrokeTouched(stroke, localPoint, radius, contentSize)) continue;
            _strokes.RemoveAt(index);
            removed = true;
        }
        if (!removed) return;
        _inkGestureChanged = true;
        _dirty = true;
        _inkOverlay?.RefreshInk();
        UpdateInkToolUi();
    }

    private static bool StrokeTouched(NoteStroke stroke, PointF point, float radius, Size contentSize)
    {
        var points = stroke.Points;
        if (points.Count < 2) return false;
        var reach = radius + Math.Clamp(stroke.Width, 1, 48) / 2f;
        PointF? previous = null;
        for (var i = 0; i + 1 < points.Count; i += 2)
        {
            if (!float.IsFinite(points[i]) || !float.IsFinite(points[i + 1])) continue;
            var current = new PointF(point.X * 0 + points[i] * contentSize.Width,
                points[i + 1] * contentSize.Height);
            if (previous is PointF start)
            {
                if (DistanceToSegment(point, start, current) <= reach) return true;
            }
            else if (Distance(point, current) <= reach) return true;
            previous = current;
        }
        return false;
    }

    private static float Distance(PointF a, PointF b)
    {
        var dx = a.X - b.X; var dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float DistanceToSegment(PointF point, PointF a, PointF b)
    {
        var dx = b.X - a.X; var dy = b.Y - a.Y;
        if (Math.Abs(dx) < .001f && Math.Abs(dy) < .001f) return Distance(point, a);
        var t = ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / (dx * dx + dy * dy);
        t = Math.Clamp(t, 0f, 1f);
        return Distance(point, new PointF(a.X + t * dx, a.Y + t * dy));
    }

    internal void UndoInk()
    {
        if (_strokeUndo.Count == 0) return;
        _strokeRedo.Add(NoteRenderer.CloneStrokes(_strokes));
        _strokes = _strokeUndo[^1];
        _strokeUndo.RemoveAt(_strokeUndo.Count - 1);
        _dirty = true;
        UpdateInkToolUi();
        _inkOverlay?.RefreshInk();
    }

    internal void RedoInk()
    {
        if (_strokeRedo.Count == 0) return;
        _strokeUndo.Add(NoteRenderer.CloneStrokes(_strokes));
        _strokes = _strokeRedo[^1];
        _strokeRedo.RemoveAt(_strokeRedo.Count - 1);
        _dirty = true;
        UpdateInkToolUi();
        _inkOverlay?.RefreshInk();
    }

    internal void ClearInk()
    {
        if (_strokes.Count == 0) return;
        _strokeUndo.Add(NoteRenderer.CloneStrokes(_strokes));
        _strokeRedo.Clear();
        _strokes.Clear();
        _dirty = true;
        UpdateInkToolUi();
        _inkOverlay?.RefreshInk();
    }

    internal int MarkDesktopIcons(bool announce)
    {
        var content = ContentRectInClient;
        var screenArea = RectangleToScreen(content);
        IReadOnlyList<Rectangle> icons;
        try { icons = DesktopIconTools.FindIcons(screenArea); }
        catch (Exception error)
        {
            if (announce) MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else throw;
            return 0;
        }
        var marked = 0;
        var before = NoteRenderer.CloneStrokes(_strokes);
        foreach (var icon in icons)
        {
            var local = new Rectangle(icon.X - screenArea.X, icon.Y - screenArea.Y, icon.Width, icon.Height);
            var visible = Rectangle.Intersect(local, new Rectangle(0, 0, content.Width, content.Height));
            if (visible.Width < 8 || visible.Height < 8) continue;
            var padding = 2;
            var left = Math.Clamp(visible.Left - padding, 0, content.Width - 1);
            var top = Math.Clamp(visible.Top - padding, 0, content.Height - 1);
            var right = Math.Clamp(visible.Right + padding, 1, content.Width);
            var bottom = Math.Clamp(visible.Bottom + padding, 1, content.Height);
            if (right <= left || bottom <= top) continue;
            var stroke = new NoteStroke { Color = NoteRenderer.ToHex(_penColor), Width = _penWidth };
            void Add(float x, float y)
            {
                stroke.Points.Add((float)x / content.Width);
                stroke.Points.Add((float)y / content.Height);
            }
            Add(left, top); Add(right, top); Add(right, bottom); Add(left, bottom); Add(left, top);
            _strokes.Add(stroke);
            marked++;
        }
        if (marked == 0)
        {
            if (announce) MessageBox.Show(this, L(
                    "В пределах заметки не найдено значков рабочего стола. Увеличьте окно или перетащите его на область со значками.",
                    "No desktop icons were found inside the note. Enlarge the window or move it over the icons."),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        _strokeUndo.Add(before);
        _strokeRedo.Clear();
        _dirty = true;
        UpdateInkToolUi();
        _inkOverlay?.RefreshInk();
        return marked;
    }

    internal void EnterOverlay()
    {
        if (OverlayActive) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        var bounds = Bounds;
        var model = CreateRenderModel();
        _inkOverlay?.Hide();
        Hide();
        var presentation = new NotePresentationForm(this, model, bounds, _layerMode, _clickThrough, _windowOpacity);
        _presentation = presentation;
        try { presentation.Show(); }
        catch
        {
            _presentation = null;
            presentation.Dispose();
            Show();
            SyncInkOverlay();
            throw;
        }
    }

    internal void ExitOverlay(NotePresentationForm? source = null)
    {
        if (_presentation is null || (source is not null && !ReferenceEquals(source, _presentation))) return;
        var presentation = _presentation;
        var bounds = presentation.Bounds;
        _presentation = null;
        try { if (!presentation.IsDisposed) presentation.Close(); }
        finally { presentation.Dispose(); }
        var target = new Rectangle(bounds.X, bounds.Y, Math.Max(MinimumSize.Width, bounds.Width),
            Math.Max(MinimumSize.Height, bounds.Height));
        if (Bounds != target)
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = target;
            _dirty = true;
        }
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        EnsureInkOverlay();
        SyncInkOverlay();
    }

    internal void RefreshPresentation()
    {
        if (!OverlayActive || _presentation is null) return;
        var bounds = _presentation.Bounds;
        var old = _presentation;
        _presentation = null;
        try { if (!old.IsDisposed) old.Close(); }
        finally { old.Dispose(); }
        var model = CreateRenderModel();
        var presentation = new NotePresentationForm(this, model, bounds, _layerMode, _clickThrough, _windowOpacity);
        _presentation = presentation;
        try { presentation.Show(); }
        catch
        {
            _presentation = null;
            presentation.Dispose();
            Show();
            SyncInkOverlay();
            throw;
        }
    }

    internal void MinimizeNote()
    {
        if (_presentation is not null) ExitOverlay(_presentation);
        WindowState = FormWindowState.Minimized;
    }

    internal void RestoreNote()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show(); Activate(); SyncInkOverlay();
    }

    internal void CloseNote()
    {
        if (_presentation is not null) ExitOverlay(_presentation);
        Close();
    }

    internal string AutoSavePath()
    {
        if (_path is not null) return _path;
        var directory = string.IsNullOrWhiteSpace(_folder) || !Path.IsPathFullyQualified(_folder)
            ? ProjectCompatibility.UserProjectDirectory : _folder;
        Directory.CreateDirectory(directory);
        var stem = "SkyNotes_" + DateTime.Now.ToString("ddMMyyyy_HHmm", CultureInfo.InvariantCulture);
        for (var suffix = 1; ; suffix++)
        {
            var path = Path.Combine(directory, stem + "_" + suffix.ToString(CultureInfo.InvariantCulture) + ".klnote");
            if (!File.Exists(path)) return path;
        }
    }

    internal bool AutoSaveAndClose()
    {
        if (IsDisposed) return true;
        var presentation = _presentation;
        if (presentation is not null)
        {
            var bounds = presentation.Bounds;
            var target = new Rectangle(bounds.X, bounds.Y, Math.Max(MinimumSize.Width, bounds.Width),
                Math.Max(MinimumSize.Height, bounds.Height));
            StartPosition = FormStartPosition.Manual;
            Bounds = target;
        }
        try { if (_dirty) SaveTo(AutoSavePath()); }
        catch (Exception error)
        {
            var owner = presentation is { IsDisposed: false } ? (IWin32Window)presentation : this;
            MessageBox.Show(owner, error.Message, L("Ошибка автосохранения SkyNotes", "SkyNotes autosave error"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (presentation is not null)
        {
            _presentation = null;
            try { if (!presentation.IsDisposed) presentation.Close(); }
            finally { presentation.Dispose(); }
        }
        _dirty = false;
        _inkOverlay?.Hide();
        Close();
        return true;
    }

    private NoteRenderModel CreateRenderModel() => new()
    {
        TextRuns = CaptureTextRuns(),
        TextVisible = _textEnabled,
        Image = _picture.Image is null ? null : new Bitmap(_picture.Image),
        ImageVisible = _imageEnabled && _picture.Image is not null,
        ImageZoom = _picture.ViewZoom,
        ImageOffsetX = _picture.ViewOffset.X,
        ImageOffsetY = _picture.ViewOffset.Y,
        PreserveImageAspect = _picture.SizeMode == PictureBoxSizeMode.Zoom,
        SplitRatio = _splitRatio,
        Strokes = NoteRenderer.CloneStrokes(_strokes),
        BackgroundColor = NoteRenderer.ToHex(_backgroundColor),
        BackgroundOpacityPercent = _backgroundOpacity,
        BorderColor = NoteRenderer.ToHex(_borderColor),
        BorderOpacityPercent = _borderOpacity,
        BorderWidth = _borderWidth,
        EdgeTransparencyPercent = _edgeTransparency,
        CornerRadiusTopLeft = _cornerTopLeft,
        CornerRadiusTopRight = _cornerTopRight,
        CornerRadiusBottomRight = _cornerBottomRight,
        CornerRadiusBottomLeft = _cornerBottomLeft
    };

    private List<NoteTextRun> CaptureTextRuns()
    {
        var runs = new List<NoteTextRun>();
        if (!_textEnabled) return runs;
        var value = _text.Text;
        if (value.Length == 0) return runs;
        _capturingRuns = true;
        var savedStart = _text.SelectionStart;
        var savedLength = _text.SelectionLength;
        try
        {
            var handle = _text.Handle;
            for (var index = 0; index < value.Length; index++)
            {
                _text.Select(index, 1);
                var format = new NativeCharFormat2W
                {
                    cbSize = Marshal.SizeOf<NativeCharFormat2W>(), FaceName = ""
                };
                SendMessage(handle, EmGetCharFormat, (IntPtr)1, ref format);
                var family = string.IsNullOrWhiteSpace(format.FaceName) ? _text.Font.FontFamily.Name : format.FaceName;
                var size = format.yHeight > 0 ? format.yHeight / 20f : _text.Font.SizeInPoints;
                var autoColor = (format.dwEffects & CfeAutoColor) != 0;
                var color = autoColor ? _text.ForeColor : Color.FromArgb(
                    format.crTextColor & 0xFF, (format.crTextColor >> 8) & 0xFF, (format.crTextColor >> 16) & 0xFF);
                var bold = (format.dwEffects & CfeBold) != 0;
                var italic = (format.dwEffects & CfeItalic) != 0;
                var underline = (format.dwEffects & CfeUnderline) != 0;
                var strikeout = (format.dwEffects & CfeStrikeout) != 0;
                var character = value[index].ToString();
                if (runs.Count > 0)
                {
                    var last = runs[^1];
                    if (last.FontFamily == family && Math.Abs(last.FontSize - size) < .01f &&
                        last.Bold == bold && last.Italic == italic && last.Underline == underline &&
                        last.Strikeout == strikeout && last.Color == NoteRenderer.ToHex(color))
                    {
                        last.Text += character;
                        continue;
                    }
                }
                runs.Add(new NoteTextRun
                {
                    Text = character, FontFamily = family, FontSize = size, Bold = bold, Italic = italic,
                    Underline = underline, Strikeout = strikeout, Color = NoteRenderer.ToHex(color)
                });
            }
        }
        finally
        {
            _text.Select(savedStart, savedLength);
            _capturingRuns = false;
        }
        return runs;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCharFormat2W
    {
        public int cbSize;
        public uint dwMask;
        public uint dwEffects;
        public int yHeight;
        public int yOffset;
        public int crTextColor;
        public byte bCharSet;
        public byte bPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
        public ushort wWeight;
        public short sSpacing;
        public int crBackColor;
        public int lcid;
        public uint dwReserved;
        public short sStyle;
        public ushort wKerning;
        public byte bUnderlineType;
        public byte bAnimation;
        public byte bRevAuthor;
        public byte bReserved1;
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, ref NativeCharFormat2W lParam);

    private void StartDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture(); SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0231) { _boundsBeforeMove = Bounds; }
        if (m.Msg == 0x0232)
        {
            if (Bounds != _boundsBeforeMove) _dirty = true;
        }
        base.WndProc(ref m);
        if (m.Msg != 0x0084 || WindowState != FormWindowState.Normal || m.Result != (IntPtr)1) return;
        var point = PointToClient(new Point(unchecked((short)(long)m.LParam),
            unchecked((short)((long)m.LParam >> 16))));
        const int edge = 6;
        var left = point.X < edge; var right = point.X >= Width - edge;
        var top = point.Y < edge; var bottom = point.Y >= Height - edge;
        if (top && left) m.Result = (IntPtr)13; else if (top && right) m.Result = (IntPtr)14;
        else if (bottom && left) m.Result = (IntPtr)16; else if (bottom && right) m.Result = (IntPtr)17;
        else if (left) m.Result = (IntPtr)10; else if (right) m.Result = (IntPtr)11;
        else if (top) m.Result = (IntPtr)12; else if (bottom) m.Result = (IntPtr)15;
    }

    internal void ApplySections(NoteRequest r)
    {
        if (r.TextVisible == "Не менять" && r.ImageVisible == "Не менять" && r.PreserveImageAspect == "Не менять" &&
            r.SplitPercent == null && r.ImageZoomPercent == null && r.ImageOffsetX == null && r.ImageOffsetY == null) return;
        if (r.TextVisible != "Не менять") _textEnabled = r.TextVisible == "Да";
        if (r.ImageVisible != "Не менять") _imageEnabled = r.ImageVisible == "Да" && _picture.Image != null;
        if (r.PreserveImageAspect != "Не менять") SetImagePreserveAspect(r.PreserveImageAspect == "Да");
        if (r.SplitPercent is int share) _splitRatio = share / 100.0;
        _picture.SetView(r.ImageZoomPercent / 100f ?? _picture.ViewZoom,
            r.ImageOffsetX ?? _picture.ViewOffset.X, r.ImageOffsetY ?? _picture.ViewOffset.Y);
        UpdateSections();
        _dirty = true;
    }

    private void UpdateSections()
    {
        _applyingSections = true;
        try
        {
            _split.Panel1Collapsed = false; _split.Panel2Collapsed = false;
            _text.Visible = _textEnabled;
            _picture.Visible = _imageEnabled;
            if (!_imageEnabled) _split.Panel2Collapsed = true;
            else if (!_textEnabled) _split.Panel1Collapsed = true;
            else if (_split.Height >= 100)
                _split.SplitterDistance = Math.Clamp((int)((_split.Height - _split.SplitterWidth) * _splitRatio),
                    40, _split.Height - _split.SplitterWidth - 40);
        }
        finally { _applyingSections = false; }
    }

    private void RemoveImage()
    {
        var previous = _picture.Image; _picture.Image = null; previous?.Dispose();
        _imageEnabled = false; UpdateSections();
    }

    private void SetImage(string path)
    {
        using var source = Image.FromFile(path);
        SetImage(source);
    }

    private void SetImage(Image source)
    {
        var replacement = new Bitmap(source);
        var previous = _picture.Image; _picture.Image = replacement; previous?.Dispose();
        _picture.SetView(1f, 0f, 0f);
        _imageEnabled = true; UpdateSections();
    }

    internal static ScreenNoteForm FromScreenshot(Bitmap image)
    {
        var note = new ScreenNoteForm();
        try
        {
            note._textEnabled = false;
            note.SetImage(image);
            note.SetImagePreserveAspect(true);
            return note;
        }
        catch
        {
            note.Dispose();
            throw;
        }
    }

    internal void SetContents(string mode, string content, string imageMode, string imagePath,
        string? textColor = null, string? fontFamily = null, int? fontSize = null, NoteRequest? style = null)
    {
        ValidateTextStyle(textColor, fontFamily, fontSize);
        if (imageMode == "Из файла") { SetImage(imagePath); _dirty = true; }
        else if (imageMode == "Убрать") { RemoveImage(); _dirty = true; }
        if (mode == "Заменить")
        {
            _textEnabled = true; _text.Text = content;
            ApplyStyleToRange(0, _text.TextLength, textColor, fontFamily, fontSize, style);
            UpdateSections(); _dirty = true;
        }
        else if (mode == "Добавить")
        {
            _textEnabled = true;
            var start = _text.TextLength;
            _text.AppendText(content);
            ApplyStyleToRange(start, content.Length, textColor, fontFamily, fontSize, style);
            UpdateSections(); _dirty = true;
        }
    }

    private static void ValidateTextStyle(string? color, string? family, int? size)
    {
        if (!string.IsNullOrWhiteSpace(color) && !NoteRenderer.IsColor(color.Trim()))
            throw new ArgumentException(L("Цвет текста задаётся как #RRGGBB.", "Text color must be #RRGGBB."));
        if (!string.IsNullOrWhiteSpace(family))
        {
            try { using var fontFamily = new FontFamily(family.Trim()); }
            catch (ArgumentException)
            {
                throw new ArgumentException(L("Шрифт не найден: ", "Font not found: ") + family.Trim());
            }
        }
        if (size is < 4 or > 200)
            throw new ArgumentOutOfRangeException(nameof(size), L("Размер текста: 4–200 пт.", "Text size: 4–200 pt."));
    }

    private void ApplyStyleToRange(int start, int length, string? color, string? family, int? size, NoteRequest? style)
    {
        bool changeStyle = style != null && (style.Bold != "Не менять" || style.Italic != "Не менять" ||
            style.Underline != "Не менять" || style.Strikeout != "Не менять");
        if (!changeStyle && string.IsNullOrWhiteSpace(color) && string.IsNullOrWhiteSpace(family) && !size.HasValue) return;
        var savedStart = _text.SelectionStart;
        var savedLength = _text.SelectionLength;
        _text.Select(Math.Clamp(start, 0, _text.TextLength), Math.Clamp(length, 0, _text.TextLength - start));
        using var current = _text.SelectionFont;
        var currentStyle = current?.Style ?? _text.Font.Style;
        if (changeStyle && style != null)
        {
            void Set(string value, FontStyle flag)
            {
                if (value == "Да") currentStyle |= flag;
                if (value == "Нет") currentStyle &= ~flag;
            }
            Set(style.Bold, FontStyle.Bold);
            Set(style.Italic, FontStyle.Italic);
            Set(style.Underline, FontStyle.Underline);
            Set(style.Strikeout, FontStyle.Strikeout);
        }
        if (changeStyle || !string.IsNullOrWhiteSpace(family) || size.HasValue)
        {
            var newFamily = string.IsNullOrWhiteSpace(family) ? current?.FontFamily.Name ?? _text.Font.FontFamily.Name : family.Trim();
            var newSize = size ?? current?.Size ?? _text.Font.SizeInPoints;
            using var font = new Font(newFamily, newSize, currentStyle);
            _text.SelectionFont = font;
        }
        if (!string.IsNullOrWhiteSpace(color)) _text.SelectionColor = NoteRenderer.ParseColor(color, Color.Black);
        if (start + length >= _text.TextLength && length > 0) _text.Select(_text.TextLength, 0);
        else _text.Select(savedStart, savedLength);
        _dirty = true;
    }

    internal void SaveTo(string path)
    {
        if (!Path.GetExtension(path).Equals(".klnote", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(L("Файл заметки должен иметь расширение .klnote.",
                "Note files must use the .klnote extension."));
        if (ScreenNoteManager.IsFileOpen(path, this))
            throw new InvalidOperationException(L("Этот файл уже открыт в другой заметке.",
                "This file is already open in another note."));
        var serialized = SerializeState();
        if (System.Text.Encoding.UTF8.GetByteCount(serialized) > 32 * 1024 * 1024)
            throw new InvalidOperationException(L("Заметка превышает 32 МиБ. Уменьшите изображение или текст.",
                "The note exceeds 32 MiB. Reduce the image or text."));
        var absolute = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(absolute)!, ".kliker-note-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temporary, serialized); File.Move(temporary, absolute, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        _path = absolute; _savedState = serialized; _dirty = false; RefreshTitle();
    }

    internal bool HasUnsavedChanges() => _savedState is null ? _dirty : SerializeState() != _savedState;

    private string SerializeState()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var data = new NoteData
        {
            Text = _text.Text, RichText = _text.Rtf ?? "", ImageZoom = _picture.ViewZoom,
            ImageOffsetX = _picture.ViewOffset.X, ImageOffsetY = _picture.ViewOffset.Y,
            TextVisible = _textEnabled, ImageVisible = _imageEnabled, SplitRatio = _splitRatio,
            PreserveImageAspect = _picture.SizeMode == PictureBoxSizeMode.Zoom,
            X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height,
            Strokes = NoteRenderer.CloneStrokes(_strokes),
            WindowOpacityPercent = _windowOpacity, BackgroundOpacityPercent = _backgroundOpacity,
            BorderOpacityPercent = _borderOpacity, BorderWidth = _borderWidth,
            EdgeTransparencyPercent = _edgeTransparency,
            CornerTopLeft = _cornerTopLeft, CornerTopRight = _cornerTopRight,
            CornerBottomRight = _cornerBottomRight, CornerBottomLeft = _cornerBottomLeft,
        BackgroundColor = NoteRenderer.ToHex(_backgroundColor), BorderColor = NoteRenderer.ToHex(_borderColor),
            LayerMode = _layerMode, ClickThrough = _clickThrough, PenColor = NoteRenderer.ToHex(_penColor),
            PenWidth = _penWidth
        };
        if (_picture.Image is not null)
        {
            using var bytes = new MemoryStream();
            _picture.Image.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
            data.ImageBase64 = Convert.ToBase64String(bytes.ToArray());
        }
        return JsonSerializer.Serialize(data);
    }

    internal static ScreenNoteForm LoadFrom(string path)
    {
        if (!Path.GetExtension(path).Equals(".klnote", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(L("Файл заметки должен иметь расширение .klnote.",
                "Note files must use the .klnote extension."));
        if (new FileInfo(path).Length > 32 * 1024 * 1024)
            throw new InvalidDataException(L("Файл заметки слишком большой.", "The note file is too large."));
        var data = JsonSerializer.Deserialize<NoteData>(File.ReadAllText(path)) ?? throw new InvalidDataException();
        var form = new ScreenNoteForm(data.Text) { _path = Path.GetFullPath(path) };
        try
        {
            if (!string.IsNullOrEmpty(data.RichText))
            {
                form._text.Rtf = data.RichText;
                if (form._text.Text != data.Text)
                    throw new InvalidDataException(L("Содержимое форматированного текста заметки повреждено.",
                        "The note rich text is inconsistent."));
            }
            form._picture.SetView(data.ImageZoom, data.ImageOffsetX, data.ImageOffsetY);
            if (!string.IsNullOrEmpty(data.ImageBase64))
            {
                using var bytes = new MemoryStream(Convert.FromBase64String(data.ImageBase64));
                using var source = Image.FromStream(bytes);
                form._picture.Image = new Bitmap(source);
            }
            form._textEnabled = data.TextVisible;
            form._imageEnabled = data.ImageVisible && form._picture.Image is not null;
            form._picture.SizeMode = data.PreserveImageAspect ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.StretchImage;
            form._splitRatio = double.IsFinite(data.SplitRatio) ? Math.Clamp(data.SplitRatio, 0.1, 0.9) : 0.55;
            if (data.Width is >= 270 and <= 3000 && data.Height is >= 200 and <= 3000)
                form.Size = new Size(data.Width.Value, data.Height.Value);
            if (data.X.HasValue && data.Y.HasValue && Screen.AllScreens.Any(screen =>
                    screen.WorkingArea.IntersectsWith(new Rectangle(data.X.Value, data.Y.Value, 50, 50))))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(data.X.Value, data.Y.Value);
            }
            form.LoadAppearance(data);
            form.UpdateSections();
            form._dirty = false;
            form._savedState = form.SerializeState();
            form.RefreshTitle();
            return form;
        }
        catch
        {
            form.Dispose();
            throw;
        }
    }

    private void LoadAppearance(NoteData data)
    {
        _windowOpacity = Math.Clamp(data.WindowOpacityPercent, 15, 100);
        _backgroundOpacity = Math.Clamp(data.BackgroundOpacityPercent, 0, 100);
        _borderOpacity = Math.Clamp(data.BorderOpacityPercent, 0, 100);
        _borderWidth = Math.Clamp(data.BorderWidth, 0, 8);
        _edgeTransparency = Math.Clamp(data.EdgeTransparencyPercent, 0, 100);
        _cornerTopLeft = Math.Clamp(data.CornerTopLeft, 0, 1500);
        _cornerTopRight = Math.Clamp(data.CornerTopRight, 0, 1500);
        _cornerBottomRight = Math.Clamp(data.CornerBottomRight, 0, 1500);
        _cornerBottomLeft = Math.Clamp(data.CornerBottomLeft, 0, 1500);
        _backgroundColor = NoteRenderer.ParseColor(data.BackgroundColor, Color.White);
        _borderColor = NoteRenderer.ParseColor(data.BorderColor, Color.FromArgb(174, 187, 208));
        _layerMode = data.LayerMode == NoteRenderer.BehindLayer ? NoteRenderer.BehindLayer : NoteRenderer.FrontLayer;
        _clickThrough = data.ClickThrough;
        _penColor = NoteRenderer.ParseColor(data.PenColor, _penColor);
        _penWidth = Math.Clamp(data.PenWidth, 1, 48);
        _strokes = SanitizeStrokes(data.Strokes);
        _strokeUndo.Clear(); _strokeRedo.Clear();
        ApplyFormAppearance();
        UpdateInkToolUi();
        UpdateTextToolUi();
    }

    private static List<NoteStroke> SanitizeStrokes(IEnumerable<NoteStroke>? source)
    {
        var result = new List<NoteStroke>();
        if (source is null) return result;
        var totalPoints = 0;
        foreach (var item in source)
        {
            if (item?.Points is null || item.Points.Count < 2) continue;
            var points = new List<float>();
            for (var index = 0; index + 1 < item.Points.Count && points.Count < 20000 && totalPoints < 200000; index += 2)
            {
                if (!float.IsFinite(item.Points[index]) || !float.IsFinite(item.Points[index + 1])) continue;
                points.Add(Math.Clamp(item.Points[index], 0, 1));
                points.Add(Math.Clamp(item.Points[index + 1], 0, 1));
                totalPoints += 2;
            }
            if (points.Count < 2) continue;
            result.Add(new NoteStroke
            {
                Color = NoteRenderer.IsColor(item.Color) ? item.Color : NoteRenderer.DefaultPenColor,
                Width = Math.Clamp(float.IsFinite(item.Width) ? item.Width : NoteRenderer.DefaultPenWidth, 1, 48),
                Points = points
            });
            if (result.Count >= 5000) break;
        }
        return result;
    }

    private void DeleteNote()
    {
        var prompt = _path is null ? L("Удалить эту несохранённую заметку?", "Delete this unsaved note?") :
            L("Удалить заметку и её файл?\n", "Delete the note and its file?\n") + _path;
        if (MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try
        {
            if (_presentation is not null) ExitOverlay(_presentation);
            if (_path is not null && File.Exists(_path)) File.Delete(_path);
            _savedState = null; _dirty = false; Close();
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, L("Ошибка удаления", "Delete error")); }
    }

    private bool SaveNote()
    {
        if (_path is not null)
        {
            try { SaveTo(_path); return true; }
            catch (Exception error) { MessageBox.Show(this, error.Message, L("Ошибка сохранения", "Save error")); return false; }
        }
        using var dialog = new SaveFileDialog
        {
            Filter = L("Заметка Kliker (*.klnote)|*.klnote", "Kliker note (*.klnote)|*.klnote"), DefaultExt = "klnote",
            FileName = _path is null ? L("Заметка", "Note") : Path.GetFileName(_path),
            InitialDirectory = _path is null ? _folder : Path.GetDirectoryName(_path)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            SaveTo(dialog.FileName);
            return true;
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, L("Ошибка сохранения", "Save error")); return false; }
    }

    internal static void OpenNote()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = L("Заметка Kliker (*.klnote)|*.klnote", "Kliker note (*.klnote)|*.klnote")
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        try
        {
            var form = LoadFrom(dialog.FileName); ScreenNoteManager.Show(form, "");
        }
        catch (Exception error) { MessageBox.Show(error.Message, L("Ошибка открытия заметки", "Note open error")); }
    }
}
