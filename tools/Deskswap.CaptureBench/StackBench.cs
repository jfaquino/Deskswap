using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Deskswap.Platform;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.CaptureBench;

/// <summary>
/// How long showing a desktop's windows in their stacking order takes when the windows belong to other, busy processes
/// (design §3.3, §12), and whether each way keeps the order. Starts its own small windows in child processes (each
/// waits a few ms in <c>WM_WINDOWPOSCHANGING</c>, like a busy browser); it never touches anyone else's windows.
/// </summary>
internal static unsafe class StackBench
{
    /// <summary>The child-process switch: <c>stackwindow index delayMs</c>.</summary>
    public const string ChildMode = "stackwindow";

    private static readonly WNDPROC s_childProcedure = ChildProcedure;
    private static int s_childDelayMs;

    /// <summary>Runs the measurement.</summary>
    /// <param name="n">How many times each way is measured.</param>
    /// <param name="row">Writes one result row.</param>
    public static void Run(int n, Action<string, string, List<double>> row)
    {
        const int Windows = 6;
        var children = new List<Process>();
        try
        {
            var windows = new List<HWND>();
            for (int i = 0; i < Windows; i++)
            {
                var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
                {
                    ArgumentList = { ChildMode, i.ToString(CultureInfo.InvariantCulture), (2 + (i * 3 % 9)).ToString(CultureInfo.InvariantCulture) },
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                })!;
                children.Add(child);
                windows.Add(new HWND(nint.Parse(child.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture)));
            }

            var random = new Random(7);
            var anchors = new StackingAnchorsProbe();
            foreach (var (name, show) in new (string, Action<IReadOnlyList<HWND>>)[]
            {
                ("SetWindowPos, one by one (as on main)", ShowSynchronously),
                ("ShowWindowAsync SW_SHOWNA, in order", ShowAsync),
                ("SetWindowPos async, below own anchors", order => anchors.Show(order)),
            })
            {
                var times = new List<double>();
                var landed = new List<double>();
                int wrong = 0;
                for (int run = 0; run < n; run++)
                {
                    foreach (var w in windows)
                    {
                        PInvoke.ShowWindow(w, SHOW_WINDOW_CMD.SW_HIDE);
                    }

                    var order = windows.OrderBy(_ => random.Next()).ToList(); // Bottom-most first.
                    long start = Stopwatch.GetTimestamp();
                    show(order);
                    times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    while (!windows.All(w => PInvoke.IsWindowVisible(w)) && Stopwatch.GetElapsedTime(start).TotalSeconds < 2)
                    {
                        Thread.Yield();
                    }

                    landed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    Thread.Sleep(30); // Let late posted moves land too.
                    var position = WindowInspector.EnumerateTopLevel().Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i);
                    var topMostFirst = order.AsEnumerable().Reverse().Select(w => position[(nint)w.Value]).ToList();
                    if (!topMostFirst.SequenceEqual(topMostFirst.Order()) || !OnTop(order, position))
                    {
                        wrong++;
                    }
                }

                row($"{Windows} windows", $"{name}: call", times);
                row($"{Windows} windows", $"{name}: shown ({wrong}/{n} out of order)", landed);
            }

            anchors.Dispose();
        }
        finally
        {
            foreach (var child in children)
            {
                child.Kill();
                child.Dispose();
            }
        }
    }

    /// <summary>Whether the windows are above every other visible window that isn't topmost.</summary>
    private static bool OnTop(List<HWND> windows, Dictionary<nint, int> position)
    {
        int lowest = windows.Max(w => position[(nint)w.Value]);
        var ours = windows.Select(w => (nint)w.Value).ToHashSet();
        return !WindowInspector.EnumerateTopLevel().Take(lowest).Any(h => !ours.Contains(h) && WindowInspector.IsVisible(h)
            && (PInvoke.GetWindowLong(new HWND(h), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & (int)WINDOW_EX_STYLE.WS_EX_TOPMOST) == 0);
    }

    private static void ShowSynchronously(IReadOnlyList<HWND> bottomMostFirst)
    {
        foreach (var w in bottomMostFirst)
        {
            PInvoke.SetWindowPos(w, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        }
    }

    private static void ShowAsync(IReadOnlyList<HWND> bottomMostFirst)
    {
        foreach (var w in bottomMostFirst)
        {
            PInvoke.ShowWindowAsync(w, SHOW_WINDOW_CMD.SW_SHOWNA);
        }
    }

    /// <summary>The child process: one window that is slow to agree to being moved, until the parent ends it.</summary>
    /// <param name="index">Which child (places the window).</param>
    /// <param name="delayMs">How long it waits in <c>WM_WINDOWPOSCHANGING</c>.</param>
    public static void Child(int index, int delayMs)
    {
        s_childDelayMs = delayMs;
        string className = "Deskswap.CaptureBench.Stack";
        fixed (char* name = className)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_childProcedure,
                hInstance = (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value,
                hbrBackground = PInvoke.CreateSolidBrush(new Windows.Win32.Foundation.COLORREF((uint)(0x202020 + (index * 0x1F3D5B)) & 0xFFFFFF)),
                lpszClassName = name,
            };
            PInvoke.RegisterClassEx(windowClass);
            var hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_TOOLWINDOW,
                className,
                className,
                WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_BORDER,
                40 + (index * 24),
                40 + (index * 24),
                160,
                100,
                HWND.Null,
                null,
                null,
                null);
            PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            Console.Out.WriteLine(((nint)hwnd.Value).ToString(CultureInfo.InvariantCulture));
            Console.Out.Flush();
        }

        while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0)
        {
            PInvoke.TranslateMessage(message);
            PInvoke.DispatchMessage(message);
        }
    }

    private static LRESULT ChildProcedure(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == PInvoke.WM_WINDOWPOSCHANGING)
        {
            Thread.Sleep(s_childDelayMs);
        }

        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    /// <summary>The anchor approach, before it is in Deskswap.Platform: own hidden windows mark where each goes.</summary>
    private sealed class StackingAnchorsProbe : IDisposable
    {
        private readonly List<HWND> _anchors = [];

        public void Show(IReadOnlyList<HWND> bottomMostFirst)
        {
            while (_anchors.Count < bottomMostFirst.Count)
            {
                _anchors.Add(PInvoke.CreateWindowEx(0, "STATIC", null, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, HWND.Null, null, null, null));
            }

            // Own windows, so these calls never wait on another app: anchor i ends up i places from the top.
            var above = HWND.Null; // HWND_TOP
            for (int i = 0; i < bottomMostFirst.Count; i++)
            {
                PInvoke.SetWindowPos(_anchors[i], above, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                    | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
                above = _anchors[i];
            }

            // Each window goes right below its own anchor, whenever its app gets to it: the order can't depend on which
            // app is first.
            for (int i = 0; i < bottomMostFirst.Count; i++)
            {
                var window = bottomMostFirst[bottomMostFirst.Count - 1 - i]; // Top-most first.
                PInvoke.SetWindowPos(window, _anchors[i], 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                    | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER
                    | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
            }
        }

        public void Dispose()
        {
            foreach (var anchor in _anchors)
            {
                PInvoke.DestroyWindow(anchor);
            }
        }
    }
}
