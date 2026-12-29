using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KlikerBlocks;

internal sealed partial class Runner
{
    private sealed class LoopSignal(bool stop) : Exception { public bool Stop => stop; }
    private readonly AsyncLocal<int> _loopDepth = new();

    private async Task<bool> LoopBody(BlockNode node, CancellationToken cancel, int depth)
    {
        cancel.ThrowIfCancellationRequested();
        await PausePointAsync(cancel);
        _loopDepth.Value++;
        try { await Execute(node.Link("Тело"), cancel, depth, rootFlow: false); return false; }
        catch (LoopSignal signal) { return signal.Stop; }
        finally { _loopDepth.Value--; }
    }

    private void DataOperation(BlockNode n)
    {
        string V(string key) => n.Value(key);
        void Set(string value) => _variables.Set(V("Result"), value);
        void Store(string[] items)
        {
            _variables.ReplaceArray(V("Array"), items);
            Set(items.Length.ToString());
        }
        var action = V("Action");
        switch (n.Kind)
        {
            case "TextTransform":
                var text = V("Text");
                Set(action switch
                {
                    "Обрезать пробелы" => text.Trim(),
                    "Сжать пробелы" => Regex.Replace(text.Trim(), @"\s+", " "),
                    "Верхний регистр" => text.ToUpperInvariant(),
                    "Нижний регистр" => text.ToLowerInvariant(),
                    "Замена" => text.Replace(V("Find"), V("With")),
                    "Фрагмент" => text.Substring(n.Int("Find"), n.Int("With")),
                    _ => throw new ArgumentException(action)
                });
                break;
            case "RegexAll":
                Store(Regex.Matches(V("Text"), V("Pattern"), RegexOptions.None, TimeSpan.FromSeconds(1))
                    .Take(10001).Select(m => m.Value).ToArray());
                break;
            case "JsonEdit":
                switch (action)
                {
                    case "Из массива": Set(JsonSerializer.Serialize(_variables.SnapshotList(V("Array")))); break;
                    case "В массив":
                        var array = JsonNode.Parse(V("Json")) as JsonArray ?? throw new FormatException("Ожидается массив JSON.");
                        Store(array.Take(10001).Select(x => x?.ToString() ?? "null").ToArray());
                        break;
                    case "Создать объект":
                    case "Задать поле":
                        var obj = action == "Создать объект" ? new JsonObject() :
                            JsonNode.Parse(V("Json")) as JsonObject ?? throw new FormatException("Ожидается объект JSON.");
                        obj[V("Key")] = V("Value");
                        Set(obj.ToJsonString());
                        break;
                    default: throw new ArgumentException(action);
                }
                break;
            case "ListTools":
                var items = _variables.SnapshotList(V("Array"));
                string[] Other() => _variables.SnapshotList(V("Other"));
                var value = V("Value");
                switch (action)
                {
                    case "Уникальные": Store(items.Distinct().ToArray()); break;
                    case "Фильтр": Store(items.Where(x => x.Contains(value)).ToArray()); break;
                    case "Перемешать": Random.Shared.Shuffle(items); Store(items); break;
                    case "Объединить массивы": Store(items.Concat(Other()).ToArray()); break;
                    case "Пересечение": Store(items.Intersect(Other()).ToArray()); break;
                    case "Соединить строки": Set(string.Join(value, items)); break;
                    case "Индекс": Set(Array.IndexOf(items, value).ToString()); break;
                    case "Массивы равны": Set(items.SequenceEqual(Other()) ? "1" : "0"); break;
                    default:
                        var numbers = items.Select(x => decimal.Parse(x.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture));
                        Set((action switch
                        {
                            "Сумма" => numbers.Sum(), "Среднее" => numbers.Average(),
                            "Минимум" => numbers.Min(), "Максимум" => numbers.Max(),
                            _ => throw new ArgumentException(action)
                        }).ToString(CultureInfo.InvariantCulture));
                        break;
                }
                break;
        }
    }
}
