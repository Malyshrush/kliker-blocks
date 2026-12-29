using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace KlikerBlocks;

internal sealed partial class Runner
{
    private readonly Dictionary<Guid, long> _gates = new();
    private readonly ConcurrentDictionary<string, Stopwatch> _timers = new(StringComparer.OrdinalIgnoreCase);
    private static string Branch(bool yes) => yes ? "Да" : "Нет";
    private static TimeOnly Clock(string text) => TimeOnly.ParseExact(text, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture);
    private static DateTime LocalDate(string text) => string.IsNullOrWhiteSpace(text)
        ? DateTime.Now : DateTime.Parse(text, CultureInfo.InvariantCulture);

    private async Task<string> SystemOperation(BlockNode n, CancellationToken cancel)
    {
        string V(string key) => n.Value(key);
        string action = V("Action");
        void Set(object value) => _variables.Set(V("Result"), Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        switch (n.Kind)
        {
            case "RunGate":
                int interval = n.Int("Interval");
                if (interval < 0) throw new ArgumentOutOfRangeException("Interval");
                lock (_gates)
                {
                    long now = Environment.TickCount64;
                    if (_gates.TryGetValue(n.Id, out long last) && (interval == 0 || now - last < interval)) return "Нет";
                    _gates[n.Id] = now;
                    return "Да";
                }
            case "Chance":
                int percent = n.Int("Percent");
                if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException("Percent");
                return Branch(Random.Shared.Next(100) < percent);
            case "IfTime":
                return Branch(TimeOnly.FromDateTime(DateTime.Now).IsBetween(Clock(V("From")), Clock(V("To"))));
            case "WaitClock":
                var nowLocal = DateTime.Now;
                var target = nowLocal.Date + Clock(V("From")).ToTimeSpan();
                if (target < nowLocal) target = target.AddDays(1);
                while (target > DateTime.Now)
                    await Task.Delay(Math.Clamp((int)(target - DateTime.Now).TotalMilliseconds, 1, 500), cancel);
                break;
            case "DateTools":
                var date = LocalDate(V("Time"));
                var amount = V("Amount");
                double Number() => double.Parse(amount.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
                var culture = CultureInfo.GetCultureInfo(UiLanguage.Code);
                Set(action switch
                {
                    "День недели" => date.ToString("dddd", culture),
                    "Разница секунд" => (date - LocalDate(amount)).TotalSeconds.ToString(CultureInfo.InvariantCulture),
                    _ => (action switch
                    {
                        "Добавить секунды" => date.AddSeconds(Number()),
                        "Добавить дни" => date.AddDays(Number()),
                        "Часовой пояс" => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(date, amount),
                        "Форматировать" => date,
                        _ => throw new ArgumentException(action)
                    }).ToString(V("Format"), culture)
                });
                break;
            case "TimerTools":
                var name = V("Timer");
                if (action == "Обратный отсчёт")
                {
                    var duration = n.Int("Duration");
                    if (duration < 0) throw new ArgumentOutOfRangeException("Duration");
                    var watch = Stopwatch.StartNew();
                    while (true)
                    {
                        int remaining = (int)Math.Max(0, duration - watch.ElapsedMilliseconds);
                        Set(remaining);
                        if (remaining == 0) break;
                        await Task.Delay(Math.Min(1000, remaining), cancel);
                    }
                }
                else if (action == "Запустить") { _timers[name] = Stopwatch.StartNew(); Set(0); }
                else
                {
                    var timer = _timers[name];
                    if (action == "Остановить") timer.Stop();
                    Set(timer.ElapsedMilliseconds);
                }
                break;
            case "IfProcess": return Branch(Running(V("Process")));
            case "IfClipboard":
                return Branch(await OnSta(() => action switch
                {
                    "Изображение" => Clipboard.ContainsImage(), "Текст" => Clipboard.ContainsText(),
                    "Список файлов" => Clipboard.ContainsFileDropList(), _ => throw new ArgumentException(action)
                }, cancel));
            case "WaitSystem": return await Observe(n, cancel) ? "Событие" : "Таймаут";
            case "WindowsInfo":
                void List(string[] rows) { _variables.ReplaceArray(V("Array"), rows); Set(rows.Length); }
                switch (action)
                {
                    case "Процессы":
                        var processes = Process.GetProcesses();
                        try { List(processes.Select(p => p.ProcessName).Order().ToArray()); }
                        finally { foreach (var p in processes) p.Dispose(); }
                        break;
                    case "Мониторы": List(Screen.AllScreens.Select(s => $"{s.DeviceName} {s.Bounds}").ToArray()); break;
                    case "Часовые пояса": List(TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).ToArray()); break;
                    case "Память доступна": Set(new Microsoft.VisualBasic.Devices.ComputerInfo().AvailablePhysicalMemory); break;
                    case "Свободно на диске": Set(new DriveInfo(ExternalTools.ResolvePath(V("Path"), _baseDirectory)).AvailableFreeSpace); break;
                    case "Заряд батареи":
                        var level = SystemInformation.PowerStatus.BatteryLifePercent;
                        Set(level is >= 0 and <= 1 ? Math.Round(level * 100) : -1);
                        break;
                    case "Сеть доступна": Set(NetworkInterface.GetIsNetworkAvailable() ? 1 : 0); break;
                    case "Простой":
                        var input = new LastInput { Size = 8 };
                        if (!GetLastInputInfo(ref input)) throw new InvalidOperationException(action);
                        Set(unchecked((uint)Environment.TickCount - input.Tick) / 1000);
                        break;
                    case "Раскладка":
                        var thread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
                        Set(CultureInfo.GetCultureInfo((int)(GetKeyboardLayout(thread).ToInt64() & 65535)).Name);
                        break;
                    case "Загрузка ЦП":
                        if (!GetSystemTimes(out var idle, out var kernel, out var user)) throw new InvalidOperationException(action);
                        await Task.Delay(300, cancel);
                        if (!GetSystemTimes(out var i, out var k, out var u)) throw new InvalidOperationException(action);
                        long total = k - kernel + u - user;
                        Set(total == 0 ? 0 : Math.Round(100.0 * (total - i + idle) / total, 1));
                        break;
                    default: throw new ArgumentException(action);
                }
                break;
        }
        return "Далее";
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    private async Task DesktopAction(BlockNode n, CancellationToken cancel)
    {
        var action = n.Value("Action");
        if (n.Kind == "ClipboardImage")
        {
            var path = ExternalTools.ResolvePath(n.Value("Path"), _baseDirectory);
            await OnSta(() =>
            {
                if (action == "Сохранить PNG")
                {
                    using var image = Clipboard.GetImage() ?? throw new InvalidOperationException("Нет изображения.");
                    using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    image.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                }
                else if (action == "В буфер из файла")
                {
                    using var image = new Bitmap(path);
                    cancel.ThrowIfCancellationRequested();
                    Clipboard.SetImage(image);
                }
                else throw new ArgumentException(action);
                return true;
            }, cancel);
            return;
        }
        if (action == "На монитор")
        {
            var screens = Screen.AllScreens;
            int index = n.Int("Monitor") - 1;
            if ((uint)index >= screens.Length) throw new ArgumentOutOfRangeException("Monitor");
            var area = screens[index].WorkingArea;
            var window = WindowTools.Find(n.Value("Title"));
            WindowTools.Position(window, area.X, area.Y);
        }
        else if (action == "Сменить раскладку")
        {
            var lang = InputLanguage.InstalledInputLanguages.Cast<InputLanguage>()
                .FirstOrDefault(x => x.Culture.Name.Equals(n.Value("Layout"), StringComparison.OrdinalIgnoreCase));
            if (lang == null || !PostMessageW(GetForegroundWindow(), 0x0050, IntPtr.Zero, lang.Handle))
                throw new InvalidOperationException("Раскладка недоступна.");
        }
        else
        {
            byte key = action switch { "Громче" => 175, "Тише" => 174, "Переключить звук" => 173, _ => throw new ArgumentException(action) };
            NativeMouse.KeyDown(key);
            NativeMouse.KeyUp(key);
        }
    }

    private static bool Running(string name)
    {
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Введите имя процесса.");
        var processes = Process.GetProcessesByName(name);
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    private async Task<bool> Observe(BlockNode n, CancellationToken cancel)
    {
        var action = n.Value("Action");
        var timeout = n.Int("TimeoutMs");
        if (timeout is < 100 or > 3600000) throw new ArgumentOutOfRangeException("TimeoutMs");
        var chord = action == "Сочетание клавиш"
            ? n.Value("Chord").Split('+').Select(NativeMouse.ParseKey).ToArray() : [];
        var file = action is "Файл появился" or "Запись завершена" or "Процесс и файл" or "Процесс или файл"
            ? ExternalTools.ResolvePath(n.Value("Path"), _baseDirectory) : "";
        var clipboard = GetClipboardSequenceNumber();
        static string[] Drives() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady)
            .Select(d => d.Name).ToArray();
        var drives = action == "Подключён накопитель" ? Drives() : [];
        var watch = Stopwatch.StartNew();
        (long, DateTime)? previous = null;
        long since = 0;
        bool Ready()
        {
            try
            {
                using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                var stamp = (stream.Length, File.GetLastWriteTimeUtc(file));
                if (previous != stamp) { previous = stamp; since = watch.ElapsedMilliseconds; }
                return watch.ElapsedMilliseconds - since >= 750;
            }
            catch (IOException) { previous = null; return false; }
        }
        while (watch.ElapsedMilliseconds < timeout)
        {
            cancel.ThrowIfCancellationRequested();
            if (action switch
            {
                "Сочетание клавиш" => chord.All(k => _keyState(k).Down),
                "Процесс и файл" => Running(n.Value("Process")) && File.Exists(file),
                "Процесс или файл" => Running(n.Value("Process")) || File.Exists(file),
                "Процесс запущен" => Running(n.Value("Process")),
                "Процесс завершён" => !Running(n.Value("Process")),
                "Файл появился" => File.Exists(file),
                "Запись завершена" => Ready(),
                "Буфер изменён" => GetClipboardSequenceNumber() != clipboard,
                "Подключён накопитель" => Drives().Except(drives).Any(),
                "Сеть доступна" => NetworkInterface.GetIsNetworkAvailable(),
                _ => throw new ArgumentException(action)
            }) return true;
            await Task.Delay(Math.Clamp(timeout - (int)watch.ElapsedMilliseconds, 1, 150), cancel);
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr process);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
