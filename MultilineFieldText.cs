namespace KlikerBlocks;

// Graph code stores newlines as JSON \n escapes; Windows text boxes display CRLF.
internal static class MultilineFieldText
{
    public static bool IsMultiline(string kind, string key) =>
        kind == "CreateFile" && key == "Content" ||
        (kind is "CountTextChars" or "CountFileChars" or "EditFileLine" or "EditFileText") && key is "Include" or "Exclude" ||
        (kind is "EditFileLine" or "EditFileText") && key is "Find" or "Replace" ||
        kind == "RadioDialog" && key == "Options" ||
        kind == "TelegramSend" && key == "WidgetHtml" ||
        kind == "Note" && key == "Text" ||
        (kind is "HttpGet" or "HttpPost") && key == "Headers" ||
        kind == "RunScenario" && (key is "Inputs" or "Outputs");

    public static string ForStorage(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    public static string ForDisplay(string text) => ForStorage(text).Replace("\n", Environment.NewLine, StringComparison.Ordinal);
}
