using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KlikerBlocks;

internal sealed record TelegramBotProfile(string Token, string BusinessConnectionId);

internal static class TelegramBotProfiles
{
    internal const string LegacyName = "Ранее сохранённый";
    private static readonly object Sync = new();
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Kliker Blocks named Telegram bots v1");
    internal static string? StoragePathOverride { get; set; }
    internal static string FilePath => StoragePathOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KLIKER Blocks", "telegram-bots.bin");

    private static Dictionary<string, TelegramBotProfile> Read()
    {
        if (!File.Exists(FilePath)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var encrypted = File.ReadAllBytes(FilePath);
            byte[]? clear = null;
            try
            {
                clear = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
                var data = JsonSerializer.Deserialize<Dictionary<string, TelegramBotProfile>>(clear) ?? throw new InvalidDataException();
                return new Dictionary<string, TelegramBotProfile>(data, StringComparer.OrdinalIgnoreCase);
            }
            finally { CryptographicOperations.ZeroMemory(encrypted); if (clear is not null) CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException or ArgumentException)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось прочитать сохранённых ботов Telegram.")); }
    }
    private static void Write(Dictionary<string, TelegramBotProfile> profiles)
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(profiles);
        byte[]? encrypted = null;
        try
        {
            encrypted = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, FilePath, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось сохранить список ботов Telegram.")); }
        finally { CryptographicOperations.ZeroMemory(clear); if (encrypted is not null) CryptographicOperations.ZeroMemory(encrypted); }
    }
    internal static string[] Names()
    {
        lock (Sync)
        {
            var names = Read().Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            if (TelegramBotSettings.IsConfigured && !names.Contains(LegacyName, StringComparer.OrdinalIgnoreCase)) names.Insert(0, LegacyName);
            return names.ToArray();
        }
    }
    internal static TelegramBotProfile Get(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new InvalidOperationException(UiLanguage.T("Выберите сохранённого бота Telegram в свойствах блока."));
        lock (Sync)
        {
            var profiles = Read();
            if (profiles.TryGetValue(name, out var profile)) return profile;
            if (name.Equals(LegacyName, StringComparison.OrdinalIgnoreCase) && TelegramBotSettings.IsConfigured)
                return new TelegramBotProfile(TelegramBotSettings.LoadToken(), "");
            throw new InvalidOperationException(UiLanguage.T("Выбранный бот Telegram не найден. Настройте его заново."));
        }
    }
    internal static void Save(string name, string token, string businessConnectionId)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl) || TelegramTools.IsValidTokenFormat(name))
            throw new InvalidOperationException(UiLanguage.T("Укажите имя бота от 1 до 60 символов без токена и переносов строк."));
        if (name.Equals(LegacyName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(UiLanguage.T("Выберите другое имя для бота."));
        lock (Sync)
        {
            var profiles = Read();
            profiles.TryGetValue(name, out var previous);
            token = token.Trim();
            if (token.Length == 0 && previous is not null) token = previous.Token;
            if (!TelegramTools.IsValidTokenFormat(token)) throw new InvalidOperationException(UiLanguage.T("Проверьте формат токена Telegram Bot API."));
            businessConnectionId = businessConnectionId.Trim();
            if (businessConnectionId.Length == 0 && previous is not null) businessConnectionId = previous.BusinessConnectionId;
            if (businessConnectionId.Length > 256 || businessConnectionId.Any(char.IsControl))
                throw new InvalidOperationException(UiLanguage.T("Проверьте идентификатор бизнес-подключения Telegram."));
            profiles[name] = new TelegramBotProfile(token, businessConnectionId);
            Write(profiles);
        }
    }
    internal static void Delete(string name)
    {
        lock (Sync)
        {
            if (name.Equals(LegacyName, StringComparison.OrdinalIgnoreCase)) { TelegramBotSettings.ClearToken(); return; }
            var profiles = Read();
            if (profiles.Remove(name)) Write(profiles);
        }
    }
}
