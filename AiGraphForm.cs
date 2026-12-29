using static KlikerBlocks.AiGraphText;

namespace KlikerBlocks;

internal sealed partial class AiGraphForm : Form
{
    private readonly TextBox _description = new()
    {
        Dock = DockStyle.Fill, Multiline = true, MaxLength = 0, ScrollBars = ScrollBars.Vertical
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

    private readonly Label _phase = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    private readonly ProgressBar _activity = new() { Dock = DockStyle.Top, Height = 5, Visible = false,
        Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 35 };
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 250 };
    private long _started, _retryAt;
    private string _step = "";

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
        Close();
        return true;
    }

    private void UpdatePhase()
    {
        long seconds = Math.Max(0, (_retryAt - Environment.TickCount64 + 999) / 1000);
        var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - _started);
        _phase.Text = _step + (seconds > 0 ? Local($" через {seconds} с", $" in {seconds} s") : "")
            + $"   ·   {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
    }

    internal void Working(string step, string detail, int delay = 0)
    {
        _step = step;
        _status.Text = detail;
        _phase.ForeColor = delay > 0 ? Color.SaddleBrown : Color.FromArgb(29, 91, 202);
        _retryAt = Environment.TickCount64 + delay * 1000L;
        if (!_clock.Enabled)
        {
            _started = Environment.TickCount64;
            _activity.Visible = true;
            _clock.Start();
        }
        UpdatePhase();
    }

    internal void Finish(string title, Color color)
    {
        _clock.Stop();
        _activity.Visible = false;
        _phase.Text = title;
        _phase.ForeColor = color;
    }

    public string? GeneratedCode { get; private set; }

    public AiGraphForm() : this(AiGraphSettings.Local) { }

    internal AiGraphForm(AiGraphSettings store)
    {
        Text = Local("Создание графа с ИИ", "Generate a graph with AI");
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(840, 680);
        MinimumSize = new Size(740, 610);
        Font = SystemFonts.MessageBoxFont;
        MinimizeBox = false;
        ShowInTaskbar = false;

        _description.PlaceholderText = Local("Например: подожди 500 миллисекунд и запиши в журнал сообщение «Готово».",
            "For example: wait 500 milliseconds, then write ‘Done’ to the journal.");
        BackColor = Color.FromArgb(246, 248, 252);
        ForeColor = Color.FromArgb(30, 45, 68);
        _code.BackColor = Color.White;
        _sharing.ForeColor = Color.FromArgb(71, 85, 105);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 11, Padding = new Padding(14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (int height in new[] { 92, 33, 29, 40, -38, 42, 38, 26, -62, 42, 68 })
            layout.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.Percent, -height));
        void Wide(Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }
        Label Heading(string title) => new() { Text = title, Dock = DockStyle.Fill,
            Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        void Style(Button button, Color accent)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Padding = new Padding(9, 2, 9, 2);
            button.MinimumSize = new Size(0, 31);
            button.Anchor = AnchorStyles.Left;
            var muted = Color.FromArgb((accent.R + 4 * 255) / 5, (accent.G + 4 * 255) / 5, (accent.B + 4 * 255) / 5);
            void PaintState() => button.BackColor = button.Enabled ? accent : muted;
            button.ForeColor = Color.White;
            button.EnabledChanged += (_, _) => PaintState();
            PaintState();
        }
        Style(_settings, Color.FromArgb(65, 87, 119));
        Style(_promptButton, Color.FromArgb(107, 70, 174));
        Style(_generate, Color.FromArgb(29, 91, 202));
        Style(_insert, Color.FromArgb(16, 125, 79));
        var promptLabel = Local("Что должен делать граф?", "What should the graph do?");
        var modelRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _provider.AccessibleName = Local("Облачная модель", "Cloud model");
        modelRow.Controls.Add(new Label { Text = _provider.AccessibleName, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        modelRow.Controls.Add(_provider, 1, 0);
        AddLocalRow(modelRow);
        Wide(modelRow, 0);
        var correctionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        _corrections.AccessibleName = Local("Попытки исправления", "Correction attempts");
        _correctionDelay.AccessibleName = Local("Пауза перед исправлением, сек.", "Delay before correction (s)");
        correctionRow.Controls.AddRange([
            new Label { Text = _corrections.AccessibleName, AutoSize = true, Margin = new Padding(3, 6, 3, 0) },
            _corrections,
            new Label { Text = _correctionDelay.AccessibleName, AutoSize = true, Margin = new Padding(12, 6, 3, 0) },
            _correctionDelay
        ]);
        Wide(correctionRow, 1);
        var diagnosticsRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        diagnosticsRow.Controls.AddRange([_diagnostics, _diagnosticsFile]);
        Wide(diagnosticsRow, 2);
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
        layout.Controls.Add(Heading(promptLabel), 0, 3);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right, WrapContents = false, Margin = Padding.Empty };
        _promptButton.Click += (_, _) => ShowSystemPrompt(store);
        buttons.Controls.AddRange([_settings, _promptButton]);
        layout.Controls.Add(buttons, 1, 3);
        Wide(_description, 4);
        layout.Controls.Add(_generate, 0, 5);
        layout.Controls.Add(_descriptionSize, 1, 5);
        Wide(_sharing, 6);
        _code.AccessibleName = Local("Предпросмотр кода", "Code preview");
        Wide(Heading(_code.AccessibleName), 7);
        Wide(_code, 8);
        _insert.Anchor = AnchorStyles.Right;
        layout.Controls.Add(_insert, 1, 9);
        layout.Controls.Add(_phase, 0, 9);
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        _status.Padding = new Padding(8, 0, 8, 0);
        _status.AutoEllipsis = true;
        panel.Controls.Add(_status);
        panel.Controls.Add(_activity);
        Wide(panel, 10);
        Controls.Add(layout);
        _clock.Tick += (_, _) => UpdatePhase();
        Disposed += (_, _) => _clock.Dispose();
        ActiveControl = _description;

        void ClearPreview()
        {
            _code.Clear();
            _insert.Enabled = false;
        }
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
        FormClosing += (_, _) => { _request?.Cancel(); _lifetime.Cancel(); };
        InitModels(store);
    }

    internal static Form CreateSystemPromptView(string? selected = null, string? complete = null)
    {
        var dialog = new Form
        {
            Text = Local("Системный промпт", "System prompt"),
            ClientSize = new Size(820, 590), MinimumSize = new Size(520, 360),
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false,
            Font = SystemFonts.MessageBoxFont
        };
        var prompt = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = selected != null, MaxLength = 0, AcceptsReturn = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 10f), Text = AiGraphGenerator.DefaultInstructions.ReplaceLineEndings(Environment.NewLine),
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
                prompt.Text = (full.Checked ? complete ?? AiGraphGenerator.SystemPrompt : selected).ReplaceLineEndings(Environment.NewLine);
                prompt.Select(0, 0);
            };
            if (complete != null && complete != selected) buttons.Controls.Add(full);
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
        bool cloud = _provider.SelectedIndex > 0;
        string? error = null;
        if (cloud)
        {
            try { _connection = store.Load(AiGraphSettings.OpenRouter); }
            catch (AiGraphException ex) { error = ex.Message; }
        }
        var local = LocalModel;
        _sharing.Text = (local != null && _connection != null
            ? Local($"Сначала {LocalProvider}. При ошибке в OpenRouter уйдут промпт и задание до 2000 байт. Более длинные задания остаются на ПК.",
                $"{LocalProvider} first. On failure, OpenRouter receives the prompt and tasks up to 2,000 bytes. Longer tasks stay local.")
            : local != null ? Local($"Только {LocalProvider} на этом ПК. Переход в OpenRouter отключён.", $"Only {LocalProvider} on this PC. OpenRouter fallback is off.")
            : cloud ? Local("OpenRouter получает описание, промпт и историю исправлений.", "OpenRouter receives your description, prompt and attempt history.")
            : Local("Выберите локальную или облачную модель.", "Select a local or cloud model."))
            + (_prefs.Prompt != null ? Local(" Свой промпт.", " Custom prompt.") :
                local != null ? Local($" Для {LocalProvider} передаётся полный справочник.", $" {LocalProvider} receives the full reference.") : "");
        Finish(local != null || _connection != null ? Local("Готов к работе", "Ready") :
            Local("Настройте модель", "Set up a model"), ForeColor);
        _status.Text = cloud && _connection == null
            ? (error ?? Local("Сохраните ключ OpenRouter в настройках ИИ.", "Save your OpenRouter key in AI settings."))
                + (local != null ? Local($" Пока доступна только {LocalProvider}.", $" Only {LocalProvider} is available for now.") : "")
            : local != null ? LocalProvider + " · " + local : _connection?.Model ?? Local("Выберите модель и опишите задачу.", "Select a model and describe your task.");
        UpdateDescriptionSize();
    }

    private void UpdateDescriptionSize()
    {
        var used = AiGraphGenerator.DescriptionByteCount(_description.Text);
        var limit = AiGraphGenerator.DescriptionByteLimit;
        bool local = LocalModel != null;
        _descriptionSize.Text = local ? $"{used} " + Local("байт", "bytes") +
            (used > limit && _connection != null ? Local(" · только локально", " · local only") : "")
            : $"{used} / {limit} " + Local("байт", "bytes");
        _descriptionSize.ForeColor = !local && used > limit ? Color.Firebrick : SystemColors.ControlText;
        _generate.Enabled = _request is null && (_connection != null || LocalModel != null) && !string.IsNullOrWhiteSpace(_description.Text) && used > 0 && (local || used <= limit);
        _refresh.Enabled = !_discovering && _request == null;
        _load.Text = LocalProvider == AiGraphGenerator.Strata ? Local("Проверить модель", "Check model") : Local("Загрузить в память", "Preload");
        _load.Enabled = _refresh.Enabled && LocalModel != null;
    }

    private async Task GenerateAsync(AiGraphSettings store)
    {
        if (_request is not null) return;
        RefreshConnection(store);
        var cloud = _connection;
        var model = LocalModel;
        if (cloud == null && model == null) return;
        var provider = model != null ? LocalProvider : AiGraphSettings.OpenRouter;
        AiGraphDiagnostics? diagnostics = null;
        if (_diagnostics.Checked)
        {
            try
            {
                diagnostics = AiGraphDiagnostics.Create(AppContext.BaseDirectory, cloud?.ApiKey ?? "");
                _diagnosticsFile.Tag = diagnostics.FilePath;
                _diagnosticsFile.Visible = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Finish(Local("Ошибка диагностики", "Diagnostics error"), Color.Firebrick);
                _status.Text = Local("Не удалось создать журнал диагностики рядом с программой. Проверьте права на запись в папку.",
                    "Could not create the diagnostics log beside the app. Check write permissions for the folder.");
                return;
            }
        }
        using var request = new CancellationTokenSource();
        _request = request;
        _code.Clear();
        SetBusy(true);
        try
        {
            var progress = new Progress<AiGraphGenerator.GenerationProgress>(update =>
            {
                if (IsDisposed || request.IsCancellationRequested || _request != request) return;
                var attempt = Local($"Исправление {update.Attempt} из {update.Total}", $"Correction {update.Attempt} of {update.Total}");
                switch (update.Stage)
                {
                    case AiGraphGenerator.Stage.CorrectionDelay:
                        Working(attempt, provider + " · " + update.Error, update.DelaySeconds);
                        break;
                    case AiGraphGenerator.Stage.Correcting:
                        Working(attempt, Local($"{provider} исправляет код по замечаниям проверки.",
                            $"{provider} is revising the code based on validation feedback."));
                        break;
                    case AiGraphGenerator.Stage.Receiving:
                        Working(Local("Получаем код", "Receiving code"), Local($"Ответ от {provider} поступает частями.", $"Streaming the response from {provider}."));
                        break;
                    default:
                        Working(Local("Ждём ответ", "Waiting for response"), Local($"{provider} принял запрос.", $"{provider} accepted the request."));
                        break;
                }
            });
            string? restored = null;
            var result = await AiGraphGenerator.GeneratePreferredAsync(model, cloud, _description.Text, _prefs.Prompt, request.Token,
                active =>
                {
                    provider = active;
                    bool fallback = model != null && active == AiGraphSettings.OpenRouter;
                    Working(fallback ? Local("Переход на облачную модель", "Switching to cloud") : Local("Создаём граф", "Generating graph"),
                        fallback ? Local($"{LocalProvider} не справился. Запрос передан в OpenRouter.", $"{LocalProvider} failed. Request sent to OpenRouter.")
                            : Local($"{active} обрабатывает описание. Ждём код графа.", $"{active} is processing the task. Waiting for graph code."));
                }, progress, (int)_corrections.Value, (int)_correctionDelay.Value, diagnostics, localProvider: LocalProvider, port: Selection?.Port ?? 8080, onLinkRepair: link => restored = link);
            if (request.IsCancellationRequested || IsDisposed) return;
            Finish(Local("Граф готов", "Graph ready"), Color.SeaGreen);
            _code.Text = result.Code;
            _status.Text = (model != null && result.Provider == AiGraphSettings.OpenRouter ? LocalProvider + " → " : "") + result.Provider + " · " + Local("Проверьте код. После вставки нажмите «Применить код», чтобы заменить блоки текущего графа.",
                "Review the code. After inserting it, select Apply code to replace the blocks in the current graph.");
            if (restored != null)
                _status.Text = Local("Восстановлена связь", "Restored link") + " " + restored + "\n" + _status.Text;
            _insert.Enabled = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            try { diagnostics?.Record("cancelled", "Cancelled by user"); }
            catch (AiGraphException) { }
        }
        catch (AiGraphException error)
        {
            if (!IsDisposed)
            {
                Finish(Local("Не удалось создать граф", "Generation failed"), Color.Firebrick);
                _status.Text = error.Message;
            }
            try { diagnostics?.Record("failure", error.Message); }
            catch (AiGraphException logError) { if (!IsDisposed) _status.Text += "\n" + logError.Message; }
        }
        finally
        {
            _request = null;
            if (!IsDisposed && !request.IsCancellationRequested)
            {
                SetBusy(false);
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
        AddField(Local("Облачная модель", "Cloud model"), model, 1);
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
