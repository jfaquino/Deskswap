using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shapes = System.Windows.Shapes;
using Deskswap.Core;

namespace Deskswap.Ui.Overview;

/// <summary>What a point in the strip is over.</summary>
/// <param name="IsAdd">Whether it is the <c>+</c> card.</param>
/// <param name="Desktop">The desktop, when it is a desktop card.</param>
internal readonly record struct StripTarget(bool IsAdd, DesktopId Desktop);

/// <summary>
/// The desktop strip at the top of each monitor's overview (overview-ux.md §3). It opens as a row of names; when the
/// pointer reaches it, each name grows into a card showing that desktop (its wallpaper and its windows in miniature)
/// and stays that way until the overview closes. Cards can be dragged sideways to reorder desktops.
/// <para>
/// With many desktops, cards (and their gaps) shrink to fit the monitor down to a minimum size; past that the row
/// scrolls sideways, with faded edges and arrows showing there is more, and follows the selection and drags
/// (overview-ux.md §3.1). The sizing math is <see cref="StripLayout"/>.
/// </para>
/// </summary>
internal sealed class DesktopStrip : Canvas
{
    /// <summary>Height of the collapsed strip, in DIPs.</summary>
    public const double CollapsedHeight = 60;

    private const double TopPadding = 14;
    private const double PillHeight = 30;
    private const double PillGap = 8;
    private const double PillPadding = 28;
    private const double MinPillWidth = 56;
    private const double CardGap = 16;
    private const double MinCardGap = 8;

    /// <summary>The smallest a card's longer side gets before the row scrolls instead of shrinking further.</summary>
    private const double MinCardSide = 96;

    /// <summary>The same, when cards near the pointer grow: they can rest smaller, as they grow when pointed at.</summary>
    private const double MinMagnifiedSide = 56;

    /// <summary>The most the card under the pointer grows (it never grows past the size it has with few desktops).</summary>
    private const double MaxMagnification = 1.6;

    /// <summary>How far magnification reaches on each side of the pointer, in cards.</summary>
    private const double MagnifyRadius = 2.5;

    /// <summary>
    /// How magnification moves, from card to card as the pointer moves and growing in or settling back: each move starts
    /// at full speed and eases out softly into place (an exponential, time constant 1 / frequency: 0.2 s to 95 % of the
    /// way, which is where the eye sees it end), without overshoot. Run on critically damped springs, so a move already under way in
    /// the same direction keeps its speed.
    /// </summary>
    private const double FocusFrequency = 15;

    /// <summary>
    /// How close magnification must come to rest before the animation stops: a quarter pixel of focus movement, and 0.2 %
    /// of the growth (well under a pixel). Cards land on whole pixels, so finer motion changes nothing on screen and would
    /// only keep drawing frames for another half second after the pointer stops.
    /// </summary>
    private const double FocusSettle = 0.25;
    private const double AmountSettle = 0.002;
    private const double AmountFrequency = 15;

    /// <summary>How fast cards change size when a desktop added or removed moves them to another size step (the same ease).</summary>
    private const double SizeFrequency = 15;

    /// <summary>
    /// The <c>+</c> button, pinned at the right end of the strip as on macOS: its diameter expanded (collapsed it is a
    /// name's height) and its inset from the monitor's edge. Its size and place never depend on the number of desktops.
    /// </summary>
    private const double AddSize = 44;
    private const double AddInset = 28;

    /// <summary>How long a newly added desktop's card takes to grow in.</summary>
    private const double NewCardMs = 280;

    /// <summary>Space kept clear at each end of the row (and the inset that scrolling keeps a card clear of the edge by).</summary>
    private const double SideMargin = 48;

    /// <summary>Width of the fade at an edge with more desktops beyond it.</summary>
    private const double EdgeFade = 40;

    /// <summary>How close to an edge a drag must come to scroll the row.</summary>
    private const double EdgeZone = 72;
    private const double MaxEdgeSpeed = 1400;
    private const double ArrowSize = 28;
    private const double ArrowInset = 8;
    private const double LabelGap = 6;
    private const double LabelHeight = 20;
    /// <summary>
    /// Once cards are small enough to magnify (from the first size step on), names under the cards are hidden, and only the
    /// pointed-at card's name shows: names are text, costly to move and draw every frame, they crowd small cards, and the
    /// pointed-at card is the one being read. A name shows once its card has (nearly) stopped growing, fading in, so it
    /// never moves with the animation; names that go fade out faster.
    /// </summary>
    private const double LabelDelayMs = 150;
    private const double LabelFadeInMs = 120;
    private const double LabelFadeOutMs = 80;

    /// <summary>How long a removed desktop's card takes to fade out (its space closes with the size-change ease).</summary>
    private const double GoneCardMs = 120;
    private const double ExpandMs = 260;
    private const double ShiftMs = 170;
    private const double ScrollMs = 220;
    private const double DragThreshold = 5;

    private static readonly SolidColorBrush ButtonBrush = Frozen(Color.FromArgb(0xB8, 0x20, 0x20, 0x20));
    private static readonly SolidColorBrush CloseHoverBrush = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush BadgeBrush = Frozen(Color.FromArgb(0xA0, 0x00, 0x00, 0x00));

    private readonly Theme _theme;
    private readonly OverviewText _text;
    private readonly List<Item> _items = [];

    /// <summary>Holds the names and cards; its opacity mask fades the edges the row runs past.</summary>
    private readonly Canvas _track = new();
    private readonly LinearGradientBrush _fade = new() { MappingMode = BrushMappingMode.Absolute };
    private readonly Border _arrowLeft;
    private readonly Border _arrowRight;
    private OverviewState? _state;
    private OverviewMonitor? _monitor;
    private double _width = 1280;
    private double _height = 720;
    private double _cardWidth = 160;
    private double _cardHeight = 90;

    /// <summary>
    /// The card size being moved to (<see cref="_cardWidth"/> and <see cref="_gap"/> are what is shown, mid-animation):
    /// pictures are drawn for it, and the strip's height is kept for it.
    /// </summary>
    private double _fitWidth = 160;
    private double _fitHeight = 90;
    private double _aspect = 16 / 9.0;
    /// <summary>
    /// A size change runs from one size step to the next: the card width and gap, the width a pointed-at card grows to
    /// (<c>Peak</c>, so that card changes size smoothly too, rather than jumping to the new step's magnification and
    /// growing back), and how a row that fits is placed (<c>Centered</c>: 1 centered on the monitor, 0 in the room left
    /// of the <c>+</c>, where magnified rows go).
    /// </summary>
    private (double Width, double Gap, double Peak, double Centered) _sizeFrom;
    private (double Width, double Gap, double Peak, double Centered) _sizeTo;
    private double _sizeProgress = 1;
    private double _sizeVelocity;
    private long _lastSizeTick;

    /// <summary>
    /// A removed desktop's card stays in the row, before card <see cref="_holeIndex"/>, as a stand-in that shrinks away
    /// (with its gap) on the same ease as a size change and magnifies like any card: at first the row is exactly as it
    /// was, so nothing jumps, and the cards on either side then slide together. <see cref="_holeSize"/> is its size in
    /// cards (more than one when removed next to another still shrinking).
    /// </summary>
    private int _holeIndex = -1;
    private double _holeSize;
    private double _holeProgress = 1;
    private double _holeVelocity;
    private long _lastHoleTick;

    /// <summary>The removed desktop's card, fading out on its shrinking stand-in.</summary>
    private Item? _holeGhost;

    /// <summary>Where the pointer was when the desktop was removed: magnification holds still there while the row closes up.</summary>
    private double _holdX;

    /// <summary>Where the pointer last was along the strip.</summary>
    private double _pointerX;

    /// <summary>Each card's resting place and width, with the stand-in of a removed card while it shrinks.</summary>
    private StripSlot[] _resting = [];
    private long _lastLabelTick;

    /// <summary>
    /// How long a frame of the display lasts, measured while animating: an animation's first frame moves it this far in
    /// time. A fixed 1/60 s would make that first step twice the size of the next ones on a 120 Hz display (a jolt).
    /// </summary>
    private double _frameSeconds = 1 / 60.0;
    private long _lastFrame;

    /// <summary>The time the last frame handled was drawn for (WPF can raise <c>Rendering</c> more than once for a frame).</summary>
    private TimeSpan _lastRenderingTime;

    /// <summary>The card height with few desktops; the strip always keeps this much room, whatever the count.</summary>
    private double _preferredHeight = 90;
    private double _gap = CardGap;

    /// <summary>Where the first card starts in the row (centered when the row fits, else after the margin).</summary>
    private double _cardOrigin;
    private double _cardRow;
    private bool _cardsOverflow;

    /// <summary>How far the expanded row is scrolled, in DIPs (0 when it fits).</summary>
    private double _scroll;
    private double _scrollFrom;
    private double _scrollTo;
    private long _scrollStart = -1;

    /// <summary>Speed of edge scrolling while something is dragged near an edge, in DIPs per second.</summary>
    private double _edgeSpeed;
    private long _lastTick;
    private Point? _dragPoint;
    private double _reorderX;
    private double _pressRowX;
    private bool _showLeft;
    private bool _showRight;
    /// <summary>How much the card nearest the pointer grows (1: cards don't magnify).</summary>
    private double _magnification = 1;
    private double _focusX;
    private double _focusTarget;

    /// <summary>How far magnification has grown in: 0 at rest, 1 fully magnified.</summary>
    private double _amount;
    private double _amountTarget;
    private long _lastMagnifyTick;
    private double _focusVelocity;
    private double _amountVelocity;

    /// <summary>The <c>+</c> card (always the last item), pinned outside the scrolling row.</summary>
    private Item? _addItem;

    /// <summary>The desktops the strip has shown since the overview opened, so a new one can grow in.</summary>
    private readonly HashSet<DesktopId> _known = [];

    /// <summary>Whether magnification follows the keyboard selection (or a rename) rather than the pointer.</summary>
    private bool _keyboardFocus;

    /// <summary>The card magnification is centered on, or -1.</summary>
    private int _focusIndex = -1;
    private double _grabFraction;
    private double _progress;
    private double _progressFrom;
    private double _progressTo;
    private long _progressStart = -1;
    private bool _rendering;
    private StripTarget? _highlight;
    private int _selected = -1;
    private Item? _pressed;
    private Point _pressPoint;
    private bool _reordering;
    private int _insertIndex;
    private double _grabOffset;
    private TextBox? _renameBox;
    private DesktopId _renaming;
    private bool _pendingRebuild;

    public DesktopStrip(Theme theme, OverviewText text)
    {
        _theme = theme;
        _text = text;
        Background = Brushes.Transparent; // Hit-testable, so reaching anywhere along the top expands it.
        VerticalAlignment = VerticalAlignment.Top;
        Height = CollapsedHeight;

        foreach (double offset in (double[])[0, 0, 1, 1])
        {
            _fade.GradientStops.Add(new GradientStop(Colors.Black, offset));
        }

        Children.Add(_track);
        _arrowLeft = Arrow(Icons.ChevronLeft, -1);
        _arrowRight = Arrow(Icons.ChevronRight, 1);
        Children.Add(_arrowLeft);
        Children.Add(_arrowRight);

        // The width given by Update comes from the monitor's size and DPI; what the window really lays out wins.
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && ActualWidth > 0 && Math.Abs(ActualWidth - _width) > 0.5)
            {
                _width = ActualWidth;
                Refit();
                if (_items.Count > 0)
                {
                    FitPills();
                    Layout();
                    RebuildWhenIdle(); // Previews are drawn at card size: redraw them at the new one.
                }
            }
        };
    }

    /// <summary>Raised when a desktop card or name is clicked (not dragged).</summary>
    public event EventHandler<DesktopId>? DesktopClicked;

    /// <summary>Raised when <c>+</c> is clicked.</summary>
    public event EventHandler? AddClicked;

    /// <summary>Raised when a desktop's close button or Remove is chosen.</summary>
    public event EventHandler<DesktopId>? RemoveClicked;

    /// <summary>Raised when a desktop card is dropped at a new place: the desktop and its new 1-based number.</summary>
    public event EventHandler<(DesktopId Desktop, int Number)>? DesktopMoved;

    /// <summary>Raised when a rename is committed.</summary>
    public event EventHandler<(DesktopId Desktop, string Name)>? Renamed;

    /// <summary>Raised when editing a name ends, saved or not.</summary>
    public event EventHandler? RenameEnded;

    /// <summary>Raised when the strip starts expanding (the window area moves down at the same time).</summary>
    public event EventHandler? ExpandedChanged;

    /// <summary>Gets a value indicating whether the strip is expanded or expanding.</summary>
    public bool IsExpanded => _progressTo >= 1;

    /// <summary>Gets a value indicating whether a name is being edited.</summary>
    public bool IsRenaming => _renameBox is not null;

    /// <summary>Gets the height of the expanded strip, in DIPs.</summary>
    /// <remarks>
    /// Always room for a card at its preferred size (what a magnified card grows to at most), so the strip is as tall
    /// with 16 desktops as with 2 and the window area never moves when desktops are added or removed.
    /// </remarks>
    public double ExpandedHeight => TopPadding + Math.Max(_preferredHeight, _fitHeight * _magnification) + LabelGap + LabelHeight + 12;

    /// <summary>Gets the height the strip will have once its animation ends, in DIPs.</summary>
    public double TargetHeight => IsExpanded ? ExpandedHeight : CollapsedHeight;

    /// <summary>Gets the size of a desktop card where it is pointed at (magnified, if cards magnify), in DIPs.</summary>
    public Size CardSize => new(_fitWidth * _magnification, _fitHeight * _magnification);

    /// <summary>Gets a value indicating whether cards near the pointer grow (many desktops, animations on).</summary>
    private bool Magnifies => ShownMagnification > 1;

    /// <summary>
    /// Gets how much the pointed-at card grows now: the size step's magnification, or mid-way through a size change, what
    /// makes that card's size move smoothly from the old step's to the new one's.
    /// </summary>
    private double ShownMagnification => _sizeProgress >= 1
        ? _magnification
        : Math.Max(1, Lerp(_sizeFrom.Peak, _sizeTo.Peak, _sizeProgress) / Math.Max(1, _cardWidth));

    /// <summary>Gets how a row that fits is placed now: 1 centered on the monitor, 0 in the room left of the <c>+</c>.</summary>
    private double CenterWeight => _sizeProgress >= 1
        ? (_magnification > 1 ? 0 : 1)
        : Lerp(_sizeFrom.Centered, _sizeTo.Centered, _sizeProgress);

    /// <summary>Gets how much of a card a removed card's stand-in still is (0 when there is none).</summary>
    private double HolePresence => _holeIndex >= 0 ? _holeSize * (1 - _holeProgress) : 0;

    /// <summary>Gets where card <paramref name="index"/> is in <see cref="_resting"/> (after a removed card's stand-in).</summary>
    private int RestingIndex(int index) => _holeIndex >= 0 && index >= _holeIndex ? index + 1 : index;

    /// <summary>Gets how many desktop cards are in the row (the items before <c>+</c>).</summary>
    private int RowCount => _addItem is null ? _items.Count : _items.Count - 1;

    /// <summary>Gets the width the row of desktops may use: the strip, less the <c>+</c> pinned at its right end.</summary>
    private double RowViewport => Math.Max(0, _width - AddSize - AddInset);

    /// <summary>Gets how long expanding takes, so the window area can move in step.</summary>
    public static double ExpandDuration => ExpandMs;

    /// <summary>Gets the target of the keyboard selection.</summary>
    public StripTarget? SelectedTarget => _selected >= 0 && _selected < _items.Count ? _items[_selected].Target : null;

    /// <summary>Gets or sets the keyboard-selected item (desktops, then <c>+</c>), or -1.</summary>
    public int Selected
    {
        get => _selected;
        set
        {
            _selected = value < 0 || _items.Count == 0 ? -1 : Math.Clamp(value, 0, _items.Count - 1);
            Restyle();
            if (_selected >= 0 && _selected < RowCount)
            {
                ScrollIntoView(_selected, animate: true);
                _keyboardFocus = true;
                FocusOn(_selected); // Magnify around the selection, as if the pointer were on it.
            }
            else if (_selected >= 0)
            {
                _keyboardFocus = false;
                ReleaseFocus(); // + is selected: the cards settle, as when the pointer is on it.
            }
            else if (_keyboardFocus)
            {
                _keyboardFocus = false;
                if (!IsMouseOver)
                {
                    ReleaseFocus();
                }
            }
        }
    }

    /// <summary>Shows the current desktops.</summary>
    /// <param name="state">The overview state.</param>
    /// <param name="monitor">This strip's monitor.</param>
    /// <param name="width">The monitor width, in DIPs.</param>
    /// <param name="height">The monitor height, in DIPs.</param>
    public void Update(OverviewState state, OverviewMonitor monitor, double width, double height)
    {
        _state = state;
        _monitor = monitor;
        _width = ActualWidth > 0 && IsVisible ? ActualWidth : width;
        _height = height;
        Refit();

        if (IsRenaming || _reordering)
        {
            _pendingRebuild = true; // Rebuilding now would throw away typing or the drag.
            return;
        }

        Rebuild();
    }

    /// <summary>Expands (animated) or collapses (at once, when the overview reopens).</summary>
    /// <param name="expanded">Whether to expand.</param>
    public void SetExpanded(bool expanded)
    {
        double target = expanded ? 1 : 0;
        if (target == _progressTo)
        {
            return;
        }

        _progressTo = target;
        StopScroll();
        if (expanded && _items.FindIndex(i => i.Here) is var here and >= 0)
        {
            // Open with this monitor's desktop in the middle (the names row does the same while collapsed).
            UpdateRow();
            _scroll = StripLayout.ScrollToCenter(_items[here].Slot, _cardWidth, RowViewport, _cardRow);
        }
        else if (!expanded)
        {
            _scroll = 0;
            _amount = _amountTarget = 0;
            _amountVelocity = _focusVelocity = 0;
            _keyboardFocus = false;
        }

        if (!expanded || !SystemParameters.ClientAreaAnimation)
        {
            _progress = target;
            _progressStart = -1;
            Layout();
        }
        else
        {
            _progressFrom = _progress;
            _progressStart = 0;
            EnsureRendering();
        }

        Height = TargetHeight;
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lets go of every card and the state they show (when the overview closes).</summary>
    public void Clear()
    {
        _renameBox = null;
        _pressed = null;
        _reordering = false;
        _pendingRebuild = false;
        _state = null;
        _monitor = null;
        RemovePinned();
        _track.Children.Clear();
        _items.Clear();
        _known.Clear();
        _holeGhost = null;
        _holeIndex = -1;
        _holeProgress = 1;
        _holeVelocity = 0;
        _scroll = 0;
        _scrollStart = -1;
        _edgeSpeed = 0;
        _dragPoint = null;
        _amount = _amountTarget = 0;
        _amountVelocity = _focusVelocity = 0;
        _keyboardFocus = false;
        SetArrows(false, false);
        if (_rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
            _lastFrame = 0;
        }
    }

    /// <summary>Finds the card or name under a point.</summary>
    /// <param name="point">The point, relative to this strip.</param>
    /// <returns>The target, or <see langword="null"/>.</returns>
    public StripTarget? HitTest(Point point)
    {
        if (point.X < 0 || point.X >= _width)
        {
            return null; // Cards scrolled out of view can't be dropped on.
        }

        foreach (var item in _items)
        {
            if (!item.Target.IsAdd && point.X >= RowViewport)
            {
                continue; // Desktops scrolled under the + aren't targets; the + is.
            }

            var bounds = new Rect(GetLeft(item.Container), GetTop(item.Container), item.Container.Width, item.Container.Height);
            bounds.Inflate(_gap / 2, 8);
            if (bounds.Contains(point))
            {
                return item.Target;
            }
        }

        return null;
    }

    /// <summary>Highlights a drop target while a window is dragged.</summary>
    /// <param name="target">The target, or <see langword="null"/> for none.</param>
    public void Highlight(StripTarget? target)
    {
        if (_highlight != target)
        {
            _highlight = target;
            Restyle();
        }
    }

    /// <summary>
    /// Follows a dragged window: near either edge of a row that runs past the monitor, the row scrolls (faster the
    /// closer to the edge), and the card under the pointer stays highlighted as cards pass under it.
    /// </summary>
    /// <param name="point">The pointer, relative to this strip; <see langword="null"/> when the drag left or ended.</param>
    public void FollowDrag(Point? point)
    {
        _dragPoint = point;
        bool near = point is { } p && IsExpanded && p.Y >= 0 && p.Y < ExpandedHeight + 24 && p.X < RowViewport; // Not over the +.
        SetEdgeSpeed(near ? StripLayout.EdgeScrollSpeed(point!.Value.X, RowViewport, EdgeZone, MaxEdgeSpeed) : 0);

        // The cards nearest a dragged window grow too, so a small card is easy to drop on.
        if (near)
        {
            _keyboardFocus = false;
            FocusAt(point!.Value.X);
        }
        else if (!IsMouseOver)
        {
            ReleaseFocus();
        }
    }

    /// <summary>Scrolls the expanded row by a mouse wheel's turn.</summary>
    /// <param name="delta">The wheel delta (120 per notch); positive scrolls toward the end of the row.</param>
    /// <returns>Whether the row can scroll (so the wheel was used).</returns>
    public bool ScrollByWheel(int delta)
    {
        if (!IsExpanded || !_cardsOverflow)
        {
            return false;
        }

        double basis = _scrollStart >= 0 ? _scrollTo : _scroll;
        ScrollTo(basis + (delta / 120.0 * (_cardWidth + _gap)), animate: true);
        return true;
    }

    /// <summary>Starts editing a desktop's name in place.</summary>
    /// <param name="desktop">The desktop.</param>
    public void BeginRename(DesktopId desktop)
    {
        if (_items.FirstOrDefault(i => !i.Target.IsAdd && i.Target.Desktop == desktop) is not { Desktop: { } info } item)
        {
            return;
        }

        SetExpanded(true);
        CancelRename();
        ScrollIntoView(_items.IndexOf(item), animate: false);
        _keyboardFocus = true;
        FocusOn(_items.IndexOf(item)); // The name box gets a full-size card to sit under.
        _renaming = desktop;
        _renameBox = new TextBox
        {
            Text = info.Title,
            FontFamily = Theme.TextFont,
            FontSize = 13,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            MaxLength = 40,
            MinWidth = 120,
        };
        _renameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitRename();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelRename();
                e.Handled = true;
            }
        };
        _renameBox.LostKeyboardFocus += (_, _) => CommitRename();
        item.LabelHost.Child = _renameBox;
        item.LabelWanted = true;
        item.LabelAlpha = 1; // The name box shows at once, even while names are hidden for magnification.
        Layout();
        _renameBox.Focus();
        _renameBox.SelectAll();
    }

    /// <summary>Stops editing without saving.</summary>
    public void CancelRename()
    {
        if (_renameBox is null)
        {
            return;
        }

        _renameBox = null;
        Rebuild();
        RenameEnded?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (_pendingRebuild && !IsRenaming && !_reordering)
        {
            // Mouse events can arrive around a layout pass; rebuild the children only once it is over.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (_pendingRebuild && !IsRenaming && !_reordering)
                {
                    Rebuild();
                }
            });
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_reordering && !IsRenaming && IsExpanded)
        {
            _keyboardFocus = false;
            FocusAt(e.GetPosition(this).X);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_reordering && !IsRenaming)
        {
            ReleaseFocus();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        // Wheel down (or toward you) moves along the row, as scrolling a horizontal list does in Windows.
        if (!e.Handled && !_reordering && ScrollByWheel(-e.Delta))
        {
            e.Handled = true;
        }
    }

    private static Geometry CreatePlus()
    {
        var plus = Geometry.Parse("M 1,7 H 13 M 7,1 V 13");
        plus.Freeze();
        return plus;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    /// <summary>Moves a rectangle's edges to the nearest device pixels (an edge moving one way never steps back).</summary>
    /// <param name="r">The rectangle, in DIPs.</param>
    /// <param name="pixel">One device pixel, in DIPs.</param>
    private static Rect Snap(Rect r, double pixel)
    {
        double left = Math.Round(r.Left / pixel) * pixel;
        double top = Math.Round(r.Top / pixel) * pixel;
        double right = Math.Round(r.Right / pixel) * pixel;
        double bottom = Math.Round(r.Bottom / pixel) * pixel;
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static Rect Lerp(Rect a, Rect b, double t) =>
        new(Lerp(a.X, b.X, t), Lerp(a.Y, b.Y, t), Lerp(a.Width, b.Width, t), Lerp(a.Height, b.Height, t));

    /// <summary>Gets a value indicating whether an element is the rename box or inside it.</summary>
    /// <param name="element">The element, e.g. the source of a click.</param>
    /// <returns><see langword="true"/> if it belongs to the rename box.</returns>
    public bool IsInRenameBox(object? element) =>
        _renameBox is { } box && element is Visual visual && (visual == box || box.IsAncestorOf(visual));

    /// <summary>
    /// Gets where a desktop's card is drawn right now, as it is (magnified, scrolled, grown on hover), and how its picture
    /// maps the monitor it shows onto it, so the zoom into it starts exactly on the card (overview-ux.md §7).
    /// </summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="relativeTo">The element whose coordinates to use (DIPs).</param>
    /// <returns>The card's frame and what it shows; <see langword="null"/> if the strip has no card for it.</returns>
    public (CardFrame Frame, OverviewDesktop Desktop)? CardPlacement(DesktopId desktop, Visual relativeTo)
    {
        if (_items.Find(i => !i.Target.IsAdd && i.Target.Desktop == desktop) is not { Desktop: { } shown } item
            || (_state?.Monitors.FirstOrDefault(m => m.Id == shown.PreviewMonitor) ?? _monitor) is not { } monitor)
        {
            return null;
        }

        var bounds = monitor.Bounds;
        if (!IsExpanded || ((Viewbox)item.Preview).Child is not FrameworkElement picture || picture.Width <= 0
            || !relativeTo.IsAncestorOf(item.Container))
        {
            // Still collapsed to names (e.g. 1…9 pressed right away): a card at the size cards have, where the name is.
            var center = item.Container.IsVisible && relativeTo.IsAncestorOf(item.Container)
                ? item.Container.TransformToVisual(relativeTo).Transform(new Point(item.Container.ActualWidth / 2, item.Container.ActualHeight / 2))
                : new Point(_width / 2, TopPadding + (_cardHeight / 2));
            return (CardFrame.Around(center.X, center.Y, Math.Max(1, _cardWidth), bounds.Width, bounds.Height), shown);
        }

        // The picture (drawn at magnified size, scaled by its viewbox and the card's own transforms) gives the mapping; the
        // clip gives the card's visible edges.
        var toRoot = picture.TransformToVisual(relativeTo);
        var origin = toRoot.Transform(new Point(0, 0));
        double perUnit = toRoot.Transform(new Point(1, 0)).X - origin.X;
        double scale = perUnit * picture.Width / Math.Max(1, bounds.Width);
        var card = item.Container.TransformToVisual(relativeTo).TransformBounds(item.Clip.Rect);
        return (new CardFrame(new MotionRect(card.X, card.Y, card.Width, card.Height), origin.X, origin.Y, scale), shown);
    }

    /// <summary>Hides a desktop's card at once: the zoom into it draws it from here on.</summary>
    /// <param name="desktop">The desktop.</param>
    public void HideCard(DesktopId desktop)
    {
        if (_items.Find(i => !i.Target.IsAdd && i.Target.Desktop == desktop) is { } item)
        {
            item.Container.Opacity = 0;
        }
    }

    /// <summary>Saves the name being edited, if any, and ends editing.</summary>
    public void CommitRename()
    {
        if (_renameBox is not { } box)
        {
            return;
        }

        _renameBox = null;
        Renamed?.Invoke(this, (_renaming, box.Text.Trim()));
        Rebuild();
        RenameEnded?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ building

    /// <summary>Sizes the cards for the number of desktops and the monitor (overview-ux.md §3.1).</summary>
    private void Refit()
    {
        if (_state is null || _monitor is null)
        {
            return;
        }

        // Preferred size: a share of the monitor's height, with the monitor's shape. With many desktops, cards and
        // gaps shrink to fit the width, down to a minimum (by the longer side, so portrait monitors work too).
        double aspect = _monitor.Bounds.Width / (double)Math.Max(1, _monitor.Bounds.Height);
        double preferredHeight = Math.Clamp(_height * 0.12, 76, 140);
        double preferredWidth = preferredHeight * aspect;
        _preferredHeight = preferredHeight;
        // With animations on, cards rest smaller and grow near the pointer (Dock-style); with them off, nothing moves
        // and the row scrolls sooner instead.
        bool magnify = SystemParameters.ClientAreaAnimation;
        double minSide = magnify ? MinMagnifiedSide : MinCardSide;
        double minWidth = aspect >= 1 ? minSide : minSide * aspect;
        // A few size steps only (usually four: preferred, two between, and the size that fits the most desktops), so
        // cards don't change size with every desktop added or removed; a change of step is animated.
        int count = _state.Desktops.Count;
        double shownPeak = _cardWidth * ShownMagnification;
        double shownCentered = CenterWeight;
        var fit = StripLayout.FitStepped(
            count,
            DesktopPool.MaxDesktops,
            Math.Max(0, RowViewport - (2 * SideMargin)),
            preferredWidth,
            minWidth,
            CardGap,
            MinCardGap,
            magnify ? MaxMagnification : 1,
            MagnifyRadius);
        _magnification = fit.Overflows ? 1 : fit.Magnification;
        _aspect = aspect;
        _fitWidth = fit.CardWidth;
        _fitHeight = fit.CardWidth / aspect;
        bool animate = IsExpanded && _items.Count > 0 && SystemParameters.ClientAreaAnimation && Math.Abs(fit.CardWidth - _cardWidth) > 0.5;
        if (!animate)
        {
            _sizeProgress = 1;
            _sizeVelocity = 0;
            _cardWidth = fit.CardWidth;
            _cardHeight = _fitHeight;
            _gap = fit.Gap;
        }
        else if (_sizeProgress >= 1 || Math.Abs(_sizeTo.Width - fit.CardWidth) > 0.5)
        {
            // From the size shown now to the new step, starting fast and easing out, like magnification.
            _sizeFrom = (_cardWidth, _gap, shownPeak, shownCentered);
            _sizeTo = (fit.CardWidth, fit.Gap, fit.CardWidth * _magnification, _magnification > 1 ? 0 : 1);
            _sizeProgress = 0;
            _sizeVelocity = Spring.EaseOut(0, 0, 1, SizeFrequency);
            EnsureRendering();
        }
    }

    /// <summary>Shortens the collapsed names to fit the monitor, longest first.</summary>
    private void FitPills()
    {
        var widths = StripLayout.FitPills([.. _items.Take(RowCount).Select(i => i.PillNatural)], Math.Max(0, RowViewport - (2 * SideMargin)), PillGap, MinPillWidth);
        for (int i = 0; i < RowCount; i++)
        {
            var item = _items[i];
            item.PillWidth = widths[i];
            if (item.Name is { } name)
            {
                name.MaxWidth = Math.Max(0, item.NameNatural - (item.PillNatural - widths[i]));
            }
        }
    }

    private void RebuildWhenIdle()
    {
        _pendingRebuild = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (_pendingRebuild && !IsRenaming && !_reordering)
            {
                Rebuild();
            }
        });
    }

    private void Rebuild()
    {
        _pendingRebuild = false;
        List<Item> previous = [.. _items.Where(i => i.Desktop is not null)];
        RemovePinned();
        _items.Clear();
        if (_state is null || _monitor is null)
        {
            _track.Children.Clear();
            SetArrows(false, false);
            return;
        }

        bool first = _known.Count == 0;
        bool quiet = Magnifies;

        // Cards whose desktop looks the same are kept as they are, in place: a new card's picture must be drawn again
        // (its cached bitmap with it), and redrawing every card at once, as a desktop is added or removed, drops frames
        // right as the cards start to move.
        var kept = new Dictionary<DesktopId, Item>();
        foreach (var old in previous)
        {
            var desktop = _state.Desktops.FirstOrDefault(d => d.Id == old.Desktop!.Id);
            if (desktop is not null && Unchanged(old, desktop))
            {
                kept[desktop.Id] = old;
            }
        }

        var shown = _state.Desktops.Select(d => d.Id).ToHashSet();
        var gone = previous.Where(i => !shown.Contains(i.Desktop!.Id)).ToList();
        bool closeUp = gone.Count == 1 && !first && IsExpanded && _progress >= 1 && SystemParameters.ClientAreaAnimation;
        foreach (var old in previous.Where(i => !kept.ContainsValue(i)))
        {
            _track.Children.Remove(old.LabelHost);
            if (!(closeUp && old == gone[0]))
            {
                _track.Children.Remove(old.Container); // A removed card that closes up fades out where it is instead.
            }
        }

        List<Item> added = [];
        foreach (var desktop in _state.Desktops)
        {
            if (kept.TryGetValue(desktop.Id, out var item))
            {
                item.ShiftStart = -1;
                item.Shift.X = 0;
            }
            else
            {
                item = CreateDesktopItem(desktop);
                if (previous.FirstOrDefault(i => i.Desktop!.Id == desktop.Id) is { } old)
                {
                    // The name keeps showing (or staying hidden, or waiting to show) as it was.
                    item.LabelWanted = old.LabelWanted;
                    item.LabelAlpha = old.LabelAlpha;
                    item.LabelShowAt = old.LabelShowAt;
                    if (old.Hover)
                    {
                        SetHover(item, true); // Its close button stays up under a still pointer.
                    }
                }
                else
                {
                    item.LabelWanted = !quiet;
                    item.LabelAlpha = quiet ? 0 : 1;
                }
            }

            _items.Add(item);
            if (!first && !_known.Contains(desktop.Id))
            {
                added.Add(item);
            }
        }

        _known.Clear();
        _known.UnionWith(shown);
        if (closeUp)
        {
            CloseSpace(previous.IndexOf(gone[0]), gone[0]);
        }
        else if (gone.Count > 0)
        {
            _holeIndex = -1;
            _holeGhost = null;
            _holeProgress = 1;
        }

        // + is always there, pinned at the right end; at the limit it is dimmed and says why.
        _addItem = CreateAddItem(_state.CanAddDesktop);
        _items.Add(_addItem);

        if (_selected >= _items.Count)
        {
            _selected = _items.Count - 1;
        }

        FitPills();
        UpdateRow();
        _scroll = StripLayout.ClampScroll(_scroll, _cardRow, RowViewport);
        Layout();
        Restyle();
        if (_selected >= 0)
        {
            ScrollIntoView(_selected, animate: false);
        }

        foreach (var item in added)
        {
            GrowIn(item);
        }
    }

    /// <summary>
    /// Gets a value indicating whether a card still shows a desktop as it is now. Mid-way through a size change its
    /// picture may be drawn for the old size; it is drawn again once the cards stop (see <see cref="OnRendering"/>).
    /// </summary>
    private bool Unchanged(Item item, OverviewDesktop desktop) =>
        item.Desktop is { } shown
        && shown.Title == desktop.Title
        && shown.ShownOn == desktop.ShownOn
        && shown.PreviewMonitor == desktop.PreviewMonitor
        && shown.Windows.SequenceEqual(desktop.Windows)
        && item.Here == (desktop.Id == _monitor!.Shown)
        && item.CanRemove == _state!.CanRemoveDesktop
        && item.LabelHost.Child == item.Label
        && (_sizeProgress < 1 || Math.Abs(item.PreviewSize - (_fitWidth * _magnification)) < 0.5);

    /// <summary>
    /// A removed desktop's card fades out where it was, and the space it leaves closes with the size-change ease, so the
    /// cards on either side slide together (and, with the pointer there, the next card slides under it and grows).
    /// </summary>
    /// <param name="index">Where the card was in the row.</param>
    /// <param name="gone">The removed desktop's card.</param>
    private void CloseSpace(int index, Item gone)
    {
        // Removing the card just after one still shrinking makes one wider stand-in (a stand-in elsewhere just goes).
        double left = _holeIndex == index ? HolePresence : 0;
        _holeIndex = index;
        _holeSize = 1 + left;
        _holeProgress = 0;
        _holeVelocity = Spring.EaseOut(0, 0, 1, SizeFrequency);
        _lastHoleTick = 0;
        _holdX = _pointerX;
        if (_focusIndex > index)
        {
            _focusIndex--; // Magnification stays on the same desktop.
        }

        var ghost = gone.Container; // Still in the track, where it was.
        ghost.IsHitTestVisible = false;
        _holeGhost = gone;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(GoneCardMs));
        fade.Completed += (_, _) =>
        {
            _track.Children.Remove(ghost);
            if (_holeGhost == gone)
            {
                _holeGhost = null;
            }
        };
        ghost.BeginAnimation(OpacityProperty, fade);
        EnsureRendering();
    }

    /// <summary>Once a removed card's stand-in is gone, magnification centers on a card again (the one pointed at).</summary>
    private void RefocusAfterRemoval()
    {
        if (_amountTarget <= 0)
        {
            return;
        }

        if (_keyboardFocus && _selected >= 0 && _selected < RowCount)
        {
            FocusOn(_selected);
        }
        else
        {
            _focusIndex = -1;
            FocusAt(_pointerX);
        }
    }

    /// <summary>A desktop just added grows into its place, so it is clear where it went.</summary>
    private static void GrowIn(Item item)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(NewCardMs);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        item.Container.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        item.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.5, 1, duration) { EasingFunction = ease });
        item.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.5, 1, duration) { EasingFunction = ease });
    }

    /// <summary>Takes the pinned + off the strip (it isn't in the track, so clearing the track doesn't).</summary>
    private void RemovePinned()
    {
        if (_addItem is { } add)
        {
            Children.Remove(add.Container);
            Children.Remove(add.LabelHost);
            _addItem = null;
        }
    }


    private Item CreateDesktopItem(OverviewDesktop desktop)
    {
        bool here = desktop.Id == _monitor!.Shown;

        // Collapsed face: the name, and where else the desktop is shown.
        var pill = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = desktop.Title, FontFamily = Theme.TextFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        pill.Children.Add(name);
        if (desktop.ShownOn is { } other && other != _monitor.Id)
        {
            var shownElsewhere = Icons.Draw(Icons.Monitor, 12, _theme.Text, 1.1);
            shownElsewhere.Margin = new Thickness(8, 0, 0, 0);
            shownElsewhere.Opacity = 0.75;
            pill.Children.Add(shownElsewhere);
        }

        // Expanded face: the desktop in miniature.
        var preview = CreatePreview(desktop);
        var overlay = new Grid();
        if (desktop.ShownOn is { } shownOn && shownOn != _monitor.Id)
        {
            overlay.Children.Add(MonitorBadge(shownOn));
        }

        Border? remove = null;
        if (_state!.CanRemoveDesktop)
        {
            remove = CloseButton();
            remove.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                RemoveClicked?.Invoke(this, desktop.Id);
            };
            overlay.Children.Add(remove);
        }

        var item = CreateItem(new StripTarget(false, desktop.Id), desktop, pill, preview, overlay, remove, here);
        item.PreviewSize = preview.Width;
        item.CanRemove = _state.CanRemoveDesktop;
        item.Name = name;
        item.NameNatural = name.DesiredSize.Width; // Measured with the pill, before any shortening.
        item.Label.Text = desktop.Title;
        item.Label.FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal;
        item.LabelHost.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                BeginRename(desktop.Id);
            }
        };

        string state = desktop.ShownOn == _monitor.Id ? " (✓)" : desktop.ShownOn is { } monitor
            ? ", " + string.Format(CultureInfo.CurrentCulture, _text.ShownOn, LabelOf(monitor))
            : string.Empty;
        AutomationProperties.SetName(item.Container, desktop.Title + state);

        var rename = new MenuItem { Header = _text.Rename };
        rename.Click += (_, _) => BeginRename(desktop.Id);
        var removeItem = new MenuItem { Header = _text.Remove, IsEnabled = _state.CanRemoveDesktop };
        removeItem.Click += (_, _) => RemoveClicked?.Invoke(this, desktop.Id);
        item.Container.ContextMenu = new ContextMenu { Items = { rename, removeItem } };
        return item;
    }

    /// <summary>
    /// The + button: a round, glassy button with a single glyph that stays the same through the expand (no card picture
    /// fading in), at the same size and place whatever the number of desktops.
    /// </summary>
    private static readonly Geometry PlusGeometry = CreatePlus();

    private Item CreateAddItem(bool enabled)
    {
        // Drawn as two strokes rather than a font glyph: crisp at any scale, with no ClearType color fringes.
        var glyph = new Shapes.Path
        {
            Data = PlusGeometry,
            Width = 14,
            Height = 14,
            Stroke = _theme.Text,
            StrokeThickness = 1.75,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var item = CreateItem(new StripTarget(true, default), null, glyph, new Grid(), new Grid(), null, here: false, pinned: true);

        // A clip on the ring's own edge would cut its anti-aliasing (a lumpy circle), and snapping a circle to pixels
        // flattens it: the round border needs neither.
        // Its content is just the + in the middle: no corner clip either (cards size theirs as they lay out; + doesn't).
        item.Container.Clip = null;
        item.Container.Child.Clip = null;
        item.Container.SnapsToDevicePixels = false;
        string name = enabled ? _text.NewDesktop : _text.MaximumReached;
        item.Container.ToolTip = name;
        ToolTipService.SetPlacement(item.Container, PlacementMode.Left); // Away from the monitor's edge.
        ToolTipService.SetHorizontalOffset(item.Container, -6);
        AutomationProperties.SetName(item.Container, name);
        if (!enabled)
        {
            item.Container.Opacity = 0.45;
        }

        return item;
    }

    private Item CreateItem(StripTarget target, OverviewDesktop? desktop, FrameworkElement pill, FrameworkElement preview, Grid overlay, Border? remove, bool here, bool pinned = false)
    {
        // The preview is drawn at card size; the viewbox scales it to whatever size the item has mid-animation (the card's
        // exact size, not its whole-pixel one: see Fit).
        var previewBox = new Viewbox
        {
            Stretch = Stretch.UniformToFill,
            Child = preview,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        // The outline is a ring drawn over the content rather than the container's own border: the content then fills
        // the card to its rounded edge and the ring covers that edge, so no sliver of the card's background can show
        // between outline and picture (it would flicker brighter as the card grows and moves, and the hovered card's
        // background is brighter still), and the picture's corners always follow the outline's curve.
        var ring = new Border { IsHitTestVisible = false, SnapsToDevicePixels = false };
        var face = new Grid { Children = { previewBox, overlay, pill, ring } };
        var clip = new RectangleGeometry();
        var scale = new ScaleTransform(1, 1);
        var shift = new TranslateTransform();
        var container = new Border
        {
            Child = face,
            Cursor = Cursors.Hand,
            Clip = clip,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { scale, shift } },
            SnapsToDevicePixels = false, // Outline and picture move together, smoothly, as the card grows.
        };

        var label = new TextBlock
        {
            FontFamily = Theme.TextFont,
            FontSize = 12.5,
            Foreground = _theme.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var labelHost = new Border { Child = label, RenderTransform = shift };

        // Desktops go in the (scrolling, edge-faded) track; + is pinned on the strip itself.
        var host = pinned ? Children : _track.Children;
        host.Add(container);
        host.Add(labelHost);
        if (pinned)
        {
            SetZIndex(container, 5);
            SetZIndex(labelHost, 5);
        }

        double pillWidth = MeasureWidth(pill) + PillPadding;
        var item = new Item(target, desktop, container, clip, scale, shift, pill, previewBox, overlay, remove, label, labelHost)
        {
            PillNatural = pillWidth,
            PillWidth = pillWidth,
            Here = here,
            Ring = ring,
        };

        container.MouseEnter += (_, _) => SetHover(item, true);
        container.MouseLeave += (_, _) => SetHover(item, false);
        container.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _pressed = item;
            _pressPoint = e.GetPosition(this);
            _pressRowX = _pressPoint.X + _scroll;
            _grabFraction = Math.Clamp((_pressPoint.X - GetLeft(container)) / Math.Max(1, container.Width), 0, 1);
            container.CaptureMouse();
        };
        container.MouseMove += (_, e) => OnItemMove(item, e);
        container.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OnItemRelease(item);
        };
        container.LostMouseCapture += (_, _) =>
        {
            if (_reordering && _pressed == item)
            {
                EndReorder(commit: false);
            }
        };
        return item;
    }

    /// <summary>A desktop in miniature: its monitor's wallpaper with its windows in their places, bottom-most first.</summary>
    private Canvas CreatePreview(OverviewDesktop desktop)
    {
        var monitor = _state!.Monitors.FirstOrDefault(m => m.Id == desktop.PreviewMonitor) ?? _monitor!;
        // Drawn at the size the card has when magnified, so it stays sharp when it grows (the viewbox shrinks it at rest).
        double cardWidth = _fitWidth * _magnification;
        double cardHeight = _fitHeight * _magnification;
        var canvas = new Canvas { Width = cardWidth, Height = cardHeight, ClipToBounds = true };
        var wallpaper = Images.WallpaperView(monitor.Wallpaper, _theme.Backdrop);
        wallpaper.Width = cardWidth;
        wallpaper.Height = cardHeight;
        canvas.Children.Add(wallpaper);

        double scale = cardWidth / Math.Max(1, monitor.Bounds.Width);
        foreach (var window in desktop.Windows)
        {
            var r = window.Bounds;
            double w = r.Width * scale;
            double h = r.Height * scale;
            if (w < 2 || h < 2)
            {
                continue;
            }

            var mini = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(2),
                BorderBrush = _theme.Stroke,
                BorderThickness = new Thickness(0.5),
                Background = _theme.Surface,
                ClipToBounds = true,
            };
            if (window.Image is { } image)
            {
                // Fill and crop (from the top left, where title bars are), never stretch: the window may have changed shape
                // since its picture was taken.
                var picture = new Image { Source = Images.ToBitmap(image), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                mini.Child = picture;
            }
            else if (Images.FromIcon(window.Icon) is { } icon)
            {
                double size = Math.Min(20, Math.Min(w, h) * 0.6);
                mini.Child = new Image { Source = icon, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }

            SetLeft(mini, r.Left * scale);
            SetTop(mini, r.Top * scale);
            canvas.Children.Add(mini);
        }

        // Drawn once into a bitmap at its full (magnified) size, in device pixels. Without this, every frame a card grows
        // or shrinks re-renders its wallpaper and window pictures at the new scale, resampling each with high-quality
        // scaling (costly on the CPU); with it, the GPU just scales the one finished picture.
        canvas.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).PixelsPerDip) { EnableClearType = false };
        RenderOptions.SetBitmapScalingMode(canvas, BitmapScalingMode.Linear);
        return canvas;
    }

    /// <summary>Windows 11 style close button: a dark translucent circle that turns red on hover.</summary>
    private Border CloseButton()
    {
        var button = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = ButtonBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 0),
            Opacity = 0,
            Cursor = Cursors.Hand,
            ToolTip = _text.Remove,
            Child = Icons.Draw(Icons.Close, 12, Brushes.White, 1.4),
        };
        AutomationProperties.SetName(button, _text.Remove);
        button.MouseEnter += (_, _) => button.Background = CloseHoverBrush;
        button.MouseLeave += (_, _) => button.Background = ButtonBrush;
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return button;
    }

    /// <summary>A round arrow at one end of the strip that pages the row when there is more beyond that end.</summary>
    /// <param name="chevron">The chevron icon.</param>
    /// <param name="direction">-1 to page toward the start, 1 toward the end.</param>
    private Border Arrow(Geometry chevron, int direction)
    {
        string name = direction < 0 ? _text.ScrollLeft : _text.ScrollRight;
        var arrow = new Border
        {
            Width = ArrowSize,
            Height = ArrowSize,
            CornerRadius = new CornerRadius(ArrowSize / 2),
            Background = ButtonBrush,
            BorderBrush = _theme.Stroke,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Opacity = 0,
            IsHitTestVisible = false,
            ToolTip = name,
            Child = Icons.Draw(chevron, 14, Brushes.White, 1.6),
        };
        AutomationProperties.SetName(arrow, name);
        SetZIndex(arrow, 20);
        arrow.MouseEnter += (_, _) => arrow.Background = _theme.AccentBrush;
        arrow.MouseLeave += (_, _) => arrow.Background = ButtonBrush;
        arrow.MouseLeftButtonDown += (_, e) => e.Handled = true;
        arrow.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;

            // A page: everything visible but the last card, so one card stays in sight for context.
            double page = Math.Max(_cardWidth + _gap, RowViewport - (2 * SideMargin) - (_cardWidth + _gap));
            double basis = _scrollStart >= 0 ? _scrollTo : _scroll;
            ScrollTo(basis + (direction * page), animate: true);
        };
        return arrow;
    }

    private Border MonitorBadge(MonitorId monitor)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Icons.Draw(Icons.Monitor, 12, Brushes.White, 1.1));
        content.Children.Add(new TextBlock { Text = LabelOf(monitor), FontFamily = Theme.TextFont, FontSize = 10.5, Foreground = Brushes.White, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            Child = content,
            Background = BadgeBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            ToolTip = string.Format(CultureInfo.CurrentCulture, _text.ShownOn, LabelOf(monitor)),
        };
    }

    private string LabelOf(MonitorId monitor) => _state?.Monitors.FirstOrDefault(m => m.Id == monitor)?.Label ?? string.Empty;

    private static double MeasureWidth(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    // ------------------------------------------------------------------ layout and animation

    /// <summary>Where the cards go: their row's width, whether it runs past the monitor, and each card's slot.</summary>
    private void UpdateRow()
    {
        int n = RowCount;
        double viewport = RowViewport;
        if (_holeIndex > n)
        {
            _holeIndex = -1;
        }

        double presence = HolePresence;
        double hole = presence * (_cardWidth + _gap);
        double cardsWidth = (n * _cardWidth) + (Math.Max(0, n - 1) * _gap) + hole;
        _cardRow = StripLayout.RowWidth(cardsWidth, SideMargin);
        _cardsOverflow = _cardRow > viewport + 0.5;
        _cardOrigin = _cardsOverflow ? SideMargin : RowStart(cardsWidth, viewport);
        int slots = _holeIndex >= 0 ? n + 1 : n;
        if (_resting.Length != slots)
        {
            _resting = new StripSlot[slots];
        }

        for (int i = 0; i < n; i++)
        {
            _items[i].Slot = _cardOrigin + (i * (_cardWidth + _gap)) + (_holeIndex >= 0 && i >= _holeIndex ? hole : 0);
            _resting[RestingIndex(i)] = new StripSlot(_items[i].Slot, _cardWidth);
        }

        if (_holeIndex >= 0)
        {
            // Its gap shrinks with it: after it, or (the last card's stand-in) before it.
            double left = _holeIndex < n
                ? _cardOrigin + (_holeIndex * (_cardWidth + _gap))
                : _cardOrigin + (n * (_cardWidth + _gap)) - _gap + (presence * _gap);
            _resting[_holeIndex] = new StripSlot(left, presence * _cardWidth);
        }
    }

    /// <summary>
    /// Where a row that fits starts: as near the middle of the monitor as it can be while leaving the + clear (centered on
    /// the monitor when it is short enough). Magnified rows are centered in the room left of the +, so the room kept for
    /// growth is the same on both sides; a size change between the two moves the row smoothly from one to the other.
    /// </summary>
    private double RowStart(double rowWidth, double viewport)
    {
        double inView = (viewport - rowWidth) / 2;
        double onMonitor = Math.Max(inView, Math.Min((_width - rowWidth) / 2, viewport - SideMargin - rowWidth));
        return Lerp(inView, onMonitor, CenterWeight);
    }

    /// <summary>Places every item for the current expansion progress and scroll: names morph into cards.</summary>
    private void Layout()
    {
        if (_items.Count == 0)
        {
            return;
        }

        double p = _progress;
        double eased = 1 - Math.Pow(1 - p, 3);
        double pixel = 1 / VisualTreeHelper.GetDpi(this).PixelsPerDip; // One device pixel, in DIPs.
        UpdateRow();
        double viewport = RowViewport;
        int n = RowCount;
        _scroll = StripLayout.ClampScroll(_scroll, _cardRow, viewport);

        // The names row: shortened to fit (FitPills); if it still runs past the monitor, it is scrolled to keep this
        // monitor's desktop in the middle. It is only seen until the pointer reaches the strip, so it never scrolls by hand.
        double pillsWidth = _items.Take(n).Sum(i => i.PillWidth) + (PillGap * Math.Max(0, n - 1));
        double pillRow = StripLayout.RowWidth(pillsWidth, SideMargin);
        bool pillsOverflow = pillRow > viewport + 0.5;
        double pillX = pillsOverflow ? SideMargin : RowStart(pillsWidth, viewport);
        double pillScroll = 0;
        if (pillsOverflow && _items.FindIndex(i => i.Here) is var here and >= 0)
        {
            double left = pillX + _items.Take(here).Sum(i => i.PillWidth + PillGap);
            pillScroll = StripLayout.ScrollToCenter(left, _items[here].PillWidth, viewport, pillRow);
        }

        // Cards near the pointer grow (Dock-style), hanging from the top; the strip keeps room for the largest.
        // Mid-way through a size change, the pointed-at card's size moves smoothly from the old step's to the new one's.
        double magnification = 1 + ((ShownMagnification - 1) * _amount);
        var grown = !_cardsOverflow && magnification > 1.001
            ? StripLayout.Magnify(_resting, _cardWidth + _gap, magnification, MagnifyRadius, _focusX, SideMargin, viewport - SideMargin)
            : null;
        double aspect = _cardWidth / Math.Max(1, _cardHeight);
        Rect Card(int restingIndex) => grown is null
            ? new Rect(_resting[restingIndex].Left - _scroll, TopPadding, _resting[restingIndex].Width, _resting[restingIndex].Width / aspect)
            : new Rect(grown[restingIndex].Left, TopPadding, grown[restingIndex].Width, grown[restingIndex].Width / aspect);

        // Mid-expansion each name moves from its place in the names row to its card's place in the cards row.
        for (int i = 0; i < n; i++)
        {
            var item = _items[i];
            var collapsed = new Rect(pillX - pillScroll, TopPadding, item.PillWidth, PillHeight);
            pillX += item.PillWidth + PillGap;
            Place(item, collapsed, Card(RestingIndex(i)), p, eased, pixel);
        }

        // A removed desktop's card fades out on its stand-in, shrinking with it.
        if (_holeIndex >= 0 && _holeGhost is { } ghost)
        {
            var r = Fit(ghost, Card(_holeIndex), pixel);
            ghost.Clip.Rect = new Rect(0, 0, r.Width, r.Height);
        }

        // + stays put at the right end, whatever the number of desktops or the scroll: a round button beside the names
        // while collapsed, then a larger one level with the top of the cards (as macOS puts it in the top-right corner).
        if (_addItem is { } add)
        {
            double center = _width - AddInset - (AddSize / 2);
            var collapsed = new Rect(center - (PillHeight / 2), TopPadding, PillHeight, PillHeight);
            var expanded = new Rect(center - (AddSize / 2), TopPadding, AddSize, AddSize);
            var r = Lerp(collapsed, expanded, eased);
            SetLeft(add.Container, r.X);
            SetTop(add.Container, r.Y);
            add.Container.Width = r.Width;
            add.Container.Height = r.Height;
            add.Container.CornerRadius = new CornerRadius(r.Width / 2);
            add.Clip.Rect = new Rect(0, 0, r.Width, r.Height);
            add.Clip.RadiusX = add.Clip.RadiusY = r.Width / 2;
            add.LabelHost.Opacity = 0;
            add.LabelHost.IsHitTestVisible = false;
        }

        Height = Lerp(CollapsedHeight, ExpandedHeight, eased);

        // Edges with more beyond them fade out, and (once expanded) get an arrow.
        double pillMax = StripLayout.MaxScroll(pillRow, viewport);
        double cardMax = StripLayout.MaxScroll(_cardRow, viewport);
        double fadeLeft = Lerp(pillScroll > 0.5 ? 1 : 0, _scroll > 0.5 ? 1 : 0, eased);
        double fadeRight = Lerp(pillScroll < pillMax - 0.5 ? 1 : 0, _scroll < cardMax - 0.5 ? 1 : 0, eased);
        SetFade(fadeLeft, fadeRight);
        SetArrows(IsExpanded && _scroll > 0.5, IsExpanded && _scroll < cardMax - 0.5);
        double arrowTop = Lerp(TopPadding + (PillHeight / 2), TopPadding + (_cardHeight / 2), eased) - (ArrowSize / 2);
        SetLeft(_arrowLeft, ArrowInset);
        SetLeft(_arrowRight, viewport - ArrowInset - ArrowSize);
        SetTop(_arrowLeft, arrowTop);
        SetTop(_arrowRight, arrowTop);
    }

    /// <summary>
    /// Puts a card at a place: its edges (the outline and the clip) on whole device pixels, and its picture at that
    /// whole-pixel corner, sized by the card's exact width rounded to whole pixels. Rounding the edges keeps the outline
    /// sharp; but with both edges rounded, a card sliding along at (nearly) one size is a pixel wider one frame and
    /// narrower the next as one edge and then the other crosses a pixel. A picture filling the rounded card was scaled
    /// anew each time, and flickered (overview-ux.md §7). Sized this way, it changes size only when the card's size
    /// changes by a pixel, never back and forth, and in between it moves by whole pixels, unchanged.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="exact">Its place, in DIPs.</param>
    /// <param name="pixel">One device pixel, in DIPs.</param>
    /// <returns>The card's place on whole device pixels.</returns>
    private static Rect Fit(Item item, Rect exact, double pixel)
    {
        var r = Snap(exact, pixel);
        SetLeft(item.Container, r.X);
        SetTop(item.Container, r.Y);
        item.Container.Width = r.Width;
        item.Container.Height = r.Height;
        if (exact.Width <= 0 || exact.Height <= 0)
        {
            item.Preview.Width = r.Width;
            item.Preview.Height = r.Height;
            return r;
        }

        // Whole pixels wide, with the card's own shape. The rounded edges can lie up to a pixel beyond the exact ones, and
        // the outline is faint: the picture runs on past the card's right and bottom by a few pixels (cut off by its
        // clip), so it always covers the card and no strip of the card's background ever shows at an edge.
        double tall = exact.Height / exact.Width;
        double overhang = Math.Ceiling(Math.Max(1.5, 0.5 + (1 / tall))) * pixel;
        double width = (Math.Round(exact.Width / pixel) * pixel) + overhang;
        item.Preview.Width = width;
        item.Preview.Height = width * tall;
        return r;
    }

    /// <summary>
    /// Puts an item between its collapsed (name) and expanded (card) places for the expansion progress. The card's edges
    /// land on whole device pixels: a thin outline that falls between pixels is drawn as a fainter, wider line, so a card
    /// that moves or grows by fractions of a pixel each frame would shimmer along its edges.
    /// </summary>
    private static void Place(Item item, Rect collapsed, Rect expanded, double p, double eased, double pixel)
    {
        var r = Fit(item, Lerp(collapsed, expanded, eased), pixel);
        double radius = Lerp(PillHeight / 2, 8, eased);
        item.Container.CornerRadius = new CornerRadius(radius);
        item.Clip.Rect = new Rect(0, 0, r.Width, r.Height);
        item.Clip.RadiusX = item.Clip.RadiusY = radius;

        // The name fades out quickly as the card's picture fades in, so they never muddle together. What can't be seen is
        // taken out of layout too: an invisible name would still be laid out (its text formatted) every frame.
        item.Pill.Opacity = Math.Clamp(1 - (p * 2.5), 0, 1);
        item.Preview.Opacity = Math.Clamp((p * 1.6) - 0.3, 0, 1);
        item.Overlay.Opacity = Math.Clamp((p * 2) - 1, 0, 1);
        item.Pill.Visibility = item.Pill.Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
        item.Preview.Visibility = item.Preview.Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
        item.Overlay.Visibility = item.Overlay.Opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
        item.Ring.CornerRadius = new CornerRadius(radius);

        // A hidden name (while cards magnify, all but the pointed-at card's) is left where it is: it is placed again
        // before it shows.
        if (!ApplyLabelOpacity(item, p))
        {
            return;
        }

        // The name under the card. Text is formatted again whenever the width it is given changes, which for a growing
        // card would be every frame; so a name that fits keeps its own width and is just centered under the card (moving
        // it costs nothing), and only a name too long for its card gets the card's width, to be shortened.
        var label = Snap(new Rect(expanded.X, 0, expanded.Width, 0), pixel);
        double labelLeft = label.X;
        double labelWidth = label.Width;
        if (item.LabelHost.Child == item.Label)
        {
            if (double.IsNaN(item.LabelNatural))
            {
                item.Label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                item.LabelNatural = Math.Ceiling(item.Label.DesiredSize.Width / pixel) * pixel;
            }

            if (item.LabelNatural <= label.Width)
            {
                labelWidth = item.LabelNatural;
                labelLeft = Math.Round((label.X + ((label.Width - labelWidth) / 2)) / pixel) * pixel;
            }
        }

        SetLeft(item.LabelHost, labelLeft);
        SetTop(item.LabelHost, expanded.Bottom + LabelGap + ((1 - eased) * -8));
        item.LabelHost.Width = labelWidth;
        item.LabelHost.IsHitTestVisible = p >= 1;
    }

    /// <summary>Shows a card's name as far as the expansion and the name's own fade allow.</summary>
    /// <returns>Whether the name can be seen (and so needs placing).</returns>
    private static bool ApplyLabelOpacity(Item item, double progress)
    {
        double opacity = Math.Clamp((progress * 2) - 1, 0, 1) * item.LabelAlpha;
        item.LabelHost.Opacity = opacity;
        item.LabelHost.Visibility = opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
        return opacity > 0;
    }

    /// <summary>
    /// Fades names in and out: when cards magnify, only the pointed-at card's name shows (and a name being edited), and
    /// it shows only after <see cref="LabelDelayMs"/>, once its card has about stopped growing; with few desktops (no
    /// magnification) every name shows.
    /// </summary>
    /// <param name="now">The frame's time stamp.</param>
    /// <param name="appeared">Set when a hidden name starts to show, so it must be placed.</param>
    /// <returns>Whether a name is still waiting or fading.</returns>
    private bool UpdateLabels(long now, out bool appeared)
    {
        appeared = false;
        double dt = _lastLabelTick == 0 ? _frameSeconds : Math.Min(0.05, Stopwatch.GetElapsedTime(_lastLabelTick, now).TotalSeconds);
        bool pointing = _amountTarget > 0;
        bool busy = false;
        for (int i = 0; i < RowCount; i++)
        {
            var item = _items[i];
            bool editing = item.LabelHost.Child != item.Label;
            bool wanted = editing || !Magnifies || (pointing && i == _focusIndex);
            if (wanted != item.LabelWanted)
            {
                item.LabelWanted = wanted;
                item.LabelShowAt = now + (long)(LabelDelayMs / 1000 * Stopwatch.Frequency);
            }

            double alpha = item.LabelAlpha;
            if (editing)
            {
                alpha = 1;
            }
            else if (!wanted)
            {
                alpha = Math.Max(0, alpha - (dt * 1000 / LabelFadeOutMs));
            }
            else if (now >= item.LabelShowAt)
            {
                alpha = Math.Min(1, alpha + (dt * 1000 / LabelFadeInMs));
            }

            if (alpha != item.LabelAlpha)
            {
                appeared |= item.LabelAlpha <= 0;
                item.LabelAlpha = alpha;
                ApplyLabelOpacity(item, _progress);
            }

            busy |= wanted ? alpha < 1 : alpha > 0;
        }

        _lastLabelTick = busy ? now : 0;
        return busy;
    }

    /// <summary>Fades the track's edges: 1 hides what passes under that edge, 0 leaves it as is.</summary>
    private void SetFade(double left, double right)
    {
        double viewport = RowViewport;
        _track.Width = viewport;
        _track.Height = Height;

        // A mask costs an extra drawing pass, so it is only there while an edge is faded.
        bool faded = left > 0.001 || right > 0.001;
        _track.OpacityMask = faded ? _fade : null;
        if (!faded)
        {
            return;
        }

        _fade.StartPoint = new Point(0, 0);
        _fade.EndPoint = new Point(Math.Max(1, viewport), 0);
        double inner = Math.Clamp(EdgeFade / Math.Max(1, viewport), 0, 0.5);
        _fade.GradientStops[0].Color = Color.FromScRgb((float)(1 - left), 0, 0, 0);
        _fade.GradientStops[1].Offset = inner;
        _fade.GradientStops[2].Offset = 1 - inner;
        _fade.GradientStops[3].Color = Color.FromScRgb((float)(1 - right), 0, 0, 0);
    }

    private void SetArrows(bool left, bool right)
    {
        Show(_arrowLeft, left, ref _showLeft);
        Show(_arrowRight, right, ref _showRight);

        static void Show(Border arrow, bool show, ref bool shown)
        {
            if (show == shown)
            {
                return;
            }

            shown = show;
            arrow.IsHitTestVisible = show;
            arrow.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 120 : 0)));
        }
    }

    /// <summary>Scrolls the expanded row, clamped to its ends.</summary>
    private void ScrollTo(double offset, bool animate)
    {
        UpdateRow();
        double target = StripLayout.ClampScroll(offset, _cardRow, RowViewport);
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            _scrollStart = -1;
            _scroll = target;
            Layout();
            return;
        }

        if (Math.Abs(target - (_scrollStart >= 0 ? _scrollTo : _scroll)) < 0.5)
        {
            return;
        }

        _scrollFrom = _scroll;
        _scrollTo = target;
        _scrollStart = 0;
        EnsureRendering();
    }

    /// <summary>Scrolls as little as needed to show an item fully, clear of the faded edges.</summary>
    private void ScrollIntoView(int index, bool animate)
    {
        if (index < 0 || index >= RowCount || !IsExpanded)
        {
            return; // + is pinned: always in view.
        }

        UpdateRow();
        if (!_cardsOverflow)
        {
            return;
        }

        double basis = _scrollStart >= 0 ? _scrollTo : _scroll;
        ScrollTo(StripLayout.ScrollToShow(basis, _items[index].Slot, _cardWidth, RowViewport, _cardRow, SideMargin), animate);
    }

    /// <summary>Magnifies the cards nearest a point along the strip (the pointer, a dragged window or the selection).</summary>
    private void SetFocus(double x)
    {
        if (!Magnifies)
        {
            return;
        }

        if (_amount <= 0.001 && _amountTarget <= 0)
        {
            _focusX = x; // Grow in where the pointer is, rather than sweeping over from the last place.
            _focusVelocity = 0;
        }

        AimFocus(x);
        AimAmount(1);
        EnsureRendering();
    }

    /// <summary>Moves magnification's center toward a new place, starting fast and easing out.</summary>
    private void AimFocus(double x)
    {
        if (x != _focusTarget)
        {
            _focusVelocity = Spring.EaseOut(_focusX, _focusVelocity, x, FocusFrequency);
            _focusTarget = x;
        }
    }

    /// <summary>Grows magnification in (1) or settles it back (0), starting fast and easing out.</summary>
    private void AimAmount(double amount)
    {
        if (amount != _amountTarget)
        {
            _amountVelocity = Spring.EaseOut(_amount, _amountVelocity, amount, AmountFrequency);
            _amountTarget = amount;
        }
    }

    /// <summary>
    /// Magnifies the card under a pointer. Magnification stays centered on that card while the pointer is anywhere on
    /// it as magnified (its close button in a corner included), so the card holds still under the pointer; it moves on
    /// only when the pointer leaves it, to the card whose resting place is under the pointer (which, magnified, is
    /// under the pointer too, so it never flips back).
    /// </summary>
    private void FocusAt(double x)
    {
        _pointerX = x;
        if (!Magnifies || RowCount == 0)
        {
            return;
        }

        if (x >= RowViewport - (SideMargin / 2))
        {
            ReleaseFocus(); // Over the +: the cards settle, so + reads as its own thing.
            return;
        }

        if (_holeIndex >= 0 && _amountTarget > 0 && Math.Abs(x - _holdX) < 8)
        {
            // A desktop was just removed under the pointer: magnification holds still while the row closes up, so the
            // next card slides under the pointer and grows there (re-centering on a card now would swing it aside first).
            return;
        }

        UpdateRow();
        if (_focusIndex >= 0 && _focusIndex < RowCount && _amountTarget > 0)
        {
            var held = StripLayout.Magnify(_resting, _cardWidth + _gap, ShownMagnification, MagnifyRadius, RestingCenter(_focusIndex), SideMargin, RowViewport - SideMargin)[RestingIndex(_focusIndex)];
            if (x >= held.Left - (_gap / 2) && x <= held.Right + (_gap / 2))
            {
                return;
            }
        }

        // The card whose resting place (with half the gap on each side) is under the pointer.
        int index = 0;
        while (index + 1 < RowCount && _items[index + 1].Slot - (_gap / 2) <= x)
        {
            index++;
        }

        FocusOn(index);
    }

    private double RestingCenter(int index) => _items[index].Slot - _scroll + (_cardWidth / 2);

    /// <summary>Magnifies around an item, by its resting place.</summary>
    private void FocusOn(int index)
    {
        if (index >= 0 && index < RowCount && IsExpanded)
        {
            UpdateRow();
            _focusIndex = index;
            SetFocus(RestingCenter(index));
        }
    }

    /// <summary>Lets the cards settle back to rest, unless the keyboard selection holds the magnification.</summary>
    private void ReleaseFocus()
    {
        if (_keyboardFocus && _selected >= 0 && _selected < RowCount)
        {
            FocusOn(_selected);
            return;
        }

        _keyboardFocus = false;
        _focusIndex = -1;
        if (_amountTarget != 0)
        {
            AimAmount(0);
            EnsureRendering();
        }
    }

    private void StopScroll()
    {
        _scrollStart = -1;
        SetEdgeSpeed(0);
    }

    private void SetEdgeSpeed(double speed)
    {
        if (!_cardsOverflow)
        {
            speed = 0;
        }

        if (speed != 0 && _edgeSpeed == 0)
        {
            _lastTick = 0; // Timed from the next frame.
        }

        _edgeSpeed = speed;
        if (speed != 0)
        {
            _scrollStart = -1; // The drag takes over from any wheel or arrow scroll.
            EnsureRendering();
        }
    }

    private void EnsureRendering()
    {
        if (!_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    /// <summary>
    /// Moves a 0-to-1 progress one frame along the size-change ease (an ease-out spring started by
    /// <see cref="Spring.EaseOut"/>).
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="velocity">Its velocity, per second.</param>
    /// <param name="lastTick">When it last moved (0: this is its first frame).</param>
    /// <param name="now">The frame's time stamp.</param>
    /// <param name="firstStep">How far in time the first frame moves it, in seconds (one frame).</param>
    /// <returns>Whether it is still under way.</returns>
    private static bool Ease(ref double progress, ref double velocity, ref long lastTick, long now, double firstStep)
    {
        double dt = lastTick == 0 ? firstStep : Math.Min(0.05, Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds);
        lastTick = now;
        (progress, velocity) = Spring.Step(progress, velocity, 1, SizeFrequency, 1, dt);
        if (progress >= 1 || Spring.IsSettled(progress, velocity, 1, 0.001))
        {
            (progress, velocity, lastTick) = (1, 0, 0);
            return false;
        }

        return true;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // Everything moves by the time the frame is drawn for, as WPF's own animations do. The time this handler happens to
        // run varies by several milliseconds from frame to frame (most of all in the first frames after a pause, when a
        // glide is fastest), and moving by it put uneven steps between evenly shown frames: a judder.
        long now;
        if (e is RenderingEventArgs { RenderingTime: var time })
        {
            if (time == _lastRenderingTime)
            {
                return; // Raised again for the same frame.
            }

            _lastRenderingTime = time;
            now = Math.Max(1, (long)(time.TotalSeconds * Stopwatch.Frequency));
        }
        else
        {
            now = Stopwatch.GetTimestamp();
        }

        if (_lastFrame != 0 && Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds is var frame and > 0.003 and < 0.035)
        {
            _frameSeconds = frame; // The display's frame time, as last seen while animating.
        }

        _lastFrame = now;
        bool busy = false;
        bool layout = false;

        if (_progressStart >= 0)
        {
            if (_progressStart == 0)
            {
                _progressStart = now; // Timed from the first frame drawn.
            }

            double t = Math.Clamp(Stopwatch.GetElapsedTime(_progressStart, now).TotalMilliseconds / ExpandMs, 0, 1);
            _progress = Lerp(_progressFrom, _progressTo, t);
            if (t >= 1)
            {
                _progressStart = -1;
            }
            else
            {
                busy = true;
            }

            layout = true;
        }

        if (_scrollStart >= 0)
        {
            if (_scrollStart == 0)
            {
                _scrollStart = now;
            }

            double t = Math.Clamp(Stopwatch.GetElapsedTime(_scrollStart, now).TotalMilliseconds / ScrollMs, 0, 1);
            _scroll = Lerp(_scrollFrom, _scrollTo, 1 - Math.Pow(1 - t, 3));
            if (t >= 1)
            {
                _scrollStart = -1;
            }
            else
            {
                busy = true;
            }

            layout = true;
        }

        bool reshaping = false;
        if (_sizeProgress < 1)
        {
            // Cards move to another size step (a desktop was added or removed).
            if (!Ease(ref _sizeProgress, ref _sizeVelocity, ref _lastSizeTick, now, _frameSeconds)
                && _items.Any(i => i.Desktop is not null && Math.Abs(i.PreviewSize - (_fitWidth * _magnification)) >= 0.5))
            {
                RebuildWhenIdle(); // Cards kept through the change have pictures drawn for the old size: redraw them, now that nothing moves.
            }

            _cardWidth = Lerp(_sizeFrom.Width, _sizeTo.Width, _sizeProgress);
            _gap = Lerp(_sizeFrom.Gap, _sizeTo.Gap, _sizeProgress);
            _cardHeight = _cardWidth / _aspect;
            reshaping = true;
        }

        if (_holeIndex >= 0)
        {
            // The space a removed desktop's card left closes.
            if (!Ease(ref _holeProgress, ref _holeVelocity, ref _lastHoleTick, now, _frameSeconds))
            {
                _holeIndex = -1;
                _holeGhost = null;
                RefocusAfterRemoval();
            }

            reshaping = true;
        }

        if (reshaping)
        {
            busy = true;
            layout = true;
            if (_holeIndex < 0 && _focusIndex >= 0 && _focusIndex < RowCount && _amountTarget > 0)
            {
                // Magnification stays on its card as the row resizes or closes up under it.
                UpdateRow();
                AimFocus(RestingCenter(_focusIndex));
            }
        }

        bool focusMoving = !Spring.IsSettled(_focusX, _focusVelocity, _focusTarget, FocusSettle);
        bool amountMoving = !Spring.IsSettled(_amount, _amountVelocity, _amountTarget, AmountSettle);
        if (focusMoving || amountMoving)
        {
            // Magnification rides springs: it glides from card to card and grows in or settles back, and a new target
            // bends the motion under way rather than restarting it.
            double dt = _lastMagnifyTick == 0 ? _frameSeconds : Math.Min(0.05, Stopwatch.GetElapsedTime(_lastMagnifyTick, now).TotalSeconds);
            _lastMagnifyTick = now;
            (_focusX, _focusVelocity) = Spring.Step(_focusX, _focusVelocity, _focusTarget, FocusFrequency, 1, dt);
            (_amount, _amountVelocity) = Spring.Step(_amount, _amountVelocity, _amountTarget, AmountFrequency, 1, dt);
            _amount = Math.Clamp(_amount, 0, 1);
            if (Spring.IsSettled(_focusX, _focusVelocity, _focusTarget, FocusSettle))
            {
                (_focusX, _focusVelocity) = (_focusTarget, 0);
            }

            if (Spring.IsSettled(_amount, _amountVelocity, _amountTarget, AmountSettle))
            {
                (_amount, _amountVelocity) = (_amountTarget, 0);
            }

            busy = true;
            layout |= Magnifies;
        }
        else
        {
            _lastMagnifyTick = 0;
        }

        if (_edgeSpeed != 0)
        {
            // Edge scrolling while a window or card is dragged near an end of the row.
            double dt = _lastTick == 0 ? 0 : Math.Min(0.05, Stopwatch.GetElapsedTime(_lastTick, now).TotalSeconds);
            _lastTick = now;
            double next = StripLayout.ClampScroll(_scroll + (_edgeSpeed * dt), _cardRow, RowViewport);
            bool moved = Math.Abs(next - _scroll) > 0.01;
            _scroll = next;
            busy |= moved || dt == 0;
            layout |= moved;
        }

        if (UpdateLabels(now, out bool appeared))
        {
            busy = true;
        }

        if (layout || appeared)
        {
            Layout();
            if (_reordering)
            {
                FollowPointer(); // The dragged card stays under the pointer as the row moves under it.
            }
            else if (_dragPoint is { } point)
            {
                Highlight(HitTest(point)); // So does the highlight of the card under a dragged window.
            }
        }

        foreach (var item in _items)
        {
            if (item.ShiftStart < 0)
            {
                continue;
            }

            if (item.ShiftStart == 0)
            {
                item.ShiftStart = now;
            }

            double t = Math.Clamp(Stopwatch.GetElapsedTime(item.ShiftStart, now).TotalMilliseconds / ShiftMs, 0, 1);
            item.Shift.X = Lerp(item.ShiftFrom, item.ShiftTo, 1 - Math.Pow(1 - t, 3));
            if (t >= 1)
            {
                item.ShiftStart = -1;
            }
            else
            {
                busy = true;
            }
        }

        if (!busy)
        {
            CompositionTarget.Rendering -= OnRendering;
            _rendering = false;
            _lastFrame = 0;
        }
    }

    // ------------------------------------------------------------------ hover, selection and highlight

    private void SetHover(Item item, bool hover)
    {
        item.Hover = hover;
        if (item.Remove is { } remove)
        {
            remove.BeginAnimation(OpacityProperty, new DoubleAnimation(hover && IsExpanded ? 1 : 0, TimeSpan.FromMilliseconds(120)));
        }

        if (!_reordering)
        {
            AnimateScale(item, hover && IsExpanded && (!Magnifies || item.Target.IsAdd) ? 1.04 : 1); // Magnified cards already grow.
        }

        Restyle();
    }

    private static void AnimateScale(Item item, double scale)
    {
        var animation = new DoubleAnimation(scale, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 120 : 0))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        item.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        item.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <summary>Applies colors for shown/hover/highlight/selection.</summary>
    private void Restyle()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            bool marked = _highlight == item.Target || i == _selected;
            if (item.Target.IsAdd)
            {
                StyleAdd(item, marked);
                continue;
            }

            item.Container.Background = item.Here ? _theme.AccentBrush : item.Hover || marked ? _theme.SurfaceHover : _theme.Surface;
            item.Ring.BorderBrush = item.Here || marked ? _theme.AccentBrush : _theme.Stroke;
            item.Ring.BorderThickness = new Thickness(item.Here || marked ? 2 : 1);
            var foreground = item.Here ? _theme.OnAccent : _theme.Text;
            if (item.Pill is TextBlock glyph)
            {
                glyph.Foreground = foreground;
            }
            else if (item.Pill is Panel panel)
            {
                foreach (var text in panel.Children.OfType<TextBlock>())
                {
                    text.Foreground = foreground;
                }

                foreach (var icon in panel.Children.OfType<Shapes.Path>())
                {
                    icon.Stroke = foreground;
                }
            }

            if (_highlight == item.Target && !_reordering && (!Magnifies || item.Target.IsAdd))
            {
                AnimateScale(item, 1.06);
            }
            else if (!item.Hover && !_reordering)
            {
                AnimateScale(item, 1);
            }
        }
    }

    /// <summary>
    /// + is glass rather than a card: a faint tint of the text color with a fine ring, so it sits lightly on any wallpaper
    /// in light or dark mode. Pointing at it brightens the glass and the ring and grows it a little; selecting it with the
    /// keyboard or dragging a window over it gives it the accent outline cards get. At the limit it stays faint.
    /// </summary>
    private void StyleAdd(Item item, bool marked)
    {
        bool enabled = _state?.CanAddDesktop ?? false;
        bool lit = (item.Hover || marked) && enabled;
        item.Container.Background = Tint(lit ? 0.2 : 0.1);
        item.Container.BorderBrush = marked && enabled ? _theme.AccentBrush : Tint(lit ? 0.55 : 0.3);
        item.Container.BorderThickness = new Thickness(marked && enabled ? 2 : 1);
        if (item.Pill is Shapes.Shape glyph)
        {
            glyph.Stroke = _theme.Text;
        }

        if (_reordering)
        {
            return;
        }

        AnimateScale(item, !IsExpanded ? 1 : _highlight == item.Target ? 1.12 : item.Hover && enabled ? 1.08 : 1);
    }

    private SolidColorBrush Tint(double alpha)
    {
        var color = _theme.Text.Color;
        return Frozen(Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B));
    }

    // ------------------------------------------------------------------ clicking and reordering (macOS: drag a card sideways)

    private void OnItemMove(Item item, MouseEventArgs e)
    {
        if (_pressed != item || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (!_reordering)
        {
            bool canReorder = !item.Target.IsAdd && IsExpanded && _progressStart < 0 && !IsRenaming;
            if (!canReorder || Math.Abs(position.X - _pressPoint.X) < DragThreshold)
            {
                return;
            }

            _reordering = true;
            _insertIndex = _items.IndexOf(item);
            // Cards settle to their resting size while one is dragged, so slots stay put; the same spot of the card stays
            // under the pointer.
            _grabOffset = _grabFraction * _cardWidth;
            _keyboardFocus = false;
            AimAmount(0);
            EnsureRendering();
            SetZIndex(item.Container, 10);
            SetZIndex(item.LabelHost, 10);
            AnimateScale(item, 1.08);
            item.Remove?.BeginAnimation(OpacityProperty, null);
            if (item.Remove is not null)
            {
                item.Remove.Opacity = 0;
            }
        }

        // Near either end of a row that runs past the monitor, the row scrolls under the card.
        _reorderX = position.X;
        SetEdgeSpeed(StripLayout.EdgeScrollSpeed(position.X, RowViewport, EdgeZone, MaxEdgeSpeed));
        FollowPointer();
    }

    /// <summary>While reordering: the card follows the pointer; the others slide aside to show where it will land.</summary>
    private void FollowPointer()
    {
        if (_pressed is not { } item)
        {
            return;
        }

        int desktops = _items.Count(i => !i.Target.IsAdd);
        double pitch = _cardWidth + _gap;
        double left = _reorderX + _scroll - _grabOffset; // In row coordinates, like the slots.
        item.ShiftStart = -1;
        item.Shift.X = left - item.Slot;

        int index = Math.Clamp((int)Math.Round((left - _cardOrigin) / pitch), 0, desktops - 1);
        if (index != _insertIndex)
        {
            _insertIndex = index;
            int from = _items.IndexOf(item);
            for (int i = 0; i < desktops; i++)
            {
                if (_items[i] == item)
                {
                    continue;
                }

                int slot = i;
                if (from < index && i > from && i <= index)
                {
                    slot = i - 1;
                }
                else if (index < from && i >= index && i < from)
                {
                    slot = i + 1;
                }

                SlideTo(_items[i], (slot - i) * pitch);
            }
        }
    }

    private void OnItemRelease(Item item)
    {
        bool wasPressed = _pressed == item;
        bool wasReordering = _reordering;
        if (wasReordering)
        {
            EndReorder(commit: true);
        }

        _pressed = null;
        item.Container.ReleaseMouseCapture();
        if (!wasPressed || wasReordering)
        {
            return;
        }

        if (item.Target.IsAdd)
        {
            AddClicked?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            DesktopClicked?.Invoke(this, item.Target.Desktop);
        }
    }

    private void EndReorder(bool commit)
    {
        if (_pressed is not { } item)
        {
            _reordering = false;
            return;
        }

        int from = _items.IndexOf(item);
        int to = _insertIndex;
        _reordering = false;
        SetEdgeSpeed(0);
        SetZIndex(item.Container, 0);
        SetZIndex(item.LabelHost, 0);
        AnimateScale(item, item.Hover && !Magnifies ? 1.04 : 1);

        if (commit && to != from && item.Desktop is { } desktop)
        {
            // Land in the new slot, then let the model's update rebuild the strip in the new order.
            SlideTo(item, (to - from) * (_cardWidth + _gap));
            _pendingRebuild = false;
            DesktopMoved?.Invoke(this, (desktop.Id, to + 1));
            return;
        }

        foreach (var other in _items)
        {
            SlideTo(other, 0);
        }

        if (_pendingRebuild)
        {
            Rebuild();
        }
    }

    private void SlideTo(Item item, double x)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            item.Shift.X = x;
            return;
        }

        item.ShiftFrom = item.Shift.X;
        item.ShiftTo = x;
        item.ShiftStart = 0;
        EnsureRendering();
    }

    /// <summary>One desktop (or the <c>+</c>) in the strip: a container that morphs from a name pill into a card.</summary>
    private sealed class Item(
        StripTarget target,
        OverviewDesktop? desktop,
        Border container,
        RectangleGeometry clip,
        ScaleTransform scale,
        TranslateTransform shift,
        FrameworkElement pill,
        FrameworkElement preview,
        Grid overlay,
        Border? remove,
        TextBlock label,
        Border labelHost)
    {
        public StripTarget Target { get; } = target;

        public OverviewDesktop? Desktop { get; } = desktop;

        public Border Container { get; } = container;

        public RectangleGeometry Clip { get; } = clip;

        /// <summary>Gets the card's outline, drawn over its content.</summary>
        public required Border Ring { get; init; }

        public ScaleTransform Scale { get; } = scale;

        public TranslateTransform Shift { get; } = shift;

        public FrameworkElement Pill { get; } = pill;

        public FrameworkElement Preview { get; } = preview;

        public Grid Overlay { get; } = overlay;

        public Border? Remove { get; } = remove;

        public TextBlock Label { get; } = label;

        public Border LabelHost { get; } = labelHost;

        /// <summary>Gets or sets the width the name needs untrimmed (measured once, in whole device pixels).</summary>
        public double LabelNatural { get; set; } = double.NaN;

        /// <summary>Gets or sets the width the card's picture is drawn at (the magnified card width at the time).</summary>
        public double PreviewSize { get; set; }

        /// <summary>Gets or sets a value indicating whether the card was made with a close button.</summary>
        public bool CanRemove { get; set; }

        /// <summary>Gets or sets a value indicating whether the name should show (see <see cref="UpdateLabels"/>).</summary>
        public bool LabelWanted { get; set; } = true;

        /// <summary>Gets or sets how far the name has faded in: 0 hidden, 1 shown.</summary>
        public double LabelAlpha { get; set; } = 1;

        /// <summary>Gets or sets when a name that should show starts fading in (a frame's time, in <see cref="Stopwatch"/> ticks).</summary>
        public long LabelShowAt { get; set; }

        /// <summary>Gets the width the name needs in full.</summary>
        public double PillNatural { get; init; }

        /// <summary>Gets or sets the width the name gets, shortened when the names don't all fit.</summary>
        public double PillWidth { get; set; }

        /// <summary>Gets or sets the desktop's name in the collapsed face (not for <c>+</c>).</summary>
        public TextBlock? Name { get; set; }

        /// <summary>Gets or sets the full width of <see cref="Name"/>.</summary>
        public double NameNatural { get; set; }

        public bool Here { get; init; }

        public bool Hover { get; set; }

        /// <summary>Gets or sets the card's x position when expanded and not shifted.</summary>
        public double Slot { get; set; }

        public double ShiftFrom { get; set; }

        public double ShiftTo { get; set; }

        /// <summary>Gets or sets when the shift animation started: -1 idle, 0 on the next frame.</summary>
        public long ShiftStart { get; set; } = -1;
    }
}
