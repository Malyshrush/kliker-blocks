using System.ComponentModel;
using System.Drawing.Imaging;

namespace KlikerBlocks;

// The ink surface is a per-pixel-alpha layered window floating above the editor.
// It passes all input through unless a drawing tool is active over the content.
internal sealed class NoteInkOverlayForm : Form
{
    private readonly ScreenNoteForm _note;

    internal NoteInkOverlayForm(ScreenNoteForm note)
    {
        _note = note;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Magenta;
        Text = "SkyNotes ink";
        Bounds = note.Bounds;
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

    internal void SyncBounds()
    {
        if (_note.IsDisposed || _note.Disposing) return;
        var shouldShow = _note.Visible && _note.WindowState != FormWindowState.Minimized &&
            !_note.OverlayActive;
        if (!shouldShow)
        {
            if (Visible) Hide();
            return;
        }
        if (Bounds != _note.Bounds) Bounds = _note.Bounds;
        TopMost = _note.TopMost;
        Cursor = _note.CurrentInkTool switch
        {
            NoteInkTool.Pen => Cursors.Cross,
            _ => Cursors.Default
        };
        if (!Visible) Show(_note);
        RefreshInk();
    }

    internal void RefreshInk()
    {
        if (!IsHandleCreated || IsDisposed || !Visible || !_note.Visible) return;
        var size = ClientSize;
        if (size.Width < 2 || size.Height < 2) return;
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // Windows layered windows pass the mouse through fully transparent pixels.
            // A 1/255 hit mask keeps drawing active over text and images while staying invisible.
            if (_note.CurrentInkTool != NoteInkTool.Pointer)
            {
                using var hitMask = new SolidBrush(Color.FromArgb(1, 0, 0, 0));
                graphics.FillRectangle(hitMask, _note.ContentRectInClient);
            }
            NoteRenderer.DrawInk(graphics, _note.StrokesSnapshot, _note.ContentRectInClient,
                _note.WindowOpacityPercent);
        }
        try { LayeredWindow.Update(Handle, Location, bitmap); }
        catch (Win32Exception) { /* Window is being recreated or closed. */ }
        catch (ObjectDisposedException) { }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SyncBounds();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _note.CurrentInkTool == NoteInkTool.Pointer) return;
        var content = _note.ContentRectInClient;
        if (!content.Contains(e.Location)) return;
        var point = new PointF(e.X - content.Left, e.Y - content.Top);
        _note.InkPointerDown(point, content.Size);
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Capture || (e.Button & MouseButtons.Left) == 0 ||
            _note.CurrentInkTool == NoteInkTool.Pointer) return;
        var content = _note.ContentRectInClient;
        var point = new PointF(Math.Clamp(e.X - content.Left, 0, Math.Max(0, content.Width - 1)),
            Math.Clamp(e.Y - content.Top, 0, Math.Max(0, content.Height - 1)));
        _note.InkPointerMove(point, content.Size);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Capture) return;
        Capture = false;
        _note.InkPointerUp();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0084) // WM_NCHITTEST
        {
            var screen = new Point(unchecked((short)(long)message.LParam),
                unchecked((short)((long)message.LParam >> 16)));
            var client = PointToClient(screen);
            var content = _note.ContentRectInClient;
            message.Result = _note.CurrentInkTool != NoteInkTool.Pointer && content.Contains(client)
                ? (IntPtr)1   // HTCLIENT
                : (IntPtr)(-1); // HTTRANSPARENT
            return;
        }
        base.WndProc(ref message);
    }
}
