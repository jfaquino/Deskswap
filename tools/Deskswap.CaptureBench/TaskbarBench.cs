using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Deskswap.Core;
using Deskswap.Platform;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.CaptureBench;

/// <summary>
/// Whether the taskbar keeps its button order when a desktop's windows are hidden and shown again (design §9), and
/// what each way of showing them costs. Starts its own windows in child processes, each with its own taskbar button
/// (its own AppUserModelID) and each slow to agree to being moved, like a busy app; it never touches anyone else's
/// windows. The taskbar's order is read through UI Automation, the documented accessibility API, which names each
/// button <c>Appid: &lt;AppUserModelID&gt;</c>.
/// </summary>
internal static unsafe class TaskbarBench
{
    /// <summary>The child-process switch: <c>taskbarwindow index delayMs</c>.</summary>
    public const string ChildMode = "taskbarwindow";

    /// <summary>The message the parent posts to make a child stop responding for <c>wParam</c> ms.</summary>
    private const uint HangMessage = PInvoke.WM_USER + 1;

    private const string AppIdPrefix = "Deskswap.CaptureBench.Taskbar.";
    private const int Windows = 6;

    private const SET_WINDOW_POS_FLAGS Keep = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
        | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER;

    private static readonly WNDPROC s_childProcedure = ChildProcedure;
    private static readonly int SettleMs = int.Parse(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_SETTLE") ?? "0", CultureInfo.InvariantCulture);
    private static readonly bool Verbose = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_VERBOSE") == "1";
    private static int s_childDelayMs;

    /// <summary>Runs the measurement on a thread of its own (COM and UI Automation want a single-threaded apartment).</summary>
    /// <param name="n">How many times each way is measured.</param>
    /// <param name="row">Writes one result row.</param>
    public static void Run(int n, Action<string, string, List<double>> row)
    {
        ExceptionDispatchInfoHolder holder = new();
        var thread = new Thread(() => holder.Capture(() => RunOnSta(n, row)));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        holder.Throw();
    }

    private static void RunOnSta(int n, Action<string, string, List<double>> row)
    {
        var children = new List<Process>();
        var anchors = new AnchorProbe();
        var taskbar = (ITaskbarList)new TaskbarList();
        taskbar.HrInit();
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

            // The children start one by one, so their buttons should already stand 0, 1, 2, ...
            int[] remembered = [.. Enumerable.Range(0, Windows)];
            var start = WaitForButtons(Windows);
            Console.WriteLine($"  Buttons after start: {Format(start)}");
            if (!start.SequenceEqual(remembered))
            {
                // Put them in order: hide all, then show one at a time.
                HideAll(windows);
                foreach (int i in remembered)
                {
                    PInvoke.ShowWindow(windows[i], SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
                    WaitForButtons(i + 1);
                }

                Console.WriteLine($"  Buttons put in order: {Format(WaitForButtons(Windows))}");
            }

            // Does a button come back where it was, or at the end? Hide one window, show it again.
            PInvoke.ShowWindow(windows[1], SHOW_WINDOW_CMD.SW_HIDE);
            WaitForButtons(Windows - 1);
            PInvoke.ShowWindow(windows[1], SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            var appended = WaitForButtons(Windows);
            Console.WriteLine($"  Window 1 hidden and shown again: {Format(appended)}");
            Reorder(taskbar, windows, remembered);
            Console.WriteLine($"  Put back with DeleteTab/AddTab: {Format(WaitForButtons(Windows))}");

            // Does AddTab give a hidden window a button, and does the button keep its place when the window shows?
            PInvoke.ShowWindow(windows[1], SHOW_WINDOW_CMD.SW_HIDE);
            WaitForButtons(Windows - 1);
            taskbar.AddTab(windows[1]);
            var hiddenTab = WaitForButtons(Windows, timeoutMs: 600);
            Console.WriteLine($"  AddTab on a hidden window: {Format(hiddenTab)}");
            PInvoke.ShowWindow(windows[1], SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            Console.WriteLine($"  ...then shown: {Format(WaitForButtons(Windows))}");
            Reorder(taskbar, windows, remembered);
            WaitForButtons(Windows);
            Console.WriteLine();

            if (Environment.GetEnvironmentVariable("DESKSWAP_BENCH_FRAMES") is { Length: > 0 } framesPath)
            {
                Frames(framesPath, windows, anchors, taskbar, remembered);
                return;
            }

            var random = new Random(11);
            var ways = new (string Name, Func<List<HWND>, (double Call, double Shown, double Extra)> Show)[]
            {
                ("sync SetWindowPos, stacking order (before #18)", order => Timed(() => ShowSynchronously(order), order)),
                ("async below anchors (today)", order => Timed(() => anchors.ShowAll(order), order)),
                ("(a) async below anchors, chained in taskbar order", order => Timed(() => { }, order, () => anchors.ShowChained(order, [.. remembered.Select(i => windows[i])], 250))),
                ("(b) today, then DeleteTab/AddTab when shown", order =>
                {
                    var (call, shown, _) = Timed(() => anchors.ShowAll(order), order);
                    WaitForButtons(Windows);
                    Thread.Sleep(SettleMs);
                    long mark = Stopwatch.GetTimestamp();
                    Reorder(taskbar, windows, remembered);
                    return (call, shown, Stopwatch.GetElapsedTime(mark).TotalMilliseconds);
                }),
                ("(c) AddTab in taskbar order, then today", order =>
                {
                    long mark = Stopwatch.GetTimestamp();
                    foreach (int i in remembered)
                    {
                        taskbar.AddTab(windows[i]);
                    }

                    double extra = Stopwatch.GetElapsedTime(mark).TotalMilliseconds;
                    var (call, shown, _) = Timed(() => anchors.ShowAll(order), order);
                    return (call, shown, extra);
                }),
            };

            string only = Environment.GetEnvironmentVariable("DESKSWAP_BENCH_ONLY") ?? string.Empty;
            foreach (var (name, show) in ways.Where(w => w.Name.Contains(only, StringComparison.Ordinal)))
            {
                var calls = new List<double>();
                var shownTimes = new List<double>();
                var extras = new List<double>();
                int wrongTaskbar = 0, inShowOrder = 0, wrongStack = 0;
                for (int run = 0; run < n; run++)
                {
                    HideAll(windows);
                    WaitForButtons(0);
                    var order = windows.OrderBy(_ => random.Next()).ToList(); // Bottom-most first.
                    var (call, shown, extra) = show(order);
                    calls.Add(call);
                    shownTimes.Add(shown);
                    extras.Add(extra);
                    var buttons = WaitForButtons(Windows);
                    if (!buttons.SequenceEqual(remembered))
                    {
                        wrongTaskbar++;
                        if (Verbose)
                        {
                            Console.WriteLine($"    shown bottom-most first {string.Join(' ', order.Select(w => windows.IndexOf(w)))}: buttons {Format(buttons)}");
                        }
                    }

                    if (buttons.SequenceEqual(order.Select(w => windows.IndexOf(w))))
                    {
                        inShowOrder++;
                    }

                    if (!InStackingOrder(order))
                    {
                        wrongStack++;
                    }

                    // Each run starts from the remembered order.
                    if (wrongTaskbar > 0 && !buttons.SequenceEqual(remembered))
                    {
                        Reorder(taskbar, windows, remembered);
                        WaitForButtons(Windows);
                    }
                }

                string label = $"{name}";
                row($"{Windows} windows", $"{label}: call", calls);
                row($"{Windows} windows", $"{label}: all shown", shownTimes);
                if (extras.Any(x => x > 0))
                {
                    row($"{Windows} windows", $"{label}: taskbar calls", extras);
                }

                Console.WriteLine($"  {string.Empty,-22} -> taskbar out of order {wrongTaskbar}/{n}, buttons in stacking order {inShowOrder}/{n}, stack wrong {wrongStack}/{n}");
            }

            if ("Deskswap's ChangeApplier".Contains(only, StringComparison.Ordinal))
            {
                Product(windows, n, row, random, taskbar, remembered, Advance.Polled);
                Product(windows, n, row, random, taskbar, remembered, Advance.EventsAndTimer);
                Product(windows, n, row, random, taskbar, remembered, Advance.TimerOnly);
            }

            Console.WriteLine();
            Hung(windows, anchors, taskbar, remembered);
        }
        finally
        {
            anchors.Dispose();
            Marshal.ReleaseComObject(taskbar);
            foreach (var child in children)
            {
                child.Kill();
                child.Dispose();
            }
        }
    }

    /// <summary>
    /// Deskswap's own path (<see cref="ChangeApplier"/>, design §9): the windows hidden and shown again by a switch, the
    /// remaining shows asked for as soon as each window shows (as the app does on each window-shown event), or only
    /// every 15 ms (the app's timer, which catches what the events miss).
    /// </summary>
    private static void Product(List<HWND> windows, int n, Action<string, string, List<double>> row, Random random, ITaskbarList taskbar, int[] remembered, Advance advance)
    {
        string journalPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"deskswap-bench-journal-{Environment.ProcessId}.json");
        var layout = MonitorLayout.Capture();
        var ids = windows.Select(w => WindowInspector.TryGetId((nint)w.Value, out var id) ? id : throw new InvalidOperationException("A test window is gone.")).ToList();
        var monitor = layout.MonitorOf((nint)windows[0].Value)!.Id;
        var calls = new List<double>();
        var shownTimes = new List<double>();
        int wrongTaskbar = 0, wrongStack = 0, waitedOut = 0, byEvent = 0, byTimer = 0;
        try
        {
            using var applier = new ChangeApplier(new HiddenWindowJournal(journalPath));
            applier.ObserveTaskbar([.. ids.Select(id => new ObservedWindow(id, monitor, IsVisible: true))]); // In the order they started.
            for (int run = 0; run < n; run++)
            {
                var order = windows.OrderBy(_ => random.Next()).ToList(); // Bottom-most first.
                ShowSynchronously(order); // Stacked so, then hidden by the switch.
                applier.Apply(new PoolChanges(ids, [], [], null, []), layout);
                HideAll(windows);
                WaitForButtons(0);
                applier.ObserveTaskbar([.. ids.Select(id => new ObservedWindow(id, monitor, IsVisible: false))]);

                long start = Stopwatch.GetTimestamp();
                applier.Apply(new PoolChanges([], [], ids, null, []), layout);
                calls.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                ShowSequenceResult? result = null;
                if (advance == Advance.EventsAndTimer)
                {
                    result = PumpLikeTheApp(applier, ref byEvent, ref byTimer);
                }

                while (applier.IsShowing)
                {
                    if (advance == Advance.Polled)
                    {
                        Thread.Yield();
                    }
                    else
                    {
                        Thread.Sleep(15);
                    }

                    result = applier.AdvanceShows() ?? result;
                }

                shownTimes.Add(result?.LandedMs ?? Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                waitedOut += result?.WaitedOut ?? 0;
                Thread.Sleep(30);
                applier.ObserveTaskbar([.. ids.Select(id => new ObservedWindow(id, monitor, IsVisible: true))]);
                var buttons = WaitForButtons(Windows);
                if (!buttons.SequenceEqual(remembered))
                {
                    wrongTaskbar++;
                    Reorder(taskbar, windows, remembered);
                    WaitForButtons(Windows);
                }

                if (!InStackingOrder(order))
                {
                    wrongStack++;
                    if (Verbose)
                    {
                        var position = WindowInspector.EnumerateTopLevel().Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i);
                        Console.WriteLine($"    wanted bottom-most first {string.Join(' ', order.Select(w => windows.IndexOf(w)))}; z positions {string.Join(' ', order.Select(w => position[(nint)w.Value]))}");
                    }
                }
            }
        }
        finally
        {
            System.IO.File.Delete(journalPath);
        }

        string name = advance switch
        {
            Advance.Polled => "Deskswap's ChangeApplier, polled",
            Advance.EventsAndTimer => "Deskswap's ChangeApplier, show events + timer",
            _ => "Deskswap's ChangeApplier, 15 ms timer only",
        };
        row($"{Windows} windows", $"{name}: Apply", calls);
        row($"{Windows} windows", $"{name}: all shown", shownTimes);
        Console.WriteLine($"  {string.Empty,-22} -> taskbar out of order {wrongTaskbar}/{n}, stack wrong {wrongStack}/{n}, {waitedOut} windows waited out"
            + (advance == Advance.EventsAndTimer ? $"; shows asked for on an event {byEvent}, on the timer {byTimer}" : string.Empty));
    }

    /// <summary>
    /// Advances the shows the way the app does: on each window-shown event (an out-of-context WinEvent hook, delivered
    /// through this thread's messages) and on a 10 ms thread timer, pumping messages until the last show has landed.
    /// </summary>
    private static ShowSequenceResult? PumpLikeTheApp(ChangeApplier applier, ref int byEvent, ref int byTimer)
    {
        ShowSequenceResult? result = null;
        int events = 0, timers = 0;
        void Step(ref int counter)
        {
            var done = applier.AdvanceShows();
            result = done ?? result;
            counter++;
        }

        WINEVENTPROC callback = (_, _, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject == 0 && idChild == 0 && applier.IsShowing)
            {
                Step(ref events);
            }
        };
        var hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_SHOW, PInvoke.EVENT_OBJECT_SHOW, HMODULE.Null, callback, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        nuint timer = PInvoke.SetTimer(HWND.Null, 0, 10, null);
        long start = Stopwatch.GetTimestamp();
        while (applier.IsShowing && Stopwatch.GetElapsedTime(start).TotalSeconds < 3 && PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0)
        {
            if (message.message == PInvoke.WM_TIMER)
            {
                Step(ref timers);
                continue;
            }

            PInvoke.TranslateMessage(message);
            PInvoke.DispatchMessage(message);
        }

        PInvoke.KillTimer(HWND.Null, timer);
        PInvoke.UnhookWinEvent(hook);
        GC.KeepAlive(callback);
        byEvent += events;
        byTimer += timers;
        return result;
    }

    private enum Advance
    {
        Polled,
        EventsAndTimer,
        TimerOnly,
    }

    /// <summary>One app stops responding while its window is hidden; the others are shown.</summary>
    private static void Hung(List<HWND> windows, AnchorProbe anchors, ITaskbarList taskbar, int[] remembered)
    {
        const int HangMs = 1500;
        int hung = 2;
        foreach (var (name, show) in new (string, Action<List<HWND>>)[]
        {
            ("today", order => anchors.ShowAll(order)),
            ("(a) chained, 250 ms per window at most", order => anchors.ShowChained(order, [.. remembered.Select(i => windows[i])], 250)),
            ("(a) chained, 50 ms per window at most", order => anchors.ShowChained(order, [.. remembered.Select(i => windows[i])], 50)),
            ("(c) AddTab first", order =>
            {
                foreach (int i in remembered)
                {
                    taskbar.AddTab(windows[i]);
                }

                anchors.ShowAll(order);
            }),
        })
        {
            HideAll(windows);
            WaitForButtons(0);
            PInvoke.PostMessage(windows[hung], HangMessage, (nuint)HangMs, 0);
            Thread.Sleep(50);
            var order = windows.ToList();
            long start = Stopwatch.GetTimestamp();
            show(order);
            double call = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            while (windows.Where((_, i) => i != hung).Any(w => !PInvoke.IsWindowVisible(w)) && Stopwatch.GetElapsedTime(start).TotalSeconds < 3)
            {
                Thread.Sleep(1);
            }

            double others = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var during = ReadButtons();
            Thread.Sleep(HangMs + 300);
            var after = WaitForButtons(Windows);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  Window {hung} hung {HangMs} ms, {name}: call {call:0.0} ms, others shown after {others:0.0} ms; buttons while hung {Format(during)}, after {Format(after)}"));
            Reorder(taskbar, windows, remembered);
            WaitForButtons(Windows);
        }
    }

    /// <summary>
    /// Films the middle of the primary taskbar every 16 ms while the windows are shown the way Deskswap does today and
    /// then put back in order with DeleteTab/AddTab, to see what the user would see. Writes one PNG, a frame per row.
    /// </summary>
    private static void Frames(string path, List<HWND> windows, AnchorProbe anchors, ITaskbarList taskbar, int[] remembered)
    {
        HideAll(windows);
        WaitForButtons(0);
        var tray = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
        var bounds = tray.Current.BoundingRectangle;
        const int Width = 1000;
        int left = (int)(bounds.X + (bounds.Width / 2) - (Width / 2) + 250), top = (int)bounds.Y, height = (int)bounds.Height;
        var frames = new List<(double At, System.Drawing.Bitmap Image, string Note)>();
        string note = string.Empty;
        long start = Stopwatch.GetTimestamp();
        using var done = new ManualResetEventSlim();
        var filming = new Thread(() =>
        {
            while (!done.IsSet)
            {
                var image = new System.Drawing.Bitmap(Width, height);
                using (var g = System.Drawing.Graphics.FromImage(image))
                {
                    g.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(Width, height));
                }

                frames.Add((Stopwatch.GetElapsedTime(start).TotalMilliseconds, image, note));
                Thread.Sleep(16);
            }
        });
        filming.Start();
        Thread.Sleep(50);
        note = "show";
        var order = new List<HWND> { windows[3], windows[0], windows[5], windows[1], windows[4], windows[2] };
        anchors.ShowAll(order);
        while (!windows.All(w => PInvoke.IsWindowVisible(w)))
        {
            Thread.Yield();
        }

        note = "shown";
        Thread.Sleep(40);
        note = "reorder";
        Reorder(taskbar, windows, remembered);
        note = "reordered";
        Thread.Sleep(900);
        done.Set();
        filming.Join();

        using var strip = new System.Drawing.Bitmap(Width + 160, frames.Count * height);
        using (var g = System.Drawing.Graphics.FromImage(strip))
        {
            g.Clear(System.Drawing.Color.White);
            using var font = new System.Drawing.Font("Segoe UI", 11);
            for (int i = 0; i < frames.Count; i++)
            {
                g.DrawImage(frames[i].Image, 160, i * height);
                g.DrawString(string.Create(CultureInfo.InvariantCulture, $"{frames[i].At:0} ms {frames[i].Note}"), font, System.Drawing.Brushes.Black, 2, (i * height) + 12);
                frames[i].Image.Dispose();
            }
        }

        strip.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"  {frames.Count} frames written to {path}; buttons now {Format(WaitForButtons(Windows))}");
    }

    private static (double Call, double Shown, double Extra) Timed(Action show, List<HWND> order, Action? after = null)
    {
        long start = Stopwatch.GetTimestamp();
        show();
        double call = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        after?.Invoke();
        while (!order.All(w => PInvoke.IsWindowVisible(w)) && Stopwatch.GetElapsedTime(start).TotalSeconds < 2)
        {
            Thread.Yield();
        }

        double shown = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Thread.Sleep(30); // Let late posted moves land too.
        return (call, shown, 0);
    }

    /// <summary>Takes every test window off the taskbar, then puts them back in the given order.</summary>
    private static void Reorder(ITaskbarList taskbar, List<HWND> windows, int[] order)
    {
        foreach (int i in order)
        {
            taskbar.DeleteTab(windows[i]);
        }

        foreach (int i in order)
        {
            taskbar.AddTab(windows[i]);
        }
    }

    private static void HideAll(List<HWND> windows)
    {
        foreach (var w in windows)
        {
            PInvoke.ShowWindowAsync(w, SHOW_WINDOW_CMD.SW_HIDE);
        }

        long start = Stopwatch.GetTimestamp();
        while (windows.Any(w => PInvoke.IsWindowVisible(w)) && Stopwatch.GetElapsedTime(start).TotalSeconds < 3)
        {
            Thread.Sleep(1);
        }
    }

    private static void ShowSynchronously(IReadOnlyList<HWND> bottomMostFirst)
    {
        foreach (var w in bottomMostFirst)
        {
            PInvoke.SetWindowPos(w, HWND.Null, 0, 0, 0, 0, Keep | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
        }
    }

    private static bool InStackingOrder(List<HWND> bottomMostFirst)
    {
        var position = WindowInspector.EnumerateTopLevel().Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i);
        var topMostFirst = bottomMostFirst.AsEnumerable().Reverse().Select(w => position[(nint)w.Value]).ToList();
        return topMostFirst.SequenceEqual(topMostFirst.Order());
    }

    /// <summary>Reads the test buttons once the taskbar has settled on <paramref name="count"/> of them.</summary>
    private static List<int> WaitForButtons(int count, int timeoutMs = 3000)
    {
        long start = Stopwatch.GetTimestamp();
        List<int> previous = [];
        while (true)
        {
            var buttons = ReadButtons();
            if (buttons.Count == count && buttons.SequenceEqual(previous))
            {
                return buttons;
            }

            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > timeoutMs)
            {
                return buttons;
            }

            previous = buttons;
            Thread.Sleep(60);
        }
    }

    /// <summary>The test windows' buttons, left to right, on every taskbar.</summary>
    private static List<int> ReadButtons()
    {
        var buttons = new List<(double X, double Y, int Index)>();
        foreach (string trayClass in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            var trays = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, trayClass));
            foreach (AutomationElement tray in trays)
            {
                var found = tray.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                foreach (AutomationElement button in found)
                {
                    string id = button.Current.AutomationId;
                    const string Prefix = "Appid: " + AppIdPrefix;
                    if (id.StartsWith(Prefix, StringComparison.Ordinal))
                    {
                        var bounds = button.Current.BoundingRectangle;
                        buttons.Add((bounds.X, bounds.Y, int.Parse(id[Prefix.Length..], CultureInfo.InvariantCulture)));
                    }
                }
            }
        }

        return [.. buttons.OrderBy(b => b.Y).ThenBy(b => b.X).Select(b => b.Index)];
    }

    /// <summary>Where the children put their windows: the top left of the monitor <c>DESKSWAP_BENCH_MONITOR</c> (0 = first).</summary>
    private static (int X, int Y) Origin()
    {
        int index = int.Parse(Environment.GetEnvironmentVariable("DESKSWAP_BENCH_MONITOR") ?? "0", CultureInfo.InvariantCulture);
        var monitors = MonitorLayout.Capture().Monitors;
        var area = monitors[Math.Min(index, monitors.Count - 1)].WorkArea;
        return (area.Left, area.Top);
    }

    private static string Format(List<int> buttons) => buttons.Count == 0 ? "(none)" : string.Join(' ', buttons);

    /// <summary>The child process: one window with a button of its own, slow to agree to being moved.</summary>
    /// <param name="index">Which child (its AppUserModelID and place).</param>
    /// <param name="delayMs">How long it waits in <c>WM_WINDOWPOSCHANGING</c>.</param>
    public static void Child(int index, int delayMs)
    {
        s_childDelayMs = delayMs;
        PInvoke.SetCurrentProcessExplicitAppUserModelID(AppIdPrefix + index.ToString(CultureInfo.InvariantCulture)).ThrowOnFailure();
        string className = "Deskswap.CaptureBench.Taskbar";
        string title = $"Deskswap taskbar test {index}";
        fixed (char* name = className)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_childProcedure,
                hInstance = (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value,
                hbrBackground = PInvoke.CreateSolidBrush(new COLORREF((uint)(0x202020 + (index * 0x1F3D5B)) & 0xFFFFFF)),
                lpszClassName = name,
            };
            PInvoke.RegisterClassEx(windowClass);
            var hwnd = PInvoke.CreateWindowEx(
                0,
                className,
                title,
                WINDOW_STYLE.WS_OVERLAPPEDWINDOW,
                Origin().X + 60 + (index * 30),
                Origin().Y + 60 + (index * 30),
                260,
                140,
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
            if (message.message == HangMessage)
            {
                Thread.Sleep((int)message.wParam.Value);
                continue;
            }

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

    /// <summary>Carries an exception from the bench thread to the caller.</summary>
    private sealed class ExceptionDispatchInfoHolder
    {
        private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _error;

        public void Capture(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is InvalidOperationException or COMException or ElementNotAvailableException or KeyNotFoundException)
            {
                _error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
            }
        }

        public void Throw() => _error?.Throw();
    }

    /// <summary>Deskswap's anchor approach (<see cref="StackingAnchors"/>), with a chained variant.</summary>
    private sealed class AnchorProbe : IDisposable
    {
        private readonly List<HWND> _anchors = [];

        /// <summary>As <see cref="StackingAnchors.Show"/>: every window posted at once.</summary>
        public void ShowAll(List<HWND> bottomMostFirst)
        {
            Place(bottomMostFirst.Count);
            for (int i = 0; i < bottomMostFirst.Count; i++)
            {
                Post(bottomMostFirst[bottomMostFirst.Count - 1 - i], i);
            }
        }

        /// <summary>
        /// Anchors placed for the stacking order, then one window posted at a time in taskbar order, each once the
        /// previous one is shown (or after <paramref name="timeoutMs"/>).
        /// </summary>
        public void ShowChained(List<HWND> bottomMostFirst, List<HWND> taskbarOrder, int timeoutMs)
        {
            Place(bottomMostFirst.Count);
            foreach (var window in taskbarOrder)
            {
                int fromTop = bottomMostFirst.Count - 1 - bottomMostFirst.IndexOf(window);
                Post(window, fromTop);
                long start = Stopwatch.GetTimestamp();
                while (!PInvoke.IsWindowVisible(window) && Stopwatch.GetElapsedTime(start).TotalMilliseconds < timeoutMs)
                {
                    Thread.Yield();
                }
            }
        }

        public void Dispose()
        {
            foreach (var anchor in _anchors)
            {
                PInvoke.DestroyWindow(anchor);
            }
        }

        private void Place(int count)
        {
            while (_anchors.Count < count)
            {
                _anchors.Add(PInvoke.CreateWindowEx(
                    WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, "STATIC", null, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, HWND.Null, null, null, null));
            }

            var above = HWND.Null; // HWND_TOP
            for (int i = 0; i < count; i++)
            {
                PInvoke.SetWindowPos(_anchors[i], above, 0, 0, 0, 0, Keep);
                above = _anchors[i];
            }
        }

        private void Post(HWND window, int anchor) =>
            PInvoke.SetWindowPos(window, _anchors[anchor], 0, 0, 0, 0, Keep | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
    }
}
