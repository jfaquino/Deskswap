using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.System.TaskScheduler;

namespace Deskswap.Platform;

/// <summary>Reads scheduled tasks. Any thread may use it.</summary>
internal static class TaskSchedulerReader
{
    private const int FileNotFound = unchecked((int)0x80070002);

    /// <summary>Reads a task's definition as it is now.</summary>
    /// <param name="name">Its name, in the root folder.</param>
    /// <returns>The XML, or <see langword="null"/> if there is no such task.</returns>
    /// <exception cref="COMException">Task Scheduler didn't answer.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not see it.</exception>
    public static string? ReadXml(string name)
    {
        var service = (ITaskService)new Windows.Win32.System.TaskScheduler.TaskScheduler();
        var path = (BSTR)Marshal.StringToBSTR(name);
        var root = (BSTR)Marshal.StringToBSTR(@"\");
        try
        {
            service.Connect(null!, null!, null!, null!);
            service.GetFolder(root, out var folder);
            folder.GetTask(path, out var task);
            var xml = task.Xml;
            try
            {
                return xml.ToString();
            }
            finally
            {
                Marshal.FreeBSTR(xml);
            }
        }
        catch (FileNotFoundException)
        {
            return null; // What .NET makes of 0x80070002.
        }
        catch (COMException ex) when (ex.HResult == FileNotFound)
        {
            return null;
        }
        finally
        {
            Marshal.FreeBSTR(path);
            Marshal.FreeBSTR(root);
            Marshal.FinalReleaseComObject(service);
        }
    }
}
