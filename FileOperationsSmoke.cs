using System.IO.Compression;
using System.Net;

namespace KlikerBlocks;

internal static class FileOperationsSmoke
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("kliker-file-blocks-");
        try
        {
            foreach (var language in new[] { "ru", "en" })
            {
                UiLanguage.Configure(language);
                var testFolder = Directory.CreateDirectory(Path.Combine(folder.FullName, language)).FullName;
                await CheckGraphs(testFolder);
                await CheckDownload(testFolder);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
            UiLanguage.Configure("ru");
        }
        Console.WriteLine("File operation blocks passed (RU/EN).");
    }

    private static async Task CheckGraphs(string root)
    {
        const string sample = "files/sample.bin";
        const string copied = "backup/copy.bin";
        const string moved = "files/renamed.bin";
        const string zip = "packed.zip";
        var start = BlockCatalog.Create("Start", 0, 0);
        var actions = new List<BlockNode> { start };
        BlockNode Add(string kind, params (string Key, string Value)[] values)
        {
            var node = BlockCatalog.Create(kind, 0, 0);
            actions[^1].Links["Далее"] = node.Id;
            actions.Add(node);
            foreach (var item in values) node.Values[item.Key] = item.Value;
            return node;
        }
        Add("CreateFolder", ("Path", "files"));
        Add("CreateFile", ("Path", sample), ("Content", "example content"));
        Add("CopyFile", ("Path", "${created_file}"), ("OutputPath", copied));
        Add("MoveFile", ("Path", "${created_file}"), ("OutputPath", moved));
        Add("HideFile", ("Path", "${moved_file}"));
        Add("HideFolder", ("Path", "files"));
        Add("CreateFolder", ("Path", "files/empty"));
        Add("ZipArchive", ("Path", "files"), ("OutputPath", zip), ("Action", "Упаковать папку"));
        Add("ZipArchive", ("Path", "${zip_result}"), ("OutputPath", "unpacked"), ("Action", "Распаковать ZIP"));
        Add("DeleteFile", ("Path", copied));
        var testPath = Add("IfPathExists", ("Path", moved), ("Kind", "Файл"));
        var yes = BlockCatalog.Create("Log", 0, 0);
        yes.Values["Text"] = "exists";
        var no = BlockCatalog.Create("Log", 0, 0);
        no.Values["Text"] = "missing";
        testPath.Links["Да"] = yes.Id;
        testPath.Links["Нет"] = no.Id;
        actions.AddRange([yes, no]);
        var project = new ProjectModel { Nodes = GraphCodeCodec.Parse(GraphCodeCodec.Serialize(new ProjectModel { Nodes = actions })), VariableNamesAsciiOnly = true };
        var log = new List<string>();
        await new Runner(project, log.Add, (_, _) => { }, root).RunAsync(CancellationToken.None);
        string Full(string relative) => Path.Combine(root, relative);
        Check(log.Contains("exists") && !File.Exists(Full(sample)) && !File.Exists(Full(copied)), "move, delete and yes branch");
        Check(File.GetAttributes(Full(moved)).HasFlag(FileAttributes.Hidden) &&
            File.GetAttributes(Full("files")).HasFlag(FileAttributes.Hidden), "Windows hidden attributes");
        Check(File.ReadAllText(Full("unpacked/renamed.bin")) == "example content" &&
            Directory.Exists(Full("unpacked/empty")), "ZIP round trip and empty folders");
        Check(!FileOperations.Exists(Full(copied), "Файл") && !FileOperations.Exists(Full("files"), "Файл") &&
            FileOperations.Exists(Full("files"), "Папка"), "existence checks by type");
        var originals = File.GetAttributes(Full(moved));
        FileOperations.SetHidden(Full(moved), folder: false, "Нет");
        Check(File.GetAttributes(Full(moved)) == (originals & ~FileAttributes.Hidden), "unhiding preserves other attributes");
        await ExpectIo(() => FileOperations.TransferAsync(Full(moved), Full("unpacked/renamed.bin"), move: true, CancellationToken.None));
        Check(File.Exists(Full(moved)), "move conflict preserves source");
        using (var archive = ZipFile.Open(Full("unsafe.zip"), ZipArchiveMode.Create))
        {
            archive.CreateEntry("safe.txt");
            archive.CreateEntry("../escaped.txt");
        }
        await ExpectIo(() => FileOperations.ZipAsync(Full("unsafe.zip"), Full("unsafe"), "Распаковать ZIP", CancellationToken.None));
        Check(!Directory.Exists(Full("unsafe")) && !File.Exists(Full("escaped.txt")) &&
            !Directory.EnumerateDirectories(root, ".kliker-zip-*").Any(), "invalid ZIP writes nothing outside staging");
    }

    private static async Task CheckDownload(string root)
    {
        using var client = new HttpClient(new DownloadReply());
        var path = Path.Combine(root, "download.bin");
        await FileOperations.DownloadAsync("https://example.invalid/report", path, 1000, CancellationToken.None, client);
        Check(File.ReadAllBytes(path).SequenceEqual(new byte[] { 0, 128, 255 }), "download preserves binary data");
        var truncated = Path.Combine(root, "truncated.bin");
        await ExpectIo(() => FileOperations.DownloadAsync("https://example.invalid/truncated", truncated, 1000, CancellationToken.None, client));
        Check(!File.Exists(truncated) && !Directory.EnumerateFiles(root, "*.tmp").Any(), "interrupted download leaves no partial file");
    }

    private static async Task ExpectIo(Func<Task> action)
    {
        try { await action(); }
        catch (IOException) { return; }
        throw new InvalidOperationException("Expected a file operation error.");
    }

    private static void Check(bool value, string title)
    {
        if (!value) throw new InvalidOperationException("File block test failed: " + title);
    }

    private sealed class DownloadReply : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new ByteArrayContent([0, 128, 255]);
            if (request.RequestUri!.AbsolutePath == "/truncated") content.Headers.ContentLength = 100;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
