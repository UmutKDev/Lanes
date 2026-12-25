using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lanes.App;

/// <summary>
/// Content that is built again whenever something changes, without the user
/// noticing: the scroll position and the focused control stay, and while the
/// user types, has a menu open or holds the mouse down it waits.
/// </summary>
abstract class LiveView : ContentControl
{
    bool pending;
    bool startsAtTop;
    int quiet;
    DispatcherTimer? retry;

    protected LiveView()
    {
        Focusable = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
    }

    protected abstract UIElement Build();

    /// <summary>Builds the content again, now or as soon as the user is done with what they are doing.</summary>
    public void Refresh()
    {
        if (quiet > 0) return;
        if (Content != null && IsInUse())
        {
            pending = true;
            retry ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Retry(), Dispatcher);
            retry.Start();
            return;
        }
        Rebuild();
    }

    void Retry()
    {
        if (!pending) { retry!.Stop(); return; }
        if (!IsVisible || IsInUse()) return;
        Rebuild();
    }

    /// <summary>Builds the content at once, for changes the user asked for in this view.</summary>
    /// <param name="fromTop">For another tab: it starts at its top.</param>
    protected void Rebuild(bool fromTop = false)
    {
        pending = false;
        retry?.Stop();
        fromTop |= startsAtTop;
        startsAtTop = false;
        var offsets = Scrollers().Select(s => s.VerticalOffset).ToList();
        var focus = Focused();
        Content = Build();
        if (!fromTop && offsets.Any(o => o > 0))
        {
            void Restore() { foreach (var (viewer, offset) in Scrollers().Zip(offsets)) viewer.ScrollToVerticalOffset(offset); }
            UpdateLayout();
            Restore();
            // A page that is built while it is being measured has its viewers only after that.
            void Once(object? sender, EventArgs e) { LayoutUpdated -= Once; Restore(); }
            if (!Scrollers().Any()) LayoutUpdated += Once;
        }
        if (focus != null) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => InPlace(() => Focus(focus)));
    }

    /// <summary>The next build shows something else, such as another tab, so it starts at its top.</summary>
    public void StartAtTop() => startsAtTop = true;

    /// <summary>Gives a control the keyboard back without scrolling to it: the user may be reading elsewhere by now.</summary>
    protected void InPlace(Action focus)
    {
        var kept = Scrollers().Select(s => (Viewer: s, s.VerticalOffset)).ToList();
        focus();
        UpdateLayout();
        foreach (var (viewer, offset) in kept) viewer.ScrollToVerticalOffset(offset);
    }

    /// <summary>What the user can scroll: the page's own viewers and those of lists, but not the ones inside text fields.</summary>
    IEnumerable<ScrollViewer> Scrollers() => Find<ScrollViewer>(this).Where(s => s.TemplatedParent is null or ListBox);

    /// <summary>Runs a change whose result the control already shows, such as a switch, without building again.</summary>
    protected void Quietly(Action change)
    {
        quiet++;
        try { change(); }
        finally { quiet--; }
    }

    /// <summary>Runs a change and builds again a moment later, so that a switch can finish its movement first.</summary>
    protected void Then(Action change)
    {
        Quietly(change);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += (_, _) => { timer.Stop(); Refresh(); };
        timer.Start();
    }

    bool IsInUse()
    {
        if (Menu.OpenCount > 0 || Mouse.LeftButton == MouseButtonState.Pressed && IsMouseOver) return true;
        if (!IsKeyboardFocusWithin) return false;
        return Keyboard.FocusedElement is TextBox { IsReadOnly: false } or ShortcutBox
            || Find<ComboBox>(this).Any(c => c.IsDropDownOpen);
    }

    // MARK: The keyboard's place

    /// <summary>The focused control: the way down to it from this view as child numbers, and what it is.</summary>
    sealed record Place(List<int> Path, Type Type, string Name, (int Start, int Length)? Cursor)
    {
        public bool IsAt(Control control) => control.GetType() == Type && AutomationProperties.GetName(control) == Name;
    }

    Place? Focused()
    {
        // A window that isn't in front has a control too, which gets the keyboard back with the window.
        var focused = Window.GetWindow(this) is { IsActive: false } window ? FocusManager.GetFocusedElement(window) : Keyboard.FocusedElement;
        if (focused is not Control control || !IsAncestorOf(control)) return null;
        var path = new List<int>();
        for (DependencyObject at = control; at != this;)
        {
            if (VisualTreeHelper.GetParent(at) is not { } parent) return null;
            path.Insert(0, Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).First(i => VisualTreeHelper.GetChild(parent, i) == at));
            at = parent;
        }
        return new Place(path, control.GetType(), AutomationProperties.GetName(control), control is TextBox box ? (box.SelectionStart, box.SelectionLength) : null);
    }

    /// <summary>
    /// Focuses the control that had the keyboard. It may stand elsewhere now, like a row that moved up.
    /// When it is gone or switched off, the nearest one that can be used takes its place.
    /// </summary>
    void Focus(Place place)
    {
        // The way down to it, as far as there still is one.
        var way = new List<DependencyObject> { this };
        foreach (var index in place.Path)
        {
            if (index >= VisualTreeHelper.GetChildrenCount(way[^1])) break;
            way.Add(VisualTreeHelper.GetChild(way[^1], index));
        }
        var control = way.Count > place.Path.Count ? way[^1] as Control : null;
        if (control == null || !place.IsAt(control)) control = Find<Control>(this).FirstOrDefault(place.IsAt) ?? control;
        if (control == null || !CanFocus(control))
        {
            // From the smallest part around its place outwards, so that the keyboard stays near.
            Enumerable.Reverse(way).FirstOrDefault(FocusFirst);
            return;
        }
        GiveFocus(control);
        if (control is TextBox box && place.Cursor is var (start, length)) box.Select(start, length);
    }

    /// <summary>For a page that comes to the front: it takes the keyboard and stays where it was scrolled to.</summary>
    public void TakeFocus() => InPlace(() => FocusFirst(this));

    /// <summary>Puts the keyboard on the first control that can be used. Not on a text field, because a view waits with its changes while there is a cursor in it.</summary>
    bool FocusFirst(DependencyObject part)
    {
        var first = Find<Control>(part).FirstOrDefault(c => c is not TextBoxBase && c.IsTabStop && CanFocus(c));
        if (first is RadioButton { GroupName: { Length: > 0 } group }) first = Find<RadioButton>(this).FirstOrDefault(r => r.GroupName == group && r.IsChecked == true) ?? first;
        if (first != null) GiveFocus(first);
        return first != null;
    }

    static bool CanFocus(Control control) => control is { Focusable: true, IsEnabled: true, IsVisible: true };

    void GiveFocus(Control control)
    {
        // Focus() would bring a window forward that isn't in front.
        if (Window.GetWindow(this) is { IsActive: false } window) FocusManager.SetFocusedElement(window, control);
        else control.Focus();
    }

    protected static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Find<T>(child)) yield return inner;
        }
    }
}

/// <summary>Leaves the keys that scroll a page to the window, which scrolls the page in front wherever the keyboard is.</summary>
sealed class Scroller : ScrollViewer
{
    public Scroller() => SetResourceReference(StyleProperty, typeof(ScrollViewer));

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Home or Key.End) return;
        base.OnKeyDown(e);
    }
}

/// <summary>A page of the main window.</summary>
abstract class Page(MainWindow window) : LiveView
{
    /// <summary>The widest a page's content gets; wider windows leave space at both sides.</summary>
    public const double MaximumWidth = 1160;
    public const double Edge = 32;

    protected MainWindow Shell { get; } = window;
    protected AppController Controller => Shell.Controller;

    /// <summary>Called when the page comes to the front.</summary>
    public virtual void Shown() { }

    /// <summary>Opens a part of the page, such as a tab, named after the colon in the page's key.</summary>
    public virtual void ShowPart(string part) { }

    /// <summary>Scrolls for a key that no control wanted. In the content that happens by itself, but not from the page's header.</summary>
    public bool Scroll(Key key)
    {
        if (Find<ScrollViewer>(this).FirstOrDefault(s => s.TemplatedParent is null or ListBox && s.ScrollableHeight > 0) is not { } viewer) return false;
        switch (key)
        {
            case Key.PageUp: viewer.PageUp(); break;
            case Key.PageDown: viewer.PageDown(); break;
            case Key.Home: viewer.ScrollToHome(); break;
            case Key.End: viewer.ScrollToEnd(); break;
            default: return false;
        }
        return true;
    }

    /// <summary>Puts the cursor in the page's search field, when it has one.</summary>
    public virtual bool FocusSearch() => false;

    /// <summary>
    /// The frame every page has: a title with a line under it, actions at the
    /// right, optional tabs, then the content.
    /// </summary>
    /// <param name="fill">The content takes the whole height and scrolls by itself, for lists.</param>
    protected static UIElement Frame(string title, string? subtitle, IEnumerable<UIElement>? actions, UIElement content, UIElement? tabs = null, bool fill = false)
        => Frame(Ui.Titles(title, null, "Page"), subtitle == null ? null : Ui.Text(subtitle, "Body", "T2", wrap: true), actions, content, tabs, fill);

    protected static UIElement Frame(FrameworkElement title, UIElement? subtitle, IEnumerable<UIElement>? actions, UIElement content, UIElement? tabs = null, bool fill = false, UIElement? lead = null)
    {
        FrameworkElement heads = Ui.Stack(0, title, subtitle);
        if (lead == null) heads.MinHeight = 52;
        if (lead != null)
        {
            heads.VerticalAlignment = VerticalAlignment.Center;
            heads = new DockPanel { Children = { ((FrameworkElement)lead).Margin(0, 0, 18).Docked(Dock.Left), heads } };
        }
        var head = new BesidePanel(heads, actions == null ? null : Ui.Line(8, actions.ToArray()), 24, lead == null ? 240 : 300) { MinHeight = 52 };
        var dock = new DockPanel();
        dock.Children.Add(Column(head, new Thickness(Edge, 20, Edge, tabs == null ? 20 : 12)).Docked(Dock.Top));
        if (tabs != null)
        {
            var line = new Border { Child = Column(tabs, new Thickness(Edge, 0, Edge, 0)), BorderThickness = new Thickness(0, 0, 0, 1) };
            line.SetResourceReference(Border.BorderBrushProperty, "LayerLine");
            dock.Children.Add(line.Docked(Dock.Top));
        }
        if (fill) dock.Children.Add(Column(content, new Thickness(Edge, tabs == null ? 0 : 20, Edge, 0)));
        else
        {
            if (content is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(new Scroller { Content = Column(content, new Thickness(Edge, tabs == null ? 2 : 20, Edge, 32)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        }
        return dock;
    }

    /// <summary>Content between the page's edges, no wider than <see cref="MaximumWidth"/>.</summary>
    protected static Border Column(UIElement content, Thickness padding) => new() { Child = content, Padding = padding, MaxWidth = MaximumWidth + 2 * Edge };
}
