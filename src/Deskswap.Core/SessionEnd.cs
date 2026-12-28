namespace Deskswap.Core;

/// <summary>
/// Where Deskswap is in a sign-out, shutdown or Restart Manager close (design §8.5). Windows first asks every app
/// (<see cref="Query"/>), then says whether the session really ends (<see cref="End"/>). From the question until a
/// cancelled end has been undone, <see cref="IsSuspended"/> is <see langword="true"/>: every window is on screen, so
/// nothing may be reconciled or saved, or the layout would be replaced by one where apps are closing.
/// Not thread-safe.
/// </summary>
public sealed class SessionEnd
{
    private enum State
    {
        /// <summary>No session end is going on.</summary>
        None,

        /// <summary>Windows asked, and hasn't said how it ended.</summary>
        Asked,

        /// <summary>It was cancelled; the windows are still to be hidden again.</summary>
        Cancelled,

        /// <summary>The session ends: nothing is undone any more.</summary>
        Ended,
    }

    private State _state;
    private DateTime _askedAt;

    /// <summary>
    /// Gets how long a question may stay unanswered before Deskswap checks whether Windows is still ending the session.
    /// </summary>
    public static TimeSpan AnswerTimeout { get; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets a value indicating whether windows must be left alone and the layout not saved.</summary>
    public bool IsSuspended => _state != State.None;

    /// <summary>Windows asks whether the session may end (<c>WM_QUERYENDSESSION</c>).</summary>
    /// <param name="now">The current time (UTC).</param>
    /// <returns>
    /// <see langword="true"/> if the layout must be saved and every window shown now; <see langword="false"/> if that
    /// was done already, by an earlier question that hasn't been undone.
    /// </returns>
    public bool Query(DateTime now)
    {
        bool first = _state == State.None;
        if (_state != State.Ended)
        {
            _state = State.Asked;
        }

        _askedAt = now;
        return first;
    }

    /// <summary>The session ends (<c>WM_ENDSESSION</c> with <see langword="true"/>), whether or not Windows asked first.</summary>
    /// <returns><see langword="true"/> if the layout must be saved and every window shown now, as for <see cref="Query"/>.</returns>
    public bool End()
    {
        bool first = _state == State.None;
        _state = State.Ended;
        return first;
    }

    /// <summary>
    /// The session end was cancelled (<c>WM_ENDSESSION</c> with <see langword="false"/>). Still suspended until
    /// <see cref="TryResume"/>: hiding the windows again has to wait until the message is answered, and Windows may ask
    /// again before that.
    /// </summary>
    /// <returns><see langword="true"/> if there is something to undo.</returns>
    public bool Cancel()
    {
        if (_state != State.Asked)
        {
            return false;
        }

        _state = State.Cancelled;
        return true;
    }

    /// <summary>
    /// Treats a question that never got an answer as cancelled, once <see cref="AnswerTimeout"/> has passed and nothing
    /// says the session is still ending.
    /// </summary>
    /// <param name="now">The current time (UTC).</param>
    /// <param name="stillEnding">
    /// Whether Windows says it is shutting down, or shows something else than the user's desktop (such as "This app is
    /// preventing shutdown"). Asked only once the time has passed.
    /// </param>
    /// <returns><see langword="true"/> if there is something to undo, as for <see cref="Cancel"/>.</returns>
    public bool CancelIfUnanswered(DateTime now, Func<bool> stillEnding)
    {
        ArgumentNullException.ThrowIfNull(stillEnding);
        return _state == State.Asked && now - _askedAt >= AnswerTimeout && !stillEnding() && Cancel();
    }

    /// <summary>Ends the suspension after a cancelled session end.</summary>
    /// <returns>
    /// <see langword="true"/> if the windows of hidden desktops must be hidden again now; <see langword="false"/> if
    /// Windows asked again meanwhile, or the session ends after all.
    /// </returns>
    public bool TryResume()
    {
        if (_state != State.Cancelled)
        {
            return false;
        }

        _state = State.None;
        return true;
    }
}
