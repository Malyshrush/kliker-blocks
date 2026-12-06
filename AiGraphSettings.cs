using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KlikerBlocks;

internal sealed record AiGraphConnection(string Provider, string Model, string ApiKey);

internal sealed class AiGraphSettings(string filePath)
{
    public const string Groq = "Groq";
    public const string OpenRouter = "OpenRouter";
    public const string DefaultModel = "openai/gpt-oss-120b";
    public const string NemotronModel = "nvidia/nemotron-3.5-lightning:free";
    public const string FileName = "ai-settings.json";
    private static readonly byte[] Entropy = "Kliker Blocks AI settings v1"u8.ToArray();
    private sealed record StoredConnection(string Provider, string Model, byte[] ProtectedKey);

    public static AiGraphSettings Local { get; } = new(Path.Combine(AppContext.BaseDirectory, FileName));
    public string FilePath { get; } = filePath;

    internal static string ModelFor(string provider) => provider == OpenRouter ? NemotronModel : DefaultModel;

    public string PathFor(string provider) => provider switch
    {
        Groq => FilePath,
        OpenRouter => FilePath + ".openrouter",
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    public AiGraphConnection? Load(string provider = Groq)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<StoredConnection>(File.ReadAllBytes(PathFor(provider)));
            if (saved is null || saved.Provider != provider || !ValidModel(provider, saved.Model) || saved.ProtectedKey is null)
                throw new InvalidDataException();
            var keyBytes = ProtectedData.Unprotect(saved.ProtectedKey, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                var key = Encoding.UTF8.GetString(keyBytes);
                if (!ValidKey(provider, key) || saved.Model.Contains(key, StringComparison.Ordinal)) throw new InvalidDataException();
                return new(saved.Provider, saved.Model, key);
            }
            finally { CryptographicOperations.ZeroMemory(keyBytes); }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            throw new AiGraphException($"Не удалось прочитать ключ {provider}. Введите и сохраните его заново.",
                $"Could not read the {provider} key. Enter and save it again.");
        }
    }

    public void Save(AiGraphConnection connection)
    {
        if (!ValidModel(connection.Provider, connection.Model))
            throw new AiGraphException("Укажите действительный идентификатор модели.", "Enter a valid model ID.");
        if (!ValidKey(connection.Provider, connection.ApiKey))
            throw new AiGraphException($"Введите ключ API выбранного сервиса ({connection.Provider}).", $"Enter the API key for the selected provider ({connection.Provider}).");
        if (connection.Model.Contains(connection.ApiKey, StringComparison.Ordinal))
            throw new AiGraphException("Введите идентификатор модели без ключа API.", "Enter the model ID without the API key.");

        var keyBytes = Encoding.UTF8.GetBytes(connection.ApiKey);
        var path = PathFor(connection.Provider);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var protectedKey = ProtectedData.Protect(keyBytes, Entropy, DataProtectionScope.CurrentUser);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new StoredConnection(connection.Provider, connection.Model, protectedKey));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new AiGraphException("Не удалось сохранить настройки ИИ. Проверьте право записи в папку программы.",
                "Could not save AI settings. Check that you can write to the program folder.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Clear(string provider = Groq)
    {
        try { File.Delete(PathFor(provider)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AiGraphException("Не удалось удалить настройки ИИ. Проверьте право записи в папку программы.",
                "Could not delete AI settings. Check that you can write to the program folder.");
        }
    }

    internal static bool ValidModel(string provider, string? model) => provider switch
    {
        Groq => model is { Length: > 0 and <= 128 } && model.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or '/'),
        OpenRouter => model == NemotronModel,
        _ => false
    };

    internal static bool ValidKey(string provider, string? key) => key is { Length: > 0 and <= 512 } &&
        key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') && (provider switch
        {
            Groq => !key.StartsWith("sk-or-", StringComparison.Ordinal),
            OpenRouter => key.StartsWith("sk-or-", StringComparison.Ordinal),
            _ => false
        });
}

internal class AiGraphException(string russian, string english) : Exception(AiGraphText.Local(russian, english));

internal static class AiGraphText
{
    public static string Local(string russian, string english) => UiLanguage.Code == "ru" ? russian : english;

    public const string HelpTitle = "Создание графа с ИИ";
    public const string StreamingHelpRu = "Перед отправкой выберите от 1 до 20 попыток исправления и паузу от 10 до 180 секунд. При ошибке OpenRouter получает исходную задачу, предыдущие ответы и результаты их проверки. Клиент исправляет однозначно неверные обратные косые черты в строках с путями и проверяет граф повторно. Закрытие окна отменяет запрос или паузу. Включите «Записывать диагностику ИИ», чтобы при отправке запроса создать журнал JSONL с автоматическим именем рядом с программой. Нажмите «Открыть файл» для просмотра. Журнал содержит тексты запросов и ответов. Ключ сервиса и распознаваемые токены скрываются.";
    public const string StreamingHelpEn = "Before sending, choose 1 to 20 correction attempts and a delay of 10 to 180 seconds. If validation fails, OpenRouter receives the original task, previous replies, and their validation results. The client fixes unambiguous invalid backslashes in path strings and validates the graph again. Closing the window cancels the request or the delay. Select Record AI diagnostics to create an automatically named JSONL log beside the app when you send the request. Select Open file to view it. The log contains request and reply text. The service key and recognized tokens are masked.";
    public const string PromptSizeHelpRu = "OpenRouter получает полный проверенный справочник. Описание занимает до 2 000 байт. Счётчик учитывает UTF-8 и экранирование JSON. Откройте «Системный промпт…», чтобы увидеть текст для выбранной модели. HTTP 413 означает, что запрос превысил лимит сервиса.";
    public const string PromptSizeHelpEn = "OpenRouter receives the full verified reference. The description gets up to 2,000 bytes. The counter includes UTF-8 and JSON escaping. Select System prompt to see the text for the selected model. HTTP 413 means the request exceeded a service limit.";
    public const string ConnectionHelpRu = "Откройте «Настройки → ИИ…», сохраните ключ OpenRouter. Ключ зашифрован для текущей учётной записи Windows и хранится рядом с программой. Обновление в ту же папку сохраняет настройку. «Проверить подключение» проверяет ключ без отправки описания. Доступность Nemotron подтверждается при генерации.";
    public const string ConnectionHelpEn = "Open Settings → AI…, and save your OpenRouter key. The key is encrypted for your Windows account and stored beside the app. Updates in the same folder preserve the setting. Check connection tests the key without sending your description. Nemotron availability is checked during generation.";
    public const string HelpRu = "Нажмите «ИИ» справа вверху редактора для работы с Nemotron 3.5 Lightning :free через OpenRouter. Опишите задачу простым языком. Например, попросите подождать 500 миллисекунд и записать в журнал сообщение «Готово». Перед отправкой Kliker Blocks проверяет целостность системного промпта. Провайдер получает описание и справочник в объёме для выбранной модели. Текущий граф и файлы остаются на компьютере. Оставьте пароли и личные данные за пределами запроса. После проверки синтаксиса просмотрите код, вставьте его в редактор и нажмите «Применить код». Применение заменяет блоки текущего графа.";
    public const string HelpEn = "Select AI at the upper right of the editor to use Nemotron 3.5 Lightning :free through OpenRouter. Describe your task in plain language. For example, ask to wait 500 milliseconds and write Done to the journal. Kliker Blocks checks the system prompt before sending the request. The provider receives your description and the reference for the selected model. Your current graph and files stay on your computer. Keep passwords and personal data out of prompts. After the syntax check, review the code, insert it into the editor and select Apply code. Applying replaces the blocks in the current graph.";
}
