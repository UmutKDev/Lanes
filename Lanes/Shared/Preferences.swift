import Foundation

/// UserDefaults keys. Views read them with `@AppStorage` using the same keys.
enum Preferences {
    enum Key {
        static let showsDockIconWithWindow = "showsDockIconWithWindow"
        static let showsRunningCountInMenuBar = "showsRunningCountInMenuBar"
        static let linkRoutingEnabled = "linkRoutingEnabled"
        static let lastSettingsPane = "lastSettingsPane"
        /// The last one-time cleanup of files and settings early builds left
        /// behind. See `AlphaCleanup`.
        static let alphaCleanupVersion = "alphaCleanupVersion"
        static let relaunchedAfterUpdate = "relaunchedAfterUpdate"
        static let shortcuts = "shortcuts"
        static let recentClaudeCodeFolders = "recentClaudeCodeFolders"
        static let showsFrontAccountInMenuBar = "showsFrontAccountInMenuBar"
        static let tabModeEnabled = "tabModeEnabled"
        static let tabLayout = "tabLayout"
        static let linkRules = "linkRules"
        static let tabContentHeight = "tabContentHeight"
        static let focusModeEnabled = "focusModeEnabled"
        static let reopensLastAccounts = "reopensLastAccounts"
        static let lastOpenAccounts = "lastOpenAccounts"
        static let panelSortsByRecent = "panelSortsByRecent"
        static let lastUsedAccounts = "lastUsedAccounts"
        static let memoryAlertGigabytes = "memoryAlertGigabytes"
        /// Set once the Kurulum page has been shown, so the first launch
        /// opens it at most once.
        static let setupShown = "setupShown"
        static let onboardingCompleted = "onboardingCompleted"
        /// Set on a new install until the Başlarken tour is closed, so a
        /// tour cut short by a crash, a quit or a translocated first launch
        /// comes back on the next launch.
        static let onboardingPending = "onboardingPending"
        static let doneNoticesEnabled = "doneNoticesEnabled"
        static let accountFrameEnabled = "accountFrameEnabled"
        static let clipboardGuardEnabled = "clipboardGuardEnabled"
        static let doneNoticeKinds = "doneNoticeKinds"
        static let doneNoticesWhileTerminalInFront = "doneNoticesWhileTerminalInFront"
        static let doneNoticesInAccountFiles = "doneNoticesInAccountFiles"
        /// On unless turned off: before opening an account, Lanes raises
        /// its Claude worktree cleanup to a year. See `WorktreeReapGuard`.
        static let protectsWorktrees = "protectsWorktrees"
        /// Off unless turned on: each account's Claude Code settings.json
        /// gets deny rules for the other accounts' folders. See
        /// `ClaudeCodeReadGuard`.
        static let claudeCodeReadGuard = "claudeCodeReadGuard"
        /// When a link falls to "Öndeki hesap" while several accounts are
        /// open, Lanes asks which one with a menu at the pointer.
        static let linkAsksWhenSeveralOpen = "linkAsksWhenSeveralOpen"
        /// Every `claude://` link that reaches Lanes, sign-in and connector
        /// returns included, asks which account takes it when more than one
        /// could.
        static let linkAlwaysAsks = "linkAlwaysAsks"
    }

    /// Whether this launch should open the Başlarken tour: a new install
    /// whose tour has not been closed yet.
    static var onboardingDue: Bool {
        let defaults = UserDefaults.standard
        return defaults.bool(forKey: Key.onboardingPending) && !defaults.bool(forKey: Key.onboardingCompleted)
    }

    static func finishOnboarding() {
        UserDefaults.standard.set(true, forKey: Key.onboardingCompleted)
        UserDefaults.standard.removeObject(forKey: Key.onboardingPending)
    }

    /// Accounts as tabs under one strip. Off until the user turns it on,
    /// because it needs the Accessibility permission.
    static var tabModeEnabled: Bool {
        UserDefaults.standard.bool(forKey: Key.tabModeEnabled)
    }

    /// How tab mode gathers the accounts: one Lanes window with the account
    /// list beside Claude (the default), or the older strip above Claude.
    enum TabLayout: String, CaseIterable, Identifiable {
        case singleWindow
        case strip

        var id: String { rawValue }
    }

    static var tabLayout: TabLayout {
        UserDefaults.standard.string(forKey: Key.tabLayout).flatMap(TabLayout.init(rawValue:)) ?? .singleWindow
    }

    /// The menu bar icon takes the colour and letter of the account whose
    /// Claude is in front.
    static var showsFrontAccountInMenuBar: Bool {
        UserDefaults.standard.object(forKey: Key.showsFrontAccountInMenuBar) as? Bool ?? true
    }

    /// When an account's Claude comes forward, the other accounts' Claude
    /// windows are hidden (Cmd-H), so only one account is on screen.
    static var focusModeEnabled: Bool {
        UserDefaults.standard.bool(forKey: Key.focusModeEnabled)
    }

    /// A border in the account's colour around the Claude window in front.
    static var accountFrameEnabled: Bool {
        UserDefaults.standard.bool(forKey: Key.accountFrameEnabled)
    }

    /// A warning when something copied in one account is about to be
    /// pasted into another.
    static var clipboardGuardEnabled: Bool {
        UserDefaults.standard.bool(forKey: Key.clipboardGuardEnabled)
    }

    /// Lanes reopens the accounts that were open when it last ran, for
    /// example after a restart.
    static var reopensLastAccounts: Bool {
        UserDefaults.standard.bool(forKey: Key.reopensLastAccounts)
    }

    static var showsDockIconWithWindow: Bool {
        UserDefaults.standard.object(forKey: Key.showsDockIconWithWindow) as? Bool ?? true
    }

    static var showsRunningCountInMenuBar: Bool {
        UserDefaults.standard.object(forKey: Key.showsRunningCountInMenuBar) as? Bool ?? true
    }

    /// Off by default; the user turns it on.
    static var linkRoutingEnabled: Bool {
        UserDefaults.standard.bool(forKey: Key.linkRoutingEnabled)
    }
}
