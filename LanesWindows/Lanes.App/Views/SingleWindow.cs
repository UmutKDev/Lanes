using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// "Tek pencere": one Lanes window with the accounts in a rail. The chosen
/// account's Claude window is kept over the content area and moves with it;
/// the others are minimised, not quit, and leave the taskbar.
/// </summary>
sealed class SingleWindow : Window
{
    /// <summary>How long Claude may take to show its window before Lanes stops waiting for it.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    readonly AppController controller;
    readonly Rail rail;
    readonly Stage stage;
    readonly Border layer = new() { CornerRadius = new CornerRadius(8, 0, 0, 0), BorderThickness = new Thickness(1, 1, 0, 0) };
    readonly DispatcherTimer follow = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly bool wasOn;
    string? chosenId;
    DateTime waitsUntil;
    /// <summary>The Claude window over the content area, and the window that was in front when Lanes last looked.</summary>
    IntPtr pinned, front;

    Profile? Chosen => chosenId != null && controller.Library.Find(chosenId) is { IsArchived: false } account ? account : null;

    /// <param name="chosen">The account to show first. Its Claude is not started.</param>
    public SingleWindow(AppController controller, string? chosen = null)
    {
        Theme.Prepare(this, WindowKind.Main);
        this.controller = controller;
        wasOn = controller.Settings.SingleWindow;
        Title = "Lanes";
        Width = 1200;
        Height = 800;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        rail = new Rail(this);
        stage = new Stage(this);
        layer.Child = stage;
        layer.SetResourceReference(Border.BackgroundProperty, "Layer");
        layer.SetResourceReference(Border.BorderBrushProperty, "LayerLine");
        var root = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(64) }, new ColumnDefinition() },
            RowDefinitions = { new RowDefinition { Height = new GridLength(40) }, new RowDefinition() },
        };
        root.Children.Add(new TitleStrip(this).At(0, 0, 2));
        root.Children.Add(rail.At(0, 1));
        root.Children.Add(layer.At(1, 1));
        Content = root;
        TitleStrip.KeepInsideWhenMaximised(this, root);

        controller.SingleWindowOwns = p => chosenId != null && p.Id != chosenId;
        controller.Changed += Refresh;
        Theme.Changed += Refresh;
        LocationChanged += (_, _) => Pin();
        // Its place in the window changes too, when the window is maximised.
        layer.SizeChanged += (_, _) => Pin();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) PutAway(null); else Pin(); };
        Activated += (_, _) => Raise();
        follow.Tick += (_, _) => Follow();
        follow.Start();
        Closed += (_, _) =>
        {
            follow.Stop();
            controller.Changed -= Refresh;
            Theme.Changed -= Refresh;
            controller.SingleWindowOwns = null;
            foreach (var p in controller.Library.ActiveProfiles.Where(p => !p.HidesFromTaskbar))
                foreach (var hwnd in controller.WindowsOf(p)) Native.SetTaskbarButton(hwnd, true);
        };
        if (chosen != null && controller.Library.Find(chosen) is { } first) Choose(first);
        else Refresh();
    }

    void Refresh()
    {
        // Turned off in the settings: the accounts go back to windows of their own.
        if (wasOn && !controller.Settings.SingleWindow) { Close(); return; }
        rail.Refresh();
        stage.Refresh();
    }

    // MARK: Choosing an account

    /// <summary>Makes the account the one that is shown and puts the other Claude windows away.</summary>
    void Choose(Profile account)
    {
        chosenId = account.Id;
        pinned = IntPtr.Zero;
        waitsUntil = controller.IsRunning(account) ? DateTime.Now + Patience : DateTime.MinValue;
        PutAway(account);
        foreach (var hwnd in controller.WindowsOf(account)) Native.SetTaskbarButton(hwnd, !account.HidesFromTaskbar);
        Refresh();
        Pin();
    }

    /// <summary>Shows the account's Claude and starts it when it has no window.</summary>
    void Open(Profile account)
    {
        if (account.Id != chosenId) Choose(account);
        if (ClaudeWindow() != IntPtr.Zero) { Pin(); Raise(); return; }
        waitsUntil = DateTime.Now + Patience;
        stage.Refresh();
        controller.Open(account);
    }

    void PutAway(Profile? except)
    {
        foreach (var p in controller.Library.ActiveProfiles.Where(p => p.Id != except?.Id))
            foreach (var hwnd in controller.WindowsOf(p))
            {
                if (!Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_MINIMIZE);
                Native.SetTaskbarButton(hwnd, false);
            }
    }

    void AddAccount()
    {
        var dialog = new AddAccountDialog(controller);
        if (!dialog.Ask(this)) return;
        controller.Add(dialog.Result);
        if (dialog.OpensAfter) Open(dialog.Result); else Choose(dialog.Result);
    }

    // MARK: Claude's window

    /// <summary>The chosen account's window, or zero. Once found it stays the same one, also when Claude opens a second.</summary>
    IntPtr ClaudeWindow()
    {
        if (pinned != IntPtr.Zero && Native.IsWindowVisible(pinned)) return pinned;
        return pinned = Chosen is { } account ? controller.WindowsOf(account).FirstOrDefault() : IntPtr.Zero;
    }

    /// <summary>
    /// Puts Claude's window exactly over the content area. Every number is a real pixel, so
    /// screens with another scale and a maximised window need nothing special.
    /// </summary>
    void Pin()
    {
        if (WindowState == WindowState.Minimized || !IsVisible || PresentationSource.FromVisual(layer) == null) return;
        var hwnd = ClaudeWindow();
        if (hwnd == IntPtr.Zero) return;
        if (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd)) Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
        var from = layer.PointToScreen(new Point(layer.BorderThickness.Left, layer.BorderThickness.Top));
        var to = layer.PointToScreen(new Point(layer.ActualWidth, layer.ActualHeight));
        Native.GetWindowRect(hwnd, out var whole);
        var seen = Native.VisibleRect(hwnd);
        var (left, top) = ((int)Math.Round(from.X) - (seen.Left - whole.Left), (int)Math.Round(from.Y) - (seen.Top - whole.Top));
        var (right, bottom) = ((int)Math.Round(to.X) + (whole.Right - seen.Right), (int)Math.Round(to.Y) + (whole.Bottom - seen.Bottom));
        if ((whole.Left, whole.Top, whole.Right, whole.Bottom) != (left, top, right, bottom))
            // Without waiting: a Claude that hangs must not hold Lanes up.
            Native.SetWindowPos(hwnd, IntPtr.Zero, left, top, right - left, bottom - top, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
    }

    const uint OnlyOrder = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;

    /// <summary>
    /// Lanes came to the front, and with it Claude's window right above it. The keyboard goes to
    /// Claude too, unless the user clicked something of Lanes.
    /// </summary>
    void Raise()
    {
        var hwnd = ClaudeWindow();
        if (hwnd == IntPtr.Zero || WindowState == WindowState.Minimized) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, OnlyOrder | Native.SWP_ASYNCWINDOWPOS);
        if (Native.IsMouseDown()) return;
        // A moment later, because Lanes may be about to open another window of its own.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (IsActive && Menu.OpenCount == 0) Native.SetForegroundWindow(hwnd); });
    }

    /// <summary>
    /// Looks twice a second where Claude's window is. An account that came to the front in
    /// another way, such as a shortcut or a link, becomes the chosen one.
    /// </summary>
    void Follow()
    {
        var now = Native.GetForegroundWindow();
        if (now != front)
        {
            front = now;
            if (controller.ProfileOfProcess(Native.ProcessOf(now)) is { IsArchived: false } account)
            {
                if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
                if (account.Id != chosenId) Choose(account);
                // Lanes stands right behind it, also when it was behind another app.
                Native.SetWindowPos(new WindowInteropHelper(this).Handle, now, 0, 0, 0, 0, OnlyOrder);
            }
        }
        Pin();
        stage.RefreshIfChanged();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.K) controller.Fire(ShortcutTarget.Palette);
        else if (e.Key == Key.N) AddAccount();
        else if (e.Key == Key.OemComma) controller.OpenPage("settings");
        else if (e.Key is >= Key.D1 and <= Key.D9 && controller.Library.ActiveProfiles.ElementAtOrDefault(e.Key - Key.D1) is { } account) Open(account);
        else return;
        e.Handled = true;
    }

    Menu AccountMenu(Profile account)
    {
        var running = controller.IsRunning(account);
        var menu = new Menu();
        menu.Item(L.T("Open"), () => Open(account), "window");
        menu.Item("Claude Code", () => controller.OpenClaudeCode(account), "terminal");
        menu.Folders(controller, account, this).Line();
        menu.Item(L.S("Hesap sayfası", "Account page"), () => controller.OpenPage("account:" + account.Id), "person");
        menu.Rest(controller, account);
        if (running) menu.Line().Quit(controller, account);
        return menu;
    }

    // MARK: The rail

    /// <summary>The accounts as badges, and the ways to the rest of Lanes under them.</summary>
    sealed class Rail(SingleWindow window) : LiveView
    {
        protected override UIElement Build()
        {
            var accounts = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var account in window.controller.Library.ActiveProfiles) accounts.Children.Add(AccountRow(account));
            accounts.Children.Add(Tool("add", L.T("AddAccount"), window.AddAccount).Margin(0, 4));
            var tools = Ui.Stack(4, Tool("search", L.S("Ara ya da aç (Ctrl+K)", "Search or open (Ctrl+K)"), () => window.controller.Fire(ShortcutTarget.Palette)),
                Tool("home", L.S("Lanes sayfaları", "Lanes pages"), () => window.controller.OpenPage("overview")),
                Tool("settings", L.S("Ayarlar", "Settings"), () => window.controller.OpenPage("settings")));
            var dock = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
            dock.Children.Add(tools.Margin(0, 8).Docked(Dock.Bottom));
            dock.Children.Add(new ScrollViewer { Content = accounts, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            return dock;
        }

        RadioButton AccountRow(Profile account)
        {
            var controller = window.controller;
            var running = controller.IsRunning(account);
            string Tip()
            {
                var state = account.IsResting(DateTimeOffset.Now) && account.LimitedUntil is { } until
                    ? L.S($"Dinleniyor, bitiş {Format.Until(until)}", $"Resting until {Format.Until(until)}") : L.T(running ? "Running" : "NotRunning");
                var today = controller.Settings.TracksFrontTime ? controller.FrontToday(account) : 0;
                return $"{account.Name}\n{state}" + (today >= 60 ? L.S($"\nBugün {Format.Duration(today)}", $"\nToday {Format.Duration(today)}") : "");
            }
            var row = new RadioButton { GroupName = "single", IsChecked = account.Id == window.chosenId, HorizontalContentAlignment = HorizontalAlignment.Center, Content = new AccountBadge(account, 32, running) };
            row.SetResourceReference(StyleProperty, "NavRow");
            row.Height = 44;
            Beside(row.Tip(Tip()).Named(Tip().Replace("\n", ", ")));
            // The time goes on while the rail stays as it is.
            row.ToolTipOpening += (_, _) => row.ToolTip = Tip();
            row.Click += (_, _) => window.Open(account);
            row.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu.Show(window.AccountMenu(account), row, atPointer: true); };
            row.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) { e.Handled = true; Menu.Show(window.AccountMenu(account), row); }
                else if (e.Key == Key.Enter) { e.Handled = true; window.Open(account); }
            };
            return row;
        }

        static Button Tool(string icon, string title, Action action)
        {
            var button = Ui.IconButton(icon, title, action, 40);
            button.Content = new Glyph(icon, 20);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            Beside(button);
            return button;
        }

        static void Beside(FrameworkElement element) => ToolTipService.SetPlacement(element, System.Windows.Controls.Primitives.PlacementMode.Right);
    }

    // MARK: The content area

    /// <summary>What stands where Claude's window goes, while there is none.</summary>
    sealed class Stage(SingleWindow window) : LiveView
    {
        enum State { NoClaude, NothingChosen, Closed, Starting, NoWindow, Shown }

        State shown;

        State Now()
        {
            var controller = window.controller;
            if (controller.Installation is not ClaudeInstallation.Standard) return State.NoClaude;
            if (window.Chosen is not { } account) return State.NothingChosen;
            if (window.ClaudeWindow() != IntPtr.Zero) return State.Shown;
            if (DateTime.Now < window.waitsUntil) return State.Starting;
            return controller.IsRunning(account) ? State.NoWindow : State.Closed;
        }

        /// <summary>Waiting ends without anything else changing.</summary>
        public void RefreshIfChanged() { if (Now() != shown) Refresh(); }

        protected override UIElement Build()
        {
            shown = Now();
            var controller = window.controller;
            if (shown == State.NoClaude)
            {
                var store = controller.Installation is ClaudeInstallation.StorePackage;
                return Ui.Empty("warning", L.T(store ? "StoreTitle" : "ClaudeMissingTitle"), L.T(store ? "StoreBody" : "ClaudeMissingBody"),
                    Ui.Button(L.T("Download"), () => AppController.OpenUrl("https://claude.ai/download"), ButtonKind.Primary), Ui.Button(L.T("Recheck"), controller.RecheckInstallation));
            }
            if (window.Chosen is not { } account)
                return Ui.Empty("window", L.S("Bir hesap seç", "Choose an account"),
                    L.S("Claude'u burada açılır, ötekiler arkada bekler.", "Its Claude opens here, the others wait behind it."));
            var open = Ui.Button(L.T("Open"), () => window.Open(account), ButtonKind.Primary);
            open.MinWidth = 96;
            switch (shown)
            {
                case State.Shown: return new Grid();
                case State.Starting:
                    var starting = Ui.Empty(new AccountBadge(account, 56), L.S($"{account.Name} açılıyor", $"Opening {account.Name}"), L.S("Claude'un penceresi birazdan buraya yerleşir.", "Claude's window will be here in a moment."));
                    starting.Children.Add(Ui.Busy().Margin(0, 20));
                    return starting;
                case State.NoWindow:
                    return Ui.Empty(new AccountBadge(account, 56), L.S($"{account.Name} arka planda açık", $"{account.Name} is open in the background"), L.S("Claude çalışıyor ama penceresi kapalı.", "Claude is running, but its window is closed."), open);
                default:
                    var rests = account.IsResting(DateTimeOffset.Now) && account.LimitedUntil != null;
                    return Ui.Empty(new AccountBadge(account, 56, filled: false), L.S($"{account.Name} kapalı", $"{account.Name} is closed"),
                        rests ? L.S($"Bu hesap limitine takıldı ve dinleniyor. Bitiş {Format.Until(account.LimitedUntil!.Value)}.", $"This account hit its limit and rests until {Format.Until(account.LimitedUntil!.Value)}.")
                            : L.S("Açtığında Claude'u burada görünür.", "Open it and its Claude appears here."), open);
            }
        }
    }
}
