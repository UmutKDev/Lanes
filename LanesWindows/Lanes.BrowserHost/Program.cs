using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Lanes.Core;

// The Lanes extension for Chrome and Edge talks to this program over stdin
// and stdout (Chrome's native messaging). It keeps saved claude.ai sessions
// in a DPAPI-sealed vault, hands over the account list Lanes shares and opens
// Lanes. It never reads browser data, Claude content or account folders.

var origin = args.FirstOrDefault(a => a.StartsWith("chrome-extension://", StringComparison.Ordinal));
var extensionId = origin == null ? null : BrowserHost.ExtensionId(origin);
if (extensionId == null || !BrowserHost.AllowedExtensionIds.Contains(extensionId)) return 1;

var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lanes");
var entropy = Encoding.UTF8.GetBytes("UmutKDev.Lanes.BrowserVault");
var vault = new BrowserHost.FileVault(Path.Combine(root, "BrowserVault"),
    data => ProtectedData.Protect(data, entropy, DataProtectionScope.CurrentUser),
    data => ProtectedData.Unprotect(data, entropy, DataProtectionScope.CurrentUser));
var version = typeof(BrowserHost).Assembly.GetName().Version?.ToString(3) ?? "0";

JsonNode? Accounts()
{
    try
    {
        var file = Path.Combine(root, BrowserHost.AccountsFileName);
        return File.Exists(file) && new FileInfo(file).Length < 1 << 20 ? JsonNode.Parse(File.ReadAllText(file)) : null;
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return null; }
}

bool Open(string url)
{
    var lanes = Path.Combine(AppContext.BaseDirectory, "Lanes.exe");
    if (!File.Exists(lanes)) return false;
    try
    {
        var info = new ProcessStartInfo(lanes) { UseShellExecute = false };
        info.ArgumentList.Add(LanesArguments.LanesUrlSwitch);
        info.ArgumentList.Add(url);
        Process.Start(info)?.Dispose();
        return true;
    }
    catch (System.ComponentModel.Win32Exception) { return false; }
}

using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
while (true)
{
    string? text;
    try { text = BrowserHost.ReadMessage(input); }
    catch (InvalidDataException) { return 2; }
    if (text == null) return 0;
    JsonObject reply;
    try
    {
        reply = JsonNode.Parse(text) is JsonObject message
            ? BrowserHost.Handle(message, extensionId, vault, Accounts, Open, version)
            : new JsonObject { ["ok"] = false, ["error"] = "bad message" };
    }
    catch (System.Text.Json.JsonException) { reply = new JsonObject { ["ok"] = false, ["error"] = "bad message" }; }
    var frame = BrowserHost.Frame(reply.ToJsonString());
    output.Write(frame);
    output.Flush();
}
