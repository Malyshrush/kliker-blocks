using System.Security.Cryptography;

namespace KlikerBlocks;

internal sealed partial class Runner
{
    private static Task<T> OnSta<T>(Func<T> work, CancellationToken cancel)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { cancel.ThrowIfCancellationRequested(); completion.TrySetResult(work()); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(cancel);
    }

    private static async Task<string> Digest(string file, CancellationToken cancel)
    {
        await using var input = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, cancel));
    }

    private async Task<string> FileOperation(BlockNode n, CancellationToken cancel)
    {
        string V(string key) => n.Value(key);
        string Full(string key) => ExternalTools.ResolvePath(V(key), _baseDirectory);
        void Set(string value) => _variables.Set(V("Result"), value);
        var action = V("Action");
        if (n.Kind == "PickPath")
        {
            var selected = await OnSta(() =>
            {
                if (action == "Папка")
                {
                    using var folder = new FolderBrowserDialog();
                    return folder.ShowDialog() == DialogResult.OK ? folder.SelectedPath : "";
                }
                using var file = new OpenFileDialog { RestoreDirectory = true };
                return file.ShowDialog() == DialogResult.OK ? file.FileName : "";
            }, cancel);
            Set(selected);
            return selected.Length > 0 ? "Да" : "Нет";
        }
        var path = Full("Path");
        if (n.Kind == "CompareFiles")
        {
            var other = Full("Destination");
            return new FileInfo(path).Length == new FileInfo(other).Length &&
                await Digest(path, cancel) == await Digest(other, cancel) ? "Да" : "Нет";
        }
        var directory = new DirectoryInfo(path);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        if (n.Kind == "PathDetails")
        {
            long Size()
            {
                if (!directory.Exists) return new FileInfo(path).Length;
                options.RecurseSubdirectories = true;
                return directory.EnumerateFiles("*", options).Sum(f => { cancel.ThrowIfCancellationRequested(); return f.Length; });
            }
            string Timestamp(bool created)
            {
                FileSystemInfo info = directory.Exists ? directory : new FileInfo(path);
                if (!info.Exists) throw new FileNotFoundException(path);
                return (created ? info.CreationTime : info.LastWriteTime).ToString("yyyy-MM-dd HH:mm:ss");
            }
            Set(action switch
            {
                "Полный путь" => path, "Имя файла" => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                "Без расширения" => Path.GetFileNameWithoutExtension(path), "Расширение" => Path.GetExtension(path),
                "Родительская папка" => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? "",
                "Размер в байтах" => Size().ToString(), "Создан" => Timestamp(true), "Изменён" => Timestamp(false),
                _ => throw new ArgumentException(action)
            });
            return "Далее";
        }
        var mask = V("Mask");
        if (string.IsNullOrWhiteSpace(mask) || mask.IndexOfAny(['/', '\\', ':']) >= 0) throw new ArgumentException("Требуется маска имени.");
        var files = directory.EnumerateFiles(mask, options).Take(10001).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length > 10000) throw new InvalidOperationException("Более 10000 файлов.");
        if (n.Kind == "ScanFolder")
        {
            var list = new List<string>();
            if (action == "Последний файл")
            {
                var newest = files.MaxBy(f => f.LastWriteTimeUtc);
                if (newest != null) list.Add(newest.FullName);
                Set(newest?.FullName ?? "");
            }
            else
            {
                var hashes = new HashSet<string>();
                foreach (var f in files)
                    if (!hashes.Add(await Digest(f.FullName, cancel))) list.Add(f.FullName);
                Set(list.Count.ToString());
            }
            _variables.ReplaceArray(V("Array"), list);
            return "Далее";
        }

        bool rename = action == "Переименовать";
        var target = rename ? path : Full("Destination");
        if (action == "Резервная копия") target = Path.Combine(target, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        else if (!rename && action != "Синхронизация") throw new ArgumentException(action);
        var template = V("Template");
        if (rename && (!template.Contains("{n}") || template.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new ArgumentException("Укажите шаблон имени с {n}.");
        var plan = new List<(string Source, string Target)>();
        foreach (var f in files)
        {
            cancel.ThrowIfCancellationRequested();
            var name = rename ? template.Replace("{n}", (plan.Count + 1).ToString()) + f.Extension : f.Name;
            var to = Path.Combine(target, name);
            if (action == "Синхронизация" && File.Exists(to)) continue;
            if (Path.Exists(to)) throw new IOException("Путь уже занят: " + to);
            plan.Add((f.FullName, to));
        }
        _variables.ReplaceArray(V("Array"), plan.Select(p => p.Source + " → " + p.Target).ToArray());
        if (V("Mode") == "Выполнить")
        {
            cancel.ThrowIfCancellationRequested();
            Directory.CreateDirectory(target);
            foreach (var pair in plan)
            {
                cancel.ThrowIfCancellationRequested();
                if (rename) File.Move(pair.Source, pair.Target);
                else File.Copy(pair.Source, pair.Target, overwrite: false);
            }
        }
        return "Далее";
    }
}
