using System.Diagnostics;
using System.Globalization;
using Deskswap.Platform;
using Deskswap.Ui.Slide;

namespace Deskswap.App;

/// <summary>
/// Where the time goes between a shortcut's key press and its sliding switch (design §12), for the log line each slide
/// writes when it ends ("Before the switch: …"). Marks are <see cref="Stopwatch"/> timestamps; zero when not reached.
/// </summary>
internal sealed class SwitchTiming
{
    /// <summary>Gets or sets when the keyboard hook saw the shortcut; 0 when the switch didn't come from a key.</summary>
    public long Pressed { get; set; }

    /// <summary>Gets or sets when the UI thread started on the shortcut.</summary>
    public long Started { get; set; }

    /// <summary>Gets or sets when the slides were planned and the pictures were about to be taken.</summary>
    public long Planned { get; set; }

    /// <summary>Gets or sets how long Deskswap waited for the compositor before capturing, in ms.</summary>
    public double CompositorWaitMs { get; set; }

    /// <summary>Gets or sets what the full-size pictures cost.</summary>
    public CaptureCost Capture { get; set; }

    /// <summary>Gets or sets how long the card-sized pictures of monitors that don't slide took, in ms.</summary>
    public double CardPicturesMs { get; set; }

    /// <summary>Gets or sets when the pictures were taken and the covers were asked for.</summary>
    public long Captured { get; set; }

    /// <summary>Gets or sets what putting up the covers cost.</summary>
    public CoverCost Covers { get; set; }

    /// <summary>Gets or sets when the covers were on screen.</summary>
    public long Covered { get; set; }

    /// <summary>Gets or sets when the switch had been applied (windows hidden and shown, focus set).</summary>
    public long Applied { get; set; }

    /// <summary>Formats the breakdown, e.g. "Before the switch: 31.2 ms after the key (…)".</summary>
    /// <param name="monitors">How many monitors were covered.</param>
    /// <returns>The text for the log.</returns>
    public string Format(int monitors)
    {
        var text = new System.Text.StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        long from = Pressed != 0 ? Pressed : Started;
        text.Append(culture, $"Before the switch: covered {Ms(from, Covered):0.0} ms after the {(Pressed != 0 ? "key" : "command")}");
        text.Append(culture, $" (queue {Ms(Pressed, Started):0.0}, prepare {Ms(Started, Planned):0.0}");
        text.Append(culture, $", pictures {Ms(Planned, Captured):0.0} [wait {CompositorWaitMs:0.0}, capture {Capture.CopyMs:0.0} in {Capture.Captures}, buffers {Capture.AllocateMs:0.0} ({Capture.BuffersReused} reused), cards {CardPicturesMs:0.0}]");
        text.Append(culture, $", covers {Ms(Captured, Covered):0.0} [slide thread {Covers.QueuedMs:0.0} to start, {Covers.WorkMs:0.0} to cover; windows {Covers.Created} new, {Covers.Reused} reused]");
        text.Append(culture, $"; {monitors} monitors); switch applied {Ms(Covered, Applied):0.0} ms later, {Ms(from, Applied):0.0} ms after the {(Pressed != 0 ? "key" : "command")}.");
        return text.ToString();

        static double Ms(long start, long end) =>
            start == 0 || end == 0 || end < start ? 0 : Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
    }
}
