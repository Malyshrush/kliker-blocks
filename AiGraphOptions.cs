using static KlikerBlocks.AiGraphText;

namespace KlikerBlocks;

internal sealed partial class AiGraphForm
{
    private readonly ComboBox _local = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button _refresh = new() { AutoSize = true, Text = Local("Обновить", "Refresh") };
    private readonly Button _load = new() { AutoSize = true, Text = Local("Загрузить в память", "Preload") };
    private readonly Button _promptButton = new() { AutoSize = true, Text = Local("Системный промпт…", "System prompt…") };
    private readonly Label _localState = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private GraphPreferences _prefs = new();
    private bool _updating, _discovering;
    private readonly CancellationTokenSource _lifetime = new();
    private LocalChoice? Selection => _local.SelectedItem as LocalChoice;
    private string? LocalModel => Selection?.Name;
    private string LocalProvider => Selection?.Provider ?? AiGraphGenerator.Ollama;
    private readonly ToolTip _modelTip = new();

    private void AddLocalRow(TableLayoutPanel row)
    {
        _refresh.AccessibleDescription = Local("Найти установленные модели Ollama и Strata", "Find installed Ollama and Strata models");
        _modelTip.SetToolTip(_refresh, _refresh.AccessibleDescription);
        row.ColumnCount = 4;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowCount = 3;
        foreach (int height in new[] { 32, 34, 24 }) row.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        row.SetColumnSpan(_provider, 3);
        _local.AccessibleName = Local("Локальная модель", "Local model");
        row.Controls.Add(new Label { Dock = DockStyle.Fill, Text = _local.AccessibleName, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        row.Controls.Add(_local, 1, 1);
        row.Controls.Add(_refresh, 2, 1);
        row.Controls.Add(_load, 3, 1);
        row.Controls.Add(_localState, 0, 2);
        row.SetColumnSpan(_localState, 4);
    }

    private void InitModels(AiGraphSettings store)
    {
        string? warning = null;
        try { _prefs = GraphPreferences.Load(store); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { warning = Local("Настройки моделей недоступны. Выберите модель заново.", "Cannot read preferences. Select models again."); }
        var none = Local("Не выбрана", "None");
        _provider.Items.AddRange([none, "OpenRouter · Nemotron 3.5 Lightning :free"]);
        _provider.SelectedIndex = _prefs.Cloud ? 1 : 0;
        _local.Items.Add(none);
        if (_prefs.Model != null) _local.Items.Add(new LocalChoice(_prefs.Provider, _prefs.Model, _prefs.Port, false));
        _local.SelectedIndex = _local.Items.Count - 1;
        RefreshConnection(store);
        if (warning != null) _status.Text = warning;
        void Changed(object? sender, EventArgs e)
        {
            if (_updating) return;
            _prefs = _prefs with { Cloud = _provider.SelectedIndex > 0, Model = LocalModel, Provider = LocalProvider, Port = Selection?.Port ?? 8080 };
            _code.Clear();
            _insert.Enabled = false;
            RefreshConnection(store);
            if (sender == _local) _localState.Text = LocalHint();
            try { _prefs.Save(store); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _status.Text = Local("Выбор действует только в этом окне. Нет доступа к файлу настроек.", "Selection applies only in this window. Cannot save preferences."); }
        }
        _provider.SelectedIndexChanged += Changed;
        _local.SelectedIndexChanged += Changed;
        Shown += async (_, _) => await Discover();
        _refresh.Click += async (_, _) => await Discover();
        _load.Click += async (_, _) =>
        {
            if (LocalModel is not string model || _request != null) return;
            using var request = new CancellationTokenSource();
            _request = request;
            SetBusy(true);
            _localState.Text = LocalProvider == AiGraphGenerator.Strata ? Local("Проверка модели Strata…", "Checking Strata model…")
                : Local("Загрузка модели в память…", "Loading model into memory…");
            try
            {
                if (LocalProvider == AiGraphGenerator.Strata)
                {
                    var active = await AiGraphGenerator.RequireStrata(model, Selection!.Port, request.Token);
                    if (IsDisposed) return;
                    _updating = true;
                    try { _local.Items[_local.SelectedIndex] = active; }
                    finally { _updating = false; }
                }
                else await AiGraphGenerator.PreloadAsync(model, request.Token);
                if (!IsDisposed)
                {
                    _localState.Text = Local("Модель доступна", "Model available") + " · " + model;
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (AiGraphException ex) { if (!IsDisposed) _localState.Text = ex.Message; }
            finally { _request = null; if (!IsDisposed) SetBusy(false); }
        };
        void StopDiscovery(object? sender, EventArgs e)
        {
            Disposed -= StopDiscovery;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _modelTip.Dispose();
        }
        Disposed += StopDiscovery;
    }

    private string LocalHint() => Selection switch
    {
        null => Local("Обновить — найти установленные модели Ollama и Strata.", "Refresh — find installed Ollama and Strata models."),
        { Provider: AiGraphGenerator.Strata, Ready: false, MissingEngine: true } =>
            Local("Strata не находит движок. Проверьте компоненты в Strata и запустите модель.", "Strata engine missing. Check components and start the model in Strata."),
        { Provider: AiGraphGenerator.Strata, Ready: false } => Local("Нет связи с моделью через API Strata. Нажмите «Проверить модель».", "Strata API unavailable. Click Check model."),
        { Provider: AiGraphGenerator.Strata } item => Local($"Модель доступна в Strata на порту {item.ActivePort ?? item.Port}.",
            $"Strata model available on port {item.ActivePort ?? item.Port}."),
        { Ready: false } => Local("Запустите Ollama и проверьте выбранную модель.", "Start Ollama and check the selected model."),
        _ => Local("Ollama загрузит модель при первом запросе или по кнопке выше.", "Ollama loads the model on first request or via Preload.")
    };

    private async Task Discover()
    {
        if (_discovering || _request != null) return;
        _discovering = true;
        _refresh.Enabled = _load.Enabled = false;
        _localState.Text = Local("Ищем модели Ollama и Strata…", "Looking for Ollama and Strata models…");
        try
        {
            var (models, online) = await AiGraphGenerator.DiscoverModels(_lifetime.Token);
            if (IsDisposed) return;
            var selected = Selection;
            _updating = true;
            while (_local.Items.Count > 1) _local.Items.RemoveAt(1);
            foreach (var item in models) _local.Items.Add(item);
            var match = models.FirstOrDefault(x => x.Name == selected?.Name && x.Provider == selected.Provider && x.Port == selected.Port);
            if (match == null && selected != null) _local.Items.Add(selected with { Ready = false });
            _local.SelectedIndex = selected == null ? 0 : match == null ? _local.Items.Count - 1 : _local.Items.IndexOf(match);
            int strata = models.Count(x => x.Provider == AiGraphGenerator.Strata);
            string count = online ? (models.Length - strata).ToString() : Local("нет связи", "offline");
            _localState.Text = selected != null ? LocalHint() : $"Ollama · {count}     Strata · {strata}     " + LocalHint();
        }
        catch (OperationCanceledException) { }
        catch (AiGraphException ex) { if (!IsDisposed) _localState.Text = ex.Message; }
        finally
        {
            _discovering = _updating = false;
            if (!IsDisposed) UpdateDescriptionSize();
        }
    }

    private void SetBusy(bool busy)
    {
        _local.Enabled = _provider.Enabled = _settings.Enabled = _promptButton.Enabled = !busy;
        _corrections.Enabled = _correctionDelay.Enabled = _diagnostics.Enabled = !busy;
        _description.ReadOnly = busy;
        _insert.Enabled = !busy && _code.TextLength > 0;
        UpdateDescriptionSize();
    }

    private void ShowSystemPrompt(AiGraphSettings store)
    {
        using var dialog = CreateSystemPromptView();
        var prompt = dialog.Controls.OfType<TextBox>().Single();
        var buttons = dialog.Controls.OfType<FlowLayoutPanel>().Single();
        prompt.Text = AiGraphGenerator.EditableInstructions(_prefs.Prompt).ReplaceLineEndings(Environment.NewLine);
        var initial = prompt.Text;
        dialog.FormClosing += (_, e) =>
        {
            if (dialog.DialogResult != DialogResult.OK && prompt.Text != initial && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = MessageBox.Show(dialog, Local("Закрыть без сохранения изменений?", "Discard unsaved changes?"),
                    dialog.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes;
        };
        var save = new Button { Text = Local("Сохранить", "Save"), AutoSize = true };
        var reset = new Button { Text = Local("Восстановить исходный", "Restore original"), AutoSize = true };
        reset.Click += (_, _) => { prompt.Text = AiGraphGenerator.DefaultInstructions.ReplaceLineEndings(Environment.NewLine); prompt.Select(0, 0); };
        save.Click += (_, _) =>
        {
            var value = prompt.Text.ReplaceLineEndings("\n");
            if (string.IsNullOrWhiteSpace(value) || value.Length > 500000 ||
                (_connection != null && value.Contains(_connection.ApiKey)))
            {
                MessageBox.Show(dialog, Local("Введите от 1 до 500 000 символов без ключа API.", "Enter 1–500,000 characters without an API key."));
                return;
            }
            var updated = _prefs with { Prompt = value == AiGraphGenerator.DefaultInstructions ? null : value };
            try { updated.Save(store); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { MessageBox.Show(dialog, Local("Не удалось сохранить промпт. Проверьте права на запись.", "Cannot save prompt. Check write permissions.")); return; }
            _prefs = updated;
            dialog.DialogResult = DialogResult.OK;
        };
        var preview = new Button { Text = Local("Итоговый промпт…", "Final prompt…"), AutoSize = true };
        preview.Click += (_, _) =>
        {
            var text = AiGraphGenerator.CurrentPrompt(prompt.Text.ReplaceLineEndings("\n"), _description.Text,
                LocalModel ?? AiGraphSettings.NemotronModel, LocalModel != null);
            using var view = CreateSystemPromptView(text);
            view.ShowDialog(dialog);
        };
        buttons.Controls.AddRange([save, reset, preview]);
        dialog.Controls.Add(new Label { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6),
            Text = Local("Здесь сохраняются ваши инструкции. Возможности программы и справочник блоков добавляются автоматически из текущей версии. Не вводите секреты.",
                "Edit your saved instructions here. Current capabilities and the block reference are added automatically. Do not enter secrets.") });
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _code.Clear();
        _insert.Enabled = false;
        RefreshConnection(store);
    }
}
