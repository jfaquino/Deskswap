using System.Diagnostics;
using System.Globalization;
using Deskswap.Platform;
using Deskswap.Ui.Slide;

namespace Deskswap.App;

/// <summary>
/// Where the time goes between a shortcut's key press and its switch (design §12), for the log line each slide writes
/// when it ends ("Before the switch: …"), or the one a switch without a new slide writes at once ("Switch: …"). Marks
/// are <see cref="Stopwatch"/> timestamps; zero when not reached.
/// </summary>
internal sealed class SwitchTiming
{
    /// <summary>Gets or sets when the keyboard hook saw the shortcut; 0 when the switch didn't come from a key.</summary>
    public long Pressed { get; set; }

    /// <summary>Gets or sets when the UI thread started on the shortcut.</summary>
    public long Started { get; set; }

    /// <summary>Gets or sets when the windows opened since the last pass were adopted, before the pool operation.</summary>
    public long Reconciled { get; set; }

    /// <summary>Gets or sets when the slides were planned and the pictures were about to be taken.</summary>
    public long Planned { get; set; }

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

    /// <summary>Gets or sets when the switch started: everything before it (pictures, covers) was done.</summary>
    public long Switching { get; set; }

    /// <summary>Gets or sets when Windows' own fade was off for the slide and the windows were about to change.</summary>
    public long Applying { get; set; }

    /// <summary>Gets or sets when the switch had been applied (windows hidden and shown, focus set).</summary>
    public long Applied { get; set; }

    /// <summary>Gets or sets where the time went while the switch was applied.</summary>
    public ApplyCost? Apply { get; set; }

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
        text.Append(culture, $", pictures {Ms(Planned, Captured):0.0} [screen {Capture.CopyMs:0.0} in {Capture.Captures} reads, buffers {Capture.AllocateMs:0.0} ({Capture.BuffersReused} reused), cards {CardPicturesMs:0.0}]");
        text.Append(culture, $", covers {Ms(Captured, Covered):0.0} [slide thread {Covers.QueuedMs:0.0} to start, {Covers.WorkMs:0.0} to cover, {Covers.OnScreenMs:0.0} for the screen to show it; {Covers.Prepared} prepared ahead, {Covers.Created} made then]");
        text.Append(culture, $"; {monitors} monitors); switch applied {Ms(Covered, Applied):0.0} ms later, {Ms(from, Applied):0.0} ms after the {(Pressed != 0 ? "key" : "command")}");
        AppendSwitch(text);
        text.Append('.');
        return text.ToString();
    }

    /// <summary>
    /// Formats the breakdown of a switch no new slide covered, e.g. "Switch: applied 41.0 ms after the key (…)".
    /// </summary>
    /// <param name="carriedOn">Whether a slide already on screen carried on over it (a held key).</param>
    /// <returns>The text for the log.</returns>
    public string FormatUncovered(bool carriedOn)
    {
        var text = new System.Text.StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        long from = Pressed != 0 ? Pressed : Started;
        text.Append(culture, $"Switch{(carriedOn ? " (slide carried on)" : string.Empty)}: applied {Ms(from, Applied):0.0} ms after the {(Pressed != 0 ? "key" : "command")}");
        text.Append(culture, $" (queue {Ms(Pressed, Started):0.0}, reconcile {Ms(Started, Reconciled):0.0}, before the switch {Ms(Reconciled, Switching):0.0} [cards {CardPicturesMs:0.0}])");
        AppendSwitch(text);
        text.Append('.');
        return text.ToString();
    }

    private static double Ms(long start, long end) =>
        start == 0 || end == 0 || end < start ? 0 : Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;

    /// <summary>Appends where the switch itself went, e.g. "; switch 12.3 = fade off 0.4 + titles 0.2 + …".</summary>
    private void AppendSwitch(System.Text.StringBuilder text)
    {
        var culture = CultureInfo.InvariantCulture;
        text.Append(culture, $"; switch {Ms(Switching, Applied):0.0} = fade off {Ms(Switching, Applying):0.0}");
        if (Apply is not { } a)
        {
            return;
        }

        text.Append(culture, $" + owned {a.OwnedMs:0.0} + titles {a.TitlesMs:0.0} + journal {a.RecordMs:0.0} + order {a.OrderMs:0.0} + hide {a.HidesMs:0.0} ({a.Hidden}{(a.OwnedHidden > 0 ? $" and {a.OwnedHidden} owned" : string.Empty)})");
        text.Append(culture, $" + move {a.RelocationsMs:0.0} ({a.Relocated}{(a.MovesQueued > 0 ? $", {a.MovesQueued} after the switch" : string.Empty)}{(a.MoveWaitMs > 0 ? $", waited {a.MoveWaitMs:0.0} for earlier moves" : string.Empty)}) + show {a.ShowsMs:0.0} ({a.Shown})");
        text.Append(culture, $" + focus {a.FocusMs:0.0} ({(a.FocusDeferred ? "deferred" : a.Focus?.ToString().ToLowerInvariant() ?? "none")}{(a.FocusedOwned ? ", its dialog" : string.Empty)}) + forget {a.ForgetMs:0.0}");
    }
}
