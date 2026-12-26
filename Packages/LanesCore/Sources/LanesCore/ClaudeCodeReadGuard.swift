import Foundation

/// Keeps one account's Claude Code out of another account's folders: an
/// opt-in that adds `Read` and `Edit` deny rules for every other Lanes
/// account's folder to each account's own Claude Code `settings.json`.
///
/// Only Lanes's own rules are added or taken out. They are told apart by
/// their path, which always lies in Lanes's `Profiles` folder; every other
/// setting and rule stays as it was. The rules stop Claude Code's own file
/// tools; a shell command the user approves can still read the folders.
public enum ClaudeCodeReadGuard {
    static let tools = ["Read", "Edit"]

    /// The deny rules for the given folders, in Claude Code's syntax: `//`
    /// starts an absolute path.
    public static func rules(forFolders folders: [URL]) -> [String] {
        folders.flatMap { folder in
            tools.map { "\($0)(/\(folder.standardizedFileURL.path)/**)" }
        }
    }

    /// The folders an account must not read: every other account's folder
    /// in Lanes's `Profiles` folder, its Claude data and Claude Code folder.
    public static func foreignFolders(for profile: Profile, in library: ProfileLibrary, paths: ProfilePaths) -> [URL] {
        library.profiles
            .filter { $0.id != profile.id && !$0.isDefault }
            .map { paths.profileDirectory(for: $0.id) }
    }

    /// The file's contents with exactly `rules` as Lanes's deny rules.
    /// nil when nothing changes, or when the file holds something other
    /// than a JSON object, which Lanes then leaves alone.
    public static func applying(_ rules: [String], to existing: Data?, paths: ProfilePaths) -> Data? {
        guard let object = ClaudeCodeAccountHooks.parse(existing) else { return nil }
        var result = object
        var permissions = object["permissions"] as? [String: Any] ?? [:]
        let deny = (permissions["deny"] as? [Any] ?? []).filter { !isLanesRule($0, paths: paths) } + rules
        permissions["deny"] = deny.isEmpty ? nil : deny
        result["permissions"] = permissions.isEmpty ? nil : permissions
        let before = ClaudeCodeAccountHooks.serialize(object)
        let after = ClaudeCodeAccountHooks.serialize(result)
        guard after != before else { return nil }
        // A missing file stays missing when there is nothing to add.
        if (existing ?? Data()).isEmpty, rules.isEmpty { return nil }
        return after
    }

    /// Whether a deny entry is one of Lanes's: a file rule on a path in
    /// Lanes's `Profiles` folder.
    static func isLanesRule(_ value: Any, paths: ProfilePaths) -> Bool {
        guard let rule = value as? String else { return false }
        let profiles = "/" + paths.root.appendingPathComponent("Profiles", isDirectory: true).standardizedFileURL.path + "/"
        return tools.contains { rule.hasPrefix("\($0)(\(profiles)") }
    }
}
