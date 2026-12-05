using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TL;

namespace KlikerBlocks;

internal sealed record TelegramPersonalCredentials(int ApiId, string ApiHash, string Phone, string SessionKey);
internal sealed record TelegramPersonalState(TelegramPersonalCredentials Credentials, byte[] Session);

internal static class TelegramPersonalStorage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Kliker Blocks Telegram personal v1");
    internal static string? StorageDirectoryOverride { get; set; }
    internal static string DirectoryPath => StorageDirectoryOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KLIKER Blocks");
    private static string StatePath => Path.Combine(DirectoryPath, "telegram-personal.bin");
    internal static bool IsConfigured => File.Exists(StatePath);

    private static byte[] Protect(byte[] bytes) => ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
    private static byte[] Unprotect(byte[] bytes) => ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
    private static void WriteProtected(string path, byte[] clear)
    {
        var encrypted = Protect(clear);
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var temporary = path + ".tmp";
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, path, true);
        }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }
    private static byte[] ReadProtected(string path)
    {
        var encrypted = File.ReadAllBytes(path);
        try { return Unprotect(encrypted); }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }
    internal static void Save(TelegramPersonalCredentials credentials, byte[] session)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new TelegramPersonalState(credentials, session));
        try { WriteProtected(StatePath, bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    internal static TelegramPersonalState Load()
    {
        var bytes = ReadProtected(StatePath);
        try { return JsonSerializer.Deserialize<TelegramPersonalState>(bytes) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    internal static void Clear()
    {
        foreach (var path in new[] { StatePath, StatePath + ".tmp" })
            if (File.Exists(path)) File.Delete(path);
    }
    internal static byte[] ProtectForTest(byte[] value) => Protect(value);
    internal static byte[] UnprotectForTest(byte[] value) => Unprotect(value);
}

internal static class TelegramPersonalTools
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string Config(TelegramPersonalCredentials settings, string what) => what switch
    {
        "api_id" => settings.ApiId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "api_hash" => settings.ApiHash,
        "session_key" => settings.SessionKey,
        "phone_number" => settings.Phone,
        _ => null!
    };

    internal static async Task ConnectAsync(string apiId, string apiHash, string phone,
        Func<string, string?> prompt, CancellationToken cancel)
    {
        if (!int.TryParse(apiId.Trim(), out var id) || id <= 0 || apiHash.Length != 32 || !apiHash.All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(phone))
            throw new InvalidOperationException(UiLanguage.T("Проверьте API ID, API hash и номер телефона Telegram."));
        var settings = new TelegramPersonalCredentials(id, apiHash.Trim(), phone.Trim(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        await Gate.WaitAsync(cancel);
        byte[]? session = null;
        try
        {
            WTelegram.Helpers.Log = (_, _) => { };
            await using var client = new WTelegram.Client(what => Config(settings, what), Array.Empty<byte>(), bytes =>
            {
                if (session is not null) CryptographicOperations.ZeroMemory(session);
                session = bytes.ToArray();
            });
            string? request = await client.Login(settings.Phone).WaitAsync(cancel);
            while (request is not null)
            {
                if (request is not ("verification_code" or "password" or "email" or "email_verification_code"))
                    throw new InvalidOperationException(UiLanguage.T("Для этого аккаунта требуется неподдерживаемый шаг входа Telegram."));
                var reply = prompt(request);
                if (reply is null) throw new OperationCanceledException();
                request = await client.Login(reply).WaitAsync(cancel);
            }
            if (session is null || session.Length == 0) throw new InvalidOperationException(UiLanguage.T("Telegram не сохранил сессию входа."));
            TelegramPersonalStorage.Save(settings, session);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            throw new InvalidOperationException(UiLanguage.T("Не удалось подключить личный аккаунт Telegram. Проверьте данные и сетевое соединение."));
        }
        finally { if (session is not null) CryptographicOperations.ZeroMemory(session); Gate.Release(); }
    }

    internal static async Task<TelegramSendResult> SendAsync(string target, string action, string message, string filePath, int timeoutMs, CancellationToken cancel)
    {
        if (!TelegramPersonalStorage.IsConfigured) throw new InvalidOperationException(UiLanguage.T("Сначала подключите личный аккаунт в настройках Telegram."));
        target = target.Trim();
        if (target.Length == 0 || target.Length > 128 || target.Any(char.IsControl))
            throw new InvalidOperationException(UiLanguage.T("Укажите @имя, ID диалога или me для Избранного."));
        if (action is not ("Сообщение" or "Файл" or "Сообщение и файл"))
            throw new InvalidOperationException(UiLanguage.T("Неизвестный режим отправки Telegram."));
        if (action == "Сообщение" && (message.Length == 0 || message.Length > 4096))
            throw new InvalidOperationException(UiLanguage.T("Сообщение Telegram должно содержать от 1 до 4096 символов."));
        if (action == "Сообщение и файл" && message.Length > 1024)
            throw new InvalidOperationException(UiLanguage.T("Подпись Telegram должна содержать не более 1024 символов."));
        if (action != "Сообщение" && (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)))
            throw new InvalidOperationException(UiLanguage.T("Файл для отправки Telegram не найден."));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(Math.Clamp(timeoutMs, 1000, 120000));
        await Gate.WaitAsync(deadline.Token);
        byte[]? session = null;
        try
        {
            WTelegram.Helpers.Log = (_, _) => { };
            var state = TelegramPersonalStorage.Load();
            var credentials = state.Credentials;
            session = state.Session;
            await using var client = new WTelegram.Client(what => Config(credentials, what), session,
                bytes => TelegramPersonalStorage.Save(credentials, bytes));
            await client.LoginUserIfNeeded(reloginOnFailedResume: false).WaitAsync(deadline.Token);
            InputPeer peer;
            if (target.Equals("me", StringComparison.OrdinalIgnoreCase) || target.Equals("self", StringComparison.OrdinalIgnoreCase) || target == "Избранное") peer = InputPeer.Self;
            else if (target.StartsWith('@')) peer = await client.Contacts_ResolveUsername(target[1..]).WaitAsync(deadline.Token);
            else if (long.TryParse(target, out var id) && id != long.MinValue)
            {
                var dialogs = await client.Messages_GetAllDialogs().WaitAsync(deadline.Token);
                var match = dialogs.dialogs.FirstOrDefault(dialog => dialog.Peer.ID == Math.Abs(id));
                var entity = match is null ? null : dialogs.UserOrChat(match);
                peer = entity switch { User user => user, ChatBase chat => chat, _ => throw new InvalidOperationException(UiLanguage.T("Диалог Telegram не найден в списке аккаунта.")) };
            }
            else throw new InvalidOperationException(UiLanguage.T("Укажите @имя, ID диалога или me для Избранного."));
            TL.Message sent;
            if (action == "Сообщение") sent = await client.SendMessageAsync(peer, message).WaitAsync(deadline.Token);
            else
            {
                var uploaded = await client.UploadFileAsync(filePath, (_, _) => deadline.Token.ThrowIfCancellationRequested()).WaitAsync(deadline.Token);
                sent = await client.SendMediaAsync(peer, action == "Сообщение и файл" ? message : "", uploaded).WaitAsync(deadline.Token);
            }
            return new TelegramSendResult(sent.ID);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        { throw new InvalidOperationException(UiLanguage.T("Истекло время ожидания ответа Telegram.")); }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось отправить через личный аккаунт Telegram. Проверьте авторизацию и права чата.")); }
        finally { if (session is not null) CryptographicOperations.ZeroMemory(session); Gate.Release(); }
    }
}

internal sealed class TelegramPersonalSettingsForm : Form
{
    private readonly TextBox _apiId = new() { Width = 410, UseSystemPasswordChar = true };
    private readonly TextBox _apiHash = new() { Width = 410, UseSystemPasswordChar = true };
    private readonly TextBox _phone = new() { Width = 410, UseSystemPasswordChar = true };
    private readonly Label _status = new() { AutoSize = true };
    private readonly Button _connect = new() { AutoSize = true };
    private readonly Button _clear = new() { AutoSize = true };
    private readonly Button _close = new() { AutoSize = true };
    private bool _connecting;

    internal TelegramPersonalSettingsForm()
    {
        Text = UiLanguage.T("Telegram Личное — подключение"); Width = 510; Height = 480;
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14) };
        Controls.Add(panel);
        panel.Controls.Add(new Label { Width = 450, Height = 72, Text = UiLanguage.T("Укажите API ID и API hash из my.telegram.org и номер телефона. Код входа и пароль вводятся только в этой программе. Данные и сессия хранятся зашифрованными Windows.") });
        foreach (var pair in new[] { ("API ID", _apiId), ("API hash", _apiHash), (UiLanguage.T("Номер телефона"), _phone) })
        { panel.Controls.Add(new Label { Text = pair.Item1, Width = 430, Height = 20 }); panel.Controls.Add(pair.Item2); }
        panel.Controls.Add(new Label { Width = 450, Height = 42, Text = UiLanguage.T("Папка защищённых данных:") + " " + TelegramPersonalStorage.DirectoryPath });
        _status.Text = UiLanguage.T(TelegramPersonalStorage.IsConfigured ? "Личный аккаунт подключён локально" : "Личный аккаунт не подключён"); panel.Controls.Add(_status);
        var buttons = new FlowLayoutPanel { Width = 450, Height = 70, AutoSize = true };
        _connect.Text = UiLanguage.T("Подключить аккаунт"); _connect.Click += async (_, _) => await Connect();
        _clear.Text = UiLanguage.T("Удалить локальную сессию");
        _clear.Click += (_, _) => { try { TelegramPersonalStorage.Clear(); _status.Text = UiLanguage.T("Личный аккаунт не подключён"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, UiLanguage.T("Не удалось удалить локальную сессию Telegram.")); } };
        _close.Text = UiLanguage.T("Закрыть"); _close.Click += (_, _) => Close();
        FormClosing += (_, e) => { if (_connecting) e.Cancel = true; };
        buttons.Controls.AddRange([_connect, _clear, _close]); panel.Controls.Add(buttons);
        panel.Controls.Add(new Label { Width = 450, Height = 54, Text = UiLanguage.T("Для выхода на серверах Telegram завершите сеанс в настройках Telegram. Отправка использует личный аккаунт и сеть Telegram.") });
    }
    private async Task Connect()
    {
        _connecting = true;
        _connect.Enabled = _clear.Enabled = _close.Enabled = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await TelegramPersonalTools.ConnectAsync(_apiId.Text, _apiHash.Text, _phone.Text, Prompt, timeout.Token);
            _apiId.Clear(); _apiHash.Clear(); _phone.Clear(); _status.Text = UiLanguage.T("Личный аккаунт подключён локально");
        }
        catch (OperationCanceledException) { _status.Text = UiLanguage.T("Вход отменён"); }
        catch (InvalidOperationException e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { _connecting = false; _connect.Enabled = _clear.Enabled = _close.Enabled = true; }
    }
    private string? Prompt(string kind)
    {
        var text = kind switch { "verification_code" => "Код входа Telegram", "password" => "Пароль двухэтапной защиты", "email" => "Адрес электронной почты", _ => "Код электронной почты" };
        using var dialog = new Form { Text = UiLanguage.T(text), Width = 420, Height = 150, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var input = new TextBox { Left = 12, Top = 12, Width = 380, UseSystemPasswordChar = true };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 230, Top = 48, Width = 75 };
        var cancel = new Button { Text = UiLanguage.T("Отмена"), DialogResult = DialogResult.Cancel, Left = 315, Top = 48, Width = 75 };
        dialog.Controls.AddRange([input, ok, cancel]); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }
}
