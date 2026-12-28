using Xunit;

namespace Deskswap.Core.Tests;

public class SessionEndTests
{
    private static readonly DateTime Start = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TimedOut = Start + SessionEnd.AnswerTimeout;

    private readonly SessionEnd _sut = new();

    [Fact]
    public void Nothing_is_suspended_before_Windows_asks()
    {
        Assert.False(_sut.IsSuspended);
        Assert.False(_sut.TryResume());
    }

    [Fact]
    public void The_first_question_saves_and_shows_and_a_repeated_one_does_not()
    {
        Assert.True(_sut.Query(Start));
        Assert.True(_sut.IsSuspended);
        Assert.False(_sut.Query(Start));
        Assert.True(_sut.IsSuspended);
    }

    [Fact]
    public void A_cancelled_end_stays_suspended_until_resumed_and_resumes_once()
    {
        _sut.Query(Start);

        Assert.True(_sut.Cancel());
        Assert.True(_sut.IsSuspended);
        Assert.True(_sut.TryResume());
        Assert.False(_sut.IsSuspended);
        Assert.False(_sut.TryResume());
    }

    [Fact]
    public void A_question_right_after_a_cancel_keeps_the_windows_shown_and_the_saved_layout()
    {
        _sut.Query(Start);
        _sut.Cancel();

        Assert.False(_sut.Query(Start)); // The windows are still shown: saving again could only make it worse.
        Assert.False(_sut.TryResume()); // The first cancel's resume, arriving late.
        Assert.True(_sut.IsSuspended);
        Assert.True(_sut.Cancel());
        Assert.True(_sut.TryResume());
    }

    [Fact]
    public void After_a_cancelled_end_the_next_question_saves_and_shows_again()
    {
        _sut.Query(Start);
        _sut.Cancel();
        _sut.TryResume();

        Assert.True(_sut.Query(Start));
    }

    [Fact]
    public void A_cancel_without_a_question_does_nothing()
    {
        Assert.False(_sut.Cancel());
        Assert.False(_sut.IsSuspended);
    }

    [Fact]
    public void The_end_after_a_question_has_nothing_left_to_save()
    {
        _sut.Query(Start);

        Assert.False(_sut.End());
        Assert.True(_sut.IsSuspended);
    }

    [Fact]
    public void An_end_without_a_question_saves_and_shows()
    {
        Assert.True(_sut.End());
        Assert.True(_sut.IsSuspended);
    }

    [Fact]
    public void Nothing_undoes_an_end()
    {
        _sut.Query(Start);
        _sut.End();

        Assert.False(_sut.Cancel());
        Assert.False(_sut.TryResume());
        Assert.False(_sut.Query(Start));
        Assert.False(_sut.CancelIfUnanswered(TimedOut, () => false));
        Assert.True(_sut.IsSuspended);
    }

    [Fact]
    public void An_unanswered_question_counts_as_cancelled_after_the_timeout()
    {
        _sut.Query(Start);

        Assert.False(_sut.CancelIfUnanswered(TimedOut - TimeSpan.FromTicks(1), () => false));
        Assert.True(_sut.CancelIfUnanswered(TimedOut, () => false));
        Assert.True(_sut.TryResume());
    }

    [Fact]
    public void An_unanswered_question_waits_as_long_as_Windows_is_still_ending_the_session()
    {
        _sut.Query(Start);

        Assert.False(_sut.CancelIfUnanswered(TimedOut + TimeSpan.FromHours(1), () => true));
        Assert.True(_sut.IsSuspended);
        Assert.True(_sut.CancelIfUnanswered(TimedOut + TimeSpan.FromHours(2), () => false));
    }

    [Fact]
    public void A_repeated_question_restarts_the_timeout()
    {
        _sut.Query(Start);
        _sut.Query(Start + TimeSpan.FromSeconds(30));

        Assert.False(_sut.CancelIfUnanswered(TimedOut, () => false));
        Assert.True(_sut.CancelIfUnanswered(TimedOut + TimeSpan.FromSeconds(30), () => false));
    }

    [Fact]
    public void Without_a_question_there_is_nothing_to_time_out() =>
        Assert.False(_sut.CancelIfUnanswered(TimedOut, () => throw new InvalidOperationException("Not asked for.")));
}
