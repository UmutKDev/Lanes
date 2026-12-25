using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Extra properties the text field template reads.</summary>
static class Field
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Field), new PropertyMetadata(""));
    public static void SetPlaceholder(DependencyObject o, string value) => o.SetValue(PlaceholderProperty, value);
    public static string GetPlaceholder(DependencyObject o) => (string)o.GetValue(PlaceholderProperty);

    public static readonly DependencyProperty ErrorProperty = DependencyProperty.RegisterAttached("Error", typeof(bool), typeof(Field), new PropertyMetadata(false));
    public static void SetError(DependencyObject o, bool value) => o.SetValue(ErrorProperty, value);
    public static bool GetError(DependencyObject o) => (bool)o.GetValue(ErrorProperty);
}

enum ButtonKind { Normal, Primary, Quiet, Danger, DangerFill }

enum Tone { Info, Ok, Warn, Bad }

/// <summary>
/// The building blocks of every Lanes window. Pages put these together and
/// don't set fonts, colours or sizes of their own.
/// </summary>
static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    // MARK: Text

    /// <summary>
    /// Text in one of the styles of Theme/Controls.xaml: Page, Tour, Intro, Hero, Dialog, Number, Subtitle,
    /// Tile, Group, Row, Body, Caption, Label, Key or Mono. One line with an ellipsis, unless it wraps.
    /// </summary>
    public static TextBlock Text(string text, string style = "Body", string? brush = null, bool wrap = false)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(FrameworkElement.StyleProperty, "Text." + style);
        if (brush != null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        if (wrap) { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; }
        return t;
    }

    /// <summary>A quiet explanation that wraps.</summary>
    public static TextBlock Hint(string text) => Text(text, "Caption", wrap: true);

    /// <summary>A quiet explanation that names files or addresses. What stands between backticks is in the fixed-width font.</summary>
    public static TextBlock Marked(string text)
    {
        var t = Hint("");
        var parts = text.Split('`');
        for (var i = 0; i < parts.Length; i++)
        {
            var run = new Run(parts[i]);
            if (i % 2 == 1) run.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
            t.Inlines.Add(run);
        }
        return t;
    }

    /// <summary>Numbers that stand under each other: every digit takes the same width.</summary>
    public static TextBlock Digits(this TextBlock text)
    {
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    /// <summary>A name in a list of search results, with the letters that were found heavier than the rest.</summary>
    /// <param name="loose">Also marks letters that are not beside each other. Off for paths and addresses.</param>
    public static TextBlock Found(string text, string query, string style = "Row", bool loose = true)
    {
        var marked = FuzzyMatch.Positions(query, text, loose);
        if (marked.Count == 0) return Text(text, style);
        var t = Text("", style);
        t.FontWeight = FontWeights.Normal;
        for (var i = 0; i < text.Length;)
        {
            var end = i;
            var isFound = marked.Contains(i);
            while (end < text.Length && marked.Contains(end) == isFound) end++;
            var run = new Run(text[i..end]);
            if (isFound)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "T1");
            }
            t.Inlines.Add(run);
            i = end;
        }
        return t;
    }

    /// <summary>A duration with its numbers heavier than the units, in the style given.</summary>
    public static TextBlock Duration(double seconds, string style = "Body", string? suffix = null)
    {
        var t = Text("", style).Digits();
        var big = style is "Hero" or "Number";
        foreach (var (part, isNumber) in Format.DurationParts(seconds))
        {
            var run = new Run(part);
            if (isNumber && !big) run.FontWeight = FontWeights.SemiBold;
            if (!isNumber)
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "T2");
                if (big)
                {
                    run.SetResourceReference(TextElement.FontFamilyProperty, "UiFont");
                    run.FontWeight = FontWeights.Medium;
                    run.FontSize = style == "Hero" ? 15 : 13;
                }
            }
            t.Inlines.Add(run);
        }
        if (suffix != null)
        {
            var run = new Run(suffix) { FontWeight = FontWeights.Normal };
            run.SetResourceReference(TextElement.ForegroundProperty, "T2");
            t.Inlines.Add(run);
        }
        AutomationProperties.SetName(t, Format.Duration(seconds));
        return t;
    }

    // MARK: Arranging

    /// <summary>Children under each other with the same gap between them.</summary>
    public static StackPanel Stack(double gap, params UIElement?[] children) => Arrange(new StackPanel(), gap, children);

    /// <summary>Children beside each other with the same gap, centred on one line.</summary>
    public static StackPanel Line(double gap, params UIElement?[] children)
    {
        var line = Arrange(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }, gap, children);
        foreach (var child in line.Children.OfType<FrameworkElement>()) child.VerticalAlignment = VerticalAlignment.Center;
        return line;
    }

    /// <summary>A badge or icon with a text beside it that shortens when there is no room.</summary>
    public static DockPanel IconText(FrameworkElement icon, TextBlock text, double gap = 10)
    {
        text.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(icon.Margin.Left, icon.Margin.Top, icon.Margin.Right + gap, icon.Margin.Bottom);
        return new DockPanel { Children = { icon.Docked(Dock.Left), text } };
    }

    static StackPanel Arrange(StackPanel panel, double gap, UIElement?[] children)
    {
        foreach (var child in children)
        {
            if (child == null) continue;
            if (panel.Children.Count > 0 && child is FrameworkElement fe)
            {
                var m = fe.Margin;
                fe.Margin = panel.Orientation == Orientation.Horizontal ? new Thickness(m.Left + gap, m.Top, m.Right, m.Bottom) : new Thickness(m.Left, m.Top + gap, m.Right, m.Bottom);
            }
            panel.Children.Add(child);
        }
        return panel;
    }

    /// <summary>Something on the left that may shrink, something on the right that may not.</summary>
    public static Grid Split(UIElement left, UIElement? right, double gap = 16)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (left is FrameworkElement l) l.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(left);
        if (right != null)
        {
            if (right is FrameworkElement r)
            {
                r.VerticalAlignment = VerticalAlignment.Center;
                r.Margin = new Thickness(r.Margin.Left + gap, r.Margin.Top, r.Margin.Right, r.Margin.Bottom);
            }
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        return grid;
    }

    public static T Margin<T>(this T element, double left, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }

    public static T At<T>(this T element, int column, int row = 0, int columnSpan = 1) where T : UIElement
    {
        Grid.SetColumn(element, column);
        Grid.SetRow(element, row);
        Grid.SetColumnSpan(element, columnSpan);
        return element;
    }

    public static T Docked<T>(this T element, Dock dock) where T : UIElement
    {
        DockPanel.SetDock(element, dock);
        return element;
    }

    /// <summary>An icon button at the end of a row, moved so that its icon and not its empty edge lines up with what ends the other rows.</summary>
    public static T AtEdge<T>(this T element) where T : FrameworkElement
    {
        element.HorizontalAlignment = HorizontalAlignment.Right;
        element.Margin = new Thickness(element.Margin.Left, element.Margin.Top, -6, element.Margin.Bottom);
        return element;
    }

    /// <summary>What a screen reader says for a control without a text of its own.</summary>
    public static T Named<T>(this T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    public static T Tip<T>(this T element, string? text) where T : FrameworkElement
    {
        element.ToolTip = text;
        ToolTipService.SetInitialShowDelay(element, 400);
        return element;
    }

    // MARK: Cards and rows

    /// <summary>A card: white ground, thin border, rounded corners.</summary>
    public static Border Card(UIElement child, double padding = 16) => Card(child, new Thickness(padding));

    public static Border Card(UIElement child, Thickness padding)
    {
        var card = new Border { Child = child, Padding = padding, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "CardLine");
        return card;
    }

    /// <summary>A card of rows with a hairline between them. Rows bring their own padding (see <see cref="Row"/>).</summary>
    public static Border Rows(params IEnumerable<UIElement?> rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
        {
            if (row == null) continue;
            if (stack.Children.Count > 0) stack.Children.Add(Hairline());
            stack.Children.Add(row);
        }
        return Card(new RoundClip(7) { Child = stack }, 0);
    }

    /// <param name="brush">"Hair" between the rows of a card, "LayerLine" on the ground of the window.</param>
    public static Border Hairline(string brush = "Hair")
    {
        var line = new Border { Height = 1 };
        line.SetResourceReference(Border.BackgroundProperty, brush);
        return line;
    }

    /// <summary>
    /// One row of a card: an icon or badge, a title with a description under it, and a control at the right.
    /// With an action the whole row can be clicked.
    /// </summary>
    public static FrameworkElement Row(string title, string? description = null, UIElement? trailing = null, UIElement? leading = null, Action? action = null, double minHeight = 0)
    {
        var row = Row(Titles(title, description), trailing, leading, action, minHeight);
        return action == null ? row : row.Named(string.IsNullOrEmpty(description) ? title : $"{title}, {description}");
    }

    public static FrameworkElement Row(UIElement content, UIElement? trailing = null, UIElement? leading = null, Action? action = null, double minHeight = 0)
    {
        UIElement line = new BesidePanel(content, trailing);
        if (leading != null)
        {
            if (leading is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 14, 0);
            line = new DockPanel { Children = { leading.Docked(Dock.Left), line } };
        }
        if (minHeight == 0) minHeight = 48;
        if (action == null) return new Border { Child = line, Padding = new Thickness(16, 8, 16, 8), MinHeight = minHeight, Background = Brushes.Transparent };
        var button = new Button { Content = line, Padding = new Thickness(16, 8, 16, 8), MinHeight = minHeight };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Button.Row");
        // Clicks on a switch or button in the row come up to it as well; those are not for the row.
        button.Click += (_, e) => { if (e.OriginalSource == button) action(); };
        return button;
    }

    /// <summary>A name with an optional quiet line under it.</summary>
    public static StackPanel Titles(string title, string? description = null, string style = "Row", bool wrap = true)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (title.Length > 0) stack.Children.Add(Text(title, style));
        if (!string.IsNullOrEmpty(description)) stack.Children.Add(Text(description, "Caption", wrap: wrap));
        return stack;
    }

    /// <summary>A titled part of a page: the title, an optional explanation and action, then the content.</summary>
    /// <param name="more">Where the title leads when the part shows only the beginning of another page, with that page's name.</param>
    public static StackPanel Group(string title, UIElement content, string? hint = null, UIElement? action = null, (string Page, Action Open)? more = null)
    {
        if (hint == null)
        {
            var head = Split(more is { } page ? Link(Text(title, "Group"), page.Open).Tip(page.Page).Named($"{title}, {page.Page}") : Text(title, "Group"), action);
            head.MinHeight = 20;
            return Stack(8, head, content);
        }
        var explanation = Hint(hint);
        explanation.MaxWidth = 640;
        explanation.HorizontalAlignment = HorizontalAlignment.Left;
        return Stack(8, Split(Stack(2, Text(title, "Group"), explanation), action), content);
    }

    // MARK: Buttons

    public static Button Button(string title, Action action, ButtonKind kind = ButtonKind.Normal, string? icon = null, bool small = false, bool menu = false)
    {
        var button = new Button { Content = ButtonContent(title, icon, menu) };
        button.SetResourceReference(FrameworkElement.StyleProperty, kind == ButtonKind.Normal ? typeof(Button) : "Button." + kind);
        if (small) { button.MinHeight = 28; button.Padding = new Thickness(10, 0, 10, 0); }
        button.VerticalAlignment = VerticalAlignment.Center;
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Named(title);
        button.Click += (_, _) => action();
        return button;
    }

    static object ButtonContent(string title, string? icon, bool menu)
    {
        var text = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        if (icon == null && !menu) return text;
        return Line(8, icon != null ? new Glyph(icon) : null, text, menu ? new Glyph("chevD", 12).Margin(0, 1) : null);
    }

    /// <summary>A button that opens a menu below itself.</summary>
    public static Button MenuButton(string title, Func<ContextMenu> menu, ButtonKind kind = ButtonKind.Normal, string? icon = null, bool small = false)
    {
        Button button = null!;
        button = Button(title, () => Menu.Show(menu(), button), kind, icon, small, menu: true);
        return button;
    }

    /// <summary>A square button with only an icon. Its title is shown as a tooltip and read aloud.</summary>
    public static Button IconButton(string icon, string title, Action action, double size = 28, string? brush = null)
    {
        var button = new Button { Content = new Glyph(icon), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Button.Icon");
        if (size != 28) button.Width = button.Height = size;
        if (brush != null) button.SetResourceReference(Control.ForegroundProperty, brush);
        button.Tip(title).Named(title);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Copies a text and shows a check for a moment, so the user sees that it worked.</summary>
    public static Button CopyButton(string text)
    {
        Button button = null!;
        button = IconButton("copy", L.S("Kopyala", "Copy"), () =>
        {
            // Another program can hold the clipboard; then nothing is copied and no check is shown.
            try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.COMException) { return; }
            void Show(string icon, string title, string? brush)
            {
                button.Content = new Glyph(icon, 16, brush);
                button.Tip(title).Named($"{text}, {title}");
            }
            Show("check", L.S("Kopyalandı", "Copied"), "Ok");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            timer.Tick += (_, _) => { timer.Stop(); Show("copy", L.S("Kopyala", "Copy"), null); };
            timer.Start();
        });
        return button.Named($"{text}, {L.S("Kopyala", "Copy")}");
    }

    /// <summary>The "…" button of a row, tile or header.</summary>
    public static Button MoreButton(Func<ContextMenu> menu, string? title = null)
    {
        Button button = null!;
        button = IconButton("more", title ?? L.S("Diğer", "More"), () => Menu.Show(menu(), button));
        return button;
    }

    /// <summary>A quiet text button that leads somewhere else, such as "Tümü".</summary>
    public static Button Link(string title, Action action) => Link(ButtonContent(title, null, false) as UIElement, action).Named(title);

    static Button Link(UIElement? words, Action action)
    {
        var button = new Button { Content = Line(4, words, new Glyph("chevR", 12).Margin(0, 1)), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Button.Link");
        button.Click += (_, _) => action();
        return button;
    }

    // MARK: Choices

    public static CheckBox Switch(bool on, Action<bool> changed, string name)
    {
        var box = new CheckBox { IsChecked = on, HorizontalAlignment = HorizontalAlignment.Right };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box.Named(name);
    }

    /// <summary>A settings row with a switch at its right. Not enabled when another setting makes it pointless.</summary>
    public static FrameworkElement SwitchRow(string title, string? description, bool on, Action<bool> changed, UIElement? leading = null, bool enabled = true)
    {
        var titles = Titles(title, description);
        var box = Switch(on, changed, title);
        box.IsEnabled = enabled;
        if (!enabled) foreach (var part in new[] { titles, leading }.OfType<UIElement>()) part.Opacity = 0.45;
        return Row(titles, box, leading);
    }

    public static CheckBox Check(string title, bool on, Action<bool>? changed = null)
    {
        var box = new CheckBox { Content = title, IsChecked = on, HorizontalAlignment = HorizontalAlignment.Left };
        if (changed != null) box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    /// <summary>A few choices beside each other, one of them on.</summary>
    public static Border Segments<T>(IEnumerable<(T Value, string Title)> choices, T selected, Action<T> changed)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (value, title) in choices)
        {
            var part = new RadioButton { Content = title, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, selected) };
            part.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
            part.Checked += (_, _) => changed(value);
            line.Children.Add(part);
        }
        var track = new Border { Child = line, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        track.SetResourceReference(Border.BackgroundProperty, "Seg");
        track.SetResourceReference(Border.BorderBrushProperty, "SegLine");
        return track;
    }

    public static ComboBox Combo<T>(IEnumerable<(T Value, string Title)> choices, T selected, Action<T> changed, double width = 200, string? name = null)
        => Combo(choices.Select(c => (c.Value, c.Title, (Func<UIElement>?)null)), selected, changed, width, name);

    /// <summary>A drop-down list. Choices may have a badge or icon before their title.</summary>
    public static ComboBox Combo<T>(IEnumerable<(T Value, string Title, Func<UIElement>? Icon)> choices, T selected, Action<T> changed, double width = 200, string? name = null)
    {
        var combo = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        // Elements can only be in one place, so the closed box and the open list each make their own.
        var template = new DataTemplate();
        var factory = new FrameworkElementFactory(typeof(ChoiceView));
        template.VisualTree = factory;
        combo.ItemTemplate = template;
        foreach (var (value, title, icon) in choices)
        {
            var choice = new Choice(title, value, icon);
            combo.Items.Add(choice);
            if (EqualityComparer<T>.Default.Equals(value, selected)) combo.SelectedItem = choice;
        }
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is Choice c) changed((T)c.Value!); };
        combo.PreviewMouseWheel += (_, e) => { if (!combo.IsDropDownOpen) PassWheel(combo, e); };
        if (name != null) combo.Named(name);
        return combo;
    }

    internal sealed record Choice(string Title, object? Value, Func<UIElement>? Icon)
    {
        public override string ToString() => Title;
    }

    /// <summary>
    /// Hands a turn of the wheel to what lies around a control: a closed list must not change its value,
    /// and a part that only scrolls sideways must not hold up the page.
    /// </summary>
    internal static void PassWheel(UIElement from, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (VisualTreeHelper.GetParent(from) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    /// <summary>The accounts to pick from, with their badges. <paramref name="extra"/> stands above them, such as "Öndeki hesap".</summary>
    public static ComboBox AccountCombo(IEnumerable<Profile> accounts, string? selected, Action<string?> changed, IEnumerable<(string? Value, string Title, string Icon)>? extra = null, double width = 200, string? name = null)
    {
        var choices = new List<(string? Value, string Title, Func<UIElement>? Icon)>();
        foreach (var (value, title, icon) in extra ?? []) choices.Add((value, title, () => new Glyph(icon, 16, "T2").Margin(1, 0, 1)));
        foreach (var p in accounts) choices.Add((p.Id, p.Name, () => new AccountBadge(p, 18)));
        return Combo(choices, selected, changed, width, name);
    }

    // MARK: Typing

    /// <summary>A one-line field. <paramref name="commit"/> runs when the user leaves it or presses Enter, and only if the text changed.</summary>
    public static TextBox Input(string text, string placeholder = "", Action<string>? commit = null, double width = double.NaN, string? name = null)
    {
        var box = new TextBox { Text = text, Width = width, VerticalAlignment = VerticalAlignment.Center };
        Field.SetPlaceholder(box, placeholder);
        if (name != null) box.Named(name);
        if (commit != null)
        {
            var last = text;
            void Commit()
            {
                if (box.Text == last) return;
                last = box.Text;
                commit(last);
            }
            box.LostKeyboardFocus += (_, e) => { if (e.NewFocus is not ContextMenu and not MenuItem) Commit(); };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Commit(); box.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape && box.Text != last) { box.Text = last; box.SelectAll(); e.Handled = true; }
            };
        }
        return box;
    }

    /// <summary>A search field that reports every change, with a button to clear it.</summary>
    public static Grid Search(string placeholder, Action<string> changed, string text = "", double width = double.NaN)
    {
        var box = new TextBox { Text = text, Padding = new Thickness(30, 0, 28, 0) };
        Field.SetPlaceholder(box, placeholder);
        box.Named(placeholder);
        var clear = IconButton("dismiss", L.S("Temizle", "Clear"), () => { box.Text = ""; box.Focus(); }, 22);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Margin = new Thickness(0, 0, 4, 0);
        clear.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        clear.IsTabStop = false;
        box.TextChanged += (_, _) => { clear.Visibility = box.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; changed(box.Text); };
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && box.Text.Length > 0) { box.Text = ""; e.Handled = true; } };
        var icon = new Glyph("search", 16, "T2") { HorizontalAlignment = HorizontalAlignment.Left }.Margin(9);
        var grid = new Grid { Width = width, VerticalAlignment = VerticalAlignment.Center, Tag = box };
        grid.Children.Add(box);
        grid.Children.Add(icon);
        grid.Children.Add(clear);
        return grid;
    }

    /// <summary>A field of a dialog under its label, with a quiet hint and room for what is wrong with it.</summary>
    public static StackPanel Labelled(string label, FrameworkElement field, string? hint = null, FieldError? error = null)
        => Stack(6, Text(label, "Row"), field, error, hint != null ? Hint(hint) : null);

    /// <summary>A time of day such as "09.30". What the user types is tidied when they leave the field; read it with <see cref="Format.ParseTime"/>.</summary>
    public static TextBox TimeInput(int minuteOfDay, string name)
    {
        var box = Input(Format.Time(minuteOfDay), width: 64, name: name);
        box.TextAlignment = TextAlignment.Center;
        box.MaxLength = 5;
        box.LostKeyboardFocus += (_, _) => { if (Format.ParseTime(box.Text) is { } minute) box.Text = Format.Time(minute); };
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        return box;
    }

    /// <summary>The days of the week as toggles, Monday first. Days have the files' numbers; an empty list means every day.</summary>
    public static StackPanel DayToggles(IReadOnlyCollection<int> days, Action<List<int>> changed)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var day in Format.WeekOrder)
        {
            var toggle = new ToggleButton { Content = Format.ShortWeekday(day), Tag = day, IsChecked = days.Count == 0 || days.Contains(day), Margin = new Thickness(line.Children.Count > 0 ? 4 : 0, 0, 0, 0) };
            toggle.SetResourceReference(FrameworkElement.StyleProperty, "DayToggle");
            toggle.Named(Format.Weekday(day));
            toggle.Click += (_, _) =>
            {
                var on = line.Children.OfType<ToggleButton>().Where(t => t.IsChecked == true).Select(t => (int)t.Tag).ToList();
                // No day at all would mean every day in the files, so the last one stays on.
                if (on.Count == 0) { toggle.IsChecked = true; return; }
                changed(on.Count == 7 ? [] : on);
            };
            line.Children.Add(toggle);
        }
        return line;
    }

    // MARK: States and notices

    static readonly Dictionary<Tone, string> toneIcons = new() { [Tone.Info] = "info", [Tone.Ok] = "checkCircle", [Tone.Warn] = "warning", [Tone.Bad] = "error" };

    /// <summary>A small icon and a word in the tone's colour, such as a moon with "Dinleniyor, bitiş 14.30".</summary>
    public static StackPanel State(string text, Tone tone, string? icon = null)
        => Line(6, new Glyph(icon ?? toneIcons[tone], 16, tone.ToString()), Text(text, "Caption", tone.ToString()).Digits());

    /// <summary>A bar at the top of a page for something the user should know or do.</summary>
    public static Border InfoBar(Tone tone, string title, string? body = null, params UIElement?[] actions)
    {
        var icon = new Glyph(toneIcons[tone], 20, tone.ToString()) { VerticalAlignment = VerticalAlignment.Top }.Margin(0, 0, 14);
        var texts = Stack(2, title.Length > 0 ? Text(title, "Row", wrap: true) : null, body != null ? Text(body, "Caption", "T1", wrap: true) : null);
        var line = new DockPanel();
        var buttons = Line(8, actions);
        if (buttons.Children.Count > 0) line.Children.Add(buttons.Margin(16).Docked(Dock.Right));
        line.Children.Add(icon.Docked(Dock.Left));
        line.Children.Add(texts);
        texts.VerticalAlignment = VerticalAlignment.Center;
        // The icon and the text stand in the columns of the rows under the bar.
        var bar = new Border { Child = line, Padding = new Thickness(16, 10, 16, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        bar.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
        bar.SetResourceReference(Border.BorderBrushProperty, tone + "Line");
        return bar;
    }

    /// <summary>A thin bar for something that takes a while: the part that is done, 0 to 1, or null when nobody knows.</summary>
    public static ProgressBar Progress(double? done, string name)
        => new ProgressBar { Maximum = 1, Value = done ?? 0, IsIndeterminate = done == null }.Named(name);

    /// <summary>A small dot beside something that has news for the user.</summary>
    public static FrameworkElement Dot(Tone tone)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8 };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, tone.ToString());
        return dot;
    }

    /// <summary>A number in a small rounded box, for the sidebar.</summary>
    public static Border Count(int n, Tone? tone = null)
    {
        var text = Text(n.ToString(System.Globalization.CultureInfo.InvariantCulture), "Key", tone?.ToString());
        if (tone == null) return new Border { Child = text };
        var box = new Border { Child = text, MinWidth = 18, Padding = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        text.HorizontalAlignment = HorizontalAlignment.Center;
        box.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
        box.SetResourceReference(Border.BorderBrushProperty, tone + "Line");
        return box;
    }

    /// <summary>A shortcut as separate keys: Ctrl, Alt, L.</summary>
    public static StackPanel KeyCaps(string shortcut)
    {
        var caps = shortcut.Split('+').Select(key =>
        {
            var cap = new Border { Child = Text(key, "Key").Margin(0, -1, 0, 1), Padding = new Thickness(5, 0, 5, 0), MinWidth = 20, Height = 18, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
            ((TextBlock)cap.Child).HorizontalAlignment = HorizontalAlignment.Center;
            cap.SetResourceReference(Border.BackgroundProperty, "Sub");
            cap.SetResourceReference(Border.BorderBrushProperty, "CardLine");
            return (UIElement)cap;
        }).ToArray();
        return Line(3, caps).Named(shortcut);
    }

    /// <summary>What a page or card shows when there is nothing in it yet.</summary>
    public static StackPanel Empty(string icon, string title, string body, params UIElement?[] actions)
    {
        var ring = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = new Glyph(icon, 24, "T2"), HorizontalAlignment = HorizontalAlignment.Center };
        ring.SetResourceReference(Border.BackgroundProperty, "Sub");
        ring.SetResourceReference(Border.BorderBrushProperty, "CardLine");
        return Empty(ring, title, body, actions);
    }

    /// <summary>The same with something else than an icon above the title, such as an account's badge.</summary>
    public static StackPanel Empty(FrameworkElement mark, string title, string body, params UIElement?[] actions)
    {
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        var heading = Text(title, "Subtitle", wrap: true);
        heading.TextAlignment = TextAlignment.Center;
        var text = Text(body, "Body", "T2", wrap: true);
        text.TextAlignment = TextAlignment.Center;
        text.MaxWidth = 400;
        var buttons = Line(8, actions);
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Stack(0, mark, heading.Margin(0, 14), text.Margin(0, 4), buttons.Children.Count > 0 ? buttons.Margin(0, 18) : null);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        return stack.Margin(24, 40, 24, 40);
    }

    /// <summary>A thin bar for something that takes a moment. It stands still when the user turned animations off.</summary>
    public static Border Busy(double width = 160)
    {
        var part = new Border { Width = width * 0.4, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        part.SetResourceReference(Border.BackgroundProperty, "Acc");
        var bar = new Border { Child = new RoundClip(2) { Child = part }, Width = width, Height = 4, CornerRadius = new CornerRadius(2) };
        bar.SetResourceReference(Border.BackgroundProperty, "Track");
        if (SystemParameters.ClientAreaAnimation)
        {
            var move = new TranslateTransform();
            part.RenderTransform = move;
            bar.IsVisibleChanged += (_, _) => move.BeginAnimation(TranslateTransform.XProperty,
                bar.IsVisible ? new DoubleAnimation(-width * 0.4, width, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }
        return bar;
    }

    // MARK: Tabs

    /// <param name="news">What is new on a tab, in words. It gets a dot.</param>
    public static StackPanel Tabs<T>(IEnumerable<(T Value, string Title)> tabs, T selected, Action<T> changed, (T Tab, string About)? news = null)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (value, title) in tabs)
        {
            var tab = new RadioButton { Content = title, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, selected) };
            tab.SetResourceReference(FrameworkElement.StyleProperty, "Tab");
            if (news is { } n && EqualityComparer<T>.Default.Equals(value, n.Tab))
            {
                tab.Content = Line(6, new TextBlock { Text = title }, Dot(Tone.Info));
                tab.Tip(n.About).Named($"{title}, {n.About}");
            }
            tab.Checked += (_, _) => changed(value);
            line.Children.Add(tab);
        }
        return line;
    }
}

/// <summary>One line of a <see cref="Ui.Combo{T}(IEnumerable{ValueTuple{T, string}}, T, Action{T}, double, string?)"/> list.</summary>
sealed class ChoiceView : ContentControl
{
    public ChoiceView()
    {
        Focusable = false;
        IsTabStop = false;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not Ui.Choice choice) return;
            var text = new TextBlock { Text = choice.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Content = choice.Icon?.Invoke() is FrameworkElement icon ? Ui.IconText(icon, text) : text;
        };
    }
}

/// <summary>What is wrong with a field, in words under it. It goes away as soon as the user changes the field.</summary>
sealed class FieldError : ContentControl
{
    readonly Control[] fields;

    public FieldError(params Control[] fields)
    {
        this.fields = fields;
        Focusable = false;
        Show(null);
        foreach (var box in fields.OfType<TextBox>()) box.TextChanged += (_, _) => Show(null);
    }

    public void Show(string? message)
    {
        Content = message == null ? null : Ui.State(message, Tone.Bad);
        Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        foreach (var box in fields.OfType<TextBox>()) Field.SetError(box, message != null);
        // Read aloud with the field, which gets the cursor right after this.
        foreach (var field in fields) AutomationProperties.SetHelpText(field, message ?? "");
    }

    /// <summary>Shows the message of every check that fails and puts the cursor in the first of them. True when none does.</summary>
    public static bool Passes(params (FieldError Error, bool Ok, string Message)[] checks)
    {
        foreach (var (error, ok, message) in checks) error.Show(ok ? null : message);
        var wrong = checks.FirstOrDefault(c => !c.Ok).Error;
        wrong?.fields.FirstOrDefault()?.Focus();
        return wrong == null;
    }
}

/// <summary>Clips its child to rounded corners, so a highlighted first or last row stays inside its card.</summary>
sealed class RoundClip(double radius) : Decorator
{
    protected override Size ArrangeOverride(Size size)
    {
        var result = base.ArrangeOverride(size);
        Clip = new RectangleGeometry(new Rect(size), radius, radius);
        return result;
    }
}

/// <summary>Builds the app's menus and shows them at a control.</summary>
sealed class Menu : ContextMenu
{
    public Menu() => SetResourceReference(StyleProperty, typeof(ContextMenu));

    /// <param name="detail">A quiet line under the title.</param>
    public Menu Item(string title, Action? action, string? icon = null, bool enabled = true, string? keys = null, bool danger = false, bool check = false, string? detail = null)
    {
        var item = Make(title, icon, enabled, keys, danger);
        item.IsChecked = check;
        if (detail != null)
        {
            var titles = Ui.Titles(title, detail, "Body", wrap: false).Margin(0, 6, 0, 6);
            titles.MaxWidth = 360;
            item.Header = titles;
            item.Named($"{title}, {detail}");
        }
        if (action != null) item.Click += (_, e) => { e.Handled = true; action(); };
        Items.Add(item);
        return this;
    }

    /// <summary>An account as a menu row, with its badge.</summary>
    public Menu Account(Profile profile, Action action, string? keys = null, bool enabled = true, bool filled = true)
    {
        var item = new MenuItem { Header = profile.Name, Icon = new AccountBadge(profile, 18, filled), InputGestureText = keys ?? "", IsEnabled = enabled };
        item.Click += (_, _) => action();
        Items.Add(item);
        return this;
    }

    /// <summary>An account whose row opens a menu of its own.</summary>
    public Menu Account(Profile profile, Action<Menu> fill, string? keys = null, bool enabled = true)
    {
        Sub(profile.Name, fill, enabled: enabled);
        var item = (MenuItem)Items[^1]!;
        item.Icon = new AccountBadge(profile, 18);
        item.InputGestureText = keys ?? "";
        return this;
    }

    public Menu Sub(string title, Action<Menu> fill, string? icon = null, bool enabled = true)
    {
        var item = Make(title, icon, enabled, null, false);
        var inner = new Menu();
        fill(inner);
        foreach (var child in inner.Items.Cast<object>().ToList())
        {
            inner.Items.Remove(child);
            item.Items.Add(child);
        }
        Items.Add(item);
        return this;
    }

    /// <summary>A quiet title above the rows that follow.</summary>
    public Menu Caption(string title)
    {
        var item = new MenuItem { Header = title };
        item.SetResourceReference(StyleProperty, "MenuCaption");
        Items.Add(item);
        return this;
    }

    public Menu Line()
    {
        if (Items.Count > 0 && Items[^1] is not Separator) Items.Add(new Separator());
        return this;
    }

    static MenuItem Make(string title, string? icon, bool enabled, string? keys, bool danger)
    {
        var item = new MenuItem { Header = title, IsEnabled = enabled, InputGestureText = keys ?? "" };
        if (icon != null) item.Icon = new Glyph(icon, 16, danger ? "Bad" : "T2");
        if (danger) item.SetResourceReference(ForegroundProperty, "Bad");
        return item;
    }

    static readonly List<ContextMenu> open = [];

    /// <summary>How many Lanes menus are open; pages wait with redrawing until it is none. The menus are asked, because one that goes away with its window never says that it closed.</summary>
    public static int OpenCount { get { open.RemoveAll(m => !m.IsOpen); return open.Count; } }
    public static event Action? AllClosed;

    /// <summary>Opens the menu under a control, its right edges in line when the control is near the window's right.</summary>
    public static void Show(ContextMenu menu, FrameworkElement at, bool atPointer = false)
    {
        menu.PlacementTarget = at;
        if (!atPointer && at is Button { HorizontalAlignment: HorizontalAlignment.Stretch }) menu.MinWidth = at.ActualWidth + 32;
        menu.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Custom;
        // The menu carries its shadow's margin: 16 at the sides, 8 above.
        if (atPointer) { menu.HorizontalOffset = -14; menu.VerticalOffset = -6; }
        else
            menu.CustomPopupPlacementCallback = (popup, target, _) =>
            {
                var dpi = VisualTreeHelper.GetDpi(at);
                var side = 16 * dpi.DpiScaleX;
                var top = 4 * dpi.DpiScaleY;
                CustomPopupPlacement At(double x, double y) => new(new Point(x, y), PopupPrimaryAxis.Vertical);
                var left = At(-side, target.Height - top);
                var right = At(target.Width - popup.Width + side, target.Height - top);
                var above = At(target.Width - popup.Width + side, -popup.Height + 20 * dpi.DpiScaleY);
                return at.ActualWidth <= 40 || Leaves(at, popup.Width / dpi.DpiScaleX - 2 * 16) ? [right, above, left] : [left, right, above];
            };
        Open(menu);
    }

    /// <summary>Whether something this wide, starting at the control's left edge, would stick out of the window.</summary>
    static bool Leaves(FrameworkElement at, double width) =>
        Window.GetWindow(at) is { } window && at.TranslatePoint(new Point(width, 0), window).X > window.ActualWidth - 8;

    /// <summary>Opens a menu that belongs to no window, such as the one of the notification area icon.</summary>
    public static void ShowAtPointer(ContextMenu menu)
    {
        menu.Placement = PlacementMode.MousePoint;
        Open(menu);
    }

    /// <summary>
    /// The keyboard's ways to the menu that a right click on a row opens: Shift+F10 and the menu key.
    /// The menu key opens it when it goes up, because going up it would close a menu that is open.
    /// </summary>
    public static T OnKeys<T>(T row, Func<ContextMenu> menu) where T : FrameworkElement
    {
        row.KeyDown += (_, e) =>
        {
            if (e.SystemKey != Key.F10 || Keyboard.Modifiers != ModifierKeys.Shift) return;
            e.Handled = true;
            Show(menu(), row);
        };
        row.KeyUp += (_, e) =>
        {
            if (e.Key != Key.Apps) return;
            e.Handled = true;
            Show(menu(), row);
        };
        return row;
    }

    static void Open(ContextMenu menu)
    {
        menu.IsOpen = true;
        Track(menu);
    }

    /// <summary>Counts a menu that is open, until it closes. Menus that WPF opens by itself, such as that of a text field, are handed in here.</summary>
    public static void Track(ContextMenu menu)
    {
        open.Add(menu);
        void Closed(object sender, RoutedEventArgs e)
        {
            menu.Closed -= Closed;
            if (OpenCount == 0) AllClosed?.Invoke();
        }
        menu.Closed += Closed;
    }
}
