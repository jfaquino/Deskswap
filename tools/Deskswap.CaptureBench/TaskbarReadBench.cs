using System.Globalization;
using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.CaptureBench;

/// <summary>
/// Reads the real taskbars with Deskswap's <see cref="TaskbarReader"/> and matches their buttons to the visible windows
/// with <see cref="AppIds"/> and <see cref="TaskbarButtons"/> (design §9). Read only: it never touches a window.
/// </summary>
internal static class TaskbarReadBench
{
    public static void Run(int n)
    {
        var layout = MonitorLayout.Capture();
        var taskbars = TaskbarReader.FindTaskbars();
        using var reader = new TaskbarReader();
        var readings = new List<TaskbarReading>();
        using var done = new SemaphoreSlim(0);
        reader.Completed += (_, reading) =>
        {
            lock (readings)
            {
                readings.Add(reading);
            }

            done.Release();
        };

        for (int i = 0; i < n; i++)
        {
            foreach (var taskbar in taskbars)
            {
                reader.Request(taskbar, TimeSpan.Zero, TaskbarReadPurpose.Check);
                done.Wait(TimeSpan.FromSeconds(3));
            }
        }

        var windows = new WindowInspector().Observe(layout, []).Where(w => w.IsVisible).ToList();
        var appIds = new AppIds();
        foreach (var taskbar in taskbars)
        {
            var mine = readings.Where(r => r.Taskbar == taskbar).ToList();
            var last = mine[^1];
            var monitor = layout.MonitorOf(taskbar);
            var times = mine.Skip(1).Select(r => r.Ms).Order().ToList();
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {WindowInspector.GetClassName(taskbar)} on {monitor?.DeviceName}: {last.Buttons.Count} buttons; first read {mine[0].Ms:0.0} ms, then median {(times.Count > 0 ? times[times.Count / 2] : 0):0.0}, max {(times.Count > 0 ? times[^1] : 0):0.0}{(last.Error is { } e ? $"; error: {e}" : string.Empty)}"));
            foreach (var button in last.Buttons)
            {
                Console.WriteLine($"    button {button.Name}  [{button.AppId}]");
            }

            var here = windows.Where(w => monitor is not null && w.Monitor == monitor.Id)
                .Select(w => new TaskbarWindow(w.Id, appIds.Of(w.Id), WindowInspector.GetTitle((nint)w.Id.Handle))).ToList();
            foreach (var window in here)
            {
                Console.WriteLine($"    window {window.Title}  [{window.AppId}]");
            }

            var arranged = TaskbarButtons.Arrange(last.Buttons, here);
            string Title(WindowId id) => here.First(w => w.Id == id).Title;
            Console.WriteLine($"    -> left to right: {string.Join(" | ", arranged.LeftToRight.Select(Title))}");
            Console.WriteLine($"    -> no button found: {string.Join(" | ", arranged.WithoutButton.Select(Title))}{(arranged.ByElimination is { } app ? $"; by elimination: {app}" : string.Empty)}");
        }
    }
}
