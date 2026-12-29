using System.Reflection;

namespace KlikerBlocks;

internal static class MainWindowLayoutSmoke
{
    internal static void GraphFiles()
    {
        UiLanguage.Configure("ru");
        var folder = Directory.CreateTempSubdirectory("Примеры графов ");
        try
        {
            string path = Path.Combine(folder.FullName, "Живая печать.KLB");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Examples", "Notepad_live_typing.klb"), path);
            string other = Path.Combine(AppContext.BaseDirectory, "Examples", "Notepad_dialog.klb");
            var expected = ProjectCompatibility.Read(path);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            using var form = new MainForm(uiPreview: true, openPath: Program.ProjectPathFromArguments([path]))
                { StartPosition = FormStartPosition.Manual, Location = new Point(10, 10), Opacity = 0, ShowInTaskbar = false };
            T Field<T>(string name) => (T)typeof(MainForm).GetField(name, flags)!.GetValue(form)!;
            static void Check(bool passed, string name)
            {
                if (!passed) throw new InvalidOperationException("File open: " + name);
            }
            static bool Drop(Control control, params string[] files)
            {
                var data = new DataObject(DataFormats.FileDrop, files);
                var args = new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
                typeof(Control).GetMethod("OnDragEnter", flags)!.Invoke(control, [args]);
                if (args.Effect != DragDropEffects.Copy || !control.AllowDrop) return false;
                typeof(Control).GetMethod("OnDragDrop", flags)!.Invoke(control, [args]);
                return args.Effect == DragDropEffects.Copy;
            }
            form.Show();
            Application.DoEvents();
            var graph = Field<GraphCanvas>("_graph");
            var code = Field<RichTextBox>("_graphCode");
            Check(Field<string>("_file") == path && Field<object?>("_cancel") == null &&
                GraphCodeCodec.Serialize(Field<ProjectModel>("_project")) == GraphCodeCodec.Serialize(expected), "open without running");
            Check(Program.ProjectPathFromArguments(["--scheduled-run", path]) == null &&
                Program.ProjectPathFromArguments(["note.klnote"]) == null, "separate launches");
            Check(!Drop(graph, path, other) && !Drop(graph, "image.png"), "reject unsupported drops");
            Check(Drop(graph, other) && Field<string>("_file") == other, "canvas");
            typeof(MainForm).GetMethod("SwitchEditorView", flags)!.Invoke(form, [true]);
            var original = Field<ProjectModel>("_project").Nodes.Count;
            Check(Drop(code, path) && GraphCodeCodec.Parse(code.Text).Count == expected.Nodes.Count &&
                Field<bool>("_codeDirty") && Field<ProjectModel>("_project").Nodes.Count == original, "code draft");
            typeof(MainForm).GetMethod("SwitchEditorView", flags)!.Invoke(form, [false]);
            Check(Field<ProjectModel>("_project").Nodes.Count == expected.Nodes.Count, "apply draft");
            string raw = Path.Combine(folder.FullName, "Исходный код.txt");
            File.WriteAllText(raw, GraphCodeCodec.Serialize(expected));
            using var fresh = new MainForm(uiPreview: true)
                { StartPosition = FormStartPosition.Manual, Location = new Point(10, 10), Opacity = 0, ShowInTaskbar = false };
            fresh.Show();
            Application.DoEvents();
            var canvas = (GraphCanvas)typeof(MainForm).GetField("_graph", flags)!.GetValue(fresh)!;
            Check(Drop(canvas, raw) && ((ProjectModel)typeof(MainForm).GetField("_project", flags)!.GetValue(fresh)!).Nodes.Count ==
                expected.Nodes.Count, "plain text graph on new canvas");
            Console.WriteLine($"Graph file launch, canvas drop, plain text and code draft passed ({expected.Nodes.Count} blocks).");
        }
        finally { folder.Delete(true); }
    }

    internal static void Run()
    {
        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control control in root.Controls)
            {
                yield return control;
                foreach (var child in Descendants(control)) yield return child;
            }
        }
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Main window layout: " + message);
        }
        static bool clientContains(Form form, Control control) =>
            form.RectangleToScreen(form.ClientRectangle).Contains(control.RectangleToScreen(control.ClientRectangle));
        foreach (string language in new[] { "ru", "en" })
        {
            UiLanguage.Configure(language);
            using var form = new MainForm(uiPreview: true) { StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000), ShowInTaskbar = false };
            form.Show();
            Application.DoEvents();
            var children = Descendants(form).ToArray();
            var propertyTitle = (Control)typeof(MainForm).GetField("_selection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            var logButton = children.OfType<Button>().Single(b => b.AccessibleName == (language == "ru"
                ? "Открыть журнал в отдельном окне" : "Open journal in a separate window"));
            var graph = (GraphCanvas)typeof(MainForm).GetField("_graph", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            var fields = (FlowLayoutPanel)typeof(MainForm).GetField("_fields", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            bool addedWhileVisible = false;
            fields.ControlAdded += (_, _) => addedWhileVisible |= fields.Visible;
            var barcode = BlockCatalog.Create("ReadBarcode", 0, 0);
            graph.Project.Nodes.Add(barcode);
            foreach (var node in new[] { graph.Project.Nodes.First(), barcode })
            {
                graph.Select(node);
                Application.DoEvents();
                Check(fields.Visible && fields.Controls.Count > 0, "selected block properties are populated");
                Check(propertyTitle.Text == UiLanguage.T(BlockCatalog.Get(node.Kind).Title), "property title follows selection");
            }
            Check(!addedWhileVisible, "property fields are built before the panel is shown");
            var menu = form.MainMenuStrip!;
            Check(menu.Items.Count == 8 && menu.CanOverflow, "compact menu with overflow " + language);
            var tools = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == (language == "ru" ? "Инструменты" : "Tools"));
            var settings = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == (language == "ru" ? "Настройки" : "Settings"));
            Check(tools.DropDownItems.Count >= 2 && settings.DropDownItems.Count >= 2, "grouped commands available");
            var aiButton = children.OfType<ToolStrip>().SelectMany(t => t.Items.OfType<ToolStripButton>())
                .Single(button => button.Text == (language == "ru" ? "ИИ" : "AI"));
            foreach (int width in new[] { 1500, 1100, 1000, 1300 })
            {
                form.Width = width;
                Application.DoEvents();
                var client = form.RectangleToScreen(form.ClientRectangle);
                var properties = propertyTitle.RectangleToScreen(propertyTitle.ClientRectangle);
                var log = logButton.RectangleToScreen(logButton.ClientRectangle);
                Check(properties.Width >= 200 && client.Contains(properties), $"properties visible at {width}: {properties.Width}");
                Check(log.Width >= 20 && client.Contains(log), $"journal button visible at {width}");
                Check(aiButton.Alignment == ToolStripItemAlignment.Right && aiButton.Placement == ToolStripItemPlacement.Main &&
                    aiButton.Bounds.Right <= aiButton.Owner!.ClientSize.Width, $"AI button visible at the top right at {width}");
                Check(form.ClientSize.Width == form.Controls.OfType<TableLayoutPanel>().First().Width,
                    $"root fits the window at {width}");
            }
            var paletteToggle = children.OfType<ToolStrip>().SelectMany(t => t.Items.OfType<ToolStripButton>())
                .Single(b => b.Text?.Contains(language == "ru" ? "Скрыть блоки" : "Hide blocks") == true);
            paletteToggle.PerformClick();
            Application.DoEvents();
            Check(clientContains(form, propertyTitle), "properties visible with palette collapsed");
            paletteToggle.PerformClick();
            Application.DoEvents();
            Check(clientContains(form, propertyTitle), "properties visible after palette reopens");
            form.Close();
        }
        UiLanguage.Configure("ru");
        Console.WriteLine("Main window layout tests passed (RU/EN).");
    }
}
