using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KlikerBlocks;

// Reads icon bounds from Explorer's desktop list view. The list view does not
// expose its children through UI Automation, so the rectangle message needs a
// small buffer allocated in the Explorer process.
internal static class DesktopIconTools
{
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint SmtoBlock = 0x0001;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint LvmGetItemCount = 0x1004;
    private const uint LvmGetItemRect = 0x100E;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nuint size, uint allocationType,
        uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, nuint size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out NativeRect buffer,
        nuint size, out nuint read);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    internal static IReadOnlyList<Rectangle> FindIcons(Rectangle area, int maximum = 5000)
    {
        if (area.Width < 1 || area.Height < 1) return [];
        var listView = FindDesktopListView();
        if (listView == IntPtr.Zero) return [];
        GetWindowThreadProcessId(listView, out var processId);
        if (processId == 0) return [];
        var process = OpenProcess(ProcessVmOperation | ProcessVmRead | ProcessVmWrite, false, processId);
        if (process == IntPtr.Zero) return [];
        var memory = IntPtr.Zero;
        try
        {
            memory = VirtualAllocEx(process, IntPtr.Zero, (nuint)Marshal.SizeOf<NativeRect>(),
                MemCommit | MemReserve, PageReadWrite);
            if (memory == IntPtr.Zero) return [];
            var countResult = SendMessageTimeout(listView, LvmGetItemCount, IntPtr.Zero, IntPtr.Zero,
                SmtoBlock | SmtoAbortIfHung, 700, out var countValue);
            if (countResult == IntPtr.Zero) return [];
            var count = Math.Clamp(countValue.ToInt32(), 0, maximum);
            var icons = new List<Rectangle>();
            var timer = Stopwatch.StartNew();
            for (var index = 0; index < count && timer.ElapsedMilliseconds < 1800; index++)
            {
                var sent = SendMessageTimeout(listView, LvmGetItemRect, new IntPtr(index), memory,
                    SmtoBlock | SmtoAbortIfHung, 150, out var result);
                if (sent == IntPtr.Zero || result == IntPtr.Zero) continue;
                if (!ReadProcessMemory(process, memory, out var rect, (nuint)Marshal.SizeOf<NativeRect>(), out _))
                    continue;
                var width = rect.Right - rect.Left;
                var height = rect.Bottom - rect.Top;
                if (width is < 8 or > 2000 || height is < 8 or > 2000) continue;
                var topLeft = new NativePoint { X = rect.Left, Y = rect.Top };
                var bottomRight = new NativePoint { X = rect.Right, Y = rect.Bottom };
                if (!ClientToScreen(listView, ref topLeft) || !ClientToScreen(listView, ref bottomRight)) continue;
                var bounds = Rectangle.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
                if (!area.IntersectsWith(bounds) || !Screen.AllScreens.Any(screen => screen.Bounds.IntersectsWith(bounds)))
                    continue;
                icons.Add(bounds);
            }
            return icons;
        }
        finally
        {
            if (memory != IntPtr.Zero) VirtualFreeEx(process, memory, 0, MemRelease);
            CloseHandle(process);
        }
    }

    private static IntPtr FindDesktopListView()
    {
        var program = FindWindow("Progman", null);
        var list = FindInHost(program);
        if (list != IntPtr.Zero) return list;
        var worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            list = FindInHost(worker);
            if (list != IntPtr.Zero) return list;
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindInHost(IntPtr host)
    {
        if (host == IntPtr.Zero) return IntPtr.Zero;
        var view = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }
}
