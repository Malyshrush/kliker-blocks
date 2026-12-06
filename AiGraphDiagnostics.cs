using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KlikerBlocks;

internal sealed class AiGraphDiagnostics(string filePath, string apiKey)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex Credentials = new(
        """(?i)(?:\b(?:sk-or-v1-|gsk_|sk-(?:proj-|ant-)?)[a-z0-9_-]{12,}|\b\d{6,}:[a-z0-9_-]{25,}|\bbearer\s+[a-z0-9._-]+|\b(?:password|passwd|api[_-]?key|token|secret)\s*[:=]\s*(?:"[^"\r\n]*"|'[^'\r\n]*'|[^\s,;}]+))""",
        RegexOptions.CultureInvariant);

    public string FilePath { get; } = filePath;

    public static AiGraphDiagnostics Create(string directory, string apiKey)
    {
        string file = Path.Combine(directory, $"kliker-ai-{DateTime.Now:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.jsonl");
        using (File.Open(file, FileMode.CreateNew, FileAccess.Write)) { }
        return new(file, apiKey);
    }

    public void RecordRequest(byte[] body)
    {
        var request = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
        foreach (var message in request["messages"]!.AsArray())
            message!["content"] = Mask(message["content"]!.GetValue<string>());
        Append("request", request);
    }

    public void Record(string kind, string content) => Append(kind, Mask(content));

    private string Mask(string content)
    {
        string safe = string.IsNullOrEmpty(apiKey) ? content : content.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
        return Credentials.Replace(safe, "[redacted]");
    }

    private void Append(string kind, object content)
    {
        try
        {
            File.AppendAllText(FilePath, JsonSerializer.Serialize(new { time = DateTimeOffset.Now, kind, content }, JsonOptions) +
                Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AiGraphException("Не удалось записать файл диагностики ИИ.", "Could not write the AI diagnostics file.");
        }
    }
}
