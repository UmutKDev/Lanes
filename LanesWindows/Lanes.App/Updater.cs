using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Lanes.App;

/// <summary>
/// Updates from GitHub Releases. Windows releases are tagged
/// <c>windows-v&lt;version&gt;</c> and carry <c>Lanes-Setup-x64.exe</c> and
/// <c>Lanes-Setup-arm64.exe</c>. The installer runs silently and starts
/// Lanes again.
/// </summary>
static class Updater
{
    const string Releases = "https://api.github.com/repos/UmutKDev/Lanes/releases?per_page=30";
    public sealed record Release(Version Version, string Tag, string AssetUrl, string PageUrl);

    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0);
    public static Release? Available { get; private set; }
    public static string AssetName => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "Lanes-Setup-arm64.exe" : "Lanes-Setup-x64.exe";

    static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Lanes-Windows/{Current.ToString(3)}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<Release?> Check()
    {
        using var client = Client();
        var json = JsonNode.Parse(await client.GetStringAsync(Releases)) as JsonArray;
        Release? best = null;
        foreach (var r in json ?? [])
        {
            if (r is not JsonObject release || release["draft"]?.GetValue<bool>() == true || release["prerelease"]?.GetValue<bool>() == true) continue;
            var tag = release["tag_name"]?.GetValue<string>() ?? "";
            if (!tag.StartsWith("windows-v", StringComparison.Ordinal) || !Version.TryParse(tag["windows-v".Length..].Split('-')[0], out var version)) continue;
            var asset = (release["assets"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(a => a["name"]?.GetValue<string>() == AssetName);
            var url = asset?["browser_download_url"]?.GetValue<string>();
            if (url == null || !url.StartsWith("https://github.com/UmutKDev/Lanes/releases/download/", StringComparison.Ordinal)) continue;
            if (best == null || version > best.Version) best = new(version, tag, url, release["html_url"]?.GetValue<string>() ?? "");
        }
        Available = best != null && best.Version > Current ? best : null;
        return Available;
    }

    public static async Task CheckInBackground(AppController controller, TrayIcon? tray)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            if (await Check() is { } release)
                tray?.ShowNotification("Lanes", L.S($"Lanes {release.Version.ToString(3)} hazır. Ayarlar'dan güncelleyebilirsin.",
                    $"Lanes {release.Version.ToString(3)} is available. Update from Settings."));
        }
        catch (Exception e) { Trace.WriteLine("Update check: " + e.Message); }
    }

    /// <summary>Downloads the installer and runs it silently; Lanes quits so it can be replaced.</summary>
    public static async Task Install(Release release, Action quit)
    {
        var file = Path.Combine(Path.GetTempPath(), "Lanes-Update-" + release.Version.ToString(3) + ".exe");
        using (var client = Client())
        await using (var stream = await client.GetStreamAsync(release.AssetUrl))
        await using (var output = File.Create(file))
            await stream.CopyToAsync(output);
        Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1") { UseShellExecute = true })?.Dispose();
        quit();
    }
}
