using System.Security.AccessControl;

namespace Deskswap.Platform.Tests;

/// <summary>One Deskswap at a time, also when the running one is an administrator's.</summary>
public class SingleInstanceTests
{
    private readonly string _name = $@"Local\Deskswap.Tests.{Guid.NewGuid():N}";

    [Fact]
    public void The_second_waits_for_the_first_to_go()
    {
        var first = SingleInstance.TryTake(_name);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryTake(_name));

        first.Dispose();
        using var next = SingleInstance.TryTake(_name);
        Assert.NotNull(next);
    }

    [Fact]
    public void An_instance_whose_mutex_may_not_be_opened_still_counts()
    {
        // What an elevated process's mutex allows other programs: to see it, not to change it.
        var security = new MutexSecurity();
        security.SetSecurityDescriptorSddlForm("D:(A;;0x120001;;;WD)");
        using var elevated = MutexAcl.Create(initiallyOwned: true, _name, out _, security);

        Assert.Null(SingleInstance.TryTake(_name));
    }
}
