using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KlikerBlocks;

internal enum GraphCodeIssue { Syntax, BlockDeclaration, UnknownBlock, InvalidString, BareValueStatement, InvalidValueStatement, InvalidLinkStatement, DuplicateLink, MissingEnd, ExtraEnd, UnknownTarget }

internal sealed class GraphCodeException(int line, string message, GraphCodeIssue issue = GraphCodeIssue.Syntax,
    string? field = null, long? column = null) : Exception($"Строка {line}: {message}")
{
    public int LineNumber { get; } = line;
    public GraphCodeIssue Issue { get; } = issue;
    public string? Field { get; } = field;
    public long? Column { get; } = column;
    public string? BlockKind { get; init; }
}

internal static class GraphCodeCodec
{
    private const int MaxTextLength = 10 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
        { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex Header = new(
        @"^block\s+(?<alias>[A-Za-z][A-Za-z0-9_]*)\s+(?<kind>[A-Za-z][A-Za-z0-9_]*)\s+(?<x>-?\d+)\s+(?<y>-?\d+)(?:\s+id\s+(?<id>[0-9A-Fa-f-]{36}))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Value = new(
        "^value\\s+(?<key>\"(?:\\\\.|[^\"\\\\])*\")\\s*=\\s*(?<value>\"(?:\\\\.|[^\"\\\\])*\")$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Link = new(
        "^link\\s+(?<key>\"(?:\\\\.|[^\"\\\\])*\")\\s*->\\s*(?<target>[A-Za-z][A-Za-z0-9_]*|none)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LinkStyle = new(
        "^style\\s+(?<key>\"(?:\\\\.|[^\"\\\\])*\")\\s*=\\s*(?<appearance>\\{.*\\})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex WindowsPathText = new(
        """^(?:[A-Za-z]:|%[A-Za-z_][A-Za-z_0-9]*%)\\[^"<>|?*\x00-\x1f]*$""",
        RegexOptions.CultureInvariant);
    private static readonly Regex InvalidJsonPathEscape = new(
        """(?<!\\)(?:\\\\)*\\(?=[^"\\/bfnrtu])""", RegexOptions.CultureInvariant);
    private static readonly Regex AmbiguousPathEscape = new(
        """(?<!\\)(?:\\\\)*\\(?=[bfnrtu])""", RegexOptions.CultureInvariant);
    private static readonly Regex BareField = new(
        """^(?<field>[A-Za-z][A-Za-z0-9_]*)\s*=\s*(?<value>".*)$""", RegexOptions.CultureInvariant);
    private static readonly Regex ValueFieldPrefix = new(
        """^value\s+"(?<field>[A-Za-z][A-Za-z0-9_]*)"\s*=""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static string Serialize(ProjectModel project)
    {
        var aliases = project.Nodes.Select((node, index) => (node.Id, Name: $"b{index + 1}"))
            .ToDictionary(item => item.Id, item => item.Name);
        var result = new StringBuilder("# Kliker Blocks GRAPH 1\n");
        foreach (var node in project.Nodes)
        {
            result.Append("block ").Append(aliases[node.Id]).Append(' ').Append(node.Kind).Append(' ')
                .Append(node.X.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(node.Y.ToString(CultureInfo.InvariantCulture)).Append(" id ").Append(node.Id).AppendLine();
            if (node.LogActions) result.AppendLine("  trace true");
            if (node.Breakpoint) result.AppendLine("  breakpoint true");
            foreach (var (key, value) in node.Values.OrderBy(item => item.Key, StringComparer.Ordinal))
                result.Append("  value ").Append(JsonSerializer.Serialize(key, JsonOptions)).Append(" = ")
                    .Append(JsonSerializer.Serialize(MultilineFieldText.IsMultiline(node.Kind, key)
                        ? MultilineFieldText.ForStorage(value) : value, JsonOptions)).AppendLine();
            foreach (var (key, target) in node.Links.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                if (target is Guid linkedId && !aliases.ContainsKey(linkedId))
                    throw new InvalidOperationException($"У блока {aliases[node.Id]} связь «{key}» ведёт на отсутствующий блок.");
                result.Append("  link ").Append(JsonSerializer.Serialize(key, JsonOptions)).Append(" -> ")
                    .Append(target is Guid id && aliases.TryGetValue(id, out var name) ? name : "none").AppendLine();
            }
            foreach (var (key, appearance) in node.LinkStyles.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                if (!BlockCatalog.Get(node.Kind).Outputs.Contains(key) || !appearance.IsValid())
                    throw new InvalidOperationException($"Invalid link style for {node.Kind}: {key}");
                result.Append("  style ").Append(JsonSerializer.Serialize(key, JsonOptions)).Append(" = ")
                    .Append(JsonSerializer.Serialize(appearance, JsonOptions)).AppendLine();
            }
            if (node.Appearance is { } blockAppearance)
            {
                if (!blockAppearance.IsValid()) throw new InvalidOperationException($"Invalid block appearance: {node.Kind}");
                result.Append("  appearance = ").Append(JsonSerializer.Serialize(blockAppearance, JsonOptions)).AppendLine();
            }
            result.AppendLine("end").AppendLine();
        }
        return result.ToString();
    }

    public static List<BlockNode> Parse(string code, Dictionary<BlockNode, int>? blockLines = null)
    {
        if (code.Length > MaxTextLength) throw new GraphCodeException(1, "Текст графа больше 1 МиБ.");
        var lines = code.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length > 200000) throw new GraphCodeException(1, "Слишком много строк (максимум 200000).");
        var nodes = new List<BlockNode>();
        var aliases = new Dictionary<string, BlockNode>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();
        var pending = new List<(BlockNode Node, string Output, string Target, int Line)>();
        BlockNode? current = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var text = lines[i].Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            if (current is null)
            {
                if (text.Equals("end", StringComparison.OrdinalIgnoreCase))
                    throw new GraphCodeException(lineNumber, "Лишняя строка end вне блока.", GraphCodeIssue.ExtraEnd);
                var match = Header.Match(text);
                if (!match.Success) throw new GraphCodeException(lineNumber,
                    "Ожидается block <метка> <тип> <X> <Y> [id <GUID>].", GraphCodeIssue.BlockDeclaration);
                var alias = match.Groups["alias"].Value;
                var kind = match.Groups["kind"].Value;
                if (alias.Equals("none", StringComparison.OrdinalIgnoreCase) || aliases.ContainsKey(alias))
                    throw new GraphCodeException(lineNumber, $"Метка «{alias}» зарезервирована или повторяется.");
                if (!BlockCatalog.All.Any(spec => spec.Kind == kind))
                    throw new GraphCodeException(lineNumber, $"Неизвестный тип блока «{kind}».", GraphCodeIssue.UnknownBlock) { BlockKind = kind };
                if (!int.TryParse(match.Groups["x"].Value, out var x) ||
                    !int.TryParse(match.Groups["y"].Value, out var y) ||
                    x is < -1000000 or > 1000000 || y is < -1000000 or > 1000000)
                    throw new GraphCodeException(lineNumber, "Координаты должны быть целыми числами от -1000000 до 1000000.");
                current = BlockCatalog.Create(kind, x, y);
                if (match.Groups["id"].Success)
                {
                    if (!Guid.TryParse(match.Groups["id"].Value, out var id) || id == Guid.Empty)
                        throw new GraphCodeException(lineNumber, "Недопустимый GUID блока.");
                    current.Id = id;
                    current.Values.Clear();
                    current.Links.Clear();
                }
                if (!ids.Add(current.Id)) throw new GraphCodeException(lineNumber, "GUID блока повторяется.");
                nodes.Add(current);
                blockLines?.Add(current, lineNumber);
                aliases.Add(alias, current);
                if (nodes.Count > 10000) throw new GraphCodeException(lineNumber, "Слишком много блоков (максимум 10000).");
                continue;
            }
            if (text.Equals("end", StringComparison.OrdinalIgnoreCase)) { current = null; continue; }
            if (text.Equals("trace true", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("trace false", StringComparison.OrdinalIgnoreCase))
            {
                current.LogActions = text.EndsWith("true", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (text.Equals("breakpoint true", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("breakpoint false", StringComparison.OrdinalIgnoreCase))
            {
                current.Breakpoint = text.EndsWith("true", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            var value = Value.Match(text);
            if (value.Success)
            {
                var key = ReadString(value.Groups["key"].Value, lineNumber);
                var data = ReadString(value.Groups["value"].Value, lineNumber, key,
                    lines[i].Length - lines[i].TrimStart().Length + value.Groups["value"].Index);
                if (key.Length is < 1 or > 100) throw new GraphCodeException(lineNumber, "Недопустимое имя поля.");
                current.Values[key] = MultilineFieldText.IsMultiline(current.Kind, key)
                    ? MultilineFieldText.ForStorage(data) : data;
                continue;
            }
            var link = Link.Match(text);
            if (link.Success)
            {
                var output = ReadString(link.Groups["key"].Value, lineNumber);
                if (output.Length is < 1 or > 100) throw new GraphCodeException(lineNumber, "Недопустимое имя выхода.");
                if (pending.Any(item => item.Node == current && item.Output == output))
                    throw new GraphCodeException(lineNumber, $"Выход «{output}» указан повторно.", GraphCodeIssue.DuplicateLink);
                pending.Add((current, output, link.Groups["target"].Value, lineNumber));
                continue;
            }
            var style = LinkStyle.Match(text);
            if (style.Success)
            {
                var output = ReadString(style.Groups["key"].Value, lineNumber);
                LinkAppearance? appearance;
                try { appearance = JsonSerializer.Deserialize<LinkAppearance>(style.Groups["appearance"].Value); }
                catch (JsonException) { appearance = null; }
                if (!BlockCatalog.Get(current.Kind).Outputs.Contains(output) ||
                    appearance is null || !appearance.IsValid() || current.LinkStyles.ContainsKey(output))
                    throw new GraphCodeException(lineNumber, UiLanguage.T("Неверное оформление связи. Проверьте тип окончания, линию, цвет #RRGGBB, прозрачность 5–100 и толщину 1–12."));
                current.LinkStyles[output] = appearance;
                continue;
            }
            if (text.StartsWith("appearance = ", StringComparison.OrdinalIgnoreCase))
            {
                BlockAppearance? appearance;
                try { appearance = JsonSerializer.Deserialize<BlockAppearance>(text[13..]); }
                catch (JsonException) { appearance = null; }
                if (appearance is null || !appearance.IsValid() || current.Appearance is not null)
                    throw new GraphCodeException(lineNumber, UiLanguage.T("Неверное оформление блока."));
                current.Appearance = appearance;
                continue;
            }
            var bare = BareField.Match(text);
            if (bare.Success)
                throw new GraphCodeException(lineNumber, "Перед полем пропущено слово value.", GraphCodeIssue.BareValueStatement,
                    bare.Groups["field"].Value) { BlockKind = current.Kind };
            var statement = text.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
            var issue = statement.ToLowerInvariant() switch
            {
                "value" => GraphCodeIssue.InvalidValueStatement,
                "link" => GraphCodeIssue.InvalidLinkStatement,
                _ => GraphCodeIssue.Syntax
            };
            throw new GraphCodeException(lineNumber, UiLanguage.T("Ожидается trace, breakpoint, value, link, style, appearance или end."), issue,
                ValueFieldPrefix.Match(text).Groups["field"].Value) { BlockKind = current.Kind };
        }
        if (current is not null) throw new GraphCodeException(lines.Length, "Не хватает end для последнего блока.", GraphCodeIssue.MissingEnd);
        foreach (var (node, output, target, line) in pending)
        {
            if (target.Equals("none", StringComparison.OrdinalIgnoreCase)) { node.Links[output] = null; continue; }
            if (!aliases.TryGetValue(target, out var next))
                throw new GraphCodeException(line, $"Неизвестная метка назначения «{target}».", GraphCodeIssue.UnknownTarget);
            node.Links[output] = next.Id;
        }
        return nodes;
    }

    private static string ReadString(string token, int line, string? field = null, int offset = 0)
    {
        try { return JsonSerializer.Deserialize<string>(token) ?? ""; }
        catch (JsonException error)
        {
            long? column = error.BytePositionInLine is long position
                ? offset + Encoding.UTF8.GetCharCount(Encoding.UTF8.GetBytes(token).AsSpan(0, (int)position)) + 1
                : null;
            throw new GraphCodeException(line, "Неверная строка в двойных кавычках.", GraphCodeIssue.InvalidString, field, column);
        }
    }

    internal static string? RepairGeneratedPathLiteral(string line, string field)
    {
        var statement = Value.Match(line.Trim());
        if (!statement.Success || statement.Groups["key"].Value != JsonSerializer.Serialize(field)) return null;
        var quoted = statement.Groups["value"].Value;
        if (field is not ("Default" or "Path" or "OutputPath") ||
            !WindowsPathText.IsMatch(quoted[1..^1]) || AmbiguousPathEscape.IsMatch(quoted)) return null;
        string repaired = InvalidJsonPathEscape.Replace(quoted, match => match.Value + "\\");
        if (repaired == quoted) return null;
        try { _ = JsonSerializer.Deserialize<string>(repaired); }
        catch (JsonException) { return null; }
        return line[..(line.Length - line.TrimStart().Length)] + $"value {statement.Groups["key"].Value} = {repaired}";
    }

    internal static string? RepairGeneratedBareValue(string line, string blockKind, string field)
    {
        if (!BlockCatalog.Get(blockKind).Fields.Any(spec => spec.Key == field)) return null;
        var match = BareField.Match(line.Trim());
        if (!match.Success) return null;
        var value = match.Groups["value"].Value;
        try { _ = JsonSerializer.Deserialize<string>(value); }
        catch (JsonException) { return null; }
        return $"{line[..(line.Length - line.TrimStart().Length)]}value \"{field}\" = {value}";
    }

    internal static string SetBlockCoordinates(string line, int x, int y)
    {
        var trimmed = line.TrimStart();
        int offset = line.Length - trimmed.Length;
        var declaration = Header.Match(trimmed.TrimEnd());
        var first = declaration.Groups["x"];
        var last = declaration.Groups["y"];
        return line[..(offset + first.Index)] + x.ToString(CultureInfo.InvariantCulture) + " " +
            y.ToString(CultureInfo.InvariantCulture) + line[(offset + last.Index + last.Length)..];
    }
}
