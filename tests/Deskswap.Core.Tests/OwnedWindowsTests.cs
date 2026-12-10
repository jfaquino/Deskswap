using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §7: owned windows (dialogs, bubbles) leave and come back with their owner.</summary>
public class OwnedWindowsTests
{
    private static readonly WindowId Notepad = W(1);
    private static readonly WindowId OpenDialog = W(11);
    private static readonly WindowId Chrome = W(2);
    private static readonly WindowId Bubble = W(21);
    private static readonly WindowId Toast = W(22);

    private static OwnedWindow On(WindowId window, WindowId owner) => new(window, owner, IsVisible: true);

    private static OwnedWindow Off(WindowId window, WindowId owner) => new(window, owner, IsVisible: false);

    [Fact]
    public void Owned_windows_on_screen_leave_with_their_owner()
    {
        var owned = new OwnedWindows();

        var hidden = owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad), On(Bubble, Chrome)]);

        Assert.Equal([OpenDialog], hidden);
        Assert.True(owned.Contains(OpenDialog));
        Assert.False(owned.Contains(Bubble)); // Chrome stays.
    }

    [Fact]
    public void Owned_windows_already_hidden_by_their_app_stay_out_of_it()
    {
        var owned = new OwnedWindows();

        Assert.Empty(owned.HideWith(new HashSet<WindowId> { Notepad }, [Off(OpenDialog, Notepad)]));
        Assert.Empty(owned.Hidden); // Deskswap never shows a window it didn't hide.
    }

    [Fact]
    public void Owned_windows_come_back_with_their_owner_and_only_then()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad, Chrome }, [On(OpenDialog, Notepad), On(Bubble, Chrome), On(Toast, Chrome)]);

        Assert.Empty(owned.TakeForShow([W(9)]));
        var back = owned.TakeForShow([Chrome]);

        Assert.Equal([Bubble, Toast], back.Select(o => o.Window).OrderBy(w => w.Handle));
        Assert.All(back, o => Assert.Equal(Chrome, o.Owner));
        Assert.Equal([OpenDialog], owned.Hidden.Keys);
        Assert.Empty(owned.TakeForShow([Chrome])); // Taken once.
    }

    [Fact]
    public void Owned_windows_whose_owner_was_hidden_again_before_showing_stay_hidden()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);
        var back = owned.TakeForShow([Notepad]);

        owned.Return(back); // The next switch hid Notepad before its show was asked for.

        Assert.Equal(Notepad, owned.Hidden[OpenDialog]);
    }

    [Fact]
    public void An_owned_window_that_appears_while_its_owner_is_hidden_is_hidden_too()
    {
        var owned = new OwnedWindows();

        var changes = owned.Reconcile([On(Toast, Chrome), On(OpenDialog, Notepad)], new HashSet<WindowId> { Chrome });

        Assert.Equal([Toast], changes.Hide);
        Assert.True(owned.Contains(Toast));
        Assert.Empty(changes.Show);
    }

    [Fact]
    public void A_hidden_owned_window_stays_hidden_while_its_owner_is()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);

        var changes = owned.Reconcile([Off(OpenDialog, Notepad)], new HashSet<WindowId> { Notepad });

        Assert.True(changes.IsEmpty);
        Assert.True(owned.Contains(OpenDialog));
    }

    [Fact]
    public void An_owned_window_whose_owner_came_back_without_it_is_shown()
    {
        // Its owner came back without a switch of Deskswap's (its app showed it, design §5.4).
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);

        var changes = owned.Reconcile([Off(OpenDialog, Notepad)], new HashSet<WindowId>());

        Assert.Equal([OpenDialog], changes.Show);
        Assert.False(owned.Contains(OpenDialog));
    }

    [Fact]
    public void An_owned_window_its_app_showed_with_its_owner_is_forgotten()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);

        var changes = owned.Reconcile([On(OpenDialog, Notepad)], new HashSet<WindowId>());

        Assert.Equal([OpenDialog], changes.Forget);
        Assert.Empty(changes.Show);
        Assert.Empty(owned.Hidden);
    }

    [Fact]
    public void An_owned_window_that_closed_while_hidden_is_forgotten()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);

        var changes = owned.Reconcile([], new HashSet<WindowId> { Notepad });

        Assert.Equal([OpenDialog], changes.Forget);
        Assert.Empty(owned.Hidden);
    }

    [Fact]
    public void An_owned_window_its_app_keeps_showing_is_left_alone_after_a_few_hides()
    {
        var owned = new OwnedWindows();
        var hiddenOwners = new HashSet<WindowId> { Chrome };
        owned.HideWith(hiddenOwners, [On(Toast, Chrome)]);

        for (int i = 0; i < OwnedWindows.RehideLimit; i++)
        {
            Assert.Equal([Toast], owned.Reconcile([On(Toast, Chrome)], hiddenOwners).Hide);
        }

        var changes = owned.Reconcile([On(Toast, Chrome)], hiddenOwners);

        Assert.Empty(changes.Hide);
        Assert.Equal([Toast], changes.LeftAlone);
        Assert.False(owned.Contains(Toast));
        Assert.True(owned.Reconcile([On(Toast, Chrome)], hiddenOwners).IsEmpty); // Not hidden again later either.
    }

    [Fact]
    public void An_owned_window_left_alone_follows_its_owner_again_once_the_owner_is_back()
    {
        var owned = new OwnedWindows();
        var hiddenOwners = new HashSet<WindowId> { Chrome };
        owned.HideWith(hiddenOwners, [On(Toast, Chrome)]);
        for (int i = 0; i <= OwnedWindows.RehideLimit; i++)
        {
            owned.Reconcile([On(Toast, Chrome)], hiddenOwners);
        }

        owned.TakeForShow([Chrome]);

        Assert.Equal([Toast], owned.HideWith(hiddenOwners, [On(Toast, Chrome)]));
    }

    [Fact]
    public void Clear_forgets_everything()
    {
        var owned = new OwnedWindows();
        owned.HideWith(new HashSet<WindowId> { Notepad }, [On(OpenDialog, Notepad)]);

        owned.Clear();

        Assert.Empty(owned.Hidden);
        Assert.Empty(owned.TakeForShow([Notepad]));
    }

    [Fact]
    public void Owned_windows_already_above_their_owner_keep_their_place()
    {
        var ownerOf = new Dictionary<WindowId, WindowId> { [OpenDialog] = Notepad };

        // Notepad's dialog behind Chrome: Chrome was clicked after the dialog opened.
        Assert.Equal([Notepad, OpenDialog, Chrome], OwnedWindows.StackAboveOwners([Notepad, OpenDialog, Chrome], ownerOf));
    }

    [Fact]
    public void Owned_windows_below_their_owner_go_right_above_it_in_their_order()
    {
        // Notepad brought to the front through its taskbar button (design §5.4): its dialogs were ranked below it.
        var ownerOf = new Dictionary<WindowId, WindowId> { [OpenDialog] = Notepad, [W(12)] = Notepad, [Bubble] = Chrome };

        var stacked = OwnedWindows.StackAboveOwners([OpenDialog, Bubble, W(12), Chrome, Notepad], ownerOf);

        Assert.Equal([Chrome, Bubble, Notepad, OpenDialog, W(12)], stacked);
    }

    [Fact]
    public void Owned_windows_whose_owner_is_not_among_them_keep_their_place()
    {
        var ownerOf = new Dictionary<WindowId, WindowId> { [OpenDialog] = Notepad };

        Assert.Equal([OpenDialog, Chrome], OwnedWindows.StackAboveOwners([OpenDialog, Chrome], ownerOf));
    }
}
