namespace Cadence.Core.Theatre;

public enum StageControl { Like, Version, Lyrics, Queue, Shuffle, Previous, PlayPause, Next, Repeat, More }

/// <summary>Something Theatre Mode can focus: in the top bar, on a page, or on the stage.</summary>
public abstract record TheatreFocusId
{
    public sealed record Screen(TheatreScreen Value) : TheatreFocusId;
    public sealed record Settings : TheatreFocusId;
    public sealed record Back : TheatreFocusId;
    /// <summary>A tile or song, by its row and place.</summary>
    public sealed record Item(string Row, int Index) : TheatreFocusId;
    /// <summary>A button, by name.</summary>
    public sealed record Action(string Name) : TheatreFocusId;
    public sealed record Progress : TheatreFocusId;
    public sealed record Volume : TheatreFocusId;
    public sealed record Control(StageControl Value) : TheatreFocusId;

    public bool IsInTopBar => this is Screen or Settings or Back;
}

public enum TheatreMove { Up, Down, Left, Right }

/// <summary>Enter, Shift+Enter or Alt+Enter: play, shuffle from here, or the item's menu.</summary>
public enum TheatreActionKind { Primary, Alternate, More }

/// <summary>Left and Right on a slider move it instead of the focus.</summary>
public enum TheatreAdjustment { ProgressBackward, ProgressForward, VolumeDown, VolumeUp }

public enum StagePanel { Lyrics, UpNext }

/// <summary>A row of the page that Up and Down move between. <paramref name="Entry"/> is where
/// focus lands coming from a one-item row; the exits are where Left and Right go past the ends.</summary>
public sealed record TheatreFocusRow(
    string Id,
    IReadOnlyList<TheatreFocusId> Items,
    TheatreFocusId? Entry = null,
    bool Adjusts = false,
    TheatreFocusId? LeadingExit = null,
    TheatreFocusId? TrailingExit = null);

/// <summary>Runs an action later; disposing the result cancels it. The app's runs on the UI thread.</summary>
public interface ITheatreClock
{
    long NowMilliseconds { get; }
    IDisposable Schedule(TimeSpan delay, System.Action action);
}

/// <summary>
/// Theatre Mode's focus, for a keyboard or remote: it moves in two dimensions across the top bar
/// and the page's rows, remembers where it was on each page, and hides while the mouse points at
/// nothing. Also tracks when the screen has been idle, which hides the controls on the stage.
/// The Kotlin desktop app's TheatreModel.
/// </summary>
public sealed class TheatreFocusModel(ITheatreClock clock)
{
    public static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan PointerGrace = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan ScrollHoverPause = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan FocusHideDelay = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan BackdropFocusDelay = TimeSpan.FromMilliseconds(150);

    private static readonly IReadOnlyList<TheatreFocusId> TopBar =
    [
        new TheatreFocusId.Back(),
        .. Enum.GetValues<TheatreScreen>().Select(screen => new TheatreFocusId.Screen(screen)),
        new TheatreFocusId.Settings(),
    ];

    private IReadOnlyList<TheatreFocusRow> _rows = [];
    private readonly Dictionary<TheatrePageKey, TheatreFocusId> _lastFocusByPage = [];
    private readonly Dictionary<TheatreFocusId, string> _artworks = [];
    private TheatrePageKey _pageKey = new TheatrePageKey.Section(TheatreScreen.Home);
    private string? _pageArtwork;
    private TheatreFocusId? _hovered;
    private bool _isFocusParked;
    private long _lastPointerMove = long.MinValue / 2;
    private long _lastScroll = long.MinValue / 2;
    private (double X, double Y)? _pointer;
    private IDisposable? _hideTimer;
    private IDisposable? _idleTimer;
    private IDisposable? _ambientTimer;

    /// <summary>Focus, visibility or idleness changed.</summary>
    public event System.Action? Changed;

    /// <summary>The artwork behind the page changed.</summary>
    public event System.Action? AmbientChanged;

    public TheatreFocusId? Focus { get; private set; }

    /// <summary>The mouse is pointing at nothing, so no focus shows.</summary>
    public bool IsFocusHidden { get; private set; }

    public bool FocusMovedByKeyboard { get; private set; } = true;

    public bool IsIdle { get; private set; }

    public string? AmbientUrl { get; private set; }

    /// <summary>A menu is open over the page, so hovering doesn't move the focus.</summary>
    public bool IsMenuOpen { get; set; }

    public bool IsPointing => clock.NowMilliseconds - _lastPointerMove < PointerGrace.TotalMilliseconds;

    public bool IsScrolling => clock.NowMilliseconds - _lastScroll < ScrollHoverPause.TotalMilliseconds;

    public IReadOnlyList<TheatreFocusRow> Rows => _rows;

    public bool IsFocused(TheatreFocusId id) => !IsFocusHidden && Equals(Focus, id);

    /// <summary>Sets the page's rows. Focus returns to where it last was on this page, or the first item.</summary>
    public void SetPageRows(TheatrePageKey pageKey, IReadOnlyList<TheatreFocusRow> rows, string? pageArtwork = null)
    {
        _pageKey = pageKey;
        _rows = rows;
        _pageArtwork = pageArtwork;
        var all = rows.SelectMany(row => row.Items).ToHashSet();
        var current = Focus;
        if (current is null || (!current.IsInTopBar && !all.Contains(current)) || (_isFocusParked && all.Count > 0))
        {
            var restored = _lastFocusByPage.TryGetValue(pageKey, out var last) && all.Contains(last)
                ? last
                : rows.FirstOrDefault()?.Items.FirstOrDefault();
            if (restored is not null)
            {
                _isFocusParked = false;
                Focus = restored;
            }
            else if (current is null || !current.IsInTopBar)
            {
                // Nothing to focus on the page yet: wait in the top bar.
                _isFocusParked = true;
                Focus = new TheatreFocusId.Screen((pageKey as TheatrePageKey.Section)?.Screen ?? TheatreScreen.Home);
            }
        }
        Changed?.Invoke();
        ScheduleAmbientUpdate();
    }

    public void RegisterArtwork(TheatreFocusId id, string? url)
    {
        if (url is null) _artworks.Remove(id); else _artworks[id] = url;
        if (Equals(Focus, id)) ScheduleAmbientUpdate();
    }

    public void SetFocus(TheatreFocusId? id, bool byKeyboard = false)
    {
        Focus = id;
        IsFocusHidden = id is null;
        FocusMovedByKeyboard = byKeyboard;
        if (id is not null && !id.IsInTopBar)
        {
            _isFocusParked = false;
            _lastFocusByPage[_pageKey] = id;
        }
        Changed?.Invoke();
        ScheduleAmbientUpdate();
    }

    public void KeyPressed()
    {
        _lastPointerMove = long.MinValue / 2;
        Cancel(ref _hideTimer);
        var wasHidden = IsFocusHidden;
        IsFocusHidden = false;
        BumpActivity();
        if (wasHidden) Changed?.Invoke();
    }

    public void PointerMoved(double x, double y)
    {
        if (_pointer == (x, y)) return;
        _pointer = (x, y);
        _lastPointerMove = clock.NowMilliseconds;
        BumpActivity();
        if (_hovered is null) HideFocusSoon(); else FocusHovered();
    }

    public void NoteScroll() => _lastScroll = clock.NowMilliseconds;

    public void PointerEntered(TheatreFocusId id)
    {
        _hovered = id;
        Cancel(ref _hideTimer);
        IsFocusHidden = false;
        FocusHovered();
    }

    public void PointerExited(TheatreFocusId id)
    {
        if (Equals(_hovered, id)) _hovered = null;
        HideFocusSoon();
    }

    private void FocusHovered()
    {
        if (_hovered is not { } id || !IsPointing || IsScrolling || IsMenuOpen) return;
        if (!Equals(Focus, id) || IsFocusHidden) SetFocus(id, byKeyboard: false);
    }

    private void HideFocusSoon()
    {
        if (IsFocusHidden || _hideTimer is not null) return;
        _hideTimer = clock.Schedule(FocusHideDelay, () =>
        {
            _hideTimer = null;
            if (_hovered is null && IsPointing && !IsMenuOpen)
            {
                IsFocusHidden = true;
                Changed?.Invoke();
            }
        });
    }

    public void BumpActivity()
    {
        var wasIdle = IsIdle;
        IsIdle = false;
        _idleTimer?.Dispose();
        _idleTimer = clock.Schedule(IdleDelay, () =>
        {
            IsIdle = true;
            Changed?.Invoke();
        });
        if (wasIdle) Changed?.Invoke();
    }

    /// <summary>Moves focus a step; on a slider, Left and Right return an adjustment instead.</summary>
    public TheatreAdjustment? Move(TheatreMove direction, TheatreScreen screen)
    {
        IsFocusHidden = false;
        FocusMovedByKeyboard = true;
        if (Focus is not { } current)
        {
            SetFocus(_rows.FirstOrDefault()?.Items.FirstOrDefault() ?? new TheatreFocusId.Screen(screen), byKeyboard: true);
            return null;
        }

        if (current.IsInTopBar)
        {
            var at = Math.Max(0, IndexOf(TopBar, current));
            switch (direction)
            {
                case TheatreMove.Left when at > 0:
                    SetFocus(TopBar[at - 1], byKeyboard: true);
                    break;
                case TheatreMove.Right when at < TopBar.Count - 1:
                    SetFocus(TopBar[at + 1], byKeyboard: true);
                    break;
                case TheatreMove.Down:
                    var all = _rows.SelectMany(row => row.Items).ToHashSet();
                    var restored = _lastFocusByPage.TryGetValue(_pageKey, out var last) && all.Contains(last)
                        ? last
                        : _rows.FirstOrDefault() is { } first ? first.Entry ?? first.Items.FirstOrDefault() : null;
                    if (restored is not null) SetFocus(restored, byKeyboard: true);
                    break;
            }
            Changed?.Invoke();
            return null;
        }

        var rowIndex = _rows.ToList().FindIndex(row => Contains(row.Items, current));
        if (rowIndex < 0)
        {
            SetFocus(_rows.FirstOrDefault()?.Items.FirstOrDefault(), byKeyboard: true);
            return null;
        }
        var row = _rows[rowIndex];
        var column = IndexOf(row.Items, current);

        if (row.Adjusts && direction is TheatreMove.Left or TheatreMove.Right)
        {
            var isProgress = current is TheatreFocusId.Progress;
            return direction == TheatreMove.Left
                ? isProgress ? TheatreAdjustment.ProgressBackward : TheatreAdjustment.VolumeDown
                : isProgress ? TheatreAdjustment.ProgressForward : TheatreAdjustment.VolumeUp;
        }

        switch (direction)
        {
            case TheatreMove.Left:
                if (column > 0) SetFocus(row.Items[column - 1], byKeyboard: true);
                else if (row.LeadingExit is { } leading) SetFocus(leading, byKeyboard: true);
                break;
            case TheatreMove.Right:
                if (column < row.Items.Count - 1) SetFocus(row.Items[column + 1], byKeyboard: true);
                else if (row.TrailingExit is { } trailing) SetFocus(trailing, byKeyboard: true);
                break;
            case TheatreMove.Up:
                if (rowIndex > 0) SetFocus(Target(row, _rows[rowIndex - 1], column), byKeyboard: true);
                else
                {
                    var top = new TheatreFocusId.Screen(screen);
                    SetFocus(Contains(TopBar, top) ? top : TopBar[0], byKeyboard: true);
                }
                break;
            case TheatreMove.Down:
                if (rowIndex < _rows.Count - 1) SetFocus(Target(row, _rows[rowIndex + 1], column), byKeyboard: true);
                break;
        }
        Changed?.Invoke();
        return null;
    }

    private static TheatreFocusId Target(TheatreFocusRow from, TheatreFocusRow to, int column) =>
        from.Items.Count == 1 && to.Entry is { } entry ? entry : to.Items[Math.Clamp(column, 0, to.Items.Count - 1)];

    private static int IndexOf(IReadOnlyList<TheatreFocusId> items, TheatreFocusId id)
    {
        for (var index = 0; index < items.Count; index++) if (Equals(items[index], id)) return index;
        return -1;
    }

    private static bool Contains(IReadOnlyList<TheatreFocusId> items, TheatreFocusId id) => IndexOf(items, id) >= 0;

    private void ScheduleAmbientUpdate()
    {
        Cancel(ref _ambientTimer);
        var url = (Focus is { } id && _artworks.TryGetValue(id, out var art) ? art : null) ?? _pageArtwork;
        if (url == AmbientUrl) return;
        if (AmbientUrl is null)
        {
            AmbientUrl = url;
            AmbientChanged?.Invoke();
            return;
        }
        // Wait a moment, so skimming across tiles doesn't flicker the backdrop.
        _ambientTimer = clock.Schedule(BackdropFocusDelay, () =>
        {
            _ambientTimer = null;
            AmbientUrl = url;
            AmbientChanged?.Invoke();
        });
    }

    private static void Cancel(ref IDisposable? timer)
    {
        timer?.Dispose();
        timer = null;
    }

    /// <summary>Stops the timers, when Theatre Mode closes.</summary>
    public void Stop()
    {
        Cancel(ref _hideTimer);
        Cancel(ref _idleTimer);
        Cancel(ref _ambientTimer);
    }
}
