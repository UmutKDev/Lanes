using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lanes.App;

/// <summary>A dialog in Lanes' own look: a title, content, and buttons on a quiet footer. The window behind it is dimmed.</summary>
class Dialog : Window
{
    protected StackPanel Body { get; } = new();
    readonly Grid footer = new();
    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    public Dialog(string title, double width)
    {
        Theme.Prepare(this, WindowKind.Dialog);
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var heading = Ui.Text(title, "Dialog", wrap: true).Margin(24, 20, 24, 0);
        heading.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        footer.Children.Add(buttons);
        var foot = new Border { Child = footer, Padding = new Thickness(24, 16, 24, 16), BorderThickness = new Thickness(0, 1, 0, 0) };
        foot.SetResourceReference(Border.BackgroundProperty, "Sub");
        foot.SetResourceReference(Border.BorderBrushProperty, "Hair");
        var dock = new DockPanel();
        dock.Children.Add(heading.Docked(Dock.Top));
        dock.Children.Add(foot.Docked(Dock.Bottom));
        dock.Children.Add(new ScrollViewer { Content = Body.Margin(24, 12, 24, 24), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = Theme.Edge(dock);
        PreviewKeyDown += (_, e) =>
        {
            // An open list and a field that waits for keys take Esc for themselves.
            if (e.Key != Key.Escape || Keyboard.FocusedElement is ShortcutBox or ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
            e.Handled = true;
            Close();
        };
    }

    /// <summary>The buttons, the main one first. It stands at the left of "Vazgeç", as in Windows.</summary>
    protected void Buttons(Button main, Button? cancel = null, UIElement? left = null)
    {
        buttons.Children.Clear();
        main.MinWidth = 96;
        main.IsDefault = true;
        buttons.Children.Add(main);
        if (cancel != null)
        {
            cancel.MinWidth = 96;
            cancel.IsCancel = true;
            buttons.Children.Add(cancel.Margin(8));
        }
        if (left is FrameworkElement fe)
        {
            fe.HorizontalAlignment = HorizontalAlignment.Left;
            fe.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(fe);
        }
    }

    /// <summary>Shows the dialog over its owner with the owner dimmed. True when the main action was chosen.</summary>
    public bool Ask(Window? owner)
    {
        Owner = owner is { IsVisible: true } ? owner : null;
        if (Owner == null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // The buttons at the bottom must not end up behind the taskbar, also when the dialog grows while it is open.
        var room = Owner == null ? SystemParameters.WorkArea : Theme.RoomOf(Owner);
        MaxHeight = Math.Min(720, room.Height - 24);
        SizeChanged += (_, _) => { if (Top + ActualHeight > room.Bottom - 8) Top = Math.Max(room.Top, room.Bottom - 8 - ActualHeight); };
        var root = Owner?.Content as Grid;
        var smoke = new Border { IsHitTestVisible = false };
        smoke.SetResourceReference(Border.BackgroundProperty, "Smoke");
        if (root != null)
        {
            Grid.SetRowSpan(smoke, 100);
            Grid.SetColumnSpan(smoke, 100);
            root.Children.Add(smoke);
        }
        try { return ShowDialog() == true; }
        finally { root?.Children.Remove(smoke); }
    }

    // MARK: Ready-made questions

    /// <summary>Asks before something that can't be taken back, or is easy to regret.</summary>
    public static bool Confirm(Window? owner, string title, string body, string action, bool danger = false, UIElement? details = null)
        => new Question(title, body, action, danger, details).Ask(owner);

    /// <summary>Tells the user something they have to know, with one button.</summary>
    public static void Tell(Window? owner, string title, string body) => new Question(title, body, null, false, null).Ask(owner);

    internal sealed class Question : Dialog
    {
        public Question(string title, string body, string? action, bool danger, UIElement? details) : base(title, 432)
        {
            Body.Children.Add(Ui.Text(body, "Body", "T2", wrap: true));
            if (details != null) Body.Children.Add(((FrameworkElement)details).Margin(0, 14));
            if (action == null) { Buttons(Ui.Button(L.S("Tamam", "OK"), () => DialogResult = true, ButtonKind.Primary)); return; }
            var cancel = Ui.Button(L.S("Vazgeç", "Cancel"), Close);
            Buttons(Ui.Button(action, () => DialogResult = true, danger ? ButtonKind.DangerFill : ButtonKind.Primary), cancel);
            // Enter must not delete anything by accident.
            if (danger) Loaded += (_, _) => cancel.Focus();
        }
    }
}
