using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace KlikerBlocks;

// SkyNotes overlay: renders the note in a transparent layered window. It never
// activates, can pass clicks through, and is either always on top or kept
// behind ordinary application windows.
internal sealed class NotePresentationForm : Form
{
    private const int HwndBottom = 1;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private readonly ScreenNoteForm _note;
    private readonly NoteRenderModel _model;
    private readonly System.Windows.Forms.Timer _hintTimer = new() { Interval = 2600 };
    private readonly System.Windows.Forms.Timer _clickThroughTimer = new() { Interval = 40 };
    private bool _handleHot;
    private bool _closeHot;
    private bool _showHandle = true;
    private bool _dragging;
    private bool _resizing;
    private int _resizeEdges;
    private Point _dragStart;
    private Rectangle _startBounds;
    private int _opacityPercent;
    private string _layerMode;
    private bool _clickThrough;
    private bool _transparentStyleApplied;

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height,
        uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    internal NotePresentationForm(ScreenNoteForm note, NoteRenderModel model, Rectangle bounds,
        string layerMode, bool clickThrough, int opacityPercent)
    {
        _note = note;
        _model = model;
        _layerMode = layerMode == NoteRenderer.BehindLayer ? NoteRenderer.BehindLayer : NoteRenderer.FrontLayer;
        _clickThrough = clickThrough;
        _opacityPercent = Math.Clamp(opacityPercent, 15, 100);
        Text = "SkyNotes";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(180, 120);
        Bounds = ClampBounds(bounds);
        TopMost = _layerMode == NoteRenderer.FrontLayer;
        BackColor = Color.Magenta;
        DoubleBuffered = true;
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); _showHandle = false; Redraw(); };
        _clickThroughTimer.Tick += (_, _) => { if (Visible) UpdateClickThroughState(); };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_layerMode == NoteRenderer.BehindLayer) SendBehindWindows();
        UpdateClickThroughState();
        Redraw();
        _hintTimer.Start();
        _clickThroughTimer.Start();
    }

    internal void SetAppearance(int opacityPercent, string layerMode, bool clickThrough, int? edgeTransparency = null,
        int? cornerTopLeft = null, int? cornerTopRight = null, int? cornerBottomRight = null,
        int? cornerBottomLeft = null)
    {
        _opacityPercent = Math.Clamp(opacityPercent, 15, 100);
        _layerMode = layerMode == NoteRenderer.BehindLayer ? NoteRenderer.BehindLayer : NoteRenderer.FrontLayer;
        var clickThroughChanged = _clickThrough != clickThrough;
        _clickThrough = clickThrough;
        if (edgeTransparency.HasValue) _model.EdgeTransparencyPercent = Math.Clamp(edgeTransparency.Value, 0, 100);
        if (cornerTopLeft.HasValue) _model.CornerRadiusTopLeft = Math.Clamp(cornerTopLeft.Value, 0, 1500);
        if (cornerTopRight.HasValue) _model.CornerRadiusTopRight = Math.Clamp(cornerTopRight.Value, 0, 1500);
        if (cornerBottomRight.HasValue) _model.CornerRadiusBottomRight = Math.Clamp(cornerBottomRight.Value, 0, 1500);
        if (cornerBottomLeft.HasValue) _model.CornerRadiusBottomLeft = Math.Clamp(cornerBottomLeft.Value, 0, 1500);
        if (clickThroughChanged) { _handleHot = false; _closeHot = false; }
        TopMost = _layerMode == NoteRenderer.FrontLayer;
        if (_layerMode == NoteRenderer.BehindLayer) SendBehindWindows();
        Redraw();
        UpdateClickThroughState();
    }

    private void UpdateClickThroughState()
    {
        if (!IsHandleCreated || IsDisposed) return;
        if (!_clickThrough)
        {
            SetTransparentStyle(false);
            return;
        }
        var client = PointToClient(Cursor.Position);
        var nearLeft = OverHandle(client);
        var nearRight = OverClose(client);
        SetTransparentStyle(!(nearLeft || nearRight));
        if (nearLeft == _handleHot && nearRight == _closeHot) return;
        _handleHot = nearLeft;
        _closeHot = nearRight;
        if (nearLeft) _showHandle = false;
        Redraw();
    }

    private void SetTransparentStyle(bool transparent)
    {
        if (!IsHandleCreated || IsDisposed) return;
        if (transparent == _transparentStyleApplied) return;
        var style = GetWindowLong(Handle, GwlExStyle);
        var updated = transparent ? (style | WsExTransparent) : (style & ~WsExTransparent);
        if (updated != style) SetWindowLong(Handle, GwlExStyle, updated);
        _transparentStyleApplied = transparent;
    }

    private void SendBehindWindows()
    {
        if (IsHandleCreated)
            SetWindowPos(Handle, new IntPtr(HwndBottom), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private static Rectangle ClampBounds(Rectangle bounds)
    {
        var width = Math.Clamp(bounds.Width, 180, 3000);
        var height = Math.Clamp(bounds.Height, 120, 3000);
        return new Rectangle(bounds.X, bounds.Y, width, height);
    }

    private static RectangleF HandleRect => new(6, 6, 28, 28);
    private static Rectangle HandleHotZone => Rectangle.Round(RectangleF.Inflate(HandleRect, 3, 3));
    private static RectangleF CloseRect(Size size) => new(size.Width - 34f, 6f, 28f, 28f);
    private static Rectangle CloseHotZone(Size size) => Rectangle.Round(RectangleF.Inflate(CloseRect(size), 3, 3));

    private bool OverHandle(Point point) => HandleHotZone.Contains(point);
    private bool OverClose(Point point) => CloseHotZone(ClientSize).Contains(point);

    internal void Redraw()
    {
        if (!IsHandleCreated || IsDisposed || !Visible) return;
        var size = ClientSize;
        if (size.Width < 2 || size.Height < 2) return;
        using var bitmap = NoteRenderer.Render(_model, size);
        // Transparent pixels do not receive the pointer in a layered window. Invisible
        // hit areas keep the return button and resize edges reachable even when the
        // note background and border are fully transparent.
        var hitAlpha = Math.Clamp((int)Math.Ceiling(100d / _opacityPercent) + 1, 2, 16);
        using (var hit = new SolidBrush(Color.FromArgb(hitAlpha, 0, 0, 0)))
        using (var hitGraphics = Graphics.FromImage(bitmap))
        {
            hitGraphics.FillRectangle(hit, HandleHotZone);
            hitGraphics.FillRectangle(hit, CloseHotZone(size));
            if (!_clickThrough)
            {
                const int edge = 7;
                hitGraphics.FillRectangle(hit, 0, 0, size.Width, edge);
                hitGraphics.FillRectangle(hit, 0, size.Height - edge, size.Width, edge);
                hitGraphics.FillRectangle(hit, 0, 0, edge, size.Height);
                hitGraphics.FillRectangle(hit, size.Width - edge, 0, edge, size.Height);
            }
        }
        {
            using var graphics = Graphics.FromImage(bitmap);
            if (_handleHot || _showHandle) DrawCornerButton(graphics, HandleRect, "✎", _handleHot);
            if (_closeHot || _showHandle) DrawCornerButton(graphics, CloseRect(size), "✕", _closeHot);
        }
        try { LayeredWindow.Update(Handle, Location, bitmap, _opacityPercent); }
        catch (Win32Exception) { }
        catch (ObjectDisposedException) { }
    }

    private static void DrawCornerButton(Graphics graphics, RectangleF button, string glyph, bool hot)
    {
        var rect = RectangleF.Inflate(button, -2, -2);
        using var shape = new GraphicsPath();
        const float radius = 7f;
        shape.AddArc(rect.X, rect.Y, radius * 2, radius * 2, 180, 90);
        shape.AddArc(rect.Right - radius * 2, rect.Y, radius * 2, radius * 2, 270, 90);
        shape.AddArc(rect.Right - radius * 2, rect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
        shape.AddArc(rect.X, rect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        shape.CloseFigure();
        using var fill = new SolidBrush(hot ? Color.FromArgb(235, 48, 61, 82) : Color.FromArgb(205, 28, 36, 48));
        using var border = new Pen(Color.FromArgb(hot ? 255 : 235, 255, 255, 255), 1.1f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillPath(fill, shape);
        graphics.DrawPath(border, shape);
        using var font = new Font("Segoe UI Symbol", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var brush = new SolidBrush(Color.White);
        graphics.DrawString(glyph, font, brush, rect, format);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Redraw();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_handleHot && !_closeHot) return;
        _handleHot = false;
        _closeHot = false;
        Redraw();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (OverHandle(e.Location)) { _note.ExitOverlay(this); return; }
        if (OverClose(e.Location)) { _note.AutoSaveAndClose(); return; }
        if (_clickThrough) return;
        _resizeEdges = ResizeEdges(e.Location);
        _resizing = _resizeEdges != 0;
        _dragging = !_resizing;
        _dragStart = Cursor.Position;
        _startBounds = Bounds;
        Capture = true;
        _showHandle = false;
        Redraw();
    }

    private int ResizeEdges(Point point)
    {
        const int edge = 7;
        var result = 0;
        if (point.X <= edge) result |= 1;
        if (point.X >= ClientSize.Width - edge) result |= 2;
        if (point.Y <= edge) result |= 4;
        if (point.Y >= ClientSize.Height - edge) result |= 8;
        return result;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Capture) Cursor = OverHandle(e.Location) || OverClose(e.Location) ? Cursors.Hand : Cursors.Default;
        if (!Capture || (e.Button & MouseButtons.Left) == 0) return;
        var delta = new Point(Cursor.Position.X - _dragStart.X, Cursor.Position.Y - _dragStart.Y);
        if (_dragging)
        {
            Location = new Point(_startBounds.X + delta.X, _startBounds.Y + delta.Y);
            return;
        }
        if (!_resizing) return;
        var left = _startBounds.Left;
        var top = _startBounds.Top;
        var right = _startBounds.Right;
        var bottom = _startBounds.Bottom;
        if ((_resizeEdges & 1) != 0) left = Math.Min(right - 180, _startBounds.Left + delta.X);
        if ((_resizeEdges & 2) != 0) right = Math.Max(left + 180, _startBounds.Right + delta.X);
        if ((_resizeEdges & 4) != 0) top = Math.Min(bottom - 120, _startBounds.Top + delta.Y);
        if ((_resizeEdges & 8) != 0) bottom = Math.Max(top + 120, _startBounds.Bottom + delta.Y);
        var width = Math.Min(3000, right - left);
        var height = Math.Min(3000, bottom - top);
        Bounds = new Rectangle(left, top, width, height);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Capture && !_dragging && !_resizing) return;
        _dragging = false;
        _resizing = false;
        Capture = false;
        Redraw();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && !_clickThrough && !OverHandle(e.Location) && !OverClose(e.Location))
            _note.ExitOverlay(this);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0084) // WM_NCHITTEST
        {
            var screen = new Point(unchecked((short)(long)message.LParam),
                unchecked((short)((long)message.LParam >> 16)));
            var client = PointToClient(screen);
            var handleHot = OverHandle(client);
            var closeHot = OverClose(client);
            if (handleHot != _handleHot || closeHot != _closeHot)
            {
                _handleHot = handleHot;
                _closeHot = closeHot;
                if (handleHot) _showHandle = false;
                Redraw();
            }
            message.Result = handleHot || closeHot || !_clickThrough ? (IntPtr)1 : (IntPtr)(-1);
            return;
        }
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hintTimer.Stop();
            _hintTimer.Dispose();
            _clickThroughTimer.Stop();
            _clickThroughTimer.Dispose();
            _model.Image?.Dispose();
            _model.Image = null;
        }
        base.Dispose(disposing);
    }
}
