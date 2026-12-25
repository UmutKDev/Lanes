using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lanes.Core;

namespace Lanes.App;

/// <summary>The first thing a new user sees: four steps with a few words at the left and a picture at the right.</summary>
sealed class TourWindow : Window
{
    public const int Steps = 4;
    const double TextWidth = 428;

    readonly AppController controller;
    readonly Border words = new();
    readonly Border picture = new();
    readonly Border taskbar = new() { Height = 52, BorderThickness = new Thickness(0, 1, 0, 0) };
    readonly StackPanel dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Button skip, back, next, open, add;
    int step;

    public TourWindow(AppController controller, int step = 0)
    {
        Theme.Prepare(this, WindowKind.Main, resizes: false);
        this.controller = controller;
        Width = 860;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        skip = Ui.Button("", Close, ButtonKind.Quiet);
        back = Ui.Button("", () => Go(-1));
        next = Ui.Button("", () => Go(1), ButtonKind.Primary);
        open = Ui.Button("", Close);
        add = Ui.Button("", () => { Close(); ((App)Application.Current).AddAccount(); }, ButtonKind.Primary);
        next.MinWidth = 80;

        var bottom = Ui.Split(dots, Ui.Line(8, skip, back, open, next, add));
        var left = new Border { Child = new DockPanel { Children = { bottom.Docked(Dock.Bottom), words } }, Padding = new Thickness(40, 88, 32, 32), BorderThickness = new Thickness(0, 0, 1, 0) };
        left.SetResourceReference(Border.BackgroundProperty, "Layer");
        left.SetResourceReference(Border.BorderBrushProperty, "LayerLine");
        taskbar.SetResourceReference(Border.BackgroundProperty, "WindowBackground");
        taskbar.SetResourceReference(Border.BorderBrushProperty, "LayerLine");
        var stage = new Border { Child = new Drawn { Child = new DockPanel { Children = { taskbar.Docked(Dock.Bottom), picture } } } };
        stage.SetResourceReference(Border.BackgroundProperty, "Stage");

        var root = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(TextWidth) }, new ColumnDefinition() } };
        root.Children.Add(left);
        root.Children.Add(stage.At(1));
        root.Children.Add(new TitleStrip(this, null) { VerticalAlignment = VerticalAlignment.Top }.At(0, 0, 2));
        Content = root;

        Loaded += (_, _) => (this.step == Steps - 1 ? add : next).Focus();
        Theme.Changed += Restyle;
        Closed += (_, _) =>
        {
            Theme.Changed -= Restyle;
            controller.Settings.FinishedTour = true;
            controller.SaveSettings();
        };
        this.step = Math.Clamp(step, 0, Steps - 1);
        Restyle();
    }

    /// <summary>Everything in the language and colours of now; they can change while the tour is open.</summary>
    void Restyle()
    {
        Title = L.S("Lanes, başlangıç turu", "Lanes, getting started");
        foreach (var (button, title) in new[]
        {
            (skip, L.S("Turu atla", "Skip the tour")), (back, L.S("Geri", "Back")), (next, L.S("Devam", "Next")),
            (open, L.S("Lanes'i aç", "Open Lanes")), (add, L.T("AddAccount")),
        })
        {
            ((TextBlock)button.Content).Text = title;
            button.Named(title);
        }
        Show(step);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Right) Go(1);
        else if (e.Key == Key.Left) Go(-1);
        else return;
        e.Handled = true;
    }

    // MARK: From step to step

    void Go(int by)
    {
        if (step + by is < 0 or >= Steps) return;
        Show(step + by);
        (step == Steps - 1 ? add : next).Focus();
        if (!SystemParameters.ClientAreaAnimation) return;
        SlideIn(words, by * 16);
        SlideIn(picture, by * 24);
    }

    static void SlideIn(FrameworkElement part, double from)
    {
        var time = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var move = new TranslateTransform();
        part.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, time) { EasingFunction = ease });
        part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
    }

    void Show(int index)
    {
        step = index;
        dots.Children.Clear();
        for (var i = 0; i < Steps; i++)
        {
            var dot = new Border { Width = i == step ? 16 : 6, Height = 4, CornerRadius = new CornerRadius(2) };
            dot.SetResourceReference(Border.BackgroundProperty, i == step ? "Acc" : "Stub");
            dots.Children.Add(dot.Margin(i > 0 ? 6 : 0));
        }
        dots.Named(L.S($"Adım {step + 1} / {Steps}", $"Step {step + 1} of {Steps}"));
        var isLast = step == Steps - 1;
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        back.Visibility = When(step > 0);
        skip.Visibility = next.Visibility = When(!isLast);
        open.Visibility = add.Visibility = When(isLast);
        (words.Child, picture.Child) = step switch
        {
            0 => (Welcome(), new LanesLogo(148)),
            1 => (SideBySide(), Windows()),
            2 => (SignIn(), Code()),
            _ => (More(), Tools()),
        };
        taskbar.Child = Taskbar(step switch { < 2 => [Main, Work, Client], _ => [Main, Work] }, step is 1 or 2 ? Work : null);
    }

    // MARK: The words

    static StackPanel Words(string title, string text, params (FrameworkElement Mark, string Title, string Text)[] points)
    {
        var stack = Ui.Stack(8, Ui.Text(title, "Tour", wrap: true), Ui.Text(text, "Intro", wrap: true));
        for (var i = 0; i < points.Length; i++)
        {
            var (mark, name, about) = points[i];
            var place = new Border { Child = mark, Width = 24, Height = 20, VerticalAlignment = VerticalAlignment.Top };
            stack.Children.Add(new DockPanel { Children = { place.Margin(0, 0, 14).Docked(Dock.Left), Ui.Titles(name, about) } }.Margin(0, i == 0 ? 28 : 16));
        }
        return stack;
    }

    static Glyph Mark(string icon) => new(icon, 20, "T1");

    static UIElement Welcome() => Words(L.S("Lanes'e hoş geldin", "Welcome to Lanes"),
        L.S("Claude masaüstü uygulamasını birden çok hesapla aynı anda kullan. Hesap değiştirmek için çıkış yapman gerekmez.",
            "Use the Claude desktop app with several accounts at once. You never sign out to switch."),
        (Mark("folder"), L.S("Her hesabın kendi klasörü var", "Every account has its own folder"), L.S("Girişi ve ayarları ayrı durur.", "Its sign-in and settings stay apart.")),
        (Mark("taskbar"), L.S("Her hesabın kendi düğmesi var", "Every account has its own button"), L.S("Görev çubuğunda rengiyle ve harfiyle görünür.", "You know it on the taskbar by its color and letter.")),
        (Mark("shield"), L.S("Verilerin bu bilgisayarda kalır", "Your data stays on this computer"), L.S("Lanes parolalarını ve sohbetlerini okumaz.", "Lanes doesn't read your passwords or chats.")));

    static UIElement SideBySide() => Words(L.S("Hesaplar yan yana", "Accounts side by side"),
        L.S("Her hesabın ayrı bir penceresi var. Birinden ötekine tek tıkla geçersin.",
            "Every account has a window of its own. Move between them with one click."),
        (new AccountBadge(Work.Color, Work.Letter, 20), L.S("Dolu rozet", "Filled badge"), L.S("Hesabın Claude'u açık.", "The account's Claude is open.")),
        (new AccountBadge(Work.Color, Work.Letter, 20, filled: false), L.S("Çerçeveli rozet", "Outlined badge"), L.S("Hesabın Claude'u kapalı.", "The account's Claude is closed.")),
        (Mark("moon"), L.S("Ay simgesi", "Moon"), L.S("Hesap limitine takıldı ve dinleniyor.", "The account hit its limit and is resting.")));

    static UIElement SignIn()
    {
        static TextBlock Number(int n)
        {
            var number = Ui.Text(n.ToString(), "Row").Digits();
            number.HorizontalAlignment = HorizontalAlignment.Center;
            return number;
        }
        return Words(L.S("Hesap ekle, giriş yap", "Add and sign in"),
            L.S("Yeni hesabın Claude'u ayrı bir pencerede açılır. Orada bir kez giriş yaparsın.", "A new account's Claude opens in its own window. You sign in there once."),
            (Number(1), L.S("E-posta adresinle devam et", "Continue with your email address"), L.S("Google ile giriş ana hesaba dönebilir.", "Google may bring you back to the main account.")),
            (Number(2), L.S("E-postadaki bağlantıya tıklama", "Don't click the link in the email"), L.S("Bağlantı ana hesapta açılır.", "It opens in the main account.")),
            (Number(3), L.S("Gelen kodu yeni pencereye yaz", "Type the code into the new window"), L.S("Kodla her zaman doğru hesaba giriş yaparsın.", "With the code you always sign in to the right account.")));
    }

    UIElement More() => Words(L.S("Gerisi elinin altında", "The rest is close by"),
        L.S("Şimdi ikinci hesabını ekleyebilir ya da önce Lanes'e göz atabilirsin.", "Add your second account now, or have a look around Lanes first."),
        (Mark("search"), L.S("Ara ya da aç", "Search or open"), controller.Settings.Shortcuts.For(ShortcutTarget.Palette) is { } keys
            ? L.S($"Her programdan {keys} ile hesap, klasör ya da oturum bul.", $"Find an account, folder or session from any program with {keys}.")
            : L.S("Ctrl+K ile hesap, klasör ya da oturum bul.", "Find an account, folder or session with Ctrl+K.")),
        (Mark("scenes"), L.S("Sahneler", "Scenes"), L.S("Birlikte kullandığın hesapları tek tıkla aç.", "Open the accounts you use together with one click.")),
        (Mark("link"), L.S("Bağlantılar", "Links"), L.S("Claude bağlantılarını istediğin hesapta aç.", "Open Claude links in the account you choose.")));

    // MARK: The pictures

    sealed record Demo(ProfileColor Color, string Name)
    {
        public string Letter => Profile.DefaultMonogram(Name);
        public AccountBadge Badge(double size, bool filled = true) => new(Color, Letter, size, filled);
    }

    static Demo Main => new(ProfileColor.Blue, L.T("MainAccount"));
    static Demo Work => new(ProfileColor.Orange, L.S("İş", "Work"));
    static Demo Client => new(ProfileColor.Green, L.S("Müşteri", "Client"));

    /// <summary>A picture made of real controls: nothing in it can be clicked, reached with Tab or read aloud.</summary>
    sealed class Drawn : Decorator
    {
        public Drawn()
        {
            IsHitTestVisible = false;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Silent(this);

        sealed class Silent(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override List<AutomationPeer>? GetChildrenCore() => null;
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
    }

    static ContentControl Floating(UIElement content, double width)
    {
        var card = new ContentControl { Content = content, Width = width };
        card.SetResourceReference(StyleProperty, "Floating");
        return card;
    }

    static Border Fill(string brush, double width, double height, double radius)
    {
        var fill = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), HorizontalAlignment = HorizontalAlignment.Left };
        fill.SetResourceReference(Border.BackgroundProperty, brush);
        return fill;
    }

    static Border TextLine(double width) => Fill("Track", width, 5, 2.5);

    static Border Line(UIElement child, Thickness edge)
    {
        var border = new Border { Child = child, BorderThickness = edge };
        border.SetResourceReference(Border.BorderBrushProperty, "Hair");
        return border;
    }

    static UIElement Taskbar(Demo[] open, Demo? front)
    {
        var start = new Grid { Width = 16, Height = 16 };
        for (var i = 0; i < 4; i++)
        {
            var pane = Fill("T2", 7, 7, 1);
            pane.HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            pane.VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            start.Children.Add(pane);
        }
        static Grid Button(FrameworkElement icon, Border? mark = null)
        {
            var button = new Grid { Width = 44, Height = 51 };
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            button.Children.Add(icon);
            if (mark != null)
            {
                mark.HorizontalAlignment = HorizontalAlignment.Center;
                mark.VerticalAlignment = VerticalAlignment.Bottom;
                button.Children.Add(mark.Margin(0, 0, 0, 5));
            }
            return button;
        }
        var line = Ui.Line(0, [Button(start), Button(new Glyph("search", 20, "T2")), Button(new Glyph("folder", 20, "T2")),
            .. open.Select(a => Button(a.Badge(28), Fill(a == front ? "Acc" : "SwOff", a == front ? 16 : 6, 3, 1.5)))]);
        line.HorizontalAlignment = HorizontalAlignment.Center;
        return line;
    }

    /// <summary>A small Claude window with the account's badge in its title.</summary>
    static ContentControl ClaudeWindow(Demo account, double width, double height, UIElement body)
    {
        var buttons = Ui.Line(9, new Glyph("subtract", 10, "T3"), new Glyph("maximize", 10, "T3"), new Glyph("dismiss", 10, "T3"));
        var title = Ui.Split(Ui.Line(8, account.Badge(16), Ui.Text(account.Name, "Label", "T1")), buttons);
        title.Height = 30;
        var head = Line(title.Margin(10, 0, 10), new Thickness(0, 0, 0, 1));
        head.SetResourceReference(Border.BackgroundProperty, "Sub");
        var window = Floating(new RoundClip(7) { Child = new DockPanel { Children = { head.Docked(Dock.Top), body } } }, width);
        window.Height = height;
        window.HorizontalAlignment = HorizontalAlignment.Left;
        window.VerticalAlignment = VerticalAlignment.Top;
        return window;
    }

    static UIElement Chat()
    {
        var chats = Line(Ui.Stack(11, TextLine(40), TextLine(50), TextLine(34), TextLine(46)).Margin(12, 14, 0, 0), new Thickness(0, 0, 1, 0));
        chats.Width = 74;
        var asked = new Border { Child = TextLine(76), Padding = new Thickness(10, 9, 10, 9), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Right };
        asked.SetResourceReference(Border.BackgroundProperty, "Sub");
        var field = new Border { Child = Ui.Split(TextLine(60), Fill("Track", 16, 16, 4)), Padding = new Thickness(10, 5, 5, 5), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        field.SetResourceReference(Border.BorderBrushProperty, "CardLine");
        var talk = new DockPanel { LastChildFill = false, Children = { asked.Docked(Dock.Top), Ui.Stack(8, TextLine(138), TextLine(120), TextLine(92)).Margin(0, 14).Docked(Dock.Top), field.Docked(Dock.Bottom) } };
        return new DockPanel { Children = { chats.Docked(Dock.Left), talk.Margin(14, 12, 12, 10) } };
    }

    static UIElement Centred(double width, double height, params (FrameworkElement Part, double X, double Y)[] parts)
    {
        var canvas = new Canvas { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (part, x, y) in parts)
        {
            Canvas.SetLeft(part, x);
            Canvas.SetTop(part, y);
            canvas.Children.Add(part);
        }
        return canvas;
    }

    static UIElement Windows()
    {
        const double width = 260, height = 176;
        return Centred(width + 2 * 52, height + 2 * 66,
            (ClaudeWindow(Client, width, height, Chat()), 0, 0),
            (ClaudeWindow(Main, width, height, Chat()), 52, 66),
            (ClaudeWindow(Work, width, height, Chat()), 104, 132));
    }

    /// <summary>The email with its link crossed out, and the code from it in the new account's window.</summary>
    static UIElement Code()
    {
        var link = Ui.Text(L.S("Giriş bağlantısı", "Sign-in link"), "Body", "T3");
        link.TextDecorations = TextDecorations.Strikethrough;
        var mail = Floating(Ui.Stack(0,
            Line(Ui.Line(10, new Glyph("mail", 16, "T2"), Ui.Text(L.S("Claude'dan gelen e-posta", "The email from Claude"), "Label", "T1")).Margin(14, 0, 14), new Thickness(0, 0, 0, 1)),
            Ui.Split(link, new Glyph("dismiss", 16, "Bad")).Margin(14, 14, 14),
            Ui.Split(Ui.Stack(0, Ui.Text(L.S("Giriş kodu", "Sign-in code"), "Caption"), Ui.Text("482 916", "Number")), new Glyph("checkCircle", 20, "Ok")).Margin(14, 10, 14, 14)), 244);
        ((FrameworkElement)((StackPanel)mail.Content).Children[0]).Height = 36;

        var digits = Ui.Line(6, "482916".Select((digit, i) =>
        {
            var text = Ui.Text(digit.ToString(), "Subtitle").Digits();
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            var box = new Border { Child = text, Width = 32, Height = 38, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            box.SetResourceReference(Border.BackgroundProperty, "Field");
            box.SetResourceReference(Border.BorderBrushProperty, "CtlLine2");
            return (UIElement)box.Margin(i == 3 ? 8 : 0);
        }).ToArray());
        digits.HorizontalAlignment = HorizontalAlignment.Center;
        var title = Ui.Text(L.S("Kodu gir", "Enter the code"), "Subtitle");
        var about = Ui.Text(L.S("Az önce e-postana geldi", "We just emailed it to you"), "Caption");
        title.HorizontalAlignment = about.HorizontalAlignment = HorizontalAlignment.Center;
        var form = Ui.Stack(0, title, about.Margin(0, 2), digits.Margin(0, 16));
        form.VerticalAlignment = VerticalAlignment.Center;
        return Centred(364, 308, (ClaudeWindow(Work, 296, 200, form), 0, 108), (mail, 120, 0));
    }

    /// <summary>The palette, a scene and a link rule, as they look in Lanes.</summary>
    UIElement Tools()
    {
        static Border Badges(params Demo[] accounts) => new() { Child = Ui.Line(4, accounts.Select(a => (UIElement)a.Badge(20)).ToArray()) };
        static FrameworkElement Found(Demo account, bool isOpen, bool selected)
        {
            var row = new Border { Child = Ui.Line(10, account.Badge(20, isOpen), Ui.Text(account.Name, "Row"), Ui.Text(L.T(isOpen ? "Running" : "NotRunning"), "Caption")), Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 0, 8, 0) };
            if (selected) row.SetResourceReference(Border.BackgroundProperty, "AccSoft");
            return row.Margin(6, 0, 6);
        }
        var search = Line(Ui.Split(Ui.Line(10, new Glyph("search", 16, "T2"), Ui.Text(L.S("Ara ya da aç", "Search or open"), "Body", "T3")), Ui.KeyCaps(controller.PaletteKeys)).Margin(14, 0, 12), new Thickness(0, 0, 0, 1));
        search.Height = 42;
        var palette = Floating(Ui.Stack(0, search, Found(Main, true, selected: true).Margin(6, 6, 6), Found(Work, true, selected: false), Found(Client, false, selected: false).Margin(6, 0, 6, 6)), 340);
        static ContentControl Card(string icon, string title, string text, UIElement right) => Floating(Ui.Row(title, text, right, new Glyph(icon, 20, "T2"), minHeight: 58), 340);
        var scene = Card("scenes", L.S("Sabah", "Morning"), $"{Format.Weekdays([2, 3, 4, 5, 6])} {Format.Time(9 * 60)}", Badges(Main, Work));
        var rule = Card("link", "Slack", L.S("Bağlantıları bu hesapta açılır", "Its links open in this account"), Badges(Work));
        return Centred(340, 311, (palette, 0, 0), (scene, 0, 173), (rule, 0, 247));
    }
}
