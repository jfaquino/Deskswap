using System.Globalization;

namespace Deskswap.App;

/// <summary>
/// A minimal append-only log in the data folder, rotated at 1 MB. Never throws, and never waits for the disk: lines
/// are stamped when logged and written by <see cref="AppFiles.Writer"/>'s thread (smoke-test P10).
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1024 * 1024;

    /// <summary>Writes an informational line.</summary>
    /// <param name="message">The message.</param>
    public static void Info(string message) => Write("INFO", message);

    /// <summary>Writes an error with its exception.</summary>
    /// <param name="message">What was happening.</param>
    /// <param name="exception">The exception.</param>
    public static void Error(string message, Exception exception) => Write("ERROR", $"{message}{Environment.NewLine}{exception}");

    private static void Write(string level, string message)
    {
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        AppFiles.Writer.Append(AppPaths.Log, $"{stamp} {level} {message}{Environment.NewLine}", MaxBytes);
    }
}
