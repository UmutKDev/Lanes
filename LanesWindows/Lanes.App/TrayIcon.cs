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
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) showWindow(); };
        icon.ContextMenuStrip.Opening += (_, _) => Rebuild();
        controller.Changed += UpdateTip;
        Rebuild();
        UpdateTip();
    }

    void UpdateTip()
    {
        var text = L.F("TrayTip", controller.Running.Select(r => r.ProfileId).Distinct().Count());
        icon.Text = text.Length > 63 ? text[..63] : text;
    }

    void Rebuild()
    {
        var menu = icon.ContextMenuStrip!;
        foreach (var item in menu.Items.OfType<Forms.ToolStripItem>().ToList()) { menu.Items.Remove(item); item.Dispose(); }
        foreach (var profile in controller.Library.ActiveProfiles)
        {
            var running = controller.IsRunning(profile);
            var item = new Forms.ToolStripMenuItem(profile.Name, IconFactory.Draw(profile.Color, profile.Monogram, 16), (_, _) => controller.Open(profile))
            {
                Font = running ? new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) : menu.Font,
                ShortcutKeyDisplayString = running ? L.T("Running") : "",
                ToolTipText = profile.Email,
            };
            menu.Items.Add(item);
        }
        if (controller.Library.Scenes.Count > 0)
        {
            var scenes = new Forms.ToolStripMenuItem(L.S("Sahneler", "Scenes"));
            foreach (var scene in controller.Library.Scenes) scenes.DropDownItems.Add(scene.Name, null, (_, _) => controller.OpenScene(scene));
            menu.Items.Add(scenes);
        }
        var code = new Forms.ToolStripMenuItem("Claude Code");
        foreach (var profile in controller.Library.ActiveProfiles)
            code.DropDownItems.Add(profile.Name, IconFactory.Draw(profile.Color, profile.Monogram, 16), (_, _) => controller.OpenClaudeCode(profile));
        menu.Items.Add(code);
        var limit = new Forms.ToolStripMenuItem(L.S("Limite Takıldı", "Hit the Limit"));
        foreach (var profile in controller.Library.ActiveProfiles.Where(p => !p.IsDefault))
        {
            var item = new Forms.ToolStripMenuItem(profile.Name) { Checked = profile.IsResting(DateTimeOffset.Now) };
            foreach (var hours in LimitWatch.PresetHours)
                item.DropDownItems.Add(L.S($"{hours} saat dinlensin", $"Rest for {hours} h"), null, (_, _) => controller.Rest(profile, hours));
            if (item.Checked) item.DropDownItems.Add(L.S("Dinlenmeyi bitir", "End the rest"), null, (_, _) => controller.Rest(profile, null));
            limit.DropDownItems.Add(item);
        }
        if (limit.DropDownItems.Count > 0) menu.Items.Add(limit);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.S("Komut Paleti…", "Command Palette…"), null, (_, _) => controller.Fire(ShortcutTarget.Palette));
        menu.Items.Add(L.T("ShowLanes"), null, (_, _) => showWindow());
        var startup = new Forms.ToolStripMenuItem(L.T("StartWithWindows")) { Checked = controller.Settings.StartsWithWindows };
        startup.Click += (_, _) => { controller.Settings.StartsWithWindows = !controller.Settings.StartsWithWindows; controller.SaveSettings(); };
        menu.Items.Add(startup);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("Quit"), null, (_, _) => quit());
    }

    /// <summary>A Windows notification from Lanes' icon.</summary>
    public void ShowNotification(string title, string body)
    {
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
