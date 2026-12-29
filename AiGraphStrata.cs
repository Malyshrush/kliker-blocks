using System.Runtime.InteropServices;
using System.Text.Json;
using static KlikerBlocks.AiGraphText;

namespace KlikerBlocks;

internal sealed record LocalChoice(string Provider, string Name, int Port = 8080, bool Ready = true, bool MissingEngine = false, int? ActivePort = null, string? ApiId = null)
{
    public override string ToString() => Provider + " · " + Name + (Ready ? "" : MissingEngine
        ? Local(" (проверьте компоненты)", " (check components)") : Local(" (нет связи)", " (unavailable)"));
}

internal static partial class AiGraphGenerator
{
    internal const string Strata = "Strata";

    // Only read model metadata. Profiles can contain process arguments and credentials.
    internal static List<LocalChoice> StrataProfiles(string root)
    {
        var result = new List<LocalChoice>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(root, "install") };
        static JsonDocument? Read(string path)
        {
            try
            {
                if (new FileInfo(path).Length > 4_000_000) return null;
                return JsonDocument.Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
        static bool LocalPath(string? path) => path is { Length: > 2 } && char.IsAsciiLetter(path[0]) &&
            path[1] == ':' && (path[2] == '\\' || path[2] == '/');
        using var settings = Read(Path.Combine(root, "app-settings.json"));
        if (settings?.RootElement.ValueKind == JsonValueKind.Object &&
            settings.RootElement.TryGetProperty("installs", out var installs) && installs.ValueKind == JsonValueKind.Array)
            foreach (var item in installs.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && LocalPath(item.GetString())) folders.Add(item.GetString()!);

        foreach (var folder in folders)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "strata-*.json"))
                {
                    using var doc = Read(file);
                    if (doc?.RootElement.ValueKind != JsonValueKind.Object) continue;
                    var config = doc.RootElement;
                    if (!config.TryGetProperty("model_name", out var id) || id.ValueKind != JsonValueKind.String ||
                        !IsLocalName(id.GetString()!)) continue;
                    int port = 8080;
                    if (config.TryGetProperty("port", out var value) &&
                        (!int.TryParse(value.ToString(), out port) || port is < 1 or > 65535)) continue;
                    bool missing = config.TryGetProperty("exe", out var exe) && exe.ValueKind == JsonValueKind.String &&
                        LocalPath(exe.GetString()) && !File.Exists(exe.GetString());
                    result.Add(new(Strata, id.GetString()!, port, false, missing));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return result.DistinctBy(x => (x.Name, x.Port)).ToList();
    }

    private static Uri StrataApi(int port, string route) => port is > 0 and <= 65535
        ? new Uri($"http://127.0.0.1:{port}/v1/{route}")
        : throw new AiGraphException("Некорректный порт Strata.", "Invalid Strata port.");

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[]? table, ref int size, bool sort, int family, int kind, int reserved);

    // Desktop exposes its OpenAI API on a dynamic port. Only inspect loopback listeners
    // belonging to the bundled Node host, never the engine's private API or unrelated apps.
    private static int[] DesktopPorts()
    {
        var owners = new HashSet<int>();
        var host = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Strata", "node", "node.exe");
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("node"))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, host, StringComparison.OrdinalIgnoreCase))
                        owners.Add(process.Id);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        if (owners.Count == 0) return [];
        // AF_INET, TCP_TABLE_OWNER_PID_LISTENER. Each MIB_TCPROW_OWNER_PID has six DWORDs.
        int size = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            byte[]? rows = size > 0 ? new byte[size] : null;
            uint rc = GetExtendedTcpTable(rows, ref size, false, 2, 3, 0);
            if (rc == 122) continue;
            if (rc != 0 || rows == null || rows.Length < 4) break;
            var ports = new HashSet<int>();
            int count = BitConverter.ToInt32(rows);
            for (int i = 4; count-- > 0 && i <= rows.Length - 24; i += 24)
                if (BitConverter.ToUInt32(rows, i + 4) == 0x0100007f && owners.Contains(BitConverter.ToInt32(rows, i + 20)))
                    ports.Add((rows[i + 8] << 8) | rows[i + 9]);
            return ports.ToArray();
        }
        return [];
    }

    internal static async Task<LocalChoice[]> ServedAsync(int port, CancellationToken token, HttpClient? client = null, bool desktop = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, StrataApi(port, "models"));
        return await SendAsync(Strata, request, client, TimeSpan.FromSeconds(3), async (content, ct) =>
        {
            using var doc = await ReadJsonAsync(content, 1024 * 1024, ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                throw InvalidReply(Strata);
            var choices = new List<LocalChoice>();
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) ||
                    id.ValueKind != JsonValueKind.String || !IsLocalName(id.GetString()!)) continue;
                if (desktop && (!item.TryGetProperty("owned_by", out var owner) || owner.ValueKind != JsonValueKind.String ||
                    owner.GetString() != "strata")) continue;
                var apiId = id.GetString()!;
                string name = apiId;
                if (desktop && item.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object &&
                    meta.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.String &&
                    IsLocalName(label.GetString()!))
                    name = label.GetString()!.Trim().Replace(' ', '-').ToLowerInvariant();
                choices.Add(new(Strata, name, ActivePort: port, ApiId: apiId, Port: desktop ? 8080 : port));
            }
            return choices.ToArray();
        }, () => InvalidReply(Strata), token).ConfigureAwait(false);
    }

    private static async Task<LocalChoice[]> DesktopModels(CancellationToken token)
    {
        var ports = await Task.Run(DesktopPorts, token).ConfigureAwait(false);
        var results = await Task.WhenAll(ports.Select(async port =>
        {
            try { return await ServedAsync(port, token, desktop: true).ConfigureAwait(false); }
            catch (AiGraphException) { return Array.Empty<LocalChoice>(); }
        })).ConfigureAwait(false);
        return results.SelectMany(x => x).ToArray();
    }

    internal static LocalChoice? MatchDesktop(LocalChoice[] models, string name) =>
        models.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? models.FirstOrDefault(x => x.ApiId == name);

    internal static async Task<LocalChoice> RequireStrata(string name, int port, CancellationToken token, HttpClient? client = null)
    {
        if (client == null)
        {
            var active = MatchDesktop(await DesktopModels(token).ConfigureAwait(false), name);
            if (active != null) return active with { Name = name, Port = port };
        }
        var direct = await ServedAsync(port, token, client).ConfigureAwait(false);
        return direct.FirstOrDefault(x => x.Name == name) ??
            throw new AiGraphException("Сервер Strata отвечает, но выбранной модели нет в списке. Нажмите «Обновить».",
                "Strata is online but the selected model is not listed. Click Refresh.");
    }

    internal static async Task<(LocalChoice[] Models, bool OllamaOnline)> DiscoverModels(CancellationToken token,
        string? root = null, HttpClient? client = null)
    {
        var desktop = root == null && client == null ? DesktopModels(token) : Task.FromResult(Array.Empty<LocalChoice>());
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Strata);
        var profiles = await Task.Run(() => StrataProfiles(root), token).ConfigureAwait(false);
        async Task<LocalChoice[]> Inspect(int port)
        {
            try
            {
                var active = await ServedAsync(port, token, client).ConfigureAwait(false);
                return active;
            }
            catch (AiGraphException) { return []; }
        }
        var ports = profiles.Select(x => x.Port).Distinct().ToList();
        if (ports.Count == 0 && Directory.Exists(root)) ports.Add(8080);
        var live = Task.WhenAll(ports.Select(Inspect));
        string[]? ollama = null;
        try { ollama = await InstalledAsync(token, client).ConfigureAwait(false); }
        catch (AiGraphException) { }
        var choices = (ollama ?? []).Select(id => new LocalChoice(Ollama, id))
            .Concat((await desktop.ConfigureAwait(false)).Select(x =>
            {
                var profile = profiles.FirstOrDefault(p => p.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase));
                return profile == null ? x : x with { Name = profile.Name, Port = profile.Port };
            }))
            .Concat((await live.ConfigureAwait(false)).SelectMany(x => x)).Concat(profiles)
            .DistinctBy(x => (x.Provider, x.Name, x.Port)).ToArray();
        return (choices, ollama != null);
    }
}
