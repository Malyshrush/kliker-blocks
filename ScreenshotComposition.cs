using System.Drawing.Drawing2D;

namespace KlikerBlocks;

internal sealed partial class ScreenshotEditorForm
{
    // Back to front. Keep capture coordinates and annotation coordinates independent of layout.
    internal readonly record struct Layer(int Index, Point At);
    private List<Layer>? _layout;

    private List<Layer> VerticalLayout()
    {
        var layers = new List<Layer>();
        int y = 0;
        for (int i = 0; i < _parts.Count; i++)
        {
            layers.Add(new Layer(i, new Point(0, y)));
            y += _parts[i].Area.Height;
        }
        return layers;
    }

    private List<Layer> CurrentLayout() => _layout ?? VerticalLayout();
    private Rectangle LayerBox(Layer layer) => new(layer.At, _parts[layer.Index].Area.Size);
    private Rectangle LayoutBounds(List<Layer> layers)
    {
        var box = LayerBox(layers[0]);
        for (int i = 1; i < layers.Count; i++) box = Rectangle.Union(box, LayerBox(layers[i]));
        return box;
    }

    private void Preview()
    {
        CommitInlineText();
        FinishPath();
        using var window = new Composition(this);
        if (window.ShowDialog(this) == DialogResult.OK)
        {
            _layout = window.Layers.SequenceEqual(VerticalLayout()) ? null : window.Layers;
            ClearCopyRegion();
        }
    }

    internal sealed class Composition : Form
    {
        private readonly ScreenshotEditorForm _editor;
        internal List<Layer> Layers { get; private set; }
        private readonly List<Bitmap> _images = [];
        private readonly Stack<Layer[]> _history = new();
        private readonly ComboBox _picker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 138 };
        private readonly Label _info = new() { AutoSize = true, Padding = new Padding(5, 8, 0, 0) };
        private readonly FlowLayoutPanel _top = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        private readonly FlowLayoutPanel _bottom = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        private readonly Button _ok;
        private int Selected => _picker.SelectedIndex;
        private float _zoom = 1;
        private PointF _offset;
        private Point _press;
        private PointF _panOrigin;
        private Layer[]? _before;
        private bool _panning;
        private int? _guideX, _guideY;
        private int _sourceX, _sourceY;

        internal Composition(ScreenshotEditorForm editor)
        {
            _editor = editor;
            Layers = [.. editor.CurrentLayout()];
            Text = L("Весь снимок — компоновка", "Full screenshot — arrange areas");
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1200, screen.Width), Math.Min(850, screen.Height));
            MinimumSize = new Size(640, 430);
            DoubleBuffered = KeyPreview = true;
            BackColor = Color.FromArgb(27, 32, 42);
            ForeColor = Color.White;
            _top.BackColor = _bottom.BackColor = Color.FromArgb(43, 52, 67);
            Controls.AddRange([_top, _bottom]);
            for (int i = 0; i < editor._parts.Count; i++)
            {
                var size = editor._parts[i].Area.Size;
                _picker.Items.Add($"№{i + 1}   {size.Width} × {size.Height}");
            }
            _picker.SelectedIndex = editor._index;
            _picker.SelectedIndexChanged += (_, _) => Invalidate();
            _picker.MouseWheel += (_, e) => { if (e is HandledMouseEventArgs mouse) mouse.Handled = true; };
            _top.Controls.Add(_picker);
            Button Command(FlowLayoutPanel bar, string caption, Action run)
            {
                var button = new Button { AutoSize = true, Text = caption, FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(64, 77, 97), ForeColor = Color.White, Padding = new Padding(4, 2, 4, 2) };
                button.FlatAppearance.BorderSize = 0;
                button.Click += (_, _) => run();
                bar.Controls.Add(button);
                return button;
            }
            Command(_top, L("На передний план", "Bring to front"), () => Reorder(true));
            Command(_top, L("На задний план", "Send to back"), () => Reorder(false));
            Command(_top, L("В столбик", "Stack vertically"), () =>
            {
                var stack = editor.VerticalLayout();
                if (!Fits(editor.LayoutBounds(stack).Size)) return;
                _history.Push([.. Layers]);
                Layers = stack;
                Fit();
            });
            Command(_top, L("↶ Отменить", "↶ Undo"), Undo);
            Command(_top, L("Вписать", "Fit all"), Fit);
            _top.Controls.Add(_info);
            _ok = Command(_bottom, L("Применить", "Apply"), () => DialogResult = DialogResult.OK);
            _ok.BackColor = Color.FromArgb(24, 123, 94);
            CancelButton = Command(_bottom, L("Отмена", "Cancel"), () => DialogResult = DialogResult.Cancel);
            _bottom.Controls.Add(new Label { AutoSize = true, Padding = new Padding(6, 8, 0, 0),
                Text = L("Ctrl — без магнита   •   Колесо — масштаб   •   Правая кнопка — сдвиг холста",
                    "Ctrl — no snapping   •   Wheel — zoom   •   Right drag — pan") });
            RefreshSize();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            foreach (var part in _editor._parts) _images.Add(RenderPart(part));
            Fit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var image in _images) image.Dispose();
            base.Dispose(disposing);
        }

        private void RefreshSize()
        {
            var size = _editor.LayoutBounds(Layers).Size;
            _ok.Enabled = Fits(size);
            _info.Text = $"{size.Width} × {size.Height}   {_zoom:P0}" +
                (_ok.Enabled ? "" : L("  Слишком большой снимок", "  Image too large"));
            _info.ForeColor = _ok.Enabled ? Color.White : Color.Salmon;
            Invalidate();
        }

        private void Fit()
        {
            var box = _editor.LayoutBounds(Layers);
            int height = Math.Max(1, ClientSize.Height - _top.Height - _bottom.Height);
            _zoom = Math.Min(1, .82f * Math.Min((float)ClientSize.Width / box.Width, (float)height / box.Height));
            _offset = new PointF(ClientSize.Width / 2f - (box.Left + box.Width / 2f) * _zoom,
                _top.Height + height / 2f - (box.Top + box.Height / 2f) * _zoom);
            RefreshSize();
        }

        private void Reorder(bool front)
        {
            int index = Layers.FindIndex(p => p.Index == Selected);
            int target = front ? Layers.Count - 1 : 0;
            if (index == target) return;
            _history.Push([.. Layers]);
            var layer = Layers[index];
            Layers.RemoveAt(index);
            Layers.Insert(target, layer);
            Invalidate();
        }

        private void Undo()
        {
            if (Capture || !_history.TryPop(out var prior)) return;
            Layers = [.. prior];
            Fit();
        }

        private float X(int x) => _offset.X + x * _zoom;
        private float Y(int y) => _offset.Y + y * _zoom;
        private RectangleF View(Layer layer)
        {
            var b = _editor.LayerBox(layer);
            return RectangleF.FromLTRB(X(b.Left), Y(b.Top), X(b.Right), Y(b.Bottom));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Capture) return;
            float next = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f), .001f, 6);
            _offset = new PointF(e.X - (e.X - _offset.X) * next / _zoom, e.Y - (e.Y - _offset.Y) * next / _zoom);
            _zoom = next;
            RefreshSize();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_before != null || _panning) return;
            _press = e.Location;
            if (e.Button == MouseButtons.Right)
            {
                _panning = true;
                _panOrigin = _offset;
            }
            else if (e.Button == MouseButtons.Left)
            {
                int index = Layers.FindLastIndex(l => View(l).Contains(e.X, e.Y));
                if (index < 0) return;
                _picker.SelectedIndex = Layers[index].Index;
                _before = [.. Layers];
            }
            else return;
            Capture = true;
            Cursor = Cursors.SizeAll;
        }
        private void DragTo(Point pointer)
        {
            int dx = pointer.X - _press.X, dy = pointer.Y - _press.Y;
            if (_panning)
            {
                _offset = new PointF(_panOrigin.X + dx, _panOrigin.Y + dy);
                Invalidate();
                return;
            }
            if (_before == null) return;
            int slot = Layers.FindIndex(p => p.Index == Selected);
            var layer = _before[slot];
            var box = _editor.LayerBox(layer);
            box.Offset((int)Math.Round(dx / _zoom), (int)Math.Round(dy / _zoom));
            _guideX = _guideY = null;
            if ((ModifierKeys & Keys.Control) == 0 && pointer != _press)
            {
                int shiftX = 21, shiftY = 21;
                foreach (var other in Layers)
                {
                    if (other.Index == Selected) continue;
                    var target = _editor.LayerBox(other);
                    foreach (int edge in new[] { target.Left, target.Right })
                        foreach (int own in new[] { box.Left, box.Right })
                            if (Math.Abs(edge - own) < Math.Abs(shiftX))
                            {
                                shiftX = edge - own;
                                _guideX = edge;
                                _sourceX = other.Index;
                            }
                    foreach (int edge in new[] { target.Top, target.Bottom })
                        foreach (int own in new[] { box.Top, box.Bottom })
                            if (Math.Abs(edge - own) < Math.Abs(shiftY))
                            {
                                shiftY = edge - own;
                                _guideY = edge;
                                _sourceY = other.Index;
                            }
                }
                box.Offset(_guideX.HasValue ? shiftX : 0, _guideY.HasValue ? shiftY : 0);
            }
            Layers[slot] = layer with { At = box.Location };
            RefreshSize();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_before != null || _panning) DragTo(e.Location);
            else Cursor = Layers.Any(l => View(l).Contains(e.X, e.Y)) ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_before == null && !_panning) return;
            DragTo(e.Location);
            Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            if (_before != null && !Layers.SequenceEqual(_before)) _history.Push(_before);
            _before = null;
            _panning = false;
            _guideX = _guideY = null;
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_images.Count != Layers.Count) return;
            var g = e.Graphics;
            var box = _editor.LayoutBounds(Layers);
            using var grid = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(55, 64, 79), Color.FromArgb(65, 75, 92));
            g.FillRectangle(grid, X(box.Left), Y(box.Top), box.Width * _zoom, box.Height * _zoom);
            g.InterpolationMode = _zoom >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            foreach (var layer in Layers)
            {
                var image = _images[layer.Index];
                g.DrawImage(image, View(layer), new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel);
            }
            var selected = View(Layers.First(l => l.Index == Selected));
            using var outline = new Pen(CaptureOverlay.PartColor(Selected + 1), 2);
            g.DrawRectangle(outline, selected.X, selected.Y, selected.Width, selected.Height);
            var badge = new RectangleF(selected.X, selected.Y - 22, 52, 22);
            using var fill = new SolidBrush(outline.Color);
            g.FillRectangle(fill, badge);
            TextRenderer.DrawText(g, $"№{Selected + 1}", Font, Rectangle.Round(badge), CaptureOverlay.PartInk(outline.Color),
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            if (_guideX is int x)
            {
                using var line = new Pen(CaptureOverlay.PartColor(_sourceX + 1), 2) { DashStyle = DashStyle.Dash };
                g.DrawLine(line, X(x), 0, X(x), ClientSize.Height);
            }
            if (_guideY is int y)
            {
                using var line = new Pen(CaptureOverlay.PartColor(_sourceY + 1), 2) { DashStyle = DashStyle.Dash };
                g.DrawLine(line, 0, Y(y), ClientSize.Width, Y(y));
            }
        }
    }
}
