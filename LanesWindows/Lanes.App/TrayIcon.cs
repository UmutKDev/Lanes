using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Lanes.App.Platform;
using Lanes.Core;
using Forms = System.Windows.Forms;

namespace Lanes.App;

/// <summary>Lanes' icon in the notification area, with every account one click away.</summary>
sealed class TrayIcon : IDisposable
{
    readonly AppController controller;
    readonly Forms.NotifyIcon icon;
    readonly Action showWindow;
    readonly Action quit;
    Menu? open;
    /// <summary>What a click on the notification that is shown does.</summary>
    Action? notified;

    public TrayIcon(AppController controller, Action showWindow, Action quit)
    {
        this.controller = controller;
        this.showWindow = showWindow;
        this.quit = quit;
        var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Lanes.ico"))!.Stream;
        icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Lanes",
            Visible = true,
        };
        icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) showWindow();
            else if (e.Button == Forms.MouseButtons.Right) ShowMenu();
        };
        icon.BalloonTipClicked += (_, _) => notified?.Invoke();
        controller.Changed += UpdateTip;
        UpdateTip();
    }

    void UpdateTip()
    {
        var text = L.F("TrayTip", controller.Running.Select(r => r.ProfileId).Distinct().Count());
        icon.Text = text.Length > 63 ? text[..63] : text;
    }

    void ShowMenu()
    {
        if (open != null) open.IsOpen = false;
        open = MakeMenu(controller, showWindow, quit);
        Menu.ShowAtPointer(open);
        // Only a menu in the foreground closes when the user clicks somewhere else.
        if (System.Windows.PresentationSource.FromVisual(open) is HwndSource source) Native.SetForegroundWindow(source.Handle);
    }

    public static Menu MakeMenu(AppController controller, Action showWindow, Action quit)
    {
        var menu = new Menu();
        foreach (var account in controller.Library.ActiveProfiles)
        {
            var resting = account.IsResting(DateTimeOffset.Now) && account.LimitedUntil != null;
            var state = resting ? L.S($"Dinleniyor, bitiş {Format.Until(account.LimitedUntil!.Value)}", $"Resting until {Format.Until(account.LimitedUntil!.Value)}")
                : controller.IsRunning(account) ? L.T("Running") : "";
            menu.Account(account, () => controller.Open(account), state, filled: controller.IsRunning(account));
        }
        menu.Line();
        menu.Sub("Claude Code", code =>
        {
            foreach (var account in controller.Library.ActiveProfiles) code.Account(account, () => controller.OpenClaudeCode(account));
        }, "terminal");
        if (controller.Library.Scenes.Count > 0)
            menu.Sub(L.S("Sahneler", "Scenes"), scenes =>
            {
                foreach (var scene in controller.Library.Scenes) scenes.Item(scene.Name, () => controller.OpenScene(scene));
            }, "scenes");
        // Needed at the moment the limit hits, while Claude is in front and Lanes is closed.
        var others = controller.Library.ActiveProfiles.Where(p => !p.IsDefault).ToList();
        if (others.Count > 0)
            menu.Sub(L.S("Limite takıldı", "Hit its limit"), limit =>
            {
                foreach (var account in others) limit.Account(account, rest => rest.RestChoices(controller, account));
            }, "moon");
        menu.Line();
        menu.Item(L.T("ShowLanes"), showWindow, "window");
        menu.Item(L.S("Ara ya da aç…", "Search or open…"), () => controller.Fire(ShortcutTarget.Palette), "search", keys: controller.Settings.Shortcuts.For(ShortcutTarget.Palette)?.ToString());
        menu.Line();
        menu.Item(L.T("Quit"), quit, "exit");
        return menu;
    }

    /// <summary>A Windows notification from Lanes' icon.</summary>
    public void ShowNotification(string title, string body, Action? clicked = null)
    {
        notified = clicked;
        icon.BalloonTipTitle = title.Length > 63 ? title[..63] : title;
        icon.BalloonTipText = body.Length > 255 ? body[..255] : body;
        icon.BalloonTipIcon = Forms.ToolTipIcon.None;
        icon.ShowBalloonTip(5000);
    }

    public void Dispose()
    {
        controller.Changed -= UpdateTip;
        icon.Visible = false;
        icon.Dispose();
    }
}
