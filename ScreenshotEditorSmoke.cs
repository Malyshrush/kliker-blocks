using System.Drawing.Imaging;
using System.Reflection;

namespace KlikerBlocks;

internal static class ScreenshotEditorSmoke
{
    // Interactive desktop only. Use the real WM_HOTKEY path, without registering global keys.
    internal static void RunWindowCapture()
    {
        using var main = new MainForm(uiPreview: true);
        var color = Color.FromArgb(43, 169, 97);
        var patch = new Panel { BackColor = color, Bounds = new Rectangle(180, 180, 100, 100) };
        // Isolate the capture path from the graph layout and its paint timers.
        foreach (Control control in main.Controls) control.Visible = false;
        main.StartPosition = FormStartPosition.Manual;
        main.Location = new Point(20, 20);
        main.Controls.Add(patch);
        patch.BringToFront();
        main.Show();
        main.Activate();
        main.Refresh();
        Application.DoEvents();
        var center = patch.PointToScreen(new Point(patch.Width / 2, patch.Height / 2));
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        bool hidden = false;
        main.VisibleChanged += (_, _) => hidden |= !main.Visible;
        void Hotkey()
        {
            var message = Message.Create(main.Handle, 0x0312, (IntPtr)4, IntPtr.Zero);
            typeof(MainForm).GetMethod("WndProc", flags)!.Invoke(main, [message]);
        }
        using var timer = new System.Windows.Forms.Timer { Interval = 80 };
        bool selected = false, verified = false, cancelOnly = false, cancelled = false;
        Exception? failure = null;
        timer.Tick += (_, _) =>
        {
            var dialog = Application.OpenForms.Cast<Form>()
                .FirstOrDefault(f => f.Visible && f is CaptureOverlay or ScreenshotEditorForm);
            try
            {
                if (dialog is CaptureOverlay overlay)
                {
                    if (cancelOnly) { cancelled = true; overlay.DialogResult = DialogResult.Cancel; return; }
                    if (!main.Visible || hidden) throw new Exception("Main window hidden during selection.");
                    var pt = overlay.PointToClient(center);
                    void Mouse(string method, int d) => typeof(CaptureOverlay).GetMethod(method, flags)!
                        .Invoke(overlay, [new MouseEventArgs(MouseButtons.Left, 1, pt.X + d, pt.Y + d, 0)]);
                    Mouse("OnMouseDown", -30);
                    Mouse("OnMouseUp", 30);
                    selected = true;
                }
                else if (dialog is ScreenshotEditorForm editor)
                {
                    using var image = editor.RenderImage();
                    using var memory = new MemoryStream();
                    image.Save(memory, ImageFormat.Png);
                    memory.Position = 0;
                    using var png = new Bitmap(memory);
                    if (!main.Visible || hidden || png.GetPixel(30, 30).ToArgb() != color.ToArgb())
                        throw new Exception("The editor PNG lost the main window marker.");
                    verified = true;
                    editor.DialogResult = DialogResult.Cancel;
                }
            }
            catch (Exception error)
            {
                failure = error;
                if (dialog != null) dialog.DialogResult = DialogResult.Cancel;
            }
        };
        Thread.Sleep(400);
        try
        {
            if (ScreenTools.Pixel(center).ToArgb() != color.ToArgb())
                throw new Exception("The desktop did not show the test marker before capture.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 6)
        {
            Console.WriteLine("No desktop DC. Rendering the visible test window in memory.");
            main.PreviewDesktopCapture = bounds =>
            {
                var frame = ScreenTools.DesktopSurface(bounds.Size);
                if (main.Visible && patch.Visible)
                {
                    using var g = Graphics.FromImage(frame);
                    using var marker = new SolidBrush(patch.BackColor);
                    var area = patch.RectangleToScreen(patch.ClientRectangle);
                    area.Offset(-bounds.X, -bounds.Y);
                    g.FillRectangle(marker, area);
                }
                return frame;
            };
        }
        timer.Start();
        Hotkey();
        if (failure != null) throw failure;
        if (!selected || !verified || hidden || !main.Visible) throw new Exception("Visible capture failed.");
        main.Hide();
        cancelOnly = true;
        Hotkey();
        timer.Stop();
        if (!cancelled || main.Visible) throw new Exception("Capture changed hidden window state.");
        Console.WriteLine("Window capture, PNG and hidden-window cancellation passed.");
    }

    internal static void Run()
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Screenshot editor test failed: " + message);
        }
        using (var dark = ScreenTools.DesktopSurface(new Size(400, 300)))
        {
            var rect = new Rectangle(Point.Empty, dark.Size);
            var bits = dark.LockBits(rect, ImageLockMode.WriteOnly, dark.PixelFormat);
            try
            {
                for (int y = 0; y < dark.Height; y++)
                    for (int x = 0; x < dark.Width; x++)
                        System.Runtime.InteropServices.Marshal.WriteInt32(bits.Scan0, y * bits.Stride + x * 4,
                            ((x + y) % 256 << 24) | 0x090b10);
            }
            finally { dark.UnlockBits(bits); }
            using var form = new ScreenshotEditorForm(dark, rect, rect, "Прямоугольник");
            using var view = new Bitmap(rect.Width, rect.Height);
            using (var g = Graphics.FromImage(view))
            {
                g.Clear(Color.White);
                typeof(ScreenshotEditorForm).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, [new PaintEventArgs(g, rect)]);
            }
            using var frame = form.RenderImage();
            using var stream = new MemoryStream();
            frame.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            using var png = new Bitmap(stream);
            for (int x = 60; x < 316; x++)
                Check(view.GetPixel(x, 150).ToArgb() == unchecked((int)0xff090b10) &&
                    png.GetPixel(x, 150).ToArgb() == view.GetPixel(x, 150).ToArgb(), "desktop BGRX preview and PNG");
        }
        Size[] sizes = [new(120, 80), new(160, 100), new(120, 80), new(120, 140)];
        var origin = new Point(220, 170);
        var screen = new Size(500, 400);
        var same = CaptureOverlay.SnapSelection(origin, new Point(101, 86), screen, sizes);
        Check(same.Area == new Rectangle(100, 90, 120, 80) && same.WidthPart == 3 && same.HeightPart == 3,
            "reverse drag uses newest complete size match");
        var mixed = CaptureOverlay.SnapSelection(origin, new Point(374, 317), screen, sizes);
        Check(mixed.Area.Size == new Size(160, 140) && mixed.WidthPart == 2 && mixed.HeightPart == 4,
            "different parts can guide each dimension");
        using (var guides = new Bitmap(screen.Width, screen.Height))
        using (var graphics = Graphics.FromImage(guides))
        {
            CaptureOverlay.DrawGuides(graphics, mixed, origin, SystemFonts.DefaultFont, screen);
            int right = guides.GetPixel(mixed.Area.Right, origin.Y + 10).ToArgb();
            int bottom = guides.GetPixel(origin.X + 10, mixed.Area.Bottom).ToArgb();
            Check(right != bottom && right == CaptureOverlay.PartColor(2).ToArgb() &&
                bottom == CaptureOverlay.PartColor(4).ToArgb(), "each snapped edge uses its source part color");
        }
        var near = CaptureOverlay.SnapSelection(origin, new Point(342, 219), screen, [new(120,80), new(127,80)]);
        Check(near.WidthPart == 1 && near.HeightPart == 0 && near.Area.Size == new Size(120,49),
            "nearest matching width wins, free height remains unchanged");
        var threshold = CaptureOverlay.SnapSelection(origin, new Point(320, 230), screen, sizes);
        Check(threshold.Area.Size == sizes[0] && threshold.WidthPart == 3 && threshold.HeightPart == 3, "snap at 20 pixels");
        var free = CaptureOverlay.SnapSelection(origin, new Point(319, 229), screen, sizes);
        Check(free.Area.Size == new Size(99,59) && free.WidthPart == 0 && free.HeightPart == 0, "release beyond snap threshold");
        var edge = CaptureOverlay.SnapSelection(new Point(385,325), new Point(505,402), screen, sizes);
        Check(edge.Area.Right == 500 && edge.Area.Bottom == 400 && edge.WidthPart == 0 && edge.HeightPart == 0,
            "cannot snap outside desktop");
        var desktop = new Rectangle(-200, -100, 400, 300);
        using var background = new Bitmap(400, 300, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(background)) graphics.Clear(Color.White);
        foreach (var format in new[] { ZXing.BarcodeFormat.QR_CODE, ZXing.BarcodeFormat.CODE_128 })
        {
            var code = new ZXing.MultiFormatWriter().encode("KLIKER123", format, 240, 120);
            using var barcode = new Bitmap(code.Width, code.Height);
            for (int y = 0; y < code.Height; y++)
            for (int x = 0; x < code.Width; x++)
                barcode.SetPixel(x, y, code[x, y] ? Color.Black : Color.White);
            Check(BarcodeTools.Read(barcode) == "KLIKER123", "QR and barcode decoding");
        }
        using (var before = new Bitmap(2, 2))
        using (var after = new Bitmap(2, 2))
        {
            before.SetPixel(0, 0, Color.White);
            after.SetPixel(0, 0, Color.White);
            after.SetPixel(1, 1, Color.Blue);
            using var difference = ScreenshotComparison.Compare(before, after);
            Check(difference.GetPixel(0, 0).ToArgb() == Color.White.ToArgb() &&
                  difference.GetPixel(1, 1).ToArgb() == Color.Red.ToArgb(), "comparison highlights changed pixels");
        }
        var selected = new Rectangle(-180, -80, 120, 80);
        using (var frames = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник"))
        {
            frames.Append(background, new Rectangle(-100, 0, 180, 130));
            var access = BindingFlags.Instance | BindingFlags.NonPublic;
            void MouseAt(string method, int x, int y) => typeof(ScreenshotEditorForm).GetMethod(method, access)!
                .Invoke(frames, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
            CaptureOverlay.Snap Guide() => (CaptureOverlay.Snap)typeof(ScreenshotEditorForm).GetField("_guide", access)!.GetValue(frames)!;
            MouseAt("OnMouseDown", 100, 165);
            MouseAt("OnMouseMove", 139, 165);
            Check(frames.SelectedArea.Width == 141 && Guide().WidthPart == 0, "free at 21 pixels");
            MouseAt("OnMouseMove", 140, 165);
            Check(Guide().WidthPart == 1 && Guide().HeightPart == 0, "left edge shows source at 20 pixels");
            MouseAt("OnMouseUp", 140, 165);
            Check(frames.SelectedArea == new Rectangle(-40, 0, 120, 130) && Guide() == default, "left snap fixes opposite edge and clears badge");
            MouseAt("OnMouseDown", 280, 100);
            MouseAt("OnMouseMove", 266, 140);
            Check(Guide().WidthPart == 1 && Guide().HeightPart == 1, "corner identifies both dimensions");
            MouseAt("OnMouseUp", 266, 140);
            Check(frames.SelectedArea.Size == selected.Size && frames.SelectedArea.Bottom == 130, "top-right snap holds on release");
            frames.SwitchPart(0);
            MouseAt("OnMouseDown", 140, 60);
            MouseAt("OnMouseMove", 154, 60);
            Check(Guide().WidthPart == 2, "reopened part uses current sizes and original numbers");
            MouseAt("OnMouseUp", 154, 60);
        }
        using var editor = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник");
        using (var fillEditor = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник"))
        {
            var privateFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ScreenshotEditorForm).GetField("_tool", privateFlags)!.SetValue(fillEditor, ScreenshotEditorForm.DrawingTool.Rectangle);
            typeof(ScreenshotEditorForm).GetField("_fillColor", privateFlags)!.SetValue(fillEditor, Color.Blue);
            ((NumericUpDown)typeof(ScreenshotEditorForm).GetField("_fillOpacity", privateFlags)!.GetValue(fillEditor)!).Value = 50;
            void Draw(int x1, int y1, int x2, int y2)
            {
                foreach (var (name, x, y) in new[] { ("OnMouseDown", x1, y1), ("OnMouseMove", x2, y2), ("OnMouseUp", x2, y2) })
                    typeof(ScreenshotEditorForm).GetMethod(name, privateFlags)!.Invoke(fillEditor, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
            }
            Draw(30, 30, 90, 70);
            using (var rendered = fillEditor.RenderImage())
            {
                var pixel = rendered.GetPixel(40, 30);
                Check(pixel.B > 240 && pixel.R is > 110 and < 150 && pixel.G is > 110 and < 150, "semi-transparent fill is composited into the saved image");
            }
            var buttons = fillEditor.Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>());
            void Click(string label) => typeof(Button).GetMethod("OnClick", privateFlags)!
                .Invoke(buttons.Single(b => b.Text == label), [EventArgs.Empty]);
            Click("■ Заливка");
            Draw(95, 30, 130, 70);
            Click("□ Контур");
            Draw(35, 35, 75, 60);
            Click("↔ Границы");
            Draw(140, 55, 160, 55);
            Check(fillEditor.SelectedArea.Width == 140 && fillEditor.Marks.Count == 3, "resize after drawing keeps marks");
            using var next = new Bitmap(400, 300);
            using (var g = Graphics.FromImage(next)) g.Clear(Color.Green);
            fillEditor.Append(next, selected);
            fillEditor.Append(background, selected);
            var parts = fillEditor.PreparePartMenu();
            void Navigate(int index)
            {
                fillEditor.PreparePartMenu().Items[index].PerformClick();
                Check(((ToolStripMenuItem)fillEditor.PreparePartMenu().Items[index]).Checked, "active part updates in menu");
            }
            Navigate(1);
            Click("✎");
            Draw(30, 40, 70, 60);
            Navigate(0);
            Draw(50, 45, 65, 55);
            Check(fillEditor.Marks[2].Points[0] == new Point(50, 45), "earlier part retains movable objects");
            Click("■ Заливка");
            Check(fillEditor.Marks[2].FillColor.A == 0, "restyle selected object");
            fillEditor.UndoLast();
            fillEditor.UndoLast();
            Check(fillEditor.Marks[2].Points[0] == new Point(35, 35), "undo style and move");
            Navigate(1);
            Check(fillEditor.Marks.Single().Tool == ScreenshotEditorForm.DrawingTool.Pen, "second part retains its own marks");
            fillEditor.UndoLast();
            Navigate(0);
            Check(fillEditor.Marks.Count == 3, "undo in second part leaves first untouched");
            Navigate(2);
            using var joined = fillEditor.RenderImage();
            Check(joined.Size == new Size(140, 240) && joined.Size == fillEditor.OutputArea.Size &&
                joined.GetPixel(30, 25).ToArgb() == Color.Blue.ToArgb() &&
                joined.GetPixel(90, 30).ToArgb() == Color.White.ToArgb() &&
                joined.GetPixel(60, 100).ToArgb() == Color.Green.ToArgb() &&
                joined.GetPixel(130, 100).A == 0 && joined.GetPixel(60, 200).ToArgb() == Color.White.ToArgb(),
                "three parts preserve opaque fill, outline, ordering and transparent padding");
        }
        var tools = editor.Controls.OfType<FlowLayoutPanel>().Single(panel => panel.FlowDirection == FlowDirection.LeftToRight);
        var actions = editor.Controls.OfType<FlowLayoutPanel>().Single(panel => panel.FlowDirection == FlowDirection.TopDown);
        var actionButtons = actions.Controls.OfType<Button>().ToArray();
        Check(actions.Left >= selected.Right - desktop.X && actionButtons.Length == 6 &&
              actionButtons.Select(button => button.BackColor).Distinct().Count() == 6 &&
              actionButtons.All(button => button.Cursor == Cursors.Arrow),
            "commands form a colored vertical toolbar to the right of the selection");
        Check(actionButtons.Select(button => button.Text).SequenceEqual(new[] { "↶", "⇅", "📌", "⧉", "💾", "✕" }),
            "commands use icons");
        Bitmap? clipboardCopy = null;
        editor.ClipboardWriter = image => clipboardCopy = new Bitmap(image);
        Check(editor.CopyCurrentImage() && clipboardCopy is not null && clipboardCopy.Size == selected.Size,
            "copy command places the rendered selected image in the clipboard writer");
        clipboardCopy?.Dispose();
        using (var selectionEditor = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник"))
        {
            var flagsSelection = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ScreenshotEditorForm).GetField("_tool", flagsSelection)!.SetValue(selectionEditor, ScreenshotEditorForm.DrawingTool.CopyRegion);
            void SelectMouse(string name, int x, int y) => typeof(ScreenshotEditorForm).GetMethod(name, flagsSelection)!
                .Invoke(selectionEditor, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
            SelectMouse("OnMouseDown", 30, 30); SelectMouse("OnMouseMove", 90, 70); SelectMouse("OnMouseUp", 90, 70);
            Check(selectionEditor.CopyRegion == new Rectangle(30, 30, 60, 40), "copy selection uses canvas coordinates");
            Bitmap? selectedCopy = null;
            selectionEditor.ClipboardWriter = image => selectedCopy = new Bitmap(image);
            Check(selectionEditor.CopyCurrentImage() && selectedCopy is not null && selectedCopy.Size == new Size(60, 40),
                "copy selection outputs only the selected region");
            using (var full = selectionEditor.RenderImage())
                Check(selectedCopy!.GetPixel(5, 5) == full.GetPixel(15, 15), "selection highlight is not included in copied image");
            using (var paint = Graphics.FromImage(selectedCopy!)) paint.Clear(Color.Purple);
            selectionEditor.ClipboardReader = () => new Bitmap(selectedCopy!);
            var pasteKey = typeof(ScreenshotEditorForm).GetMethod("ProcessCmdKey", flagsSelection)!;
            Check((bool)pasteKey.Invoke(selectionEditor, [new Message(), Keys.Control | Keys.V])!, "paste shortcut");
            Check(selectionEditor.CopyRegion == null && selectionEditor.Marks.Single().Picture?.Size == new Size(60, 40),
                "paste turns selected pixels into an independent object");
            SelectMouse("OnMouseDown", 80, 60); SelectMouse("OnMouseMove", 95, 65); SelectMouse("OnMouseUp", 95, 65);
            Check(selectionEditor.Marks.Single().Points[0] == new Point(65, 45), "move pasted image");
            SelectMouse("OnMouseDown", 125, 85); SelectMouse("OnMouseUp", 135, 90);
            Check(selectionEditor.Marks.Single().Points[1] == new Point(135, 90), "resize pasted image");
            using (var pasted = selectionEditor.RenderImage())
                Check(pasted.GetPixel(60, 35).ToArgb() == Color.Purple.ToArgb() &&
                    pasted.GetPixel(42, 22).ToArgb() == Color.White.ToArgb(), "paste renders at destination without selection handles");
            selectionEditor.UndoLast();
            selectionEditor.UndoLast();
            selectionEditor.UndoLast();
            Check(selectionEditor.Marks.Count == 0, "undo paste");
            selectedCopy?.Dispose();
            typeof(ScreenshotEditorForm).GetField("_tool", flagsSelection)!.SetValue(selectionEditor, ScreenshotEditorForm.DrawingTool.CopyRegion);
            SelectMouse("OnMouseDown", 30, 30); SelectMouse("OnMouseUp", 90, 70);
            selectionEditor.UndoLast();
            Check(selectionEditor.CopyRegion is null, "undo removes copy selection");
            selectionEditor.ClipboardWriter = image => selectedCopy = new Bitmap(image);
            Check(selectionEditor.CopyCurrentImage() && selectedCopy!.Size == selected.Size, "copy without selection uses full screenshot");
            selectedCopy?.Dispose();
        }
        foreach (var shape in new[] { ScreenshotEditorForm.DrawingTool.Rectangle, ScreenshotEditorForm.DrawingTool.Star,
                     ScreenshotEditorForm.DrawingTool.Heart, ScreenshotEditorForm.DrawingTool.Triangle, ScreenshotEditorForm.DrawingTool.Diamond })
        {
            using var sharp = ScreenshotEditorForm.ShapePath(shape, new Rectangle(10, 10, 100, 80), 0);
            using var rounded = ScreenshotEditorForm.ShapePath(shape, new Rectangle(10, 10, 100, 80), 14);
            Check(rounded.PointCount > sharp.PointCount && rounded.PathPoints.Any(point => !sharp.PathPoints.Contains(point)),
                "corner rounding changes the geometry of each cornered shape");
        }
        using (var roundedEditor = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник"))
        {
            var flagsRounded = BindingFlags.Instance | BindingFlags.NonPublic;
            var radius = (NumericUpDown)typeof(ScreenshotEditorForm).GetField("_cornerRadius", flagsRounded)!.GetValue(roundedEditor)!;
            radius.Value = 12;
            typeof(ScreenshotEditorForm).GetField("_tool", flagsRounded)!.SetValue(roundedEditor, ScreenshotEditorForm.DrawingTool.Rectangle);
            foreach (var step in new[] { ("OnMouseDown", 30, 30), ("OnMouseMove", 100, 80), ("OnMouseUp", 100, 80) })
                typeof(ScreenshotEditorForm).GetMethod(step.Item1, flagsRounded)!.Invoke(roundedEditor, [new MouseEventArgs(MouseButtons.Left, 1, step.Item2, step.Item3, 0)]);
            Check(roundedEditor.Marks.Single().CornerRadius == 12, "each new figure keeps the selected corner radius");
            radius.Value = 0;
            Check(roundedEditor.Marks.Single().CornerRadius == 12, "changing radius does not change existing figures");
            using var roundedImage = roundedEditor.RenderImage();
            Check(roundedImage.Size == selected.Size, "rounded figure renders into the saved image");
        }
        using (var designs = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник"))
        {
            var panel = designs.Controls.OfType<FlowLayoutPanel>().Single(f => f.FlowDirection == FlowDirection.LeftToRight);
            var arrows = panel.Controls.OfType<Button>().Single(b => b.AccessibleName == "Стрелки").ContextMenuStrip!;
            var access = BindingFlags.Instance | BindingFlags.NonPublic;
            void Drag(int x, int y, int u, int v)
            {
                foreach (var (name, a, b) in new[] { ("OnMouseDown", x, y), ("OnMouseUp", u, v) })
                    typeof(ScreenshotEditorForm).GetMethod(name, access)!.Invoke(designs, [new MouseEventArgs(MouseButtons.Left, 1, a, b, 0)]);
            }
            void Pick(string name) => arrows.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == name).PerformClick();
            Pick("Объёмная лента");
            Drag(120, 35, 30, 35);
            using (var ribbon = designs.RenderImage())
                Check(ribbon.GetPixel(62, 50).G < 245, "ribbon curves outside endpoint bounds");
            typeof(Button).GetMethod("OnClick", access)!.Invoke(panel.Controls.OfType<Button>().Single(b => b.Text == "Объекты"), [EventArgs.Empty]);
            Drag(82, 70, 87, 70);
            Check(designs.Marks.Single().Points[0].X == 125, "select and move a curved ribbon by its body");
            Pick("Неоновая");
            Check(designs.Marks.Single().Tool == ScreenshotEditorForm.DrawingTool.NeonArrow, "replace arrow style in place");
            designs.UndoLast();
            Check(designs.Marks.Single().Tool == ScreenshotEditorForm.DrawingTool.Ribbon, "undo design change");
        }
        using (var wide = new Bitmap(1024, 300))
        using (var wideEditor = new ScreenshotEditorForm(wide, new Rectangle(0, 0, 1024, 300),
                   new Rectangle(80, 20, 720, 210), "Прямоугольник"))
        {
            var wideTools = wideEditor.Controls.OfType<FlowLayoutPanel>().Single(panel => panel.FlowDirection == FlowDirection.LeftToRight);
            Check(wideTools.Height == wideTools.Padding.Vertical + wideTools.Controls.OfType<Button>().Max(button => button.Height + button.Margin.Vertical),
                "the drawing toolbar has no empty row when its buttons fit on one line");
        }
        using (var onRight = new ScreenshotEditorForm(background, desktop,
                   new Rectangle(desktop.Right - 130, desktop.Top + 20, 120, 200), "Прямоугольник"))
        {
            var leftActions = onRight.Controls.OfType<FlowLayoutPanel>().Single(panel => panel.FlowDirection == FlowDirection.TopDown);
            Check(leftActions.Right <= onRight.SelectedArea.Left - desktop.X && onRight.ClientRectangle.Contains(leftActions.Bounds),
                "the command toolbar switches to the left near the right screen edge");
        }
        var linesMenu = tools.Controls.OfType<Button>().Single(button => button.AccessibleName == "Линии");
        var arrowsMenu = tools.Controls.OfType<Button>().Single(button => button.AccessibleName == "Стрелки");
        var shapesMenu = tools.Controls.OfType<Button>().Single(button => button.AccessibleName == "Фигуры");
        Check(linesMenu.ContextMenuStrip?.Items.Count == 3 && arrowsMenu.ContextMenuStrip?.Items.Count == 9 &&
              shapesMenu.ContextMenuStrip?.Items.Count == 15, "tools are grouped into compact menus");
        shapesMenu.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text?.Contains("Звезда") == true).PerformClick();
        Check(shapesMenu.AccessibleName == "Фигуры: Звезда" && shapesMenu.FlatAppearance.BorderSize > linesMenu.FlatAppearance.BorderSize,
            "chosen shape updates the group button and highlight");
        typeof(ScreenshotEditorForm).GetField("_tool", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(editor, ScreenshotEditorForm.DrawingTool.Selection);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Mouse(string name, int x, int y)
        {
            var method = typeof(ScreenshotEditorForm).GetMethod(name, flags)!;
            method.Invoke(editor, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
        }
        foreach (var (point, cursor) in new[]
        {
            (new Point(40, 20), Cursors.SizeNS), (new Point(40, 40), Cursors.SizeAll),
            (new Point(5, 5), Cursors.Default)
        })
        {
            Mouse("OnMouseMove", point.X, point.Y);
            Check(editor.Cursor == cursor, "canvas cursor follows the selection hit area");
            Check(tools.Cursor == Cursors.Arrow && tools.Controls.OfType<Button>().All(button => button.Cursor == Cursors.Arrow),
                "toolbar commands retain the arrow cursor after a canvas cursor change");
        }
        Mouse("OnMouseDown", 140, 60);
        Mouse("OnMouseMove", 180, 60);
        Mouse("OnMouseUp", 180, 60);
        Check(editor.SelectedArea == new Rectangle(-180, -80, 160, 80), "resize right edge on negative-coordinate monitor");
        typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, ScreenshotEditorForm.DrawingTool.Line);
        Mouse("OnMouseDown", 30, 40);
        Mouse("OnMouseMove", 100, 40);
        Mouse("OnMouseUp", 100, 40);
        Check(editor.Marks.Count == 1, "line created");
        using (var image = editor.RenderImage())
        {
            Check(image.Size == new Size(160, 80), "render follows adjusted bounds");
            var red = image.GetPixel(40, 20);
            Check(red.R > 180 && red.G < 100 && red.B < 100, "line appears in saved pixels");
            var white = image.GetPixel(5, 5);
            Check(white.R > 240 && white.G > 240 && white.B > 240, "background preserved");
        }
        var key = typeof(ScreenshotEditorForm).GetMethod("OnKeyDown", flags)!;
        key.Invoke(editor, [new KeyEventArgs(Keys.Control | Keys.Z)]);
        Check(editor.Marks.Count == 0, "undo removes the annotation");
        foreach (var tool in new[] { ScreenshotEditorForm.DrawingTool.Pen, ScreenshotEditorForm.DrawingTool.Arrow,
                     ScreenshotEditorForm.DrawingTool.Rectangle, ScreenshotEditorForm.DrawingTool.Ellipse })
        {
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, tool);
            Mouse("OnMouseDown", 30, 30);
            Mouse("OnMouseMove", 90, 70);
            Mouse("OnMouseUp", 90, 70);
        }
        Check(editor.Marks.Count == 4, "pen, arrow, rectangle and ellipse are retained");
        using (var marked = editor.RenderImage())
            Check(marked.Width == 160 && marked.Height == 80, "all drawing tools render into the selection");

        Check(ScreenshotEditorForm.ConstrainShape(new Point(100, 100), new Point(180, 130), true) == new Point(130, 130) &&
              ScreenshotEditorForm.ConstrainShape(new Point(100, 100), new Point(20, 70), true) == new Point(70, 70) &&
              ScreenshotEditorForm.ConstrainShape(new Point(100, 100), new Point(180, 130), false) == new Point(180, 130),
              "Shift constrains shapes in both drag directions");
        foreach (var tool in new[] { ScreenshotEditorForm.DrawingTool.Star, ScreenshotEditorForm.DrawingTool.Heart,
                     ScreenshotEditorForm.DrawingTool.Triangle, ScreenshotEditorForm.DrawingTool.Diamond })
        {
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, tool);
            Mouse("OnMouseDown", 30, 30);
            Mouse("OnMouseMove", 90, 70);
            Mouse("OnMouseUp", 90, 70);
        }
        Check(editor.Marks.Count == 8, "additional shapes are retained");
        using (var marked = editor.RenderImage())
            Check(marked.Width == 160 && marked.Height == 80, "additional shapes render");

        typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, ScreenshotEditorForm.DrawingTool.Curve);
        Mouse("OnMouseDown", 30, 30);
        Mouse("OnMouseDown", 60, 50);
        Mouse("OnMouseDown", 90, 30);
        key.Invoke(editor, [new KeyEventArgs(Keys.Enter)]);
        Check(editor.Marks.Last().Tool == ScreenshotEditorForm.DrawingTool.Curve && editor.Marks.Last().Points.Length == 3,
            "a curve keeps multiple bend points when completed with Enter");
        typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, ScreenshotEditorForm.DrawingTool.Polyline);
        Mouse("OnMouseDown", 30, 30);
        Mouse("OnMouseDown", 60, 50);
        typeof(ScreenshotEditorForm).GetMethod("OnMouseDown", flags)!.Invoke(editor,
            [new MouseEventArgs(MouseButtons.Left, 2, 90, 30, 0)]);
        Check(editor.Marks.Last().Tool == ScreenshotEditorForm.DrawingTool.Polyline && editor.Marks.Last().Points.Length == 3,
            "a polyline keeps its bend points when completed with a double click");
        foreach (var arrow in new[] { ScreenshotEditorForm.DrawingTool.DoubleArrow, ScreenshotEditorForm.DrawingTool.PolylineArrow,
                     ScreenshotEditorForm.DrawingTool.CurveArrow })
        {
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, arrow);
            Mouse("OnMouseDown", 30, 30);
            if (arrow == ScreenshotEditorForm.DrawingTool.DoubleArrow)
            {
                Mouse("OnMouseMove", 90, 70);
                Mouse("OnMouseUp", 90, 70);
            }
            else
            {
                Mouse("OnMouseDown", 60, 50);
                Mouse("OnMouseDown", 90, 30);
                key.Invoke(editor, [new KeyEventArgs(Keys.Enter)]);
            }
            Check(editor.Marks.Last().Tool == arrow, "arrow variant is retained");
        }
        using (var marked = editor.RenderImage())
            Check(marked.Width == 160, "curves and arrow variants render into PNG");

        // Exercise the real mouse handlers, including releasing Shift just before the mouse button.
        bool shift = false;
        editor.ShiftPressed = () => shift;
        foreach (var end in new[] { new Point(100, 60), new Point(30, 60), new Point(100, 25), new Point(30, 25) })
        {
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, ScreenshotEditorForm.DrawingTool.Rectangle);
            shift = true;
            Mouse("OnMouseDown", 65, 45);
            Mouse("OnMouseMove", end.X, end.Y);
            shift = false;
            Mouse("OnMouseUp", end.X, end.Y);
            var points = editor.Marks.Last().Points;
            Check(Math.Abs(points[1].X - points[0].X) == Math.Abs(points[1].Y - points[0].Y), "Shift rectangle stays square after mouse release");
        }
        foreach (var path in new[] { ScreenshotEditorForm.DrawingTool.Polyline, ScreenshotEditorForm.DrawingTool.Curve,
                     ScreenshotEditorForm.DrawingTool.PolylineArrow, ScreenshotEditorForm.DrawingTool.CurveArrow })
        {
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(editor, path);
            int before = editor.Marks.Count;
            shift = false;
            Mouse("OnMouseDown", 30, 30);
            Mouse("OnMouseDown", 60, 50);
            shift = true;
            Mouse("OnMouseDown", 90, 30);
            shift = false;
            Check(editor.Marks.Count == before + 1 && editor.Marks.Last().Tool == path && editor.Marks.Last().Points.Length == 3,
                "Shift+click finishes each path and arrow variant");
            Mouse("OnMouseDown", 40, 35);
            key.Invoke(editor, [new KeyEventArgs(Keys.Escape)]);
            Check(editor.Marks.Count == before + 1, "a finished path is independent of the next path");
        }
        var hintMenu = linesMenu.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text?.Contains("Ломаная") == true);
        hintMenu.PerformClick();
        Check(tools.Controls.OfType<Label>().Any(label => label.Text.Contains("Shift+щелчок")), "Russian path completion hint is present");
        using var textEditor = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник");
        typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(textEditor, ScreenshotEditorForm.DrawingTool.Text);
        var mouseDown = typeof(ScreenshotEditorForm).GetMethod("OnMouseDown", flags)!;
        mouseDown.Invoke(textEditor, [new MouseEventArgs(MouseButtons.Left, 1, 30, 35, 0)]);
        var input = textEditor.Controls.OfType<TextBox>().Single();
        input.Text = "Тест";
        var processKey = typeof(ScreenshotEditorForm).GetMethod("ProcessCmdKey", flags)!;
        object[] enterArgs = [new Message(), Keys.Enter];
        Check((bool)processKey.Invoke(textEditor, enterArgs)!, "Enter is handled while inline text is active");
        Check(!textEditor.Controls.OfType<TextBox>().Any() && textEditor.Marks.Single().Text == "Тест" &&
              textEditor.Marks.Single().Points[0] == new Point(30, 35), "Enter applies inline text at the clicked point");
        mouseDown.Invoke(textEditor, [new MouseEventArgs(MouseButtons.Left, 1, 40, 50, 0)]);
        input = textEditor.Controls.OfType<TextBox>().Single();
        input.Text = "Ещё";
        typeof(Control).GetMethod("OnLostFocus", flags)!.Invoke(input, [EventArgs.Empty]);
        Check(textEditor.Marks.Count == 2 && textEditor.Marks[1].Text == "Ещё", "losing focus applies inline text");
        mouseDown.Invoke(textEditor, [new MouseEventArgs(MouseButtons.Left, 1, 50, 60, 0)]);
        textEditor.Controls.OfType<TextBox>().Single().Text = "отмена";
        key.Invoke(textEditor, [new KeyEventArgs(Keys.Escape)]);
        Check(textEditor.Marks.Count == 2 && textEditor.DialogResult != DialogResult.Cancel,
            "Escape cancels inline input without cancelling the screenshot");
        using (var marked = textEditor.RenderImage())
        {
            bool redText = false;
            for (int y = 15; y < 50 && !redText; y++)
                for (int x = 10; x < 100; x++)
                {
                    var pixel = marked.GetPixel(x, y);
                    if (pixel.R > 150 && pixel.G < 150 && pixel.B < 150) { redText = true; break; }
                }
            Check(redText, "committed inline text is rendered into the saved image");
        }
        typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(textEditor, ScreenshotEditorForm.DrawingTool.Objects);
        mouseDown.Invoke(textEditor, [new MouseEventArgs(MouseButtons.Left, 2, 34, 39, 0)]);
        var reopened = textEditor.Controls.OfType<TextBox>().Single();
        Check(reopened.Text == "Тест", "double-click restores the previous text");
        reopened.Text = "Правка";
        processKey.Invoke(textEditor, enterArgs);
        Check(textEditor.Marks.Count == 2 && textEditor.Marks[0].Text == "Правка", "edit text in place");
        key.Invoke(textEditor, [new KeyEventArgs(Keys.Delete)]);
        Check(textEditor.Marks.Single().Text == "Ещё", "delete selected text");
        textEditor.UndoLast();
        textEditor.UndoLast();
        Check(textEditor.Marks[0].Text == "Тест", "undo deletion and text edit in stacking order");
        UiLanguage.Configure("en");
        try
        {
            using var english = new ScreenshotEditorForm(background, desktop, selected, "Прямоугольник");
            var buttons = english.Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>());
            Check(buttons.Any(button => button.AccessibleName == "Text") &&
                  buttons.Any(button => button.AccessibleName == "Save screenshot") &&
                  buttons.Any(button => button.AccessibleName == "Copy image") &&
                  buttons.Any(button => button.AccessibleName == "Lines") &&
                  buttons.Any(button => button.AccessibleName == "Arrows") &&
                  buttons.Any(button => button.AccessibleName == "Shapes"),
                "English screenshot editor tools are localized");
            typeof(ScreenshotEditorForm).GetField("_tool", flags)!.SetValue(english, ScreenshotEditorForm.DrawingTool.Text);
            mouseDown.Invoke(english, [new MouseEventArgs(MouseButtons.Left, 1, 30, 35, 0)]);
            Check(english.Controls.OfType<TextBox>().Single().AccessibleName!.StartsWith("Screenshot text"),
                "English inline input is localized");
        }
        finally { UiLanguage.Configure("ru"); }

        using var circle = new ScreenshotEditorForm(background, desktop, new Rectangle(-180, -80, 80, 80), "Круг");
        using (var image = circle.RenderImage())
            Check(image.GetPixel(0, 0).A == 0 && image.GetPixel(40, 40).A > 0, "circle alpha retained");

        var folder = Path.Combine(Path.GetTempPath(), "kliker-capture-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new AppSettings { ScreenshotFolder = folder, ScreenshotPrefix = "test" };
            using var image = editor.RenderImage();
            var first = CaptureService.SaveEdited(editor.SelectedArea, "Прямоугольник", "example", settings, folder, image);
            var second = CaptureService.SaveEdited(editor.SelectedArea, "Прямоугольник", "example", settings, folder, image);
            Check(first.Path != second.Path && File.Exists(first.Path) && File.Exists(second.Path), "saving avoids overwrites");
            using var opened = new Bitmap(first.Path);
            Check(opened.Size == editor.SelectedArea.Size, "saved PNG dimensions");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        Console.WriteLine("Screenshot editor tests passed.");
    }
}
