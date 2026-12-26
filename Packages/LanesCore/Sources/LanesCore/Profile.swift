import Foundation

/// Stable identifier of a profile. Folder names on disk use it, so renaming a
/// profile never moves its data.
public struct ProfileID: Hashable, Codable, Sendable, RawRepresentable, CustomStringConvertible {
    public let rawValue: String

    public init(rawValue: String) {
        self.rawValue = rawValue
    }

    public static func make() -> ProfileID {
        ProfileID(rawValue: UUID().uuidString.lowercased())
    }

    public var description: String { rawValue }
}

/// The colours a profile can take. They map to system colours in the app, so
/// they adapt to light, dark and increased-contrast appearances.
public enum ProfileColor: String, Codable, CaseIterable, Sendable {
    case blue, purple, pink, red, orange, yellow, green, mint, teal, cyan, indigo, brown, gray
}

/// How a profile's Claude Desktop instance is started.
public enum ProfileMode: String, Codable, CaseIterable, Sendable {
    /// The original Claude.app, started with the profile's own `--user-data-dir`.
    case standard
    /// An APFS clone of Claude.app with a Finder icon. Anthropic's signature stays intact.
    case signedClone
    /// A clone with its own bundle identifier, re-signed locally. Experimental.
    case separateIdentity

    /// Accounts saved by builds that could open claude.ai inside Lanes
    /// stored "lanes". That mode is gone: those accounts now open as a
    /// clone of Claude.app and sign in there again.
    static let retiredInsideLanesRawValue = "lanes"

    public init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        if raw == Self.retiredInsideLanesRawValue {
            self = .signedClone
        } else if let mode = ProfileMode(rawValue: raw) {
            self = mode
        } else {
            throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "Unknown mode \(raw)"))
        }
    }
}

/// What kind of account a profile holds. Used for warnings and defaults, never
/// to rank accounts.
public enum AccountClass: String, Codable, CaseIterable, Sendable {
    case personal
    case employer
    case client
}

public struct Profile: Identifiable, Hashable, Codable, Sendable {
    public var id: ProfileID
    public var name: String { didSet { keptFields[Field.name.rawValue] = nil } }
    public var monogram: String { didSet { keptFields[Field.monogram.rawValue] = nil } }
    public var color: ProfileColor { didSet { keptFields[Field.color.rawValue] = nil } }
    public var mode: ProfileMode { didSet { keptFields[Field.mode.rawValue] = nil } }
    public var accountClass: AccountClass { didSet { keptFields[Field.accountClass.rawValue] = nil } }
    /// The default profile uses Claude's own data folder and `~/.claude`, so the
    /// account the user already signed in to keeps working untouched.
    public var isDefault: Bool { didSet { keptFields[Field.isDefault.rawValue] = nil } }
    public var createdAt: Date { didSet { keptFields[Field.createdAt.rawValue] = nil } }
    /// The account's email as the user typed it, only to tell accounts
    /// apart. Lanes never reads it from Claude.
    public var email: String? { didSet { keptFields[Field.email.rawValue] = nil } }
    /// A note of the user's, such as what the account is for.
    public var note: String? { didSet { keptFields[Field.note.rawValue] = nil } }
    /// Folders Claude Code may open in for this account, with their
    /// subfolders. Empty means anywhere. Lanes warns before opening Claude
    /// Code elsewhere, so a client account stays in the client's folders.
    public var allowedFolders: [String] { didSet { keptFields[Field.allowedFolders.rawValue] = nil } }
    /// Whether the account's clone stays out of the Dock and Cmd-Tab. The
    /// clone is then signed again on this Mac, so it loses Anthropic's
    /// signature and Claude's menus. Only clones honour it.
    public var hidesFromDock: Bool { didSet { keptFields[Field.hidesFromDock.rawValue] = nil } }
    /// "Ayrı bildirimler": the clone gets a bundle identifier of its own,
    /// so macOS shows its notifications under the account's name and sends
    /// a click on one to this account. Like `hidesFromDock`, the clone is
    /// then signed again on this Mac. Only clones honour it.
    public var ownNotifications: Bool { didSet { keptFields[Field.ownNotifications.rawValue] = nil } }
    /// Minutes the account may sit unused before Lanes quits its Claude to
    /// free memory. nil means never. See IdleQuitPolicy.
    public var idleQuitMinutes: Int? { didSet { keptFields[Field.idleQuitMinutes.rawValue] = nil } }
    /// Minutes in front per day after which Lanes posts a reminder. nil
    /// means no reminder.
    public var dailyLimitMinutes: Int? { didSet { keptFields[Field.dailyLimitMinutes.rawValue] = nil } }
    /// Whether the user put the account away. Archived accounts keep their
    /// data but leave the overview, the panel, ⌘1-9, the Dock menu and
    /// Spotlight until they are taken out of the archive.
    public var isArchived: Bool { didSet { keptFields[Field.isArchived.rawValue] = nil } }
    /// The folder "Terminalde Aç" starts Claude Code in when no other
    /// folder is chosen. nil means the home folder.
    public var defaultProjectFolder: String? { didSet { keptFields[Field.defaultProjectFolder.rawValue] = nil } }
    /// Until when the user marked the account as having hit its Claude
    /// limit. Links go to another account meanwhile. The user enters it;
    /// Lanes reads no usage data from Claude.
    public var limitedUntil: Date? { didSet { keptFields[Field.limitedUntil.rawValue] = nil } }
    /// Project folders that belong to this account: `lanes claude` started
    /// in one of them, or below, runs Claude Code with this account.
    public var linkedFolders: [String] { didSet { keptFields[Field.linkedFolders.rawValue] = nil } }
    /// "Kimlik Bekçisi": the email domains (or whole addresses) this
    /// account's Claude Code should be signed in with, such as
    /// `musteri.com`. Empty means no check.
    public var expectedEmailDomains: [String] { didSet { keptFields[Field.expectedEmailDomains.rawValue] = nil } }
    /// Whether the account's Claude Code uses `~/.claude`, like the Claude
    /// app's own account, instead of a folder of its own. Set for imported
    /// folders whose old launcher never set `CLAUDE_CONFIG_DIR`, so their
    /// old sessions stay visible. Only the next launch follows a change.
    public var usesSharedClaudeCode: Bool { didSet { keptFields[Field.usesSharedClaudeCode.rawValue] = nil } }
    /// Fields this build could not read, as they were written. Saving puts
    /// them back, so an older Lanes never erases what a newer one stored.
    /// Setting a field drops its kept value.
    private var keptFields: [String: JSONValue] = [:]

    public init(
        id: ProfileID = .make(),
        name: String,
        monogram: String? = nil,
        color: ProfileColor,
        mode: ProfileMode = .standard,
        accountClass: AccountClass = .personal,
        isDefault: Bool = false,
        createdAt: Date = Date(),
        email: String? = nil,
        note: String? = nil,
        allowedFolders: [String] = [],
        hidesFromDock: Bool = false,
        ownNotifications: Bool = false,
        idleQuitMinutes: Int? = nil,
        dailyLimitMinutes: Int? = nil,
        isArchived: Bool = false,
        defaultProjectFolder: String? = nil,
        limitedUntil: Date? = nil,
        linkedFolders: [String] = [],
        expectedEmailDomains: [String] = [],
        usesSharedClaudeCode: Bool = false
    ) {
        self.id = id
        self.name = name
        self.monogram = monogram ?? Profile.defaultMonogram(for: name)
        self.color = color
        self.mode = mode
        self.accountClass = accountClass
        self.isDefault = isDefault
        self.createdAt = createdAt
        self.email = email
        self.note = note
        self.allowedFolders = allowedFolders
        self.hidesFromDock = hidesFromDock
        self.ownNotifications = ownNotifications
        self.idleQuitMinutes = idleQuitMinutes
        self.dailyLimitMinutes = dailyLimitMinutes
        self.isArchived = isArchived
        self.defaultProjectFolder = defaultProjectFolder
        self.limitedUntil = limitedUntil
        self.linkedFolders = linkedFolders
        self.expectedEmailDomains = expectedEmailDomains
        self.usesSharedClaudeCode = usesSharedClaudeCode
    }

    /// First letter of the name, upper-cased with Turkish rules ("işler" → "İ").
    public static func defaultMonogram(for name: String) -> String {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let first = trimmed.first else { return "?" }
        return String(first).uppercased(with: Locale(identifier: "tr_TR"))
    }

    /// Renames the profile. A monogram that only followed the old name
    /// follows the new one. A monogram this build could not read still shows
    /// the new name's letter, but saving keeps the stored value.
    /// Whether the account's clone is signed again on this Mac with a
    /// bundle identifier of its own (see `CloneRecord.bundleIdentifier`).
    public var needsOwnBundleID: Bool {
        hidesFromDock || ownNotifications
    }

    public mutating func rename(to newName: String) {
        let followsName = monogram == Profile.defaultMonogram(for: name)
        let keptMonogram = keptFields[Field.monogram.rawValue]
        name = newName
        if followsName {
            monogram = Profile.defaultMonogram(for: newName)
            keptFields[Field.monogram.rawValue] = keptMonogram
        }
    }
}

extension Profile {
    enum Field: String, CaseIterable {
        case id, name, monogram, color, mode, accountClass, isDefault, createdAt, email, note, allowedFolders, hidesFromDock, ownNotifications, idleQuitMinutes, dailyLimitMinutes, isArchived, defaultProjectFolder, limitedUntil, linkedFolders, expectedEmailDomains, usesSharedClaudeCode
    }

    /// Reads a profile even when fields are missing or hold values this build
    /// does not know, such as a colour added later. Only the ID is required,
    /// because the profile's folders are named after it.
    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: AnyCodingKey.self)
        var kept: [String: JSONValue] = [:]
        for key in container.allKeys where Field(rawValue: key.stringValue) == nil {
            kept[key.stringValue] = try container.decode(JSONValue.self, forKey: key)
        }
        func read<T: Decodable>(_ type: T.Type, _ field: Field) throws -> T? {
            let key = AnyCodingKey(field.rawValue)
            guard container.contains(key) else { return nil }
            if let value = try? container.decode(type, forKey: key) {
                return value
            }
            kept[field.rawValue] = try container.decode(JSONValue.self, forKey: key)
            return nil
        }

        let name = try read(String.self, .name) ?? L("Adsız hesap", "Untitled Account")
        id = try container.decode(ProfileID.self, forKey: AnyCodingKey(Field.id.rawValue))
        self.name = name
        monogram = try read(String.self, .monogram) ?? Profile.defaultMonogram(for: name)
        color = try read(ProfileColor.self, .color) ?? .gray
        mode = try read(ProfileMode.self, .mode) ?? .standard
        accountClass = try read(AccountClass.self, .accountClass) ?? .personal
        isDefault = try read(Bool.self, .isDefault) ?? false
        createdAt = try read(Date.self, .createdAt) ?? Date(timeIntervalSince1970: 0)
        email = try read(String.self, .email)
        note = try read(String.self, .note)
        allowedFolders = try read([String].self, .allowedFolders) ?? []
        hidesFromDock = try read(Bool.self, .hidesFromDock) ?? false
        ownNotifications = try read(Bool.self, .ownNotifications) ?? false
        idleQuitMinutes = try read(Int.self, .idleQuitMinutes)
        dailyLimitMinutes = try read(Int.self, .dailyLimitMinutes)
        isArchived = try read(Bool.self, .isArchived) ?? false
        defaultProjectFolder = try read(String.self, .defaultProjectFolder)
        limitedUntil = try read(Date.self, .limitedUntil)
        linkedFolders = try read([String].self, .linkedFolders) ?? []
        expectedEmailDomains = try read([String].self, .expectedEmailDomains) ?? []
        usesSharedClaudeCode = try read(Bool.self, .usesSharedClaudeCode) ?? false
        keptFields = kept
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: AnyCodingKey.self)
        for (key, value) in keptFields {
            try container.encode(value, forKey: AnyCodingKey(key))
        }
        func write<T: Encodable>(_ value: T, _ field: Field) throws {
            guard keptFields[field.rawValue] == nil else { return }
            try container.encode(value, forKey: AnyCodingKey(field.rawValue))
        }
        try write(id, .id)
        try write(name, .name)
        try write(monogram, .monogram)
        try write(color, .color)
        try write(mode, .mode)
        try write(accountClass, .accountClass)
        try write(isDefault, .isDefault)
        try write(createdAt, .createdAt)
        // Written only when set, so a profile without them looks as before.
        if let email, !email.isEmpty { try write(email, .email) }
        if let note, !note.isEmpty { try write(note, .note) }
        if !allowedFolders.isEmpty { try write(allowedFolders, .allowedFolders) }
        if hidesFromDock { try write(hidesFromDock, .hidesFromDock) }
        if ownNotifications { try write(ownNotifications, .ownNotifications) }
        if let idleQuitMinutes, idleQuitMinutes > 0 { try write(idleQuitMinutes, .idleQuitMinutes) }
        if let dailyLimitMinutes, dailyLimitMinutes > 0 { try write(dailyLimitMinutes, .dailyLimitMinutes) }
        if isArchived { try write(isArchived, .isArchived) }
        if let defaultProjectFolder, !defaultProjectFolder.isEmpty { try write(defaultProjectFolder, .defaultProjectFolder) }
        if let limitedUntil { try write(limitedUntil, .limitedUntil) }
        if !linkedFolders.isEmpty { try write(linkedFolders, .linkedFolders) }
        if !expectedEmailDomains.isEmpty { try write(expectedEmailDomains, .expectedEmailDomains) }
        if usesSharedClaudeCode { try write(usesSharedClaudeCode, .usesSharedClaudeCode) }
    }

    /// Whether `email` is one the account expects. True when no domain is
    /// set. An entry with `@` must match the whole address; otherwise the
    /// address's domain must be the entry or one of its subdomains.
    /// Case is ignored.
    public func expectsEmail(_ email: String) -> Bool {
        let entries = expectedEmailDomains
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
            .map { $0.hasPrefix("@") ? String($0.dropFirst()) : $0 }
            .filter { !$0.isEmpty }
        guard !entries.isEmpty else { return true }
        let address = email.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard let at = address.lastIndex(of: "@") else { return false }
        let domain = String(address[address.index(after: at)...])
        return entries.contains { entry in
            entry.contains("@") ? address == entry : (domain == entry || domain.hasSuffix("." + entry))
        }
    }

    /// Whether the account is resting after hitting its limit.
    public func isResting(at now: Date) -> Bool {
        limitedUntil.map { $0 > now } ?? false
    }

    /// Whether Claude Code may open in `path` for this account.
    public func allowsFolder(_ path: String) -> Bool {
        guard !allowedFolders.isEmpty else { return true }
        let target = InstanceMatcher.normalize(path)
        return allowedFolders.contains { folder in
            let root = InstanceMatcher.normalize(folder)
            return target == root || target.hasPrefix(root == "/" ? "/" : root + "/")
        }
    }
}
