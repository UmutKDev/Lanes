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
/// the others are minimised, not quit. Lanes' button on the taskbar stands for all of them.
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
    readonly WindowWatcher watcher;
    readonly bool wasOn;
    string? chosenId;
    DateTime waitsUntil;
    /// <summary>The Claude window over the content area, and the window that was in front when Lanes last looked.</summary>
    IntPtr pinned, front;
    /// <summary>While the user moves or resizes Claude's window by its own frame, Lanes leaves it alone.</summary>
    bool userMoves;
    /// <summary>When Lanes last brought Claude's window back from being minimised or maximised.</summary>
    DateTime broughtBack;

    Profile? Chosen => chosenId != null && controller.Library.Find(chosenId) is { IsArchived: false } account ? account : null;

    /// <param name="chosen">The account to show first. Its Claude is not started.</param>
    public SingleWindow(AppController controller, string? chosen = null)
    {
        Theme.Prepare(this, WindowKind.Main);
        this.controller = controller;
        wasOn = controller.Settings.SingleWindow;
        Title = "Lanes";
        (Width, Height) = Theme.StartSize(1200, 800);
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

        controller.SingleWindowOwns = p => chosenId != null && !p.IsArchived;
        controller.Changed += Refresh;
        Theme.Changed += Refresh;
        LocationChanged += (_, _) => Pin();
        // Its place in the window changes too, when the window is maximised.
        layer.SizeChanged += (_, _) => Pin();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) PutAway(null); else { Pin(); Raise(); } };
        Activated += (_, _) => Raise();
        follow.Tick += (_, _) => Follow();
        follow.Start();
        watcher = new WindowWatcher(Native.EVENT_SYSTEM_MOVESIZESTART, Native.EVENT_SYSTEM_MOVESIZEEND, UserMoves);
        Closed += (_, _) =>
        {
            follow.Stop();
            watcher.Dispose();
            controller.Changed -= Refresh;
            Theme.Changed -= Refresh;
            controller.SingleWindowOwns = null;
            GiveButtonsBack(controller.Library.Profiles);
        };
        if (chosen != null && controller.Library.Find(chosen) is { } first) Choose(first);
        else Refresh();
    }

    void Refresh()
    {
        // Turned off in the settings: the accounts go back to windows of their own.
        if (wasOn && !controller.Settings.SingleWindow) { Close(); return; }
        // An account that was archived while its Claude runs has no row here any more, so its button is the only way to it.
        GiveButtonsBack(controller.Library.ArchivedProfiles);
        rail.Refresh();
        stage.Refresh();
    }

    void GiveButtonsBack(IEnumerable<Profile> accounts)
    {
        foreach (var account in accounts.Where(p => !p.HidesFromTaskbar))
            foreach (var hwnd in controller.WindowsOf(account)) Native.SetTaskbarButton(hwnd, true);
    }

    // MARK: Choosing an account

    /// <summary>Makes the account the one that is shown and puts the other Claude windows away.</summary>
    void Choose(Profile account)
    {
        chosenId = account.Id;
        pinned = IntPtr.Zero;
        waitsUntil = controller.IsRunning(account) ? DateTime.Now + Patience : DateTime.MinValue;
        PutAway(account);
        foreach (var hwnd in controller.WindowsOf(account)) Native.SetTaskbarButton(hwnd, false);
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
        return pinned = Chosen is { } account ? controller.WindowsOf(account).FirstOrDefault(Native.IsMainWindow) : IntPtr.Zero;
    }

    bool CanPin => WindowState != WindowState.Minimized && IsVisible && !userMoves && PresentationSource.FromVisual(layer) != null;

    /// <summary>
    /// Puts Claude's window exactly over the content area. Every number is a real pixel, so
    /// screens with another scale and a maximised window need nothing special.
    /// </summary>
    void Pin()
    {
        if (!CanPin) return;
        var hwnd = ClaudeWindow();
        if (hwnd == IntPtr.Zero) return;
        // A window that was maximised before it was minimised comes back maximised first.
        for (var i = 0; i < 2 && (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd)); i++)
        {
            Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
            broughtBack = DateTime.Now;
        }
        var (whole, place) = Place(hwnd);
        if ((whole.Left, whole.Top, whole.Right, whole.Bottom) != (place.Left, place.Top, place.Right, place.Bottom))
            // Without waiting: a Claude that hangs must not hold Lanes up.
            Native.SetWindowPos(hwnd, IntPtr.Zero, place.Left, place.Top, place.Right - place.Left, place.Bottom - place.Top, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
    }

    /// <summary>Where the window is and where it belongs, both with the invisible border around it.</summary>
    (Native.Rect Now, Native.Rect Place) Place(IntPtr hwnd)
    {
        var from = layer.PointToScreen(new Point(layer.BorderThickness.Left, layer.BorderThickness.Top));
        var to = layer.PointToScreen(new Point(layer.ActualWidth, layer.ActualHeight));
        Native.GetWindowRect(hwnd, out var whole);
        var seen = Native.VisibleRect(hwnd);
        var (left, top) = ((int)Math.Round(from.X) - (seen.Left - whole.Left), (int)Math.Round(from.Y) - (seen.Top - whole.Top));
        var (right, bottom) = ((int)Math.Round(to.X) + (whole.Right - seen.Right), (int)Math.Round(to.Y) + (whole.Bottom - seen.Bottom));
        return (whole, new Native.Rect { Left = left, Top = top, Right = right, Bottom = bottom });
    }

    /// <summary>
    /// The user takes hold of Claude's title bar or edge, which look like the window's own. When
    /// they let go, Lanes moves and grows by the same amount.
    /// </summary>
    void UserMoves(uint what, IntPtr hwnd)
    {
        // The end counts for every window, because another account may have been chosen in between.
        userMoves = what == Native.EVENT_SYSTEM_MOVESIZESTART && hwnd == pinned;
        if (userMoves || hwnd != pinned || pinned == IntPtr.Zero) return;
        if (CanPin && WindowState == WindowState.Normal)
        {
            // Dropped at the top of the screen: Windows maximised Claude, so Lanes becomes that big too.
            if (Native.IsZoomed(hwnd)) { WindowState = WindowState.Maximized; Pin(); return; }
            var (now, place) = Place(hwnd);
            var own = new WindowInteropHelper(this).Handle;
            Native.GetWindowRect(own, out var lanes);
            var (left, top) = (lanes.Left + now.Left - place.Left, lanes.Top + now.Top - place.Top);
            var (right, bottom) = (lanes.Right + now.Right - place.Right, lanes.Bottom + now.Bottom - place.Bottom);
            // Claude may stand right at the edge. The strip and the accounts around it must stay on the screen.
            var (area, seen) = (System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea, Native.VisibleRect(hwnd));
            var (x, y) = (seen.Left >= area.Left ? Math.Max(0, area.Left - left) : 0, seen.Top >= area.Top ? Math.Max(0, area.Top - top) : 0);
            (left, top) = (left + x, top + y);
            // Only moved: Lanes keeps its size. Resized or snapped to a side: the other edges stay where they are.
            if (now.Right - now.Left == place.Right - place.Left && now.Bottom - now.Top == place.Bottom - place.Top) (right, bottom) = (right + x, bottom + y);
            Native.SetWindowPos(own, IntPtr.Zero, left, top, right - left, bottom - top, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
        Pin();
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
        Native.Lift(hwnd);
        if (Native.IsMouseDown()) return;
        // A moment later, because Lanes may be about to open another window of its own.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (IsActive && Menu.OpenCount == 0) Native.SetForegroundWindow(Native.GetLastActivePopup(hwnd)); });
    }

    /// <summary>
    /// Looks twice a second where Claude's window is. An account that came to the front in
    /// another way, such as a shortcut or a link, becomes the chosen one.
    /// </summary>
    void Follow()
    {
        var now = Native.GetForegroundWindow();
        var own = new WindowInteropHelper(this).Handle;
        if (now != front)
        {
            front = now;
            // A dialog counts as its window. A small box that floats over other programs is not for Lanes.
            var claude = Native.OwnerOf(now);
            if (Native.IsMainWindow(claude) && controller.ProfileOfProcess(Native.ProcessOf(claude)) is { IsArchived: false } account)
            {
                if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
                if (account.Id != chosenId) Choose(account);
                // Lanes stands right behind it, also when it was behind another app.
                Native.SetWindowPos(own, claude, 0, 0, 0, 0, OnlyOrder);
            }
        }
        // Claude's own buttons work for both windows, because they look like one.
        if (CanPin && pinned != IntPtr.Zero && DateTime.Now - broughtBack > TimeSpan.FromSeconds(2))
        {
            if (Native.IsIconic(pinned)) { WindowState = WindowState.Minimized; return; }
            if (Native.IsZoomed(pinned)) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        Pin();
        // Windows may have refused to put Claude above Lanes while the user clicked something here.
        if (now == own && CanPin && pinned != IntPtr.Zero && !Native.IsMouseDown() && !Native.IsAbove(pinned, own)) Native.Lift(pinned);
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
            var tools = Ui.Stack(4, Tool("search", $"{L.S("Ara ya da aç", "Search or open")} ({window.controller.PaletteKeys})", () => window.controller.Fire(ShortcutTarget.Palette)),
                Tool("home", L.S("Lanes sayfaları", "Lanes pages"), () => window.controller.OpenPage("overview")),
                Tool("settings", L.S("Ayarlar", "Settings"), () => window.controller.OpenPage("settings")));
            var all = new Grid { Margin = new Thickness(4, 0, 4, 8), RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
            all.Children.Add(new ScrollViewer { Content = accounts, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            all.Children.Add(tools.Margin(0, 8).At(0, 1));
            return all;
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
            return Menu.OnKeys(row, () => window.AccountMenu(account));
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
