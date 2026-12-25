using System.Windows;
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
    protected void Rebuild()
    {
        pending = false;
        retry?.Stop();
        var offsets = Scrollers().Select(s => s.VerticalOffset).ToList();
        var focus = FocusPath();
        Content = Build();
        if (offsets.Any(o => o > 0))
        {
            UpdateLayout();
            foreach (var (viewer, offset) in Scrollers().Zip(offsets)) viewer.ScrollToVerticalOffset(offset);
        }
        if (focus != null) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus(focus));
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

    // The way from this view down to the focused control, as child numbers.
    List<int>? FocusPath()
    {
        if (!IsKeyboardFocusWithin || Keyboard.FocusedElement is not DependencyObject focused) return null;
        var path = new List<int>();
        for (var at = focused; at != this; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not Visual || VisualTreeHelper.GetParent(at) is not { } parent) return null;
            var index = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).FirstOrDefault(i => VisualTreeHelper.GetChild(parent, i) == at, -1);
            path.Insert(0, index);
        }
        return path;
    }

    void Focus(List<int> path)
    {
        DependencyObject at = this;
        foreach (var index in path)
        {
            if (index < 0 || index >= VisualTreeHelper.GetChildrenCount(at)) return;
            at = VisualTreeHelper.GetChild(at, index);
        }
        if (at is Control { Focusable: true, IsEnabled: true } control) control.Focus();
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

    /// <summary>Puts the cursor in the page's search field, when it has one.</summary>
    public virtual bool FocusSearch() => false;

    /// <summary>
    /// The frame every page has: a title with a line under it, actions at the
    /// right, optional tabs, then the content.
    /// </summary>
    /// <param name="fill">The content takes the whole height and scrolls by itself, for lists.</param>
    protected static UIElement Frame(string title, string? subtitle, IEnumerable<UIElement>? actions, UIElement content, UIElement? tabs = null, bool fill = false)
        => Frame(Ui.Titles(title, null, "Page"), subtitle == null ? null : Ui.Text(subtitle, "Body", "T2"), actions, content, tabs, fill);

    protected static UIElement Frame(FrameworkElement title, UIElement? subtitle, IEnumerable<UIElement>? actions, UIElement content, UIElement? tabs = null, bool fill = false, UIElement? lead = null)
    {
        FrameworkElement heads = Ui.Stack(0, title, subtitle);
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
            dock.Children.Add(new ScrollViewer { Content = Column(content, new Thickness(Edge, tabs == null ? 2 : 20, Edge, 32)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        }
        return dock;
    }

    /// <summary>Content between the page's edges, no wider than <see cref="MaximumWidth"/>.</summary>
    protected static Border Column(UIElement content, Thickness padding) => new() { Child = content, Padding = padding, MaxWidth = MaximumWidth + 2 * Edge };
}
