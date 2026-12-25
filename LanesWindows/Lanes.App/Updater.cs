using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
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
    const string ReleasePages = "https://github.com/UmutKDev/Lanes/releases/";

    public sealed record Release(Version Version, string Tag, string AssetUrl, string PageUrl);

    /// <summary>Where an update stands. "Idle" is a Lanes that hasn't looked since it started.</summary>
    public enum Phase { Idle, Checking, UpToDate, Ready, Downloading, Starting, CheckFailed, InstallFailed }

    /// <summary>What went wrong, for a text the user understands.</summary>
    public enum Problem { None, NoNetwork, Busy, BadAnswer, Disk, Installer }

    public sealed record Status(Phase Phase, Problem Problem = Problem.None);

    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0);
    public static string AssetName => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "Lanes-Setup-arm64.exe" : "Lanes-Setup-x64.exe";

    public static Status State { get; private set; } = new(Phase.Idle);
    /// <summary>The newer version found last, if any. It stays while Lanes looks again or downloads.</summary>
    public static Release? Available { get; private set; }
    /// <summary>How much is downloaded, 0 to 100. Null when GitHub didn't say how large the file is.</summary>
    public static int? Percent { get; private set; }

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public static event Action? Changed;
    /// <summary>Raised when <see cref="Percent"/> changes, up to a hundred times for a download.</summary>
    public static event Action? Progressed;

    static CancellationTokenSource? download;

    static bool IsBusy => State.Phase is Phase.Checking or Phase.Downloading or Phase.Starting;

    static void Set(Status state)
    {
        State = state;
        Changed?.Invoke();
    }

    /// <summary>Lets <see cref="Preview"/> show every state without a network.</summary>
    public static void Pretend(Status state, Release? available = null, int? percent = null)
    {
        (Available, Percent) = (available, percent);
        Set(state);
    }

    static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Lanes-Windows/{Current.ToString(3)}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    // MARK: Looking for a new version

    /// <param name="quietly">Nobody asked for this check, so a failure leaves everything as it was.</param>
    public static async Task Check(AppController controller, bool quietly = false)
    {
        if (IsBusy) return;
        var before = State;
        Set(new(Phase.Checking));
        try
        {
            Available = await FindNewer();
            controller.Settings.LastUpdateCheck = DateTime.Now;
            // The answer counts even when its time can't be written down.
            try { controller.Settings.Save(controller.Paths); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine("Update check: " + e.Message); }
            Set(new(Available != null ? Phase.Ready : Phase.UpToDate));
        }
        catch (Exception e)
        {
            Trace.WriteLine("Update check: " + e.Message);
            Set(quietly ? before : new(Phase.CheckFailed, ProblemOf(e)));
        }
    }

    static async Task<Release?> FindNewer()
    {
        using var client = Client();
        if (JsonNode.Parse(await client.GetStringAsync(Releases)) is not JsonArray json) throw new InvalidDataException("Not a list of releases");
        Release? best = null;
        foreach (var r in json)
        {
            if (r is not JsonObject release || release["draft"]?.GetValue<bool>() == true || release["prerelease"]?.GetValue<bool>() == true) continue;
            var tag = release["tag_name"]?.GetValue<string>() ?? "";
            if (!tag.StartsWith("windows-v", StringComparison.Ordinal) || !Version.TryParse(tag["windows-v".Length..].Split('-')[0], out var version)) continue;
            var asset = (release["assets"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(a => a["name"]?.GetValue<string>() == AssetName);
            var url = asset?["browser_download_url"]?.GetValue<string>();
            if (url == null || !url.StartsWith("https://github.com/UmutKDev/Lanes/releases/download/", StringComparison.Ordinal)) continue;
            var page = release["html_url"]?.GetValue<string>();
            if (page == null || !page.StartsWith(ReleasePages, StringComparison.Ordinal)) page = ReleasePages;
            if (best == null || version > best.Version) best = new(version, tag, url, page);
        }
        return best != null && best.Version > Current ? best : null;
    }

    /// <summary>Looks shortly after Lanes starts and then once a day, while the setting is on. Says so once when there is a new version.</summary>
    public static async Task CheckInBackground(AppController controller, TrayIcon? tray)
    {
        string? announced = null;
        await Task.Delay(TimeSpan.FromSeconds(20));
        for (var first = true; ; first = false)
        {
            var due = first || controller.Settings.LastUpdateCheck is not { } last || DateTime.Now - last > TimeSpan.FromDays(1);
            if (controller.Settings.ChecksForUpdates && due)
            {
                await Check(controller, quietly: true);
                if (Available is { } release && release.Tag != announced)
                {
                    announced = release.Tag;
                    tray?.ShowNotification("Lanes", L.S($"Lanes {release.Version.ToString(3)} hazır. Ayarlar'dan güncelleyebilirsin.",
                        $"Lanes {release.Version.ToString(3)} is available. Update from Settings."));
                }
            }
            await Task.Delay(TimeSpan.FromHours(1));
        }
    }

    // MARK: Installing it

    /// <summary>Downloads the installer and runs it silently. Lanes quits so it can be replaced, but only once the installer runs.</summary>
    public static async Task Install(Action quit)
    {
        if (IsBusy || Available is not { } release) return;
        using var stop = download = new CancellationTokenSource();
        Percent = 0;
        Set(new(Phase.Downloading));
        try
        {
            var file = Path.Combine(Path.GetTempPath(), "Lanes-Update-" + release.Version.ToString(3) + ".exe");
            await Download(release.AssetUrl, file, stop.Token);
            Set(new(Phase.Starting));
            using var installer = Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1") { UseShellExecute = true })
                ?? throw new InvalidOperationException("The installer did not start");
            // An installer that is stopped at once, by a virus scanner for example, must not leave the user without Lanes.
            await Task.WhenAny(installer.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(1.5)));
            if (installer.HasExited && installer.ExitCode != 0) throw new InvalidOperationException($"The installer ended with {installer.ExitCode}");
            quit();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { Set(new(Phase.Ready)); }
        catch (Exception e)
        {
            Trace.WriteLine("Update: " + e.Message);
            Set(new(Phase.InstallFailed, State.Phase == Phase.Starting ? Problem.Installer : ProblemOf(e)));
        }
        finally { download = null; }
    }

    /// <summary>Stops a download. The new version stays on offer.</summary>
    public static void CancelDownload() => download?.Cancel();

    static async Task Download(string url, string file, CancellationToken stop)
    {
        using var client = Client();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        response.EnsureSuccessStatusCode();
        var size = response.Content.Headers.ContentLength;
        long done = 0;
        // Only a whole file gets the name that is run.
        await using (var input = await response.Content.ReadAsStreamAsync(stop))
        await using (var output = File.Create(file + ".part"))
        {
            var buffer = new byte[1 << 17];
            while (true)
            {
                // A connection that dies without a word would be waited for forever.
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
                patience.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await input.ReadAsync(buffer, patience.Token);
                if (read == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, read), stop);
                done += read;
                var percent = size > 0 ? (int?)(100 * done / size) : null;
                if (percent == Percent) continue;
                Percent = percent;
                Progressed?.Invoke();
            }
        }
        if (size != null && done != size) throw new HttpIOException(HttpRequestError.ResponseEnded);
        File.Move(file + ".part", file, overwrite: true);
    }

    static Problem ProblemOf(Exception e) => e switch
    {
        // GitHub answers "forbidden" when one network asked too often within the hour.
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => Problem.Busy,
        HttpRequestException { StatusCode: not null } or JsonException or InvalidDataException or InvalidOperationException or FormatException => Problem.BadAnswer,
        IOException { InnerException: not SocketException } and not HttpIOException or UnauthorizedAccessException => Problem.Disk,
        _ => Problem.NoNetwork,
    };
}
