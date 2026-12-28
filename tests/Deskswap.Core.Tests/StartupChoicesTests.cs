namespace Deskswap.Core.Tests;

/// <summary>m4-plan §2.5: the normal start and the one as administrator are exclusive, and what the settings window shows.</summary>
public class StartupChoicesTests
{
    private readonly FakeNormal _normal = new();
    private readonly FakeTask _task = new();
    private readonly StartupChoices _choices;

    public StartupChoicesTests() => _choices = new StartupChoices(_normal, _task);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void As_administrator_replaces_the_normal_start_and_off_puts_it_back(bool wasOn)
    {
        _normal.IsOn = wasOn;

        Assert.Equal(StartupTaskChange.Done, _choices.SwitchTask(true));
        Assert.False(_normal.IsOn);
        Assert.True(_choices.Read().IsTaskOn);
        Assert.Equal(StartupStatus.On, _choices.Read().Any.Status);

        Assert.Equal(StartupTaskChange.Done, _choices.SwitchTask(false));
        Assert.True(_normal.IsOn);
        Assert.False(_choices.Read().IsTaskOn);
    }

    [Theory]
    [InlineData(StartupTaskChange.Declined, StartupTaskMessage.Declined)]
    [InlineData(StartupTaskChange.Failed, StartupTaskMessage.Failed)]
    public void When_the_task_cannot_be_changed_nothing_changes(StartupTaskChange answer, StartupTaskMessage message)
    {
        _normal.IsOn = true;
        _task.Answer = answer;

        Assert.Equal(answer, _choices.SwitchTask(true));
        Assert.True(_normal.IsOn);
        Assert.False(_choices.Read(answer).IsTaskOn);
        Assert.Equal(message, _choices.Read(answer).Message);

        _normal.IsOn = false;
        _task.State = On;
        Assert.Equal(answer, _choices.SwitchTask(false));
        Assert.Equal(answer, _choices.Switch(false));
        Assert.False(_normal.IsOn);
        Assert.True(_choices.Read(answer).IsTaskOn);
    }

    [Fact]
    public void A_change_that_says_it_worked_but_did_not_is_a_failure()
    {
        _normal.IsOn = true;
        _task.Ignores = true;
        Assert.Equal(StartupTaskChange.Failed, _choices.SwitchTask(true));
        Assert.True(_normal.IsOn);

        _normal.IsOn = false;
        _task.State = On;
        Assert.Equal(StartupTaskChange.Failed, _choices.SwitchTask(false));
        Assert.False(_normal.IsOn);
    }

    [Fact]
    public void Turning_it_off_removes_both_ways()
    {
        _task.State = On;
        Assert.Equal(StartupTaskChange.Done, _choices.Switch(false));
        Assert.Equal(StartupStatus.Off, _choices.Read().Any.Status);
        Assert.False(_normal.IsOn);
    }

    [Fact]
    public void The_normal_start_never_asks_for_permission()
    {
        _choices.Switch(true);
        Assert.True(_normal.IsOn);
        _choices.Switch(false);
        Assert.False(_normal.IsOn);
        Assert.Equal(0, _task.Changes);
    }

    [Fact]
    public void Turning_it_on_while_the_task_does_it_adds_nothing()
    {
        _task.State = On;
        _choices.Switch(true);
        Assert.False(_normal.IsOn);
    }

    [Theory]
    [InlineData(StartupTaskStatus.On, true)]
    [InlineData(StartupTaskStatus.Off, false)]
    [InlineData(StartupTaskStatus.Changed, false)]
    [InlineData(StartupTaskStatus.CopyGone, false)]
    [InlineData(StartupTaskStatus.Unknown, false)]
    public void Only_a_task_that_works_removes_a_second_start(StartupTaskStatus status, bool removed)
    {
        _normal.IsOn = true;
        _task.State = new StartupTaskState(status);

        Assert.Equal(removed, _choices.RemoveDouble());
        Assert.Equal(!removed, _normal.IsOn);
        Assert.False(_choices.RemoveDouble());
    }

    [Theory]
    [InlineData(false, StartupTaskStatus.Off, false)] // A standard user.
    [InlineData(false, StartupTaskStatus.Unknown, false)]
    [InlineData(false, StartupTaskStatus.On, true)] // Not an administrator any more: it can still be turned off.
    [InlineData(true, StartupTaskStatus.Off, true)]
    [InlineData(true, StartupTaskStatus.Unknown, true)]
    public void It_is_offered_to_administrators_and_shown_to_who_has_it(bool available, StartupTaskStatus status, bool shown)
    {
        _task.IsAvailable = available;
        _task.State = new StartupTaskState(status);
        Assert.Equal(shown, _choices.Read().ShowsTask);
    }

    [Theory]
    [InlineData(StartupTaskStatus.Off, null, false, StartupTaskMessage.Explain)]
    [InlineData(StartupTaskStatus.On, null, true, StartupTaskMessage.Explain)]
    [InlineData(StartupTaskStatus.On, @"D:\Deskswap.exe", true, StartupTaskMessage.OtherCopy)]
    [InlineData(StartupTaskStatus.CopyGone, @"D:\Deskswap.exe", false, StartupTaskMessage.CopyGone)]
    [InlineData(StartupTaskStatus.Changed, null, false, StartupTaskMessage.Changed)]
    [InlineData(StartupTaskStatus.Unknown, null, false, StartupTaskMessage.Unknown)]
    public void The_switch_is_on_only_if_it_works_and_the_text_says_why_not(StartupTaskStatus status, string? other, bool on, StartupTaskMessage message)
    {
        _task.State = new StartupTaskState(status, other);
        var view = _choices.Read();
        Assert.Equal(on, view.IsTaskOn);
        Assert.Equal(message, view.Message);
    }

    [Fact]
    public void Turned_on_again_a_task_of_a_gone_copy_starts_this_one()
    {
        _task.State = new StartupTaskState(StartupTaskStatus.CopyGone, @"D:\Deskswap.exe");
        Assert.Equal(StartupTaskChange.Done, _choices.SwitchTask(true));
        Assert.Equal(On, _choices.Read().Task);
    }

    private static StartupTaskState On => new(StartupTaskStatus.On);

    private sealed class FakeNormal : IStartupRegistration
    {
        public bool IsOn { get; set; }

        public StartupState Read() => new(IsOn ? StartupStatus.On : StartupStatus.Off);

        public void TurnOn() => IsOn = true;

        public void TurnOff() => IsOn = false;
    }

    private sealed class FakeTask : IStartupTask
    {
        public StartupTaskState State { get; set; } = new(StartupTaskStatus.Off);

        public StartupTaskChange Answer { get; set; } = StartupTaskChange.Done;

        /// <summary>Gets or sets a value indicating whether it says a change is done without making it.</summary>
        public bool Ignores { get; set; }

        public int Changes { get; private set; }

        public bool IsAvailable { get; set; } = true;

        public bool CanBeTamperedWith => false;

        public StartupTaskState Read() => State;

        public StartupTaskChange TurnOn() => Change(On);

        public StartupTaskChange TurnOff() => Change(new StartupTaskState(StartupTaskStatus.Off));

        private StartupTaskChange Change(StartupTaskState state)
        {
            Changes++;
            if (Answer == StartupTaskChange.Done && !Ignores)
            {
                State = state;
            }

            return Answer;
        }
    }
}
