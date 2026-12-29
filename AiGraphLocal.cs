using System.Text.Json;

namespace KlikerBlocks;

internal sealed record GraphPreferences(bool Cloud = false, string? Model = null, string? Prompt = null, string Provider = "Ollama", int Port = 8080)
{
    static string FileFor(AiGraphSettings store) => store.FilePath + ".preferences";
    internal static GraphPreferences Load(AiGraphSettings store)
    {
        var path = FileFor(store);
        if (!File.Exists(path)) return new();
        var settings = JsonSerializer.Deserialize<GraphPreferences>(File.ReadAllText(path)) ?? throw new JsonException();
        if (settings.Provider is not ("Ollama" or "Strata") || settings.Port is < 1 or > 65535) throw new JsonException();
        if (settings.Model != null && !AiGraphGenerator.IsLocalName(settings.Model)) throw new JsonException();
        if (settings.Prompt != null && (string.IsNullOrWhiteSpace(settings.Prompt) || settings.Prompt.Length > 500000)) throw new JsonException();
        return settings;
    }

    internal void Save(AiGraphSettings store)
    {
        string path = FileFor(store), temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal static partial class AiGraphGenerator
{
    internal const string Ollama = "Ollama";
    private static readonly Uri LocalApi = new("http://127.0.0.1:11434/api/");
    internal static bool IsLocalName(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 256 &&
        !name.Any(char.IsControl) && !name.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) &&
        !name.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase);

    internal static async Task<string[]> InstalledAsync(CancellationToken token, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(LocalApi, "tags"));
        return await SendAsync(Ollama, request, client, TimeSpan.FromSeconds(5), async (content, ct) =>
        {
            using var doc = await ReadJsonAsync(content, 2 * 1024 * 1024, ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                throw InvalidReply(Ollama);
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in models.EnumerateArray())
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("name", out var name) &&
                    name.ValueKind == JsonValueKind.String && !entry.TryGetProperty("remote_host", out _) &&
                    !entry.TryGetProperty("remote_model", out _) && IsLocalName(name.GetString()!))
                    names.Add(name.GetString()!);
            return names.ToArray();
        }, () => InvalidReply(Ollama), token).ConfigureAwait(false);
    }

    private static async Task RequireInstalled(string model, CancellationToken token, HttpClient? client)
    {
        if (!IsLocalName(model) || !(await InstalledAsync(token, client).ConfigureAwait(false)).Contains(model))
            throw new AiGraphException("Модель отсутствует в Ollama. Обновите список.", "Model missing in Ollama. Refresh the list.");
    }

    internal static async Task PreloadAsync(string model, CancellationToken token, HttpClient? client = null)
    {
        await RequireInstalled(model, token, client).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(LocalApi, "chat"))
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { model, messages = Array.Empty<object>(), stream = false })
        };
        await SendAsync(Ollama, request, client, TimeSpan.FromMinutes(3), async (content, ct) =>
        {
            using var doc = await ReadJsonAsync(content, 65536, ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("done", out var done) ||
                done.ValueKind != JsonValueKind.True) throw InvalidReply(Ollama);
            return true;
        }, () => InvalidReply(Ollama), token).ConfigureAwait(false);
    }

    private static async Task<string> ReadLocal(HttpContent content, CancellationToken token)
    {
        using var doc = await ReadJsonAsync(content, 2 * 1024 * 1024, token).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("done", out var done) ||
            done.ValueKind != JsonValueKind.True || !root.TryGetProperty("message", out var message) ||
            message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var text) ||
            text.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(text.GetString())) throw InvalidReply(Ollama);
        return text.GetString()!;
    }

    internal static async Task<(string Code, string Provider)> GeneratePreferredAsync(
        string? model, AiGraphConnection? cloud, string description, string? prompt, CancellationToken token,
        Action<string> status, IProgress<GenerationProgress>? progress = null, int attempts = 1, int delay = 10,
        AiGraphDiagnostics? diagnostics = null, HttpClient? localClient = null, HttpClient? cloudClient = null, string localProvider = Ollama, int port = 8080, Action<string>? onLinkRepair = null)
    {
        token.ThrowIfCancellationRequested();
        VerifySystemPrompt(SystemPrompt);
        bool localOnlySize = DescriptionByteCount(description) > DescriptionByteLimit;
        if (string.IsNullOrWhiteSpace(description) || (model == null && localOnlySize))
            throw new AiGraphException("Проверьте описание графа.", "Check the graph description.");
        if (cloud != null && (description.Contains(cloud.ApiKey) || prompt?.Contains(cloud.ApiKey) == true))
            throw new AiGraphException("Удалите ключ API из запроса.", "Remove the API key from the request.");
        Task<string> Run(AiGraphConnection target, HttpClient? client) =>
            GenerateAsync(target, description, token, client, progress: progress, correctionCount: attempts,
                correctionDelaySeconds: delay, diagnostics: diagnostics, customPrompt: prompt, strataPort: port, onLinkRepair: onLinkRepair);

        if (model != null)
        {
            status(localProvider);
            try
            {
                if (localProvider == Strata)
                {
                    var endpoint = await RequireStrata(model, port, token, localClient);
                    port = endpoint.ActivePort ?? endpoint.Port;
                    model = endpoint.ApiId ?? model;
                }
                else await RequireInstalled(model, token, localClient);
                return (await Run(new(localProvider, model, ""), localClient), localProvider);
            }
            catch (AiGraphException error) when (cloud != null && localOnlySize && !token.IsCancellationRequested)
            {
                throw new AiGraphException(error.Message + " Задание больше 2000 байт. В OpenRouter оно не отправлялось.",
                    error.Message + " Task exceeds 2,000 bytes. Nothing was sent to OpenRouter.");
            }
            catch (AiGraphException) when (cloud != null && !token.IsCancellationRequested)
            {
                // Start a fresh cloud request. Never forward local drafts or local diagnostics.
                diagnostics?.Record("fallback", localProvider + " -> OpenRouter");
            }
        }
        token.ThrowIfCancellationRequested();
        if (cloud == null) throw new AiGraphException("Выберите модель.", "Select a model.");
        status(cloud.Provider);
        return (await Run(cloud, cloudClient), cloud.Provider);
    }
}
