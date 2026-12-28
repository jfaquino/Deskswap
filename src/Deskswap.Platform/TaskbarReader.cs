using System.Diagnostics;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform;

/// <summary>Why a taskbar is read.</summary>
public enum TaskbarReadPurpose
{
    /// <summary>To learn the order the user arranged (after a press on the taskbar, or at startup).</summary>
    Learn,

    /// <summary>To check, for the log, that a switch put the buttons back as intended.</summary>
    Check,
}

/// <summary>A taskbar's app buttons, as read.</summary>
/// <param name="Taskbar">The taskbar window (<c>Shell_TrayWnd</c> or <c>Shell_SecondaryTrayWnd</c>).</param>
/// <param name="Purpose">Why it was read.</param>
/// <param name="Attempt">Which attempt this was, from 0, as requested.</param>
/// <param name="StartedAt">When the read started (a <see cref="Stopwatch"/> timestamp).</param>
/// <param name="Buttons">The buttons, first first; empty when the read failed.</param>
/// <param name="Ms">How long the read took.</param>
/// <param name="Error">Why the read failed; <see langword="null"/> if it didn't.</param>
public sealed record TaskbarReading(
    nint Taskbar, TaskbarReadPurpose Purpose, int Attempt, long StartedAt, IReadOnlyList<TaskbarButton> Buttons, double Ms, string? Error);

/// <summary>
/// Reads the order of the taskbars' app buttons through UI Automation (design §9), on a thread of its own so a slow
/// or hung Explorer never holds up Deskswap. UI Automation is documented; the shape of the taskbar's tree (buttons
/// whose AutomationId is <c>Appid: </c> and the app's ID) is not, so a reader that finds nothing is turned off.
/// </summary>
/// <remarks>
/// Requests may come from any thread; <see cref="Completed"/> is raised on the reader's thread. One read per taskbar
/// and purpose waits at a time: a newer request replaces it.
/// </remarks>
public sealed class TaskbarReader : IDisposable
{
    private const string ButtonIdPrefix = "Appid: ";

    /// <summary>The longest a read may wait for Explorer before it is dropped.</summary>
    private const uint TimeoutMs = 500;

    private readonly Lock _lock = new();
    private readonly Dictionary<(nint Taskbar, TaskbarReadPurpose Purpose), (long Due, int Attempt)> _requests = [];
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly Thread _thread;
    private bool _stopping;

    // The reader thread's own.
    private IUIAutomation2? _automation;
    private IUIAutomationCacheRequest? _cache;
    private IUIAutomationCondition? _buttons;
    private readonly Dictionary<nint, IUIAutomationElement> _taskbars = [];
    private readonly Dictionary<Guid, string?> _knownFolders = [];
    private readonly AppTargets _targets = new();

    /// <summary>Initializes a new instance of the <see cref="TaskbarReader"/> class and starts its thread.</summary>
    public TaskbarReader()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Deskswap taskbar reader" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Raised on the reader's thread with each read.</summary>
    public event EventHandler<TaskbarReading>? Completed;

    /// <summary>Gets the taskbars: the main one first, then one per other monitor that has one.</summary>
    /// <returns>The taskbar windows.</returns>
    public static IReadOnlyList<nint> FindTaskbars()
    {
        var result = new List<nint>();
        foreach (string className in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            var after = HWND.Null;
            while (!(after = PInvoke.FindWindowEx(HWND.Null, after, className, null)).IsNull)
            {
                result.Add(after);
            }
        }

        return result;
    }

    /// <summary>Gets the taskbar a window belongs to, if it is part of one.</summary>
    /// <param name="window">Any window.</param>
    /// <returns>The taskbar window, or 0.</returns>
    public static nint TaskbarOf(nint window)
    {
        var root = PInvoke.GetAncestor(new HWND(window), GET_ANCESTOR_FLAGS.GA_ROOT);
        return !root.IsNull && WindowInspector.GetClassName(root) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? (nint)root : 0;
    }

    /// <summary>Asks for a taskbar to be read after a delay.</summary>
    /// <param name="taskbar">The taskbar window.</param>
    /// <param name="delay">How long to wait first.</param>
    /// <param name="purpose">Why.</param>
    /// <param name="attempt">Which attempt this is, passed back in the reading.</param>
    public void Request(nint taskbar, TimeSpan delay, TaskbarReadPurpose purpose, int attempt = 0)
    {
        lock (_lock)
        {
            _requests[(taskbar, purpose)] = (Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * Stopwatch.Frequency), attempt);
        }

        _wake.Set();
    }

    /// <summary>Stops the reader's thread.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _stopping = true;
        }

        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(2));
        _wake.Dispose();
    }

    private void Run()
    {
        while (true)
        {
            var due = new List<(nint Taskbar, TaskbarReadPurpose Purpose, int Attempt)>();
            int waitMs;
            lock (_lock)
            {
                if (_stopping)
                {
                    break;
                }

                long now = Stopwatch.GetTimestamp();
                foreach (var (key, request) in _requests.Where(r => r.Value.Due <= now).ToList())
                {
                    due.Add((key.Taskbar, key.Purpose, request.Attempt));
                    _requests.Remove(key);
                }

                long next = _requests.Count == 0 ? long.MaxValue : _requests.Values.Min(r => r.Due);
                waitMs = next == long.MaxValue ? Timeout.Infinite : (int)Math.Clamp((next - now) * 1000 / Stopwatch.Frequency, 1, int.MaxValue);
            }

            foreach (var (taskbar, purpose, attempt) in due)
            {
                var reading = Read(taskbar, purpose, attempt);
                try
                {
                    Completed?.Invoke(this, reading);
                }
#pragma warning disable CA1031 // The reader thread must survive a handler's failure; the handler logs its own errors.
                catch (Exception)
#pragma warning restore CA1031
                {
                }
            }

            if (due.Count == 0)
            {
                _wake.WaitOne(waitMs);
            }
        }

        _taskbars.Clear();
        _automation = null;
    }

    private TaskbarReading Read(nint taskbar, TaskbarReadPurpose purpose, int attempt)
    {
        long started = Stopwatch.GetTimestamp();
        TaskbarReading Done(IReadOnlyList<TaskbarButton> buttons, string? error) =>
            new(taskbar, purpose, attempt, started, buttons, Stopwatch.GetElapsedTime(started).TotalMilliseconds, error);

        if (!OperatingSystem.IsWindowsVersionAtLeast(8))
        {
            return Done([], "UI Automation's timeouts need Windows 8");
        }

        if (!PInvoke.IsWindow(new HWND(taskbar)))
        {
            _taskbars.Remove(taskbar); // Explorer restarted, or the monitor went away.
            return Done([], "the taskbar is gone");
        }

        try
        {
            if (_automation is null)
            {
                _automation = (IUIAutomation2)new CUIAutomation8();
                _automation.ConnectionTimeout = TimeoutMs;
                _automation.TransactionTimeout = TimeoutMs;
                _cache = _automation.CreateCacheRequest();
                _cache.AddProperty(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId);
                _cache.AddProperty(UIA_PROPERTY_ID.UIA_NamePropertyId);
                _cache.AddProperty(UIA_PROPERTY_ID.UIA_BoundingRectanglePropertyId);
                _cache.AutomationElementMode = AutomationElementMode.AutomationElementMode_None;
                _buttons = _automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId);
            }

            if (!_taskbars.TryGetValue(taskbar, out var element))
            {
                element = _taskbars[taskbar] = _automation.ElementFromHandle(new HWND(taskbar));
            }

            bool vertical = PInvoke.GetWindowRect(new HWND(taskbar), out var bounds) && bounds.bottom - bounds.top > bounds.right - bounds.left;
            var found = element.FindAllBuildCache(TreeScope.TreeScope_Descendants, _buttons!, _cache!);
            var buttons = new List<(int Position, TaskbarButton Button)>();
            for (int i = 0; i < found.Length; i++)
            {
                var button = found.GetElement(i);
                string id = TakeString(button.CachedAutomationId);
                if (id.StartsWith(ButtonIdPrefix, StringComparison.Ordinal))
                {
                    var rect = button.CachedBoundingRectangle;
                    buttons.Add((vertical ? rect.top : rect.left, new TaskbarButton(Expand(id[ButtonIdPrefix.Length..]), TakeString(button.CachedName))));
                }
            }

            return Done([.. buttons.OrderBy(b => b.Position).Select(b => b.Button with { Target = _targets.Of(b.Button.AppId) })], null);
        }
        catch (COMException ex)
        {
            _taskbars.Remove(taskbar); // Found again next time.
            return Done([], $"UI Automation failed (0x{ex.HResult:X8})");
        }
        catch (InvalidCastException ex)
        {
            return Done([], $"UI Automation is not available ({ex.Message})");
        }
    }

    /// <summary>
    /// The taskbar shows an app without an ID by its executable's path, with a known folder's GUID in place of the
    /// folder (<c>{6D809377-…}\App\app.exe</c>): spelled out here, to compare with the windows' paths.
    /// </summary>
    private string Expand(string appId)
    {
        int end = appId.IndexOf('}', StringComparison.Ordinal);
        if (!appId.StartsWith('{') || end < 0 || !Guid.TryParse(appId[..(end + 1)], out var folder))
        {
            return appId;
        }

        if (!_knownFolders.TryGetValue(folder, out string? path))
        {
            path = _knownFolders[folder] = PInvoke.SHGetKnownFolderPath(folder, KNOWN_FOLDER_FLAG.KF_FLAG_DEFAULT, null, out var text).Succeeded
                ? Read(text)
                : null;
        }

        return path is null ? appId : path + appId[(end + 1)..];

        static string Read(Windows.Win32.CoTaskMemFreePWSTRSafeHandle text)
        {
            using (text)
            {
                return Marshal.PtrToStringUni(text.DangerousGetHandle()) ?? string.Empty;
            }
        }
    }

    private static unsafe string TakeString(BSTR value)
    {
        try
        {
            return Marshal.PtrToStringBSTR((nint)value.Value);
        }
        finally
        {
            Marshal.FreeBSTR((nint)value.Value);
        }
    }
}
