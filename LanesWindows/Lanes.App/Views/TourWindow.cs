using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lanes.App;

/// <summary>A short getting started tour on first launch.</summary>
sealed class TourWindow : Window
{
    readonly AppController controller;
    int step;
    readonly StackPanel body = new() { Margin = new Thickness(28, 24, 28, 12) };
    readonly Button next;
    readonly Button back;

    static readonly (string Tr, string En, string TrBody, string EnBody)[] Steps =
    [
        ("Lanes'e hoş geldin", "Welcome to Lanes",
         "Lanes, Claude masaüstü uygulamasını birden çok hesapla aynı anda açar. Her hesabın kendi klasörü, rengi ve görev çubuğu düğmesi olur.",
         "Lanes opens the Claude desktop app with several accounts at once. Each account gets its own folder, color and taskbar button."),
        ("Hesap ekle", "Add an account",
         "Hesap Ekle'ye bas, bir ad ve renk seç. Lanes o hesabın Claude'unu açar; içinde bir kez giriş yaparsın. Ana hesap, Claude'un kendi klasörünü kullanır.",
         "Press Add Account and pick a name and color. Lanes opens that account's Claude; you sign in once. The main account uses Claude's own folder."),
        ("Claude Code ve oturumlar", "Claude Code and sessions",
         "Her hesabın Claude Code'u ayrı çalışır. Limiti dolan bir hesabın oturumunu Oturumlar sayfasından başka bir hesaba taşıyabilirsin.",
         "Each account's Claude Code runs on its own. When an account hits its limit, move its session to another account from the Sessions page."),
        ("Bağlantılar ve kısayollar", "Links and shortcuts",
         "Bağlantılar sayfasından claude:// bağlantılarının hangi hesapta açılacağını seç. Ctrl+Alt+L Lanes'i, Ctrl+Alt+Space komut paletini açar.",
         "On the Links page, choose which account opens claude:// links. Ctrl+Alt+L shows Lanes, Ctrl+Alt+Space opens the command palette."),
    ];

    public TourWindow(AppController controller)
    {
        this.controller = controller;
        Title = "Lanes";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico"));
        next = Ui.Button("", Next, primary: true);
        back = Ui.Button(L.S("Geri", "Back"), () => { step = Math.Max(0, step - 1); Show(step); });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(28, 0, 28, 20) };
        buttons.Children.Add(back);
        buttons.Children.Add(next);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;
        Closed += (_, _) => { controller.Settings.FinishedTour = true; controller.SaveSettings(); };
        Show(0);
    }

    void Show(int index)
    {
        var (tr, en, trBody, enBody) = Steps[index];
        body.Children.Clear();
        body.Children.Add(Ui.Text($"{index + 1} / {Steps.Length}", 12, brush: (Brush)Application.Current.FindResource("Subtle")));
        var title = Ui.Text(L.S(tr, en), 22, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 6, 0, 10);
        body.Children.Add(title);
        body.Children.Add(Ui.Text(L.S(trBody, enBody), 14));
        back.IsEnabled = index > 0;
        next.Content = index == Steps.Length - 1 ? L.S("Başla", "Get Started") : L.S("İleri", "Next");
    }

    void Next()
    {
        if (step == Steps.Length - 1) { Close(); return; }
        Show(++step);
    }
}
