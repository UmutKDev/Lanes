using System.Windows;
using Lanes.Core;

namespace Lanes.App;

/// <summary>The parts of an account's menu that the main window and the single window share.</summary>
static class AccountItems
{
    /// <summary>The folders Claude Code can open in with this account: the recent ones it may use, or any other.</summary>
    public static Menu Folders(this Menu menu, AppController controller, Profile account, Window owner) =>
        menu.Sub(L.S("Claude Code klasörü", "Claude Code folder"), folders =>
        {
            foreach (var path in controller.Settings.RecentFolders.Paths.Where(account.AllowsFolder))
                folders.Item(WindowsPath.FileName(path), () => controller.OpenClaudeCode(account, path), "folder");
            if (folders.Items.Count > 0) folders.Line();
            folders.Item(L.S("Klasör seç…", "Choose a folder…"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = AppController.StartFolder(account) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
                if (dialog.ShowDialog(owner) == true) controller.OpenClaudeCode(account, dialog.FolderName);
            }, "folderOpen");
        }, "folder");

    /// <summary>How long the account rests after it hit its Claude limit. The main account doesn't rest.</summary>
    public static Menu Rest(this Menu menu, AppController controller, Profile account) =>
        account.IsDefault ? menu : menu.Sub(L.S("Limite takıldı", "Hit its limit"), rest => rest.RestChoices(controller, account), "moon");

    /// <summary>Each choice stands beside the time it ends.</summary>
    public static void RestChoices(this Menu menu, AppController controller, Profile account)
    {
        menu.Caption(L.S("Dinlensin", "Rest for"));
        foreach (var hours in LimitWatch.PresetHours)
        {
            var title = hours == 24 ? L.S("1 gün", "1 day") : Format.Amount(hours * 60);
            menu.Item(title, () => controller.Rest(account, hours), keys: Format.Until(LimitWatch.Until(hours, DateTimeOffset.Now)));
        }
        if (account.IsResting(DateTimeOffset.Now)) menu.Line().Item(L.S("Dinlenmeyi bitir", "End the rest"), () => controller.Rest(account, null), "sun");
    }

    public static Menu Quit(this Menu menu, AppController controller, Profile account) =>
        menu.Item(L.S("Claude'dan çık", "Quit Claude"), () => controller.Quit(account), "exit");
}
