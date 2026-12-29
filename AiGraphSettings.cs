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
    public const string StreamingHelpRu = "Перед отправкой выберите от 1 до 20 попыток исправления и паузу от 10 до 180 секунд. Генератор может восстановить пропущенный переход от создания текстового файла к его открытию в Блокноте. Три одинаковых ошибочных ответа подряд останавливают повторы текущей модели. При исправлении текущая модель получает исходную задачу, предыдущие ответы и результаты их проверки. Клиент исправляет однозначно неверные обратные косые черты в строках с путями и проверяет граф повторно. Закрытие окна отменяет запрос или паузу. Включите «Записывать диагностику ИИ», чтобы при отправке запроса создать журнал JSONL с автоматическим именем рядом с программой. Нажмите «Открыть файл» для просмотра. Журнал содержит тексты запросов и ответов. Ключ сервиса и распознаваемые токены скрываются.";
    public const string StreamingHelpEn = "Before sending, choose 1 to 20 correction attempts and a delay of 10 to 180 seconds. The generator can restore a missing link from a new text file to Notepad. Three consecutive identical invalid responses stop retries for the current model. If validation fails, the current model receives the original task, previous replies, and their validation results. The client fixes unambiguous invalid backslashes in path strings and validates the graph again. Closing the window cancels the request or the delay. Select Record AI diagnostics to create an automatically named JSONL log beside the app when you send the request. Select Open file to view it. The log contains request and reply text. The service key and recognized tokens are masked.";
    public const string PromptSizeHelpRu = "В «Системный промпт…» измените текст и нажмите «Сохранить». Изменения хранятся рядом с программой в ai-settings.json.preferences и передаются целиком. Для сброса нажмите «Восстановить исходный» и «Сохранить». К вашим инструкциям автоматически добавляются возможности текущей версии и актуальные параметры блоков. Обе модели получают полный справочник. Локально доступна расширенная инструкция. Для просмотра нажмите «Итоговый промпт…». Только для облака лимит описания — 2 000 байт UTF-8 с экранированием JSON. Учитывайте размер контекста модели.";
    public const string PromptSizeHelpEn = "Edit System prompt and click Save. The custom text is saved beside the application in ai-settings.json.preferences and sent in full. Choose Restore original and Save to reset it. Current capabilities are added automatically to your instructions. Both receive the full catalog. Local models also get a detailed guide. Use Final prompt to preview. The cloud-only description limit is 2,000 UTF-8 bytes including JSON escaping. Check your model’s context size.";
    public const string ConnectionHelpRu = "Для облачного режима сохраните ключ OpenRouter в «Настройки → ИИ…». Ключ зашифрован для текущей учётной записи Windows и хранится рядом с программой. Обновление в ту же папку сохраняет настройку. «Проверить подключение» проверяет ключ без отправки описания. Доступность Nemotron подтверждается при генерации.";
    public const string ConnectionHelpEn = "For cloud generation, open Settings → AI… and save your OpenRouter key. The key is encrypted for your Windows account and stored beside the app. Updates in the same folder preserve the setting. Check connection tests the key without sending your description. Nemotron availability is checked during generation.";
    public const string HelpRu = "Под описанием нажмите «Создать граф». Под кодом видны этап работы и время. После проверки нажмите «Вставить в редактор кода» справа под предпросмотром. Закрыть окно можно крестиком или Esc. ${project_folder} — папка сохранённого проекта, до сохранения — папка программы. Проверьте права записи. «Создать файл» создаёт недостающие папки и не заменяет файлы. Перед созданием проверяйте путь через IfPathExists с типом «Файл или папка». Откройте «ИИ» и выберите одну или обе модели. «Не выбрана» отключает соответствующий вариант. «Обновить» ищет модели Ollama и Strata. Для Ollama доступна загрузка в память. Для Strata запустите выбранную модель в самой Strata и нажмите «Проверить модель». Программа автоматически ищет локальный API Strata Desktop и сопоставляет название модели с её идентификатором. Поддерживается также сервер на порту профиля без авторизации. Можно сразу создать граф. Если включены обе модели и настроен ключ, программа сначала обращается к выбранной локальной модели. При недоступности, ошибке, таймауте (180 секунд на запрос) или исчерпании исправлений исходное описание и промпт отправляются в OpenRouter без локальных черновиков. Отмена не запускает резервную модель. Не указывайте секреты. При запуске окна перед вводом генератор проверяет простые цепочки ожидания и активации. Проверьте заголовок окна и ветку таймаута перед применением к текущему графу.";
    public const string HelpEn = "Select Generate graph below the task. The current stage and elapsed time appear below the code. After reviewing the preview, select Insert into code editor on the right. Close the window with X or Esc. ${project_folder} points to the saved project directory or the app directory before saving. Check write permissions. CreateFile creates missing parent folders and never replaces a file. Check for both files and folders with IfPathExists before creation. Open AI and select either model or both. None disables that option. Refresh discovers Ollama and Strata models. Ollama supports Preload. For Strata start the model in Strata and click Check model. The app detects the Strata Desktop API and matches model labels to their API identifiers. A local server without authentication on the profile port is also supported. You can also generate directly. With both selected and a key configured, the selected local model runs first. On failure, timeout (180 seconds per request) or exhausted corrections, OpenRouter gets the original task and prompt without local drafts. Cancel never triggers fallback. Keep secrets out of prompts. For GUI launches the generator checks simple wait and activation chains before input. Review the window title and timeout branch before applying the graph.";
}
