using static KlikerBlocks.AiGraphText;

namespace KlikerBlocks;

internal sealed class AiGraphForm : Form
{
    private readonly TextBox _description = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical
    };
    private readonly TextBox _code = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false,
        ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 10f)
    };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _descriptionSize = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
    private readonly Button _settings = new() { Text = Local("Настройки ИИ…", "AI settings…"), AutoSize = true };
    private readonly Button _generate = new() { Text = Local("Создать граф", "Generate graph"), AutoSize = true };
    private readonly Button _insert = new() { Text = Local("Вставить в редактор кода", "Insert into code editor"), AutoSize = true, Enabled = false };
    private readonly ComboBox _provider = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Label _sharing = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly CheckBox _diagnostics = new() { AutoSize = true, Text = Local("Записывать диагностику ИИ", "Record AI diagnostics") };
    private readonly LinkLabel _diagnosticsFile = new() { AutoSize = true, Visible = false, Text = Local("Открыть файл", "Open file") };
    private readonly NumericUpDown _corrections = new()
    {
        Minimum = AiGraphGenerator.MinCorrections, Maximum = AiGraphGenerator.MaxCorrections, Value = AiGraphGenerator.MinCorrections, Width = 60
    };
    private readonly NumericUpDown _correctionDelay = new()
    {
        Minimum = AiGraphGenerator.MinCorrectionDelay, Maximum = AiGraphGenerator.MaxCorrectionDelay, Value = AiGraphGenerator.MinCorrectionDelay, Width = 70
    };
    private CancellationTokenSource? _request;
    private AiGraphConnection? _connection;

    public string? GeneratedCode { get; private set; }

    public AiGraphForm() : this(AiGraphSettings.Local) { }

    internal AiGraphForm(AiGraphSettings store)
    {
        Text = Local("Создание графа с ИИ", "Generate a graph with AI");
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(740, 585);
        MinimumSize = new Size(675, 520);
        Font = SystemFonts.MessageBoxFont;
        MinimizeBox = false;
        ShowInTaskbar = false;

        _description.PlaceholderText = Local("Например: подожди 500 миллисекунд и запиши в журнал сообщение «Готово».",
            "For example: wait 500 milliseconds, then write ‘Done’ to the journal.");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 11, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        var promptLabel = Local("Что должен делать граф?", "What should the graph do?");
        var modelRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _provider.AccessibleName = Local("Модель", "Model");
        modelRow.Controls.Add(new Label { Text = _provider.AccessibleName, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        modelRow.Controls.Add(_provider, 1, 0);
        layout.Controls.Add(modelRow, 0, 0);
        var correctionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        _corrections.AccessibleName = Local("Попытки исправления", "Correction attempts");
        _correctionDelay.AccessibleName = Local("Пауза перед исправлением, сек.", "Delay before correction (s)");
        correctionRow.Controls.AddRange([
            new Label { Text = _corrections.AccessibleName, AutoSize = true, Margin = new Padding(3, 6, 3, 0) },
            _corrections,
            new Label { Text = _correctionDelay.AccessibleName, AutoSize = true, Margin = new Padding(12, 6, 3, 0) },
            _correctionDelay
        ]);
        layout.Controls.Add(correctionRow, 0, 1);
        var diagnosticsRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        diagnosticsRow.Controls.AddRange([_diagnostics, _diagnosticsFile]);
        layout.Controls.Add(diagnosticsRow, 0, 2);
        _diagnosticsFile.LinkClicked += (_, _) =>
        {
            if (_diagnosticsFile.Tag is not string path) return;
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo("notepad.exe") { UseShellExecute = false };
                start.ArgumentList.Add(path);
                System.Diagnostics.Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, Local("Не удалось открыть журнал диагностики.", "Could not open the diagnostics file."), Text);
            }
        };
        _description.AccessibleName = promptLabel;
        layout.Controls.Add(new Label { Text = promptLabel, Dock = DockStyle.Fill }, 0, 3);
        layout.Controls.Add(_description, 0, 4);
        layout.Controls.Add(_descriptionSize, 0, 5);
        layout.Controls.Add(_sharing, 0, 6);
        var previewLabel = Local("Предпросмотр кода", "Code preview");
        _code.AccessibleName = previewLabel;
        layout.Controls.Add(new Label { Text = previewLabel, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 7);
        layout.Controls.Add(_code, 0, 8);
        layout.Controls.Add(_status, 0, 9);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var close = new Button { Text = Local("Закрыть", "Close"), DialogResult = DialogResult.Cancel, AutoSize = true };
        var viewPrompt = new Button { Text = Local("Системный промпт…", "System prompt…"), AutoSize = true };
        viewPrompt.Click += (_, _) => ShowSystemPrompt();
        buttons.Controls.AddRange([_settings, viewPrompt, _generate, _insert, close]);
        layout.Controls.Add(buttons, 0, 10);
        Controls.Add(layout);
        CancelButton = close;
        ActiveControl = _description;

        void ClearPreview()
        {
            _code.Clear();
            _insert.Enabled = false;
        }
        _provider.SelectedIndexChanged += (_, _) =>
        {
            ClearPreview();
            RefreshConnection(store);
        };
        _settings.Click += (_, _) =>
        {
            using var dialog = new AiGraphSettingsForm(store);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                ClearPreview();
                RefreshConnection(store);
            }
        };
        _generate.Click += async (_, _) => await GenerateAsync(store);
        _insert.Click += (_, _) =>
        {
            GeneratedCode = _code.Text;
            DialogResult = DialogResult.OK;
        };
        _description.TextChanged += (_, _) =>
        {
            if (_code.TextLength > 0) { ClearPreview(); RefreshConnection(store); }
            UpdateDescriptionSize();
            _insert.Enabled = false;
        };
        FormClosing += (_, _) => _request?.Cancel();
        _provider.Items.Add("OpenRouter · Nemotron 3.5 Lightning :free");
        _provider.SelectedIndex = 0;
    }

    private void ShowSystemPrompt()
    {
        using var dialog = CreateSystemPromptView();
        dialog.ShowDialog(this);
    }

    internal static Form CreateSystemPromptView(string? selected = null)
    {
        var dialog = new Form
        {
            Text = Local("Системный промпт — только чтение", "System prompt — read-only"),
            ClientSize = new Size(820, 590), MinimumSize = new Size(520, 360),
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false,
            Font = SystemFonts.MessageBoxFont
        };
        var prompt = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 10f), Text = AiGraphGenerator.SystemPrompt.ReplaceLineEndings(Environment.NewLine),
            AccessibleName = dialog.Text
        };
        var close = new Button { Text = Local("Закрыть", "Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.Add(close);
        if (selected is not null)
        {
            var full = new CheckBox { Text = Local("Показать полный справочник", "Show the full block reference"), AutoSize = true, Margin = new Padding(12, 8, 8, 3) };
            prompt.Text = selected.ReplaceLineEndings(Environment.NewLine);
            full.CheckedChanged += (_, _) =>
            {
                prompt.Text = (full.Checked ? AiGraphGenerator.SystemPrompt : selected).ReplaceLineEndings(Environment.NewLine);
                prompt.Select(0, 0);
            };
            buttons.Controls.Add(full);
        }
        dialog.Controls.Add(prompt);
        dialog.Controls.Add(buttons);
        dialog.CancelButton = close;
        dialog.ActiveControl = prompt;
        prompt.Select(0, 0);
        return dialog;
    }

    private void RefreshConnection(AiGraphSettings store)
    {
        _connection = null;
        const string provider = AiGraphSettings.OpenRouter;
        _sharing.Text = Local("OpenRouter получает описание и полный справочник. При исправлении отправляется история попыток.",
            "OpenRouter receives your description and the full reference. Corrections include attempt history.");
        try
        {
            _connection = store.Load(provider);
            _status.Text = _connection is null
                ? Local($"Сохраните ключ {provider} в настройках ИИ, чтобы создать граф.", $"Save your {provider} key in AI settings to generate a graph.")
                : Local("Выбранная модель", "Selected model") + " — " + _connection.Model;
        }
        catch (AiGraphException error) { _status.Text = error.Message; }
        UpdateDescriptionSize();
    }

    private void UpdateDescriptionSize()
    {
        var used = AiGraphGenerator.DescriptionByteCount(_description.Text);
        var limit = AiGraphGenerator.DescriptionByteLimit;
        _descriptionSize.Text = $"{used} / {limit} " + Local("байт", "bytes");
        _descriptionSize.ForeColor = used > limit ? Color.Firebrick : SystemColors.ControlText;
        _generate.Enabled = _request is null && _connection is not null && used > 0 && used <= limit;
    }

    private async Task GenerateAsync(AiGraphSettings store)
    {
        if (_request is not null) return;
        RefreshConnection(store);
        if (_connection is not { } connection) return;
        AiGraphDiagnostics? diagnostics = null;
        if (_diagnostics.Checked)
        {
            try
            {
                diagnostics = AiGraphDiagnostics.Create(AppContext.BaseDirectory, connection.ApiKey);
                _diagnosticsFile.Tag = diagnostics.FilePath;
                _diagnosticsFile.Visible = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _status.Text = Local("Не удалось создать журнал диагностики рядом с программой. Проверьте права на запись в папку.",
                    "Could not create the diagnostics log beside the app. Check write permissions for the folder.");
                return;
            }
        }
        using var request = new CancellationTokenSource();
        _request = request;
        _description.ReadOnly = true;
        _provider.Enabled = _settings.Enabled = _generate.Enabled = _insert.Enabled = false;
        _corrections.Enabled = _correctionDelay.Enabled = _diagnostics.Enabled = false;
        _code.Clear();
        _status.Text = Local($"{connection.Provider} создаёт граф…", $"{connection.Provider} is generating the graph…");
        try
        {
            var progress = new Progress<AiGraphGenerator.GenerationProgress>(update =>
            {
                if (IsDisposed || request.IsCancellationRequested || _request != request) return;
                _status.Text = update.Stage switch
                {
                    AiGraphGenerator.Stage.Receiving => Local("Получаем код графа от OpenRouter…", "Receiving graph code from OpenRouter…"),
                    AiGraphGenerator.Stage.CorrectionDelay => Local(
                        $"Исправление {update.Attempt}/{update.Total} через {update.DelaySeconds} с.\n{update.Error}",
                        $"Correction {update.Attempt}/{update.Total} in {update.DelaySeconds} s.\n{update.Error}"),
                    AiGraphGenerator.Stage.Correcting => Local(
                        $"{connection.Provider} исправляет граф ({update.Attempt}/{update.Total})…",
                        $"{connection.Provider} is correcting the graph ({update.Attempt}/{update.Total})…"),
                    _ => Local("OpenRouter принял запрос. Ждём начала ответа модели…", "OpenRouter accepted the request. Waiting for the model to respond…")
                };
            });
            var code = await AiGraphGenerator.GenerateAsync(connection, _description.Text, request.Token, progress: progress,
                correctionCount: (int)_corrections.Value, correctionDelaySeconds: (int)_correctionDelay.Value, diagnostics: diagnostics);
            if (request.IsCancellationRequested || IsDisposed) return;
            _code.Text = code;
            _status.Text = Local("Проверьте код. После вставки нажмите «Применить код», чтобы заменить блоки текущего графа.",
                "Review the code. After inserting it, select Apply code to replace the blocks in the current graph.");
            _insert.Enabled = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            try { diagnostics?.Record("cancelled", "Cancelled by user"); }
            catch (AiGraphException) { }
        }
        catch (AiGraphException error)
        {
            if (!IsDisposed) _status.Text = error.Message;
            try { diagnostics?.Record("failure", error.Message); }
            catch (AiGraphException logError) { if (!IsDisposed) _status.Text += "\n" + logError.Message; }
        }
        finally
        {
            _request = null;
            if (!IsDisposed && !request.IsCancellationRequested)
            {
                _description.ReadOnly = false;
                _settings.Enabled = _provider.Enabled = true;
                _corrections.Enabled = _correctionDelay.Enabled = _diagnostics.Enabled = true;
                UpdateDescriptionSize();
            }
        }
    }
}

internal sealed class AiGraphSettingsForm : Form
{
    private const string SelectedProvider = AiGraphSettings.OpenRouter;

    public AiGraphSettingsForm(AiGraphSettings store)
    {
        AiGraphConnection? saved = null;
        string? readError = null;

        Text = Local("Настройки ИИ", "AI settings");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new Size(580, 326);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 31, 31, 31, 46, 38, 76, 38 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

        void AddField(string label, Control control, int row)
        {
            layout.Controls.Add(new Label { Text = label, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, row);
            control.Dock = DockStyle.Fill;
            control.AccessibleName = label;
            layout.Controls.Add(control, 1, row);
        }

        void AddWide(Control control, int row)
        {
            control.Dock = DockStyle.Fill;
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }

        var provider = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        provider.Items.Add(SelectedProvider);
        var model = new TextBox { MaxLength = 128 };
        var key = new TextBox { UseSystemPasswordChar = true, MaxLength = 512 };
        AddField(Local("Сервис", "Provider"), provider, 0);
        AddField(Local("Модель", "Model"), model, 1);
        AddField(Local("Ключ API", "API key"), key, 2);
        AddWide(new Label { Text = Local("Ключ зашифрован для текущей учётной записи Windows и сохраняется рядом с программой.",
            "The API key is encrypted for your Windows account and saved beside the app.") }, 3);
        var path = new TextBox { ReadOnly = true, TabStop = false, AccessibleName = Local("Файл настроек ИИ", "AI settings file") };
        AddWide(path, 4);
        var status = new Label();
        AddWide(status, 5);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var save = new Button { Text = Local("Сохранить", "Save"), AutoSize = true };
        var cancel = new Button { Text = Local("Отмена", "Cancel"), DialogResult = DialogResult.Cancel, AutoSize = true };
        var remove = new Button { Text = Local("Удалить ключ", "Remove key"), AutoSize = true, Enabled = saved is not null || readError is not null };
        var check = new Button { Text = Local("Проверить подключение", "Check connection"), AutoSize = true, Enabled = saved is not null };
        buttons.Controls.AddRange([save, cancel, remove, check]);
        AddWide(buttons, 6);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;

        CancellationTokenSource? pendingCheck = null;
        FormClosing += (_, _) => pendingCheck?.Cancel();
        void UpdateCheckButton() => check.Enabled = pendingCheck is null && saved is not null &&
            model.Text.Trim() == saved.Model && key.TextLength == 0;
        void LoadProvider()
        {
            saved = null;
            readError = null;
            try { saved = store.Load(SelectedProvider); }
            catch (AiGraphException error) { readError = error.Message; }
            key.Clear();
            key.PlaceholderText = saved is null ? "" : Local("Оставьте пустым, чтобы сохранить прежний ключ", "Leave blank to keep the saved key");
            model.ReadOnly = true;
            model.Text = saved?.Model ?? AiGraphSettings.ModelFor(SelectedProvider);
            path.Text = store.PathFor(SelectedProvider);
            remove.Enabled = saved is not null || readError is not null;
            status.Text = readError ?? (saved is null ? Local($"Введите ключ API для {SelectedProvider}.", $"Enter an API key for {SelectedProvider}.")
                : Local("Ключ уже сохранён.", "An API key is saved."));
            UpdateCheckButton();
        }
        model.TextChanged += (_, _) => UpdateCheckButton();
        key.TextChanged += (_, _) => UpdateCheckButton();
        provider.SelectedIndexChanged += (_, _) => LoadProvider();
        provider.SelectedIndex = 0;
        check.Click += async (_, _) =>
        {
            if (pendingCheck is not null) return;
            using var request = new CancellationTokenSource();
            pendingCheck = request;
            check.Enabled = save.Enabled = remove.Enabled = provider.Enabled = false;
            model.ReadOnly = key.ReadOnly = true;
            status.Text = Local($"Проверяем сохранённый ключ {SelectedProvider}…", $"Checking the saved {SelectedProvider} key…");
            try
            {
                var connection = store.Load(SelectedProvider) ?? throw new AiGraphException("Сохраните ключ перед проверкой.", "Save your API key before checking the connection.");
                await AiGraphGenerator.CheckConnectionAsync(connection, request.Token);
                if (!request.IsCancellationRequested && !IsDisposed)
                    status.Text = Local("OpenRouter принял ключ. Доступность Nemotron проверяется при создании графа.",
                        "OpenRouter accepted the key. Generate a graph to check Nemotron availability.");
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (AiGraphException error) { if (!request.IsCancellationRequested && !IsDisposed) status.Text = error.Message; }
            finally
            {
                pendingCheck = null;
                if (!request.IsCancellationRequested && !IsDisposed)
                {
                    key.ReadOnly = false;
                    save.Enabled = provider.Enabled = true;
                    remove.Enabled = saved is not null || readError is not null;
                    UpdateCheckButton();
                }
            }
        };

        save.Click += (_, _) =>
        {
            try
            {
                var enteredKey = key.Text.Trim();
                store.Save(new(SelectedProvider, model.Text.Trim(), enteredKey.Length == 0 ? store.Load(SelectedProvider)?.ApiKey ?? "" : enteredKey));
                key.Clear();
                DialogResult = DialogResult.OK;
            }
            catch (AiGraphException error) { status.Text = error.Message; }
        };
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Local($"Удалить сохранённый ключ и настройки {SelectedProvider}?", $"Remove the saved {SelectedProvider} key and settings?"),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                store.Clear(SelectedProvider);
                key.Clear();
                DialogResult = DialogResult.OK;
            }
            catch (AiGraphException error) { status.Text = error.Message; }
        };
    }
}
