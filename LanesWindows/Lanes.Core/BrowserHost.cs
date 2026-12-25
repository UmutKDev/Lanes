using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace Lanes.Core;

/// <summary>
/// The native messaging host behind the Lanes extension for Chrome and Edge.
/// Same protocol as the Mac host: saved claude.ai sessions in a local vault,
/// the account list Lanes shares, and opening Lanes.
/// </summary>
public static class BrowserHost
{
    public const string Name = "com.umutkdev.lanes";
    public const string ExecutableName = "lanes-browser-host.exe";
    public const string AccountsFileName = "BrowserAccounts.json";
    public const string ManifestFileName = Name + ".json";
    public const int MaximumMessage = 4 * 1024 * 1024;
    public const int MaximumValue = 512 * 1024;

    public const string DevelopmentExtensionId = "gfddmgggahfmohadmaohjddpkhfnfaeg";
    public static readonly string[] StoreExtensionIds = ["oibhpcchenilokfnhhdlfbconbieibgd"];
    public static IEnumerable<string> AllowedExtensionIds => new[] { DevelopmentExtensionId }.Concat(StoreExtensionIds);
    public const string EdgeStoreUrl = "https://microsoftedge.microsoft.com/addons/detail/lanes/oibhpcchenilokfnhhdlfbconbieibgd";

    /// <summary>A Chrome-based browser and the registry key it reads hosts from, under HKCU.</summary>
    public sealed record Browser(string Id, string DisplayName, string RegistryKey, string DataFolder);

    public static readonly Browser[] Browsers =
    [
        new("chrome", "Google Chrome", @"Software\Google\Chrome\NativeMessagingHosts\" + Name, @"Google\Chrome\User Data"),
        new("edge", "Microsoft Edge", @"Software\Microsoft\Edge\NativeMessagingHosts\" + Name, @"Microsoft\Edge\User Data"),
        new("chromium", "Chromium", @"Software\Chromium\NativeMessagingHosts\" + Name, @"Chromium\User Data"),
        new("brave", "Brave", @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\" + Name, @"BraveSoftware\Brave-Browser\User Data"),
    ];

    public static string Manifest(string executable)
    {
        var origins = new JsonArray(AllowedExtensionIds.Select(id => (JsonNode)JsonValue.Create($"chrome-extension://{id}/")).ToArray());
        return new JsonObject
        {
            ["allowed_origins"] = origins,
            ["description"] = "Lanes: claude.ai sessions in a local vault",
            ["name"] = Name,
            ["path"] = executable,
            ["type"] = "stdio",
        }.ToJsonString(new() { WriteIndented = true }) + "\n";
    }

    public static string AccountList(IEnumerable<Profile> profiles, IReadOnlyDictionary<string, (string? Email, string? AccountUuid)>? identities, DateTimeOffset now)
    {
        var accounts = new JsonArray();
        foreach (var p in profiles.Where(p => !p.IsArchived))
        {
            var entry = new JsonObject { ["color"] = p.Color.ToString().ToLowerInvariant(), ["id"] = p.Id, ["monogram"] = p.Monogram, ["name"] = p.Name };
            var identity = identities?.GetValueOrDefault(p.Id);
            if ((identity?.Email ?? p.Email) is { Length: > 0 } email) entry["email"] = email;
            if (identity?.AccountUuid is { Length: > 0 } uuid) entry["accountUuid"] = uuid;
            accounts.Add(entry);
        }
        return new JsonObject { ["accounts"] = accounts, ["updatedAt"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"), ["version"] = 1 }
            .ToJsonString(new() { WriteIndented = true });
    }

    public static byte[] Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var result = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(result, (uint)body.Length);
        body.CopyTo(result, 4);
        return result;
    }

    /// <summary>Reads one message. Null at the end of input; throws on a message over 4 MB.</summary>
    public static string? ReadMessage(Stream input)
    {
        var header = new byte[4];
        if (!ReadExactly(input, header)) return null;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length > MaximumMessage) throw new InvalidDataException("message too large");
        var body = new byte[length];
        if (!ReadExactly(input, body)) return null;
        return Encoding.UTF8.GetString(body);
    }

    static bool ReadExactly(Stream s, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = s.Read(buffer, read, buffer.Length - read);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    public static string? ExtensionId(string origin)
    {
        const string prefix = "chrome-extension://";
        if (!origin.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var id = origin[prefix.Length..].Trim('/');
        return id.Length == 32 && id.All(c => c is >= 'a' and <= 'p') ? id : null;
    }

    public static bool IsValidKey(string key) =>
        key.StartsWith("session.", StringComparison.Ordinal) && key.Length <= 80 && key.All(c => char.IsAsciiLetterOrDigit(c) || "._-".Contains(c));

    public static string VaultAccount(string extensionId, string key) => extensionId + "/" + key;

    public static string LanesUrl(string? account) =>
        string.IsNullOrEmpty(account) ? "lanes://show?page=integrations" : "lanes://open?account=" + Uri.EscapeDataString(account);

    public interface IVault
    {
        string? Read(string account);
        void Write(string account, string value);
        void Delete(string account);
    }

    /// <summary>One request, one reply.</summary>
    public static JsonObject Handle(JsonObject message, string extensionId, IVault vault, Func<JsonNode?> accounts, Func<string, bool> open, string version)
    {
        static JsonObject Fail(string text) => new() { ["ok"] = false, ["error"] = text };
        string? Str(string name) => message[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        try
        {
            switch (Str("type"))
            {
                case "hello":
                    return new() { ["ok"] = true, ["version"] = version, ["keychain"] = true, ["lanes"] = accounts() };
                case "lanesAccounts":
                    return new() { ["ok"] = true, ["lanes"] = accounts() };
                case "vaultGet":
                    {
                        if (Str("key") is not { } key || !IsValidKey(key)) return Fail("bad key");
                        return new() { ["ok"] = true, ["value"] = vault.Read(VaultAccount(extensionId, key)) };
                    }
                case "vaultSet":
                    {
                        if (Str("key") is not { } key || !IsValidKey(key) || Str("value") is not { } value || Encoding.UTF8.GetByteCount(value) > MaximumValue)
                            return Fail("bad request");
                        vault.Write(VaultAccount(extensionId, key), value);
                        return new() { ["ok"] = true };
                    }
                case "vaultDelete":
                    {
                        if (Str("key") is not { } key || !IsValidKey(key)) return Fail("bad key");
                        vault.Delete(VaultAccount(extensionId, key));
                        return new() { ["ok"] = true };
                    }
                case "openLanes":
                    return open(LanesUrl(Str("account"))) ? new() { ["ok"] = true } : Fail("Lanes could not be opened");
                default:
                    return Fail("unknown message");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return Fail(e.Message);
        }
    }

    /// <summary>
    /// A vault of one file per entry, named by a hash of the account, with
    /// the value sealed by <paramref name="protect"/> (DPAPI on Windows).
    /// </summary>
    public sealed class FileVault(string folder, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) : IVault
    {
        string FileFor(string account) =>
            Path.Combine(folder, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(account))) + ".bin");

        public string? Read(string account)
        {
            var file = FileFor(account);
            return File.Exists(file) ? Encoding.UTF8.GetString(unprotect(File.ReadAllBytes(file))) : null;
        }

        public void Write(string account, string value)
        {
            Directory.CreateDirectory(folder);
            var file = FileFor(account);
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, protect(Encoding.UTF8.GetBytes(value)));
            File.Move(temp, file, overwrite: true);
        }

        public void Delete(string account)
        {
            var file = FileFor(account);
            if (File.Exists(file)) File.Delete(file);
        }
    }
}

/// <summary>Lanes' own <c>lanes://</c> addresses.</summary>
public sealed record LanesUrl(string Action, string? Account, string? Page)
{
    public const string Scheme = "lanes";

    public static LanesUrl? Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        string? account = null, page = null;
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq < 0) continue;
            var value = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            switch (part[..eq]) { case "account": account = value; break; case "page": page = value; break; }
        }
        return uri.Host.ToLowerInvariant() switch
        {
            "open" when !string.IsNullOrWhiteSpace(account) => new("open", account, null),
            "show" => new("show", null, page),
            _ => null,
        };
    }
}
