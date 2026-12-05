using System.IO.Compression;

namespace KlikerBlocks;

internal static class FileOperations
{
    private const long SizeLimit = 512L * 1024 * 1024;
    private const int EntryLimit = 10_000;
    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal static string Resolve(string value, string baseDirectory)
    {
        try
        {
            var path = ExternalTools.ResolvePath(value, baseDirectory);
            if (path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                path[Path.GetPathRoot(path)!.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
                    .Any(part => !ValidName(part)))
                throw new ArgumentException();
            return path;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        { throw new IOException(UiLanguage.T("Укажите допустимый путь к файлу или папке."), error); }
    }

    private static bool ValidName(string name)
    {
        if (name.Length == 0 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        var stem = name.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
              "123456789¹²³".Contains(stem[3]));
    }

    internal static bool Exists(string path, string kind) => kind switch
    {
        "Файл" => File.Exists(path),
        "Папка" => Directory.Exists(path),
        "Файл или папка" => File.Exists(path) || Directory.Exists(path),
        _ => throw new InvalidOperationException(UiLanguage.T("Выберите тип проверяемого объекта."))
    };

    private static FileAttributes Require(string path, bool folder)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        { throw new IOException(UiLanguage.Format("Файл или папка не найдены: {0}", path), error); }
        if (attributes.HasFlag(FileAttributes.Directory) != folder)
            throw new IOException(UiLanguage.Format("Путь указывает на объект другого типа: {0}", path));
        return attributes;
    }

    internal static async Task<string> TransferAsync(string source, string destination, bool move, CancellationToken cancel)
    {
        Require(source, folder: false);
        EnsureNew(destination);
        PrepareParent(destination);
        cancel.ThrowIfCancellationRequested();
        if (move) File.Move(source, destination);
        else await WriteNewAsync(destination, async (staging, token) =>
        {
            await using var input = File.OpenRead(source);
            await using var output = File.Create(staging);
            await input.CopyToAsync(output, token);
        }, cancel);
        return destination;
    }

    internal static string CreateFolder(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    internal static string Delete(string path)
    {
        Require(path, folder: false);
        File.Delete(path);
        return path;
    }

    internal static string SetHidden(string path, bool folder, string value)
    {
        var attributes = Require(path, folder);
        var updated = value switch
        {
            "Да" => (attributes & ~FileAttributes.Normal) | FileAttributes.Hidden,
            "Нет" => attributes & ~FileAttributes.Hidden,
            _ => throw new InvalidOperationException(UiLanguage.T("Выберите «Да» или «Нет» для атрибута скрытия."))
        };
        if (updated != attributes) File.SetAttributes(path, updated == 0 ? FileAttributes.Normal : updated);
        return path;
    }

    internal static async Task<string> DownloadAsync(string url, string destination, int timeout, CancellationToken cancel,
        HttpClient? client = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || address.UserInfo.Length != 0)
            throw new InvalidOperationException(UiLanguage.T("Укажите URL HTTP или HTTPS без данных для входа."));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Math.Clamp(timeout, 100, 600_000));
        try
        {
            await WriteNewAsync(destination, async (staging, token) =>
            {
                using var response = await (client ?? Client).GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException(UiLanguage.Format("Сервер отклонил загрузку файла: HTTP {0}.", (int)response.StatusCode));
                var length = response.Content.Headers.ContentLength;
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = File.Create(staging);
                await CopyWithinLimitAsync(input, output, length, SizeLimit, token);
            }, limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        { throw new InvalidOperationException(UiLanguage.T("Истекло время скачивания файла.")); }
        catch (HttpRequestException)
        { throw new InvalidOperationException(UiLanguage.T("Не удалось скачать файл по указанному URL.")); }
        return destination;
    }

    internal static async Task<string> ZipAsync(string source, string destination, string action, CancellationToken cancel)
    {
        if (action == "Распаковать ZIP")
        {
            Require(source, folder: false);
            await ExtractAsync(source, destination, cancel);
            return destination;
        }

        var folder = action switch
        {
            "Упаковать папку" => true,
            "Упаковать файл" => false,
            _ => throw new InvalidOperationException(UiLanguage.T("Выберите действие с ZIP-архивом."))
        };
        var attributes = Require(source, folder);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
            (folder && Path.GetRelativePath(source, destination) is var relative &&
             !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal)))
            throw new IOException(UiLanguage.T("Выберите обычный источник и путь к ZIP вне исходной папки."));

        await WriteNewAsync(destination, async (staging, token) =>
        {
            using var stream = File.Create(staging);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
            if (!folder)
            {
                await AddZipFileAsync(archive, source, Path.GetFileName(source), SizeLimit, token);
                return;
            }
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            int count = 0;
            long total = 0;
            foreach (var path in Directory.EnumerateFileSystemEntries(source, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (++count > EntryLimit) throw new IOException(UiLanguage.T("В ZIP допускается не более 10 000 элементов."));
                var name = Path.GetRelativePath(source, path).Replace('\\', '/');
                if (Directory.Exists(path)) archive.CreateEntry(name + "/");
                else total += await AddZipFileAsync(archive, path, name, SizeLimit - total, token);
            }
        }, cancel);
        return destination;
    }

    private static async Task<long> AddZipFileAsync(ZipArchive archive, string path, string name, long remaining, CancellationToken cancel)
    {
        await using var input = File.OpenRead(path);
        await using var output = archive.CreateEntry(name).Open();
        return await CopyWithinLimitAsync(input, output, input.Length, remaining, cancel);
    }

    private static async Task ExtractAsync(string source, string destination, CancellationToken cancel)
    {
        EnsureNew(destination);
        var parent = PrepareParent(destination);
        using var archive = ZipFile.OpenRead(source);
        if (archive.Entries.Count > EntryLimit) throw new IOException(UiLanguage.T("В ZIP допускается не более 10 000 элементов."));
        // Keep the staging folder on the destination volume so promotion is one rename.
        var stagingPath = Path.Combine(parent, $".kliker-zip-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingPath);
        var stagingPrefix = Path.TrimEndingDirectorySeparator(stagingPath) + Path.DirectorySeparatorChar;
        try
        {
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                var name = entry.FullName.Replace('\\', '/');
                var parts = name.TrimEnd('/').Split('/');
                if (parts.Any(part => !ValidName(part)))
                    throw new IOException(UiLanguage.T("В архиве ZIP есть недопустимый путь."));
                var path = Path.GetFullPath(Path.Combine(stagingPath, name));
                if (!path.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(UiLanguage.T("В архиве ZIP есть недопустимый путь."));
                if (name.EndsWith('/')) Directory.CreateDirectory(path);
                else
                {
                    if (entry.Length > SizeLimit - total) throw SizeError();
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await using var input = entry.Open();
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    total += await CopyWithinLimitAsync(input, output, entry.Length, SizeLimit - total, cancel);
                }
            }
            cancel.ThrowIfCancellationRequested();
            Directory.Move(stagingPath, destination);
        }
        finally
        {
            if (Directory.Exists(stagingPath)) Directory.Delete(stagingPath, recursive: true);
        }
    }

    private static async Task<long> CopyWithinLimitAsync(Stream input, Stream output, long? expected, long limit, CancellationToken cancel)
    {
        if (expected > limit) throw SizeError();
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, cancel)) > 0)
        {
            total += count;
            if (total > limit) throw SizeError();
            await output.WriteAsync(buffer.AsMemory(0, count), cancel);
        }
        if (expected.HasValue && total != expected.Value)
            throw new IOException(UiLanguage.T("Файл получен не полностью."));
        return total;
    }

    private static IOException SizeError() => new(UiLanguage.T("Объём данных превышает 512 МиБ."));

    private static void EnsureNew(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            throw new IOException(UiLanguage.Format("Файл или папка уже существует: {0}", path));
    }

    private static string PrepareParent(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent is null || Path.GetFileName(path).Length == 0)
            throw new IOException(UiLanguage.T("Укажите допустимый путь к файлу или папке."));
        Directory.CreateDirectory(parent);
        return parent;
    }

    private static async Task WriteNewAsync(string destination, Func<string, CancellationToken, Task> write, CancellationToken cancel)
    {
        EnsureNew(destination);
        var parent = PrepareParent(destination);
        var staging = Path.Combine(parent, $".kliker-{Guid.NewGuid():N}.tmp");
        using (new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        try
        {
            await write(staging, cancel);
            cancel.ThrowIfCancellationRequested();
            File.Move(staging, destination);
        }
        finally { File.Delete(staging); }
    }
}
