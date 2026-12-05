using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KlikerBlocks;

internal sealed record TelegramSendResult(long MessageId);

internal static class TelegramBotSettings
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Kliker Blocks Telegram credential v1");
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KLIKER Blocks", "telegram-token.bin");

    public static string LoadToken()
    {
        if (!File.Exists(FilePath))
            throw new InvalidOperationException(UiLanguage.T("Настройте токен бота в меню «Настройки → Telegram» перед запуском блока."));
        try
        {
            return UnprotectToken(File.ReadAllBytes(FilePath));
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new InvalidOperationException(UiLanguage.T("Не удалось прочитать защищённый токен Telegram. Задайте его заново в настройках."));
        }
    }

    public static void SaveToken(string token)
    {
        token = token.Trim();
        if (!TelegramTools.IsValidTokenFormat(token))
            throw new InvalidOperationException(UiLanguage.T("Проверьте формат токена Telegram Bot API."));
        var protectedBytes = ProtectToken(token);
        try
        {
            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            var temporary = FilePath + ".tmp";
            File.WriteAllBytes(temporary, protectedBytes);
            File.Move(temporary, FilePath, true);
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(UiLanguage.T("Не удалось сохранить защищённый токен Telegram."));
        }
        finally { CryptographicOperations.ZeroMemory(protectedBytes); }
    }

    internal static byte[] ProtectToken(string token)
    {
        var clearBytes = Encoding.UTF8.GetBytes(token);
        byte[]? protectedBytes = null;
        try
        {
            protectedBytes = ProtectedData.Protect(clearBytes, Entropy, DataProtectionScope.CurrentUser);
            return protectedBytes;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
        }
    }

    internal static string UnprotectToken(byte[] protectedBytes)
    {
        var clearBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        try { return new UTF8Encoding(false, true).GetString(clearBytes); }
        finally { CryptographicOperations.ZeroMemory(clearBytes); }
    }

    public static void ClearToken()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(UiLanguage.T("Не удалось удалить защищённый токен Telegram."));
        }
    }

    public static bool IsConfigured => File.Exists(FilePath);
}

internal static class TelegramTools
{
    private const long MaxFileBytes = 50_000_000;
    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal static bool IsValidTokenFormat(string token)
    {
        var separator = token.IndexOf(':');
        return token.Length is >= 20 and <= 256 && separator > 0 && separator < token.Length - 1 &&
            token[..separator].All(char.IsAsciiDigit) &&
            token[(separator + 1)..].All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-');
    }

    public static async Task<TelegramSendResult> SendAsync(string token, string chatId, string action,
        string message, string filePath, int timeoutMs, CancellationToken cancel, HttpClient? client = null,
        string businessConnectionId = "", string widgetHtml = "")
    {
        token = token.Trim();
        chatId = chatId.Trim();
        if (!IsValidTokenFormat(token))
            throw new InvalidOperationException(UiLanguage.T("Проверьте формат токена Telegram Bot API."));
        if (chatId.Length is 0 or > 128 || chatId.Any(char.IsControl))
            throw new InvalidOperationException(UiLanguage.T("Укажите @имя чата или числовой ID чата Telegram."));

        var sendText = action == "Сообщение";
        var sendFile = action is "Файл" or "Сообщение и файл";
        var sendWidget = action == "HTML-виджет";
        if (!sendText && !sendFile && !sendWidget)
            throw new InvalidOperationException(UiLanguage.T("Неизвестный режим отправки Telegram."));
        if (sendText && (message.Length == 0 || message.Length > 4096))
            throw new InvalidOperationException(UiLanguage.T("Сообщение Telegram должно содержать от 1 до 4096 символов."));
        if (sendFile && (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)))
            throw new InvalidOperationException(UiLanguage.T("Файл для отправки Telegram не найден."));
        if (sendFile)
        {
            try
            {
                var info = new FileInfo(filePath);
                if (info.Length > MaxFileBytes)
                    throw new InvalidOperationException(UiLanguage.T("Файл Telegram превышает ограничение 50 МБ."));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { throw new InvalidOperationException(UiLanguage.T("Не удалось прочитать файл для отправки Telegram.")); }
            if (message.Length > 1024)
                throw new InvalidOperationException(UiLanguage.T("Подпись к файлу Telegram не должна превышать 1024 символа."));
        }

        if (sendWidget)
        {
            if (businessConnectionId.Length > 0 || !long.TryParse(chatId, out var privateId) || privateId <= 0)
                throw new InvalidOperationException(UiLanguage.T("HTML-виджет отправляется только в личный чат пользователя с ботом по числовому ID."));
            ValidateWidgetHtml(widgetHtml);
            if (message.Length > 1024) throw new InvalidOperationException(UiLanguage.T("Подпись к файлу Telegram не должна превышать 1024 символа."));
        }
        if (businessConnectionId.Length > 256 || businessConnectionId.Any(char.IsControl))
            throw new InvalidOperationException(UiLanguage.T("Проверьте идентификатор бизнес-подключения Telegram."));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(Math.Clamp(timeoutMs, 1000, 120000));
        HttpRequestMessage request;
        try
        {
            request = sendWidget ? CreateWidgetRequest(token, chatId, widgetHtml, message)
                : sendFile ? CreateDocumentRequest(token, chatId, message, filePath, businessConnectionId)
                : CreateTextRequest(token, chatId, message, businessConnectionId);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось прочитать файл для отправки Telegram.")); }
        using var requestOwner = request;
        HttpResponseMessage response;
        try
        {
            response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException(UiLanguage.T("Истекло время ожидания ответа Telegram."));
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException(UiLanguage.T("Не удалось связаться с Telegram Bot API по HTTPS."));
        }

        using (response)
        {
            string body;
            try { body = await response.Content.ReadAsStringAsync(deadline.Token); }
            catch (Exception error) when (error is HttpRequestException or IOException)
            { throw new InvalidOperationException(UiLanguage.T("Не удалось связаться с Telegram Bot API по HTTPS.")); }
            if (Encoding.UTF8.GetByteCount(body) > 1024 * 1024)
                throw new InvalidOperationException(UiLanguage.T("Ответ Telegram превышает 1 МиБ."));
            JsonDocument document;
            try { document = JsonDocument.Parse(body); }
            catch (JsonException) { throw new InvalidOperationException(UiLanguage.T("Telegram вернул некорректный ответ без ID сообщения.")); }
            using var documentOwner = document;
            var root = document.RootElement;
            if (!root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            {
                var description = root.TryGetProperty("description", out var detail) && detail.ValueKind == JsonValueKind.String
                    ? detail.GetString() : null;
                var errorCode = root.TryGetProperty("error_code", out var code) && code.TryGetInt32(out var number)
                    ? $" ({number})" : "";
                if (errorCode == " (403)" && description?.Contains("bot is not a member", StringComparison.OrdinalIgnoreCase) == true)
                    throw new InvalidOperationException(UiLanguage.T("Telegram: бот не состоит в канале или группе. Добавьте бота в нужный чат; для канала назначьте его администратором с правом публикации и проверьте адрес чата."));
                throw new InvalidOperationException(UiLanguage.Format("Telegram отклонил запрос{0}. Проверьте настройки бота, права чата и данные сообщения.", errorCode));
            }
            if (!response.IsSuccessStatusCode || !root.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("message_id", out var id) || !id.TryGetInt64(out var messageId))
                throw new InvalidOperationException(UiLanguage.T("Telegram вернул некорректный ответ без ID сообщения."));
            return new TelegramSendResult(messageId);
        }
    }

    internal static async Task<string?> FindBusinessConnectionAsync(string token, CancellationToken cancel, HttpClient? client = null)
    {
        token = token.Trim();
        if (!IsValidTokenFormat(token)) throw new InvalidOperationException(UiLanguage.T("Проверьте формат токена Telegram Bot API."));
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiUri(token, "getUpdates"))
            { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["timeout"] = "0", ["limit"] = "100" }) };
        try
        {
            using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (!response.IsSuccessStatusCode || !doc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                throw new InvalidOperationException(UiLanguage.T("Не удалось получить бизнес-подключение. Проверьте webhook и подключение бота."));
            if (!doc.RootElement.TryGetProperty("result", out var updates) || updates.ValueKind != JsonValueKind.Array) return null;
            string? result = null;
            foreach (var update in updates.EnumerateArray())
                if (update.TryGetProperty("business_connection", out var connection) &&
                    connection.TryGetProperty("is_enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True &&
                    connection.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                    result = id.GetString();
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось получить бизнес-подключение. Проверьте webhook и подключение бота.")); }
    }

    internal static void ValidateWidgetHtml(string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        if (bytes.Length is < 1 or > 32768 || html.Contains('\0'))
            throw new InvalidOperationException(UiLanguage.T("HTML виджета должен занимать 1–32768 байт UTF-8 без нулевого символа."));
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(bytes);
        if (compressed.Length > 4096)
            throw new InvalidOperationException(UiLanguage.T("HTML виджета после сжатия превышает 4096 байт."));
    }

    private static HttpRequestMessage CreateWidgetRequest(string token, string chatId, string html, string caption)
    {
        var fields = new Dictionary<string, string> { ["chat_id"] = chatId, ["html"] = html };
        if (caption.Length > 0) fields["caption"] = caption;
        return new HttpRequestMessage(HttpMethod.Post, ApiUri(token, "sendWidget")) { Content = new FormUrlEncodedContent(fields) };
    }

    private static HttpRequestMessage CreateTextRequest(string token, string chatId, string message, string businessConnectionId)
    {
        var uri = ApiUri(token, "sendMessage");
        var fields = new Dictionary<string, string> { ["chat_id"] = chatId, ["text"] = message };
        if (businessConnectionId.Length > 0) fields["business_connection_id"] = businessConnectionId;
        var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new FormUrlEncodedContent(fields) };
        return request;
    }

    private static HttpRequestMessage CreateDocumentRequest(string token, string chatId, string caption, string filePath, string businessConnectionId)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(chatId, Encoding.UTF8), "chat_id");
        if (businessConnectionId.Length > 0) form.Add(new StringContent(businessConnectionId, Encoding.UTF8), "business_connection_id");
        if (caption.Length > 0) form.Add(new StringContent(caption, Encoding.UTF8), "caption");
        var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "document", Path.GetFileName(filePath));
        return new HttpRequestMessage(HttpMethod.Post, ApiUri(token, "sendDocument")) { Content = form };
    }

    private static Uri ApiUri(string token, string method) =>
        new($"https://api.telegram.org/bot{token}/{method}", UriKind.Absolute);
}

internal sealed class TelegramSettingsForm : Form
{
    private static string L(string ru, string en) => UiLanguage.Code == "ru" ? ru : en;
    private readonly ComboBox _profiles = new() { Width = 410, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _name = new() { Width = 410 };
    private readonly TextBox _token = new() { Width = 410, UseSystemPasswordChar = true };
    private readonly TextBox _connection = new() { Width = 410, UseSystemPasswordChar = true };
    private readonly Label _status = new() { Width = 450, Height = 38 };
    private readonly Button _discover = new() { AutoSize = true };

    public TelegramSettingsForm()
    {
        Text = L("Боты Telegram — настройки", "Telegram bots — settings"); Width = 525; Height = 560;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14), AutoScroll = true };
        Controls.Add(panel);
        panel.Controls.Add(new Label { Width = 460, Height = 56, Text = L("Сохраняйте ботов под разными именами. Токены и бизнес-подключения шифруются Windows и не сохраняются в графах.", "Save bots under separate names. Windows encrypts tokens and business connections; graphs store only the selected name.") });
        panel.Controls.Add(new Label { Text = L("Сохранённые боты", "Saved bots"), Width = 430, Height = 20 }); panel.Controls.Add(_profiles);
        _profiles.SelectedIndexChanged += (_, _) => { if (_profiles.SelectedItem is string name) { _name.Text = name; _token.Clear(); _connection.Clear(); } };
        panel.Controls.Add(new Label { Text = L("Имя бота", "Bot name"), Width = 430, Height = 20 }); panel.Controls.Add(_name);
        panel.Controls.Add(new Label { Text = L("Токен бота (пусто: оставить прежний)", "Bot token (empty: keep the existing token)"), Width = 430, Height = 20 }); panel.Controls.Add(_token);
        panel.Controls.Add(new Label { Text = L("ID бизнес-подключения (необязательно)", "Business connection ID (optional)"), Width = 430, Height = 20 }); panel.Controls.Add(_connection);
        _discover.Text = L("Получить бизнес-подключение", "Find business connection");
        _discover.Click += async (_, _) => await Discover(); panel.Controls.Add(_discover);
        panel.Controls.Add(new Label { Width = 460, Height = 54, Text = L("Подключите бота в Telegram Business с разрешением отвечать, затем нажмите кнопку. Webhook должен быть выключен; обновления не подтверждаются и не удаляются.", "Connect the bot in Telegram Business with reply permission, then use the button. Webhook must be disabled; updates are not acknowledged or deleted.") });
        var buttons = new FlowLayoutPanel { Width = 460, Height = 70, AutoSize = true };
        var save = new Button { Text = L("Сохранить бота", "Save bot"), AutoSize = true }; save.Click += (_, _) => Save();
        var remove = new Button { Text = L("Удалить выбранного", "Delete selected"), AutoSize = true }; remove.Click += (_, _) => Delete();
        var close = new Button { Text = L("Закрыть", "Close"), AutoSize = true }; close.Click += (_, _) => Close();
        buttons.Controls.AddRange([save, remove, close]); panel.Controls.Add(buttons); panel.Controls.Add(_status);
        panel.Controls.Add(new Label { Width = 460, Height = 45, Text = L("Путь защищённого списка:", "Protected list path:") + " " + TelegramBotProfiles.FilePath });
        RefreshNames();
    }
    private void RefreshNames()
    {
        var selected = _name.Text;
        try { _profiles.Items.Clear(); _profiles.Items.AddRange(TelegramBotProfiles.Names()); if (selected.Length > 0) _profiles.SelectedItem = selected; }
        catch (InvalidOperationException e) { _status.Text = e.Message; }
    }
    private void Save()
    {
        try { TelegramBotProfiles.Save(_name.Text, _token.Text, _connection.Text); _token.Clear(); _connection.Clear(); _status.Text = L("Бот сохранён.", "Bot saved."); RefreshNames(); }
        catch (InvalidOperationException e) { _status.Text = e.Message; }
    }
    private void Delete()
    {
        if (_profiles.SelectedItem is not string name) { _status.Text = L("Выберите бота.", "Choose a bot."); return; }
        try { TelegramBotProfiles.Delete(name); _name.Clear(); _token.Clear(); _connection.Clear(); _status.Text = L("Бот удалён из локального хранилища.", "Bot deleted from local storage."); RefreshNames(); }
        catch (InvalidOperationException e) { _status.Text = e.Message; }
    }
    private async Task Discover()
    {
        _discover.Enabled = false;
        try
        {
            var token = _token.Text.Length > 0 ? _token.Text : TelegramBotProfiles.Get(_name.Text).Token;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var id = await TelegramTools.FindBusinessConnectionAsync(token, timeout.Token);
            if (id is null) _status.Text = L("Подключение не найдено. Переподключите бота в Telegram и повторите.", "Connection not found. Reconnect the bot in Telegram and try again.");
            else { _connection.Text = id; _status.Text = L("Подключение найдено. Нажмите «Сохранить бота».", "Connection found. Select Save bot."); }
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { _status.Text = L("Не удалось получить подключение. Проверьте сеть и webhook.", "Could not find the connection. Check the network and webhook."); }
        finally { _discover.Enabled = true; }
    }
}
