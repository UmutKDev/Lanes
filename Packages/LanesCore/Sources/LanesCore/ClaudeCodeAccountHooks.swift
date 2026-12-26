import Foundation

/// "Bitti Haberi" for sessions started outside Lanes: an opt-in that puts
/// Lanes's hook into an account's own Claude Code `settings.json`, so a
/// `claude` typed straight into a terminal also tells Lanes when it
/// finishes.
///
/// Only Lanes's own entries are added or taken out. Everything else in the
/// file stays as it was, and Claude Code's notification channel is set
/// only when the file did not choose one; turning the option off puts the
/// file back the way it was.
public enum ClaudeCodeAccountHooks {
    /// Every hook command Lanes writes runs this path, so its entries can be
    /// told apart from the user's own wherever Lanes's folder sits.
    public static var commandMarker: String {
        "/\(ClaudeCodeHooks.folderName)/\(ClaudeCodeHooks.scriptName)"
    }

    /// Claude Code's settings file inside a config folder.
    public static func settingsFile(in configDirectory: URL) -> URL {
        configDirectory.appendingPathComponent("settings.json", isDirectory: false)
    }

    /// The result of adding Lanes's hooks to a settings file.
    public struct Added: Equatable {
        public var data: Data
        /// Lanes set `preferredNotifChannel` because the file had none; it
        /// takes the value out again when the option goes off.
        public var setChannel: Bool
    }

    /// Adds Lanes's hooks for the chosen kinds to the file's contents.
    /// Returns nil when the file holds something other than a JSON object,
    /// which Lanes then leaves alone. `existing` nil or empty is a new file.
    public static func adding(to existing: Data?, scriptPath: String, profileID: ProfileID, kinds: Set<ClaudeCodeHooks.Kind>) -> Added? {
        guard var object = parse(existing) else { return nil }
        object = strippingLanesHooks(object)
        let ours = (try? JSONSerialization.jsonObject(with: ClaudeCodeHooks.settings(scriptPath: scriptPath, profileID: profileID, kinds: kinds))) as? [String: Any] ?? [:]
        var hooks = object["hooks"] as? [String: Any] ?? [:]
        for (event, groups) in ours["hooks"] as? [String: Any] ?? [:] {
            let added = groups as? [Any] ?? []
            hooks[event] = (hooks[event] as? [Any] ?? []) + added
        }
        if !hooks.isEmpty { object["hooks"] = hooks }
        var setChannel = false
        if let channel = ours["preferredNotifChannel"], object["preferredNotifChannel"] == nil {
            object["preferredNotifChannel"] = channel
            setChannel = true
        }
        return Added(data: serialize(object), setChannel: setChannel)
    }

    /// Takes Lanes's hooks out again. The channel goes too when Lanes set
    /// it and the user has not changed it since. Returns nil when there is
    /// nothing of Lanes's in the file, or it is not a JSON object.
    public static func removing(from existing: Data?, channelSetByLanes: Bool) -> Data? {
        guard let existing, !existing.isEmpty, let object = parse(existing) else { return nil }
        var cleaned = strippingLanesHooks(object)
        if channelSetByLanes, cleaned["preferredNotifChannel"] as? String == ClaudeCodeHooks.replacedNotificationChannel {
            cleaned["preferredNotifChannel"] = nil
        }
        guard serialize(cleaned) != serialize(object) else { return nil }
        return serialize(cleaned)
    }

    /// Whether the file holds a hook of Lanes's.
    public static func containsLanesHooks(_ data: Data?) -> Bool {
        guard let object = parse(data) else { return false }
        return serialize(strippingLanesHooks(object)) != serialize(object)
    }

    // MARK: Helpers

    static func parse(_ data: Data?) -> [String: Any]? {
        guard let data, !data.allSatisfy({ $0 == 0x20 || $0 == 0x0A || $0 == 0x0D || $0 == 0x09 }) else { return [:] }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    static func serialize(_ object: [String: Any]) -> Data {
        var data = (try? JSONSerialization.data(withJSONObject: object, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])) ?? Data("{}".utf8)
        data.append(0x0A)
        return data
    }

    /// Drops every hook command that runs Lanes's script, then any group
    /// and event left empty by that, then `hooks` itself when empty.
    static func strippingLanesHooks(_ object: [String: Any]) -> [String: Any] {
        guard let hooks = object["hooks"] as? [String: Any] else { return object }
        var result = object
        var cleanedHooks: [String: Any] = [:]
        for (event, value) in hooks {
            guard let groups = value as? [Any] else {
                cleanedHooks[event] = value
                continue
            }
            var keptGroups: [Any] = []
            for group in groups {
                guard var dictionary = group as? [String: Any], let commands = dictionary["hooks"] as? [Any] else {
                    keptGroups.append(group)
                    continue
                }
                let kept = commands.filter { !isLanesCommand($0) }
                if kept.count == commands.count {
                    keptGroups.append(group)
                } else if !kept.isEmpty {
                    dictionary["hooks"] = kept
                    keptGroups.append(dictionary)
                }
            }
            if !keptGroups.isEmpty || groups.isEmpty {
                cleanedHooks[event] = keptGroups
            }
        }
        result["hooks"] = cleanedHooks.isEmpty && !hooks.isEmpty ? nil : cleanedHooks
        return result
    }

    static func isLanesCommand(_ value: Any) -> Bool {
        guard let command = (value as? [String: Any])?["command"] as? String else { return false }
        return command.contains(commandMarker)
    }
}
