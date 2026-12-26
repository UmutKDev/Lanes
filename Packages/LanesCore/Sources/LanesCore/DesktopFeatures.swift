import Foundation

/// The feature table Claude passes to its helper processes as
/// `--desktop-features=<json>`. Lanes reads one entry, `multiAccount`: once
/// Claude reports it as supported, Claude can hold several accounts itself.
public enum DesktopFeatures {
    static let argumentPrefix = "--desktop-features="

    /// The `multiAccount` status, such as `unavailable` or `supported`, from
    /// a helper's arguments. nil when the argument or the entry is missing.
    public static func multiAccountStatus(in arguments: [String]) -> String? {
        guard let argument = arguments.first(where: { $0.hasPrefix(argumentPrefix) }),
              case let .object(table)? = try? JSONDecoder().decode(JSONValue.self, from: Data(argument.dropFirst(argumentPrefix.count).utf8)),
              case let .object(entry)? = table["multiAccount"],
              case let .string(status)? = entry["status"] else { return nil }
        return status
    }
}

/// Keeps one Claude instance from deleting another account's Code tab
/// worktrees. Each instance started with its own `--user-data-dir` removes
/// worktrees it thinks are stale after 24 hours, also ones another account
/// is using (anthropics/claude-code#104732). Raising the account's
/// `preferences.ccWorktreeReapAfterHours` to a year stops that.
public enum WorktreeReapGuard {
    public static let preferenceKey = "ccWorktreeReapAfterHours"
    public static let hours = 8760

    /// Whether the config already waits at least a year.
    public static func isProtected(_ data: Data?) -> Bool {
        guard let data, case let .object(root)? = try? JSONDecoder().decode(JSONValue.self, from: data),
              case let .object(preferences)? = root["preferences"] else { return false }
        switch preferences[preferenceKey] {
        case let .integer(value)?: return value >= Int64(hours)
        case let .unsignedInteger(value)?: return value >= UInt64(hours)
        case let .number(value)?: return value >= Double(hours)
        default: return false
        }
    }

    /// The config with the preference set, every other field kept. nil when
    /// nothing needs to change or the file is not a JSON object, so a file
    /// Lanes can't read is never overwritten.
    public static func protected(_ data: Data?) -> Data? {
        guard !isProtected(data) else { return nil }
        var root: [String: JSONValue] = [:]
        if let data, !data.isEmpty {
            guard case let .object(existing)? = try? JSONDecoder().decode(JSONValue.self, from: data) else { return nil }
            root = existing
        }
        var preferences: [String: JSONValue] = [:]
        if case let .object(existing)? = root["preferences"] { preferences = existing }
        preferences[preferenceKey] = .integer(Int64(hours))
        root["preferences"] = .object(preferences)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        return try? encoder.encode(JSONValue.object(root))
    }
}
