import AppKit
import LanesCore
import Observation
import SwiftUI

/// The state the menu bar panel and the main window share.
@MainActor
@Observable
final class AppModel {
    struct Notice: Identifiable, Equatable {
        enum Kind { case info, warning, error }
        let id = UUID()
        var kind: Kind
        var message: String
    }

    /// An info notice closes by itself after a few seconds. Warnings and
    /// errors stay until they are dismissed, because they ask for action.
    private func scheduleInfoNoticeDismissal() {
        noticeDismissTask?.cancel()
        guard let notice, notice.kind == .info else { return }
        let id = notice.id
        noticeDismissTask = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 6_000_000_000)
            guard !Task.isCancelled, let self, self.notice?.id == id else { return }
            self.notice = nil
        }
    }

    /// A link that reached Lanes: its kind, never the link itself.
    typealias ReceivedLink = LinkLogEntry

    let paths: ProfilePaths
    @ObservationIgnored private let store: ProfileStore
    @ObservationIgnored private let monitor = RunningInstanceMonitor()

    private(set) var library: ProfileLibrary
    private(set) var instances: [RunningInstance] = []
    private(set) var claude: ClaudeInstallation?
    /// The last 30 days of links, newest first. Kept on disk, so "why did
    /// this go there" still has an answer tomorrow.
    private(set) var receivedLinks: [ReceivedLink] = []
    @ObservationIgnored private var linkLog = LinkLog()
    /// The last app in front that was neither Lanes nor Claude, for when
    /// a link arrives after Lanes itself came forward.
    @ObservationIgnored private var lastExternalFrontApp: LinkSourceApp?
    /// When Lanes started, so checks can tell this run's links from older
    /// ones in the 30-day log.
    let launchedAt = Date()
    /// True when there was no profiles file yet, so Lanes greets the user.
    private(set) var isFirstLaunch = false
    var notice: Notice? {
        didSet { scheduleInfoNoticeDismissal() }
    }
    @ObservationIgnored private var noticeDismissTask: Task<Void, Never>?
    /// The overview's "Claude was not found" warning, closed until Lanes
    /// quits. It comes back on the next launch if Claude is still missing.
    var isMissingClaudeNoticeDismissed = false
    /// Lanes runs from a translocated copy or straight from the DMG, see
    /// AppLocation.
    let isTranslocated = AppLocation.isTemporary(
        bundlePath: Bundle.main.bundlePath,
        volumeIsReadOnly: (try? Bundle.main.bundleURL.resourceValues(forKeys: [.volumeIsReadOnlyKey]).volumeIsReadOnly) ?? false
    )
    var isTranslocationNoticeDismissed = false
    /// The "could not bring forward" warning describes one attempt only, so
    /// the next attempt clears it.
    @ObservationIgnored private var activationWarningID: Notice.ID?

    let updater = Updater()
    /// Kurulum's checks, shared by the page and its sidebar badge.
    let setup = SetupStatus()
    @ObservationIgnored private var appActivationObserver: NSObjectProtocol?

    /// Global shortcuts, kept in Lanes's defaults.
    private(set) var shortcuts: ShortcutBindings
    /// Folders each account last opened Claude Code in.
    private(set) var recentFolders: [ProfileID: RecentFolders]
    /// What the last separation check after opening an account found.
    private(set) var separationResults: [ProfileID: SeparationResult] = [:]
    /// Which account routable links open in.
    private(set) var linkRules: LinkRules
    /// The account whose Claude was last in front, for links that follow
    /// the front account. Lanes itself coming forward doesn't change it.
    @ObservationIgnored private(set) var lastFrontProfileID: ProfileID?
    @ObservationIgnored private var activationObserver: NSObjectProtocol?
    @ObservationIgnored private var knownPIDs: Set<pid_t> = []
    /// Whether each clone matches Claude and its profile. Lanes renews a
    /// clone that doesn't the next time its account opens.
    private(set) var cloneStatuses: [ProfileID: CloneStatus] = [:]
    /// Accounts whose clone Lanes is making right now.
    private(set) var clonesInProgress: Set<ProfileID> = []
    /// The clone being made for each account, so a second request, such as
    /// opening an account right after adding it, waits for the same copy.
    @ObservationIgnored private var cloneTasks: [ProfileID: Task<URL?, Never>] = [:]
    /// Clones of removed accounts that were still running at removal; each
    /// goes to the Trash once its Claude closes.
    @ObservationIgnored private var pendingCloneRemovals: Set<ProfileID> = []
    /// Accounts being opened right now, so a second request (a double
    /// click, a startup scene and the reopen list together) does not start
    /// a second Claude on the same folder.
    @ObservationIgnored private var launchesInProgress: Set<ProfileID> = []
    @ObservationIgnored private var warnedStrayPIDs: Set<pid_t> = []
    /// Clones caught opening outside Lanes and being reopened right now.
    @ObservationIgnored private var redirectingStrayPIDs: Set<pid_t> = []
    @ObservationIgnored private var unredirectablePIDs: Set<pid_t> = []
    /// The stray clone warning on screen, cleared once no stray is left.
    @ObservationIgnored private var strayNoticeID: Notice.ID?
    /// The account Claude Code is signed in to for each profile, read from
    /// its `.claude.json` (email, name and organization only).
    private(set) var claudeCodeAccounts: [ProfileID: ClaudeCodeAccount] = [:]
    /// The account number the Claude app is signed in to for each profile,
    /// read from its `config.json` (only `lastKnownAccountUuid`, never the
    /// sign-in keys in the same file).
    private(set) var desktopAccountUuids: [ProfileID: String] = [:]
    /// Recent session moves to other accounts, newest first, for undo.
    private(set) var sessionMoves: [SessionMove] = SessionMoveLog.decode(UserDefaults.standard.data(forKey: AppModel.sessionMovesKey))
    /// Memory and CPU of each open account's Claude, read every few seconds.
    private(set) var resourceUsage: [ProfileID: ResourceUsage] = [:]
    /// When each open account was last in front or opened, for quitting
    /// accounts left unused.
    @ObservationIgnored private var lastActiveAt: [ProfileID: Date] = [:]
    /// Until then a held-back link waits for Claude, so Lanes leaves the
    /// `claude://` default with Claude.
    @ObservationIgnored private var linksHeldBackUntil: Date = .distantPast
    @ObservationIgnored private var lastLinkReclaim: Date = .distantPast
    @ObservationIgnored private let sampler = ResourceSampler()
    @ObservationIgnored private let activityWatcher = ClaudeCodeActivityWatcher()
    @ObservationIgnored private let accountFrame = AccountFrame()
    /// Writes window and account events into the journal; set at launch.
    @ObservationIgnored var windowEvents: WindowEventRecorder?
    @ObservationIgnored private let clipboardGuard = ClipboardGuard()
    @ObservationIgnored private let doneNotices: ClaudeCodeDoneNotices
    /// "Bitti Haberi" is on: Claude Code sessions Lanes starts tell Lanes
    /// when they finish or wait for an approval.
    private(set) var doneNoticesEnabled = UserDefaults.standard.bool(forKey: Preferences.Key.doneNoticesEnabled)
    /// Which events notify. Both by default.
    private(set) var doneNoticeKinds: Set<ClaudeCodeHooks.Kind> = AppModel.loadDoneNoticeKinds()
    /// Notify while a terminal app is in front too. Off by default, since
    /// the user is likely watching the session then.
    var doneNoticesWhileTerminalInFront = UserDefaults.standard.bool(forKey: Preferences.Key.doneNoticesWhileTerminalInFront) {
        didSet { UserDefaults.standard.set(doneNoticesWhileTerminalInFront, forKey: Preferences.Key.doneNoticesWhileTerminalInFront) }
    }
    /// Sessions started outside Lanes notify too: the hook goes into each
    /// account's own Claude Code settings.json. Off by default.
    private(set) var doneNoticesInAccountFiles = UserDefaults.standard.bool(forKey: Preferences.Key.doneNoticesInAccountFiles)
    /// Whether each account's Claude Code is kept out of the other
    /// accounts' folders. Off by default.
    private(set) var readGuardEnabled = UserDefaults.standard.bool(forKey: Preferences.Key.claudeCodeReadGuard)
    @ObservationIgnored private let displayWatcher = DisplayWatcher()
    /// What the Lanes Focus filter of the active Focus asks for. nil while
    /// no Focus with a Lanes filter is on.
    private(set) var focusSettings: FocusSettings?

    struct FocusSettings: Equatable {
        var linkProfileID: ProfileID?
        var accountClass: AccountClass?
    }
    /// When each account's Claude Code last wrote a session file, and in
    /// which project. Dates and folder names only.
    @ObservationIgnored private var claudeCodeWrites: [ProfileID: ClaudeCodeActivityWatcher.Write] = [:]
    /// Each account's estimated Claude Code state; idle accounts are left out.
    private(set) var claudeCodePulse: [ProfileID: ClaudeCodePulse] = [:]
    /// The project folder each account's Claude Code last wrote in, kept
    /// apart from the dates so views redraw only when it changes.
    private(set) var claudeCodeFolders: [ProfileID: String] = [:]
    /// Goes up with every session write, for pages that list sessions.
    private(set) var claudeCodeWriteCount = 0
    @ObservationIgnored private var resourceTimer: Timer?
    /// The day each account's daily limit reminder last showed.
    @ObservationIgnored private var limitRemindedOn: [ProfileID: String] = [:]
    @ObservationIgnored private var lastMemoryAlert: Date?
    /// How long each account was in front, per day.
    private(set) var frontTime: FrontTimeLog = AppModel.loadFrontTime()
    /// Claude Code time per account, project and day, for Zaman Çizelgesi.
    private(set) var projectTime: ProjectTimeLog = AppModel.loadProjectTime()
    @ObservationIgnored private var projectTimeDirty = false
    /// The last write per account and project, for Zaman Çizelgesi.
    @ObservationIgnored private var projectLastWrite: [ProfileID: [String: Date]] = [:]
    /// The account in front now and since when, not yet in frontTime.
    @ObservationIgnored private var currentFront: (id: ProfileID, since: Date)?
    /// True while time in front is paused because nobody touched the Mac.
    @ObservationIgnored private var frontPausedForIdle = false
    @ObservationIgnored private var sleepObservers: [NSObjectProtocol] = []
    /// When each account was last in front, kept across launches, for the
    /// panel's "most recent first" order.
    private(set) var lastUsedAt: [ProfileID: Date] = AppModel.loadLastUsed()
    /// Set when the Mac shuts down or logs out, so the accounts quitting
    /// then don't replace the list Lanes reopens next time.
    @ObservationIgnored private var isPoweringOff = false
    /// The accounts open when Lanes last ran, read before the first scan
    /// replaces the saved list with what is open now.
    @ObservationIgnored private let accountsOpenAtLastRun: [String] = UserDefaults.standard.stringArray(forKey: Preferences.Key.lastOpenAccounts) ?? []

    struct SeparationResult: Equatable {
        /// True when the account's own folder changed after it opened.
        var usesOwnFolder: Bool
        var checkedAt: Date
    }

    init(paths: ProfilePaths = .standard()) {
        let store = ProfileStore(paths: paths)
        let claudeFolder = paths.claudeDesktopDefaultDataDirectory
        let startup = store.startup(
            claudeAppAccountName: FileManager.default.fileExists(atPath: claudeFolder.path) ? String(localized: "Ana hesap") : nil
        )
        self.paths = paths
        self.store = store
        self.doneNotices = ClaudeCodeDoneNotices(paths: paths)
        self.library = startup.library
        self.shortcuts = AppModel.loadShortcuts()
        self.recentFolders = AppModel.loadRecentFolders()
        self.linkRules = AppModel.loadLinkRules()
        self.linkLog = LinkLog.load(from: paths.root.appendingPathComponent("LinkLog.json", isDirectory: false), now: Date())
        self.receivedLinks = linkLog.entries

        if startup.restoredFromBackup {
            Log.app.error("Profile list unreadable, restored from backup")
            // Saving now moves the unreadable file aside and keeps it.
            save()
            notice = Notice(kind: .warning, message: String(localized: "Hesap listesi okunamadı, yedekten geri yüklendi. Okunamayan dosya aynı klasörde başka bir adla saklandı."))
        } else if let loadError = startup.loadError {
            notice = Notice(kind: .error, message: String(localized: "Hesap listesi okunamadı: \(loadError.localizedDescription) Dosya silinmez, ilk kayıtta aynı klasörde başka bir adla saklanır."))
        } else if startup.isFirstLaunch {
            isFirstLaunch = true
            save()
        } else if startup.addedClaudeAppAccount {
            save()
        }
        renameDefaultAccountIfUntouched()
    }

    /// 1.0.0 to 1.0.1 named the Claude app's account "Claude uygulaması",
    /// the same as its kind line. A name the user never changed becomes
    /// "Ana hesap", once.
    private func renameDefaultAccountIfUntouched() {
        let key = "renamedDefaultAccount"
        guard !UserDefaults.standard.bool(forKey: key) else { return }
        UserDefaults.standard.set(true, forKey: key)
        let oldNames: Set<String> = ["Claude uygulaması", "Claude app"]
        guard let index = library.profiles.firstIndex(where: { $0.isDefault && oldNames.contains($0.name) }) else { return }
        library.profiles[index].rename(to: String(localized: "Ana hesap"))
        save()
    }

    func start() {
        claude = ClaudeInstallation.find(paths: paths)
        Log.app.info("Started, \(self.library.profiles.count) accounts, Claude \(self.claude?.version ?? "not found", privacy: .public)")
        SpotlightIndex.update(library.activeProfiles)
        publishExtensionAccounts()
        BrowserExtensionBridge.installHosts()
        CommandLineTool.writeMap(library: library, paths: paths, hookSettings: doneNoticeSettingsFiles())
        CommandLineTool.updateIfOutdated()
        monitor.onChange = { [weak self] in
            self?.refreshInstances()
        }
        monitor.onLaunch = { [weak self] app in
            _ = self?.redirectStrayClone(app)
            self?.watchLinkDefault(afterLaunchOf: app)
        }
        monitor.start()
        refreshInstances()
        AlphaCleanup.runIfNeeded(paths: paths, instances: instances)
        refreshCloneStatuses()
        updateAccountGuards()
        activationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] notification in
            let app = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            let pid = app?.processIdentifier
            let isClaude = ClaudeInstallation.isClaude(app?.bundleIdentifier)
            MainActor.assumeIsolated {
                guard let self, let pid else { return }
                // A Claude that just opened may not be in the list yet.
                if isClaude, !self.instances.contains(where: { $0.pid == pid }) {
                    self.refreshInstances()
                }
                self.frontChanged(to: self.instances.first(where: { $0.pid == pid })?.profileID)
                self.updateAccountGuards(front: pid)
                if let app, let source = self.externalApp(app) {
                    self.lastExternalFrontApp = source
                }
                guard pid != ProcessInfo.processInfo.processIdentifier else { return }
                self.hideOtherAccountsIfFocusing(front: pid)
                if let id = self.instances.first(where: { $0.pid == pid })?.profileID {
                    self.lastFrontProfileID = id
                    self.lastActiveAt[id] = Date()
                    self.noteUsed(id)
                    // A Lanes account in front may be about to start a
                    // connector sign-in: make sure its return reaches Lanes,
                    // not the plain Claude app that took `claude://` back.
                    if self.library.profile(withID: id)?.isDefault == false {
                        Task { await self.reclaimLinksIfLost() }
                    }
                }
            }
        }
        let center = NSWorkspace.shared.notificationCenter
        sleepObservers = [
            center.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.frontChanged(to: nil) }
            },
            center.addObserver(forName: NSWorkspace.screensDidSleepNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.frontChanged(to: nil) }
            },
            center.addObserver(forName: NSWorkspace.screensDidWakeNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.frontChangedToCurrentApp() }
            },
        ]
        // Time with another macOS user active is nobody's time in front.
        sleepObservers.append(center.addObserver(forName: NSWorkspace.sessionDidResignActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.frontChanged(to: nil) }
        })
        sleepObservers.append(center.addObserver(forName: NSWorkspace.sessionDidBecomeActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.frontChangedToCurrentApp() }
        })
        sleepObservers.append(center.addObserver(forName: NSWorkspace.willPowerOffNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.isPoweringOff = true
                // The running interval would otherwise be lost with Lanes.
                self.flushFrontTime()
                // Lanes still running five minutes later means the shut down
                // or log out was cancelled. The reopen list is left as it was
                // saved before the power-off began: a slow shut down may still
                // be quitting accounts, and saving now would shorten it.
                Task { [weak self] in
                    try? await Task.sleep(nanoseconds: 300_000_000_000)
                    guard let self else { return }
                    self.isPoweringOff = false
                    self.frontChangedToCurrentApp()
                }
            }
        })
        frontChangedToCurrentApp()
        Task { await stepAsideFromSignInIfNeeded() }
        // Kurulum's badge follows what the user installed or allowed while
        // Lanes was in the background. Not on every instance scan: the
        // Claude Code lookup may start a login shell.
        appActivationObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didBecomeActiveNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                Task { await self.setup.refresh() }
                Task { await self.reclaimLinksIfLost() }
            }
        }
        Task { await setup.refresh() }
        resourceTimer = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.sampleResources()
            }
        }
        sampleResources()
        activityWatcher.onWrite = { [weak self] id, write in
            guard let self else { return }
            // Per project, so two sessions of one account in two projects
            // each keep their own stretch of work.
            let last = projectLastWrite[id]?[write.projectFolderName]
            if let last, projectTime.recordWrite(id, folderName: write.projectFolderName, at: write.date, previous: (date: last, folderName: write.projectFolderName)) {
                projectTimeDirty = true
            }
            if (last ?? .distantPast) < write.date {
                projectLastWrite[id, default: [:]][write.projectFolderName] = write.date
            }
            claudeCodeWrites[id] = write
            claudeCodeWriteCount += 1
            updateClaudeCodePulse()
        }
        watchClaudeCodeActivity()
        seedClaudeCodeActivity()
        doneNotices.onEvent = { [weak self] event in
            self?.receiveDoneNotice(event)
        }
        refreshDoneNotices()
        displayWatcher.onConnect = { [weak self] displays in
            self?.openScenes(for: displays)
        }
        displayWatcher.start()
    }

    // MARK: Focus and scene triggers

    /// Applies the Lanes Focus filter. Called with no values when the
    /// Focus turns off.
    func applyFocus(linkProfileID: ProfileID?, accountClass: AccountClass?, scene sceneID: SceneID?) {
        let settings = FocusSettings(linkProfileID: linkProfileID, accountClass: accountClass)
        focusSettings = settings == FocusSettings() ? nil : settings
        Log.app.info("Focus filter \(self.focusSettings == nil ? "cleared" : "applied", privacy: .public)")
        if let sceneID, let scene = library.scene(withID: sceneID) {
            Task { await openAndWait(scene) }
        }
    }

    /// The accounts the menu bar panel lists while a Focus filter asks for
    /// one kind only.
    func isShownUnderFocus(_ profile: Profile) -> Bool {
        guard let kind = focusSettings?.accountClass else { return true }
        return profile.isDefault || profile.accountClass == kind
    }

    private static let sceneScheduleKey = "sceneScheduleLastOpened"

    /// Opens scenes whose time has come. Runs with the resource timer.
    private func markScheduleSeen(_ id: SceneID, at date: Date = Date()) {
        var lastOpened = (UserDefaults.standard.dictionary(forKey: Self.sceneScheduleKey) as? [String: Double]) ?? [:]
        lastOpened[id.rawValue] = date.timeIntervalSinceReferenceDate
        UserDefaults.standard.set(lastOpened, forKey: Self.sceneScheduleKey)
    }

    private func openScheduledScenes(now: Date) {
        var lastOpened = (UserDefaults.standard.dictionary(forKey: Self.sceneScheduleKey) as? [String: Double]) ?? [:]
        let scheduled = Set(library.scenes.filter { $0.schedule != nil }.map(\.id.rawValue))
        var changed = false
        if lastOpened.keys.contains(where: { !scheduled.contains($0) }) {
            lastOpened = lastOpened.filter { scheduled.contains($0.key) }
            changed = true
        }
        for scene in library.scenes {
            guard let schedule = scene.schedule else { continue }
            let last = lastOpened[scene.id.rawValue].map(Date.init(timeIntervalSinceReferenceDate:))
            guard schedule.isDue(now: now, lastOpened: last) else { continue }
            lastOpened[scene.id.rawValue] = now.timeIntervalSinceReferenceDate
            changed = true
            Log.app.info("Opening a scheduled scene")
            notice = Notice(kind: .info, message: String(localized: "Zamanı geldi, \(scene.name) sahnesi açılıyor."))
            Task { await openAndWait(scene) }
        }
        if changed {
            UserDefaults.standard.set(lastOpened, forKey: Self.sceneScheduleKey)
        }
    }

    private func openScenes(for displays: [DisplayWatcher.Display]) {
        let identifiers = Set(displays.map(\.identifier))
        for scene in library.scenes {
            guard let display = scene.display, identifiers.contains(display.identifier) else { continue }
            Log.app.info("Opening a scene for a connected display")
            notice = Notice(kind: .info, message: String(localized: "\(display.name) bağlandı, \(scene.name) sahnesi açılıyor."))
            Task { await openAndWait(scene) }
        }
    }

    // MARK: Claude Code activity

    private func claudeCodeProjectFolders() -> [ProfileID: URL] {
        var folders: [ProfileID: URL] = [:]
        for profile in library.profiles {
            folders[profile.id] = paths.effectiveClaudeCodeConfigDirectory(for: profile)
                .appendingPathComponent("projects", isDirectory: true)
        }
        return folders
    }

    /// Points the watcher at the current accounts. Cheap when nothing
    /// changed, so the resource timer calls it to pick up new accounts and
    /// project folders Claude Code created since.
    private func watchClaudeCodeActivity() {
        activityWatcher.watch(claudeCodeProjectFolders())
    }

    /// Starts from each account's newest session date, read off the main
    /// thread, so an account used minutes ago shows as recent at launch.
    private func seedClaudeCodeActivity() {
        let folders = claudeCodeProjectFolders()
        Task {
            let newest = await Task.detached(priority: .utility) { () -> [ProfileID: ClaudeCodeActivityWatcher.Write] in
                var found: [ProfileID: ClaudeCodeActivityWatcher.Write] = [:]
                for (id, folder) in folders {
                    if let session = ClaudeCodeSessionList.read(folder).sessions.first {
                        found[id] = ClaudeCodeActivityWatcher.Write(date: session.modifiedAt, projectFolderName: session.projectFolderName)
                    }
                }
                return found
            }.value
            for (id, write) in newest where (claudeCodeWrites[id]?.date ?? .distantPast) < write.date {
                claudeCodeWrites[id] = write
            }
            updateClaudeCodePulse()
        }
    }

    private func updateClaudeCodePulse(now: Date = Date()) {
        let known = Set(library.profiles.map(\.id))
        claudeCodeWrites = claudeCodeWrites.filter { known.contains($0.key) }
        var pulse: [ProfileID: ClaudeCodePulse] = [:]
        for (id, write) in claudeCodeWrites {
            let state = ClaudeCodePulse.pulse(lastWrite: write.date, now: now)
            if state != .idle {
                pulse[id] = state
            }
        }
        if pulse != claudeCodePulse {
            claudeCodePulse = pulse
        }
        let folders = claudeCodeWrites.mapValues(\.projectFolderName)
        if folders != claudeCodeFolders {
            claudeCodeFolders = folders
        }
    }

    /// The encoded project folder an account's Claude Code is writing in
    /// right now, while its pulse is working.
    func claudeCodeWorkingFolder(for id: ProfileID) -> String? {
        guard claudeCodePulse[id] == .working else { return nil }
        return claudeCodeFolders[id]
    }

    /// Readable project names by encoded folder name, so views showing the
    /// pulse do not look on disk each time they draw.
    @ObservationIgnored private var projectNameCache: [String: String] = [:]

    /// The project an account's Claude Code last wrote in, by name, while
    /// it is working or was used minutes ago.
    func claudeCodeActiveProject(for profile: Profile) -> String? {
        guard claudeCodePulse[profile.id] != nil, let folder = claudeCodeFolders[profile.id] else { return nil }
        if let cached = projectNameCache[folder] {
            return cached
        }
        let name = ClaudeCodeProjectName.name(forFolderName: folder)
        projectNameCache[folder] = name
        return name
    }

    // MARK: Resources and idle accounts

    /// Reads each open account's memory and CPU, then quits accounts that
    /// asked to be quit after sitting unused.
    private func sampleResources() {
        pauseFrontTimeWhileIdle()
        saveProjectTimeIfNeeded()
        postWeeklySummaryIfDue()
        watchClaudeCodeActivity()
        updateClaudeCodePulse()
        let owned = instances.compactMap { instance in
            instance.profileID.map { (id: $0, pid: instance.pid) }
        }
        let usage = sampler.sample(roots: owned.map(\.pid))
        var byProfile: [ProfileID: ResourceUsage] = [:]
        for item in owned {
            byProfile[item.id] = usage[item.pid]
        }
        resourceUsage = byProfile
        lastActiveAt = lastActiveAt.filter { byProfile[$0.key] != nil }

        let now = Date()
        expireLimits(now: now)
        openScheduledScenes(now: now)
        checkDailyLimits(now: now)
        checkMemory(now: now)
        let front = NSWorkspace.shared.frontmostApplication?.processIdentifier
        for item in owned {
            guard let profile = profile(withID: item.id), !profile.isDefault else { continue }
            // The account in front is in use: idle time starts when it leaves.
            if front == item.pid {
                lastActiveAt[item.id] = now
                continue
            }
            // An account first seen now gets its whole time from now.
            let lastActive = lastActiveAt[item.id] ?? now
            lastActiveAt[item.id] = lastActive
            guard IdleQuitPolicy.shouldQuit(
                idleMinutes: profile.idleQuitMinutes,
                lastActive: lastActive,
                now: now,
                isFrontmost: front == item.pid,
                cpuPercent: byProfile[item.id]?.cpuPercent
            ) else { continue }
            Journal.note(.accounts, "Quitting PID \(item.pid): unused for \(profile.idleQuitMinutes ?? 0) minutes")
            Log.instances.info("Quitting an account left unused for \(profile.idleQuitMinutes ?? 0) minutes")
            InstanceLauncher.terminate(pid: item.pid)
            lastActiveAt[item.id] = nil
            Notifier.post(.idleQuit, body: String(localized: "\(profile.name) \(IdleQuitPolicy.describe(minutes: profile.idleQuitMinutes ?? 0)) kullanılmadığı için kapatıldı."))
        }
    }

    // MARK: Focus

    /// With focus mode on, hides the other accounts' Claudes that share the
    /// screen with the one that came forward. Hiding is what Cmd-H does:
    /// nothing quits.
    ///
    /// Only windows on the desktop in view are hidden. Swiping to another
    /// desktop brings that desktop's Claude forward; hiding every other
    /// account then emptied the desktops the user had just left, so their
    /// windows were gone when the user swiped back.
    private func hideOtherAccountsIfFocusing(front pid: pid_t) {
        guard Preferences.focusModeEnabled, !Preferences.tabModeEnabled,
              instances.contains(where: { $0.pid == pid && $0.profileID != nil }) else { return }
        AccountHider.shared.restoreMinimized(pid: pid)
        Task { @MainActor in
            // The window list shows the new desktop only once the swipe ends.
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard NSWorkspace.shared.frontmostApplication?.processIdentifier == pid else { return }
            var hidden = 0
            for instance in self.instances where instance.pid != pid && instance.profileID != nil
                && ClaudeWindowList.hasWindowOnScreen(pid: instance.pid) {
                AccountHider.shared.hide(pid: instance.pid)
                hidden += 1
            }
            if hidden > 0 {
                Journal.note(.windows, "Focus mode: hid \(hidden) accounts on this desktop")
            }
        }
    }

    // MARK: Hesap Rengi Çerçevesi and Pano Bekçisi

    /// Draws the front account's coloured border and tells the clipboard
    /// guard which account is in front. Both are off until turned on.
    func updateAccountGuards(front pid: pid_t? = NSWorkspace.shared.frontmostApplication?.processIdentifier) {
        let id = pid.flatMap { pid in instances.first(where: { $0.pid == pid })?.profileID }
        let frontProfile = id.flatMap { self.profile(withID: $0) }
        if Preferences.accountFrameEnabled, let pid, let frontProfile {
            accountFrame.show(pid: pid, color: frontProfile.color.nsColor)
        } else {
            accountFrame.hide()
        }
        if Preferences.clipboardGuardEnabled {
            clipboardGuard.onCrossAccount = { [weak self] from, to in
                self?.warnAboutCrossAccountPaste(from: from, to: to)
            }
            clipboardGuard.frontChanged(to: frontProfile?.id)
        } else {
            clipboardGuard.stop()
        }
    }

    private func warnAboutCrossAccountPaste(from: ProfileID, to: ProfileID) {
        guard let source = profile(withID: from), let target = profile(withID: to) else { return }
        Notifier.post(.clipboardCrossAccount, body: String(localized: "Panodaki içerik \(source.name) hesabından kopyalandı, şu an \(target.name) hesabındasın."), force: true)
    }

    // MARK: Reopening and recent order

    /// Keeps the list of open accounts, in the list's order, for reopening
    /// them at the next launch.
    private func rememberOpenAccounts() {
        guard !isPoweringOff else { return }
        let open = library.profiles.filter { instance(for: $0) != nil }.map(\.id.rawValue)
        if UserDefaults.standard.stringArray(forKey: Preferences.Key.lastOpenAccounts) != open {
            UserDefaults.standard.set(open, forKey: Preferences.Key.lastOpenAccounts)
        }
    }

    /// Opens the accounts that were open when Lanes last ran and aren't
    /// open now, when the setting is on.
    func reopenLastAccountsIfWanted() {
        guard Preferences.reopensLastAccounts else { return }
        let profiles = accountsOpenAtLastRun.compactMap { profile(withID: ProfileID(rawValue: $0)) }.filter { !isRunning($0) }
        guard !profiles.isEmpty else { return }
        Log.instances.info("Reopening \(profiles.count) accounts from the last run")
        Task {
            for profile in profiles {
                await openAndWait(profile)
            }
        }
    }

    private func noteUsed(_ id: ProfileID) {
        lastUsedAt[id] = Date()
        let raw = Dictionary(uniqueKeysWithValues: lastUsedAt.map { ($0.key.rawValue, $0.value.timeIntervalSince1970) })
        UserDefaults.standard.set(raw, forKey: Preferences.Key.lastUsedAccounts)
    }

    private static func loadLastUsed() -> [ProfileID: Date] {
        let raw = UserDefaults.standard.dictionary(forKey: Preferences.Key.lastUsedAccounts) as? [String: Double] ?? [:]
        return Dictionary(uniqueKeysWithValues: raw.map { (ProfileID(rawValue: $0.key), Date(timeIntervalSince1970: $0.value)) })
    }

    /// The accounts with the most recently used first; never used ones keep
    /// the list's order at the end.
    var profilesByRecentUse: [Profile] {
        let order = Dictionary(uniqueKeysWithValues: library.activeProfiles.enumerated().map { ($0.element.id, $0.offset) })
        return library.activeProfiles.sorted { a, b in
            switch (lastUsedAt[a.id], lastUsedAt[b.id]) {
            case let (x?, y?): return x > y
            case (.some, nil): return true
            case (nil, .some): return false
            case (nil, nil): return (order[a.id] ?? 0) < (order[b.id] ?? 0)
            }
        }
    }

    // MARK: Cycling and duplicating

    /// Brings the next (or previous) open account forward, in the list's
    /// order, starting from the account last in front.
    func cycleOpenAccounts(forward: Bool) {
        refreshInstances()
        let openIDs = Set(library.profiles.filter { isRunning($0) }.map(\.id))
        let frontPID = NSWorkspace.shared.frontmostApplication?.processIdentifier
        let current = instances.first(where: { $0.pid == frontPID })?.profileID ?? lastFrontProfileID
        guard let id = AccountCycle.target(current: current, open: openIDs, order: library.profiles.map(\.id), forward: forward),
              let profile = profile(withID: id) else {
            notice = Notice(kind: .info, message: String(localized: "Açık hesap yok."))
            return
        }
        open(profile)
    }

    /// A new account with this one's settings: colour, kind, mode, note,
    /// allowed folders and Dock and idle settings. It starts signed out
    /// with its own empty folders.
    @discardableResult
    func duplicateProfile(_ source: Profile) -> Profile? {
        var copy = Profile(
            name: String(localized: "\(source.name) kopyası"),
            color: source.color,
            mode: source.mode,
            accountClass: source.accountClass,
            note: source.note,
            allowedFolders: source.allowedFolders,
            hidesFromDock: source.hidesFromDock,
            ownNotifications: source.ownNotifications,
            idleQuitMinutes: source.idleQuitMinutes
        )
        if source.isDefault {
            copy.mode = .signedClone
        }
        do {
            try library.add(copy)
            save()
            if CloneCheck.usesClone(copy) {
                Task { await prepareClone(for: copy) }
            }
            return copy
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
            return nil
        }
    }

    // MARK: Time in front

    private func frontChanged(to id: ProfileID?) {
        let now = Date()
        if let current = currentFront {
            if current.id == id { return }
            frontTime.record(current.id, from: current.since, to: now)
            // Leaving the front is the last moment it was used.
            noteUsed(current.id)
            if lastActiveAt[current.id] != nil {
                lastActiveAt[current.id] = now
            }
            frontTime.prune(now: now, keeping: Set(library.profiles.map(\.id)))
            if let data = try? JSONEncoder().encode(frontTime) {
                UserDefaults.standard.set(data, forKey: "frontTime")
            }
        }
        currentFront = id.map { (id: $0, since: now) }
    }

    /// Time in front stops after five minutes with no keyboard, mouse or
    /// trackpad input, counted up to the last input. A Claude window left in
    /// front overnight (with the screen never locked) filled hours before.
    private func pauseFrontTimeWhileIdle() {
        let anyInput = CGEventType(rawValue: ~0)!
        let idle = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: anyInput)
        if idle >= Self.frontIdleThreshold {
            guard !frontPausedForIdle, let current = currentFront else { return }
            frontPausedForIdle = true
            let lastInput = Date().addingTimeInterval(-idle)
            if lastInput > current.since {
                frontTime.record(current.id, from: current.since, to: lastInput)
                if let data = try? JSONEncoder().encode(frontTime) {
                    UserDefaults.standard.set(data, forKey: "frontTime")
                }
            }
            currentFront = nil
        } else if frontPausedForIdle {
            frontPausedForIdle = false
            frontChangedToCurrentApp()
        }
    }

    private static let frontIdleThreshold: TimeInterval = 5 * 60

    /// Writes the running front interval, before Lanes quits or the Mac
    /// powers off.
    func flushFrontTime() {
        frontChanged(to: nil)
    }

    private func frontChangedToCurrentApp() {
        let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier
        frontChanged(to: instances.first(where: { $0.pid == pid })?.profileID)
    }

    /// Seconds the account was in front over the last `days` days,
    /// counting the time it has been in front right now.
    func frontSeconds(for id: ProfileID, days: Int) -> Double {
        let now = Date()
        var total = frontTime.seconds(for: id, days: days, now: now)
        if let current = currentFront, current.id == id {
            // Only the part inside the counted days: an interval that began
            // before midnight must not fill today's limit.
            let calendar = Calendar.current
            let today = calendar.startOfDay(for: now)
            let windowStart = calendar.date(byAdding: .day, value: -(max(days, 1) - 1), to: today) ?? today
            total += max(0, now.timeIntervalSince(max(current.since, windowStart)))
        }
        return total
    }

    // MARK: Zaman Çizelgesi

    private static func loadProjectTime() -> ProjectTimeLog {
        guard let data = UserDefaults.standard.data(forKey: "projectTime") else { return ProjectTimeLog() }
        return (try? JSONDecoder().decode(ProjectTimeLog.self, from: data)) ?? ProjectTimeLog()
    }

    /// Saved at most every ten seconds, from the resource timer, because
    /// Claude Code writes its session files many times a minute.
    private func saveProjectTimeIfNeeded() {
        guard projectTimeDirty else { return }
        projectTimeDirty = false
        projectTime.prune(now: Date(), keeping: Set(library.profiles.map(\.id)))
        if let data = try? JSONEncoder().encode(projectTime) {
            UserDefaults.standard.set(data, forKey: "projectTime")
        }
    }

    /// The week holding `date`, with the time the front account has been in
    /// front right now added to today.
    func timesheet(forWeekContaining date: Date) -> Timesheet {
        var extra: [ProfileID: Double] = [:]
        if let current = currentFront {
            let today = Calendar.current.startOfDay(for: Date())
            extra[current.id] = max(0, Date().timeIntervalSince(max(current.since, today)))
        }
        return Timesheet(
            weekStart: Timesheet.weekStart(containing: date),
            accounts: library.profiles.map { (id: $0.id, name: $0.name) },
            front: frontTime,
            projects: projectTime,
            extraFront: extra,
            projectName: { [weak self] folder in self?.projectName(forFolderName: folder) ?? folder }
        )
    }

    /// A readable project name, looked up on disk once per folder.
    func projectName(forFolderName folder: String) -> String {
        if let cached = projectNameCache[folder] { return cached }
        let name = ClaudeCodeProjectName.name(forFolderName: folder)
        projectNameCache[folder] = name
        return name
    }

    /// On Monday from 09:00, once a week, last week's time per account,
    /// when "Pazartesi özeti" is on.
    private func postWeeklySummaryIfDue(now: Date = Date()) {
        guard Notifier.Kind.weeklySummary.isEnabled else { return }
        let calendar = Calendar.current
        guard calendar.component(.weekday, from: now) == 2, calendar.component(.hour, from: now) >= 9 else { return }
        let thisWeek = FrontTimeLog.dayKey(Timesheet.weekStart(containing: now))
        guard UserDefaults.standard.string(forKey: "weeklySummarySentFor") != thisWeek,
              let lastWeek = calendar.date(byAdding: .day, value: -7, to: now) else { return }
        UserDefaults.standard.set(thisWeek, forKey: "weeklySummarySentFor")
        guard let summary = timesheet(forWeekContaining: lastWeek).summary else { return }
        Notifier.post(.weeklySummary, body: String(localized: "Geçen hafta: \(summary)"))
    }

    private static func loadFrontTime() -> FrontTimeLog {
        guard let data = UserDefaults.standard.data(forKey: "frontTime") else { return FrontTimeLog() }
        return (try? JSONDecoder().decode(FrontTimeLog.self, from: data)) ?? FrontTimeLog()
    }

    // MARK: Quitting every account

    /// Memory of every open account's Claude together.
    var totalMemoryBytes: UInt64 {
        resourceUsage.values.reduce(0) { $0 + $1.memoryBytes }
    }

    /// Accounts "Tümünü Kapat" would quit: Lanes's own, open ones. The
    /// Claude app's account belongs to Claude and stays.
    var quittableOpenCount: Int {
        library.profiles.filter { !$0.isDefault && isRunning($0) }.count
    }

    /// Quits every open Lanes account the way Claude's own Quit does.
    func quitAllLanesAccounts() {
        let profiles = library.profiles.filter { !$0.isDefault && isRunning($0) }
        for profile in profiles {
            quit(profile)
        }
        Log.instances.info("Quit all: \(profiles.count) accounts")
    }

    /// Accounts in the lists (not archived) whose Claude is closed.
    var closedActiveProfiles: [Profile] {
        library.activeProfiles.filter { !isRunning($0) }
    }

    /// Opens every closed account that is not archived, one after another,
    /// like a scene does.
    func openAllClosedAccounts() {
        let profiles = closedActiveProfiles
        guard !profiles.isEmpty else { return }
        Log.instances.info("Open all: \(profiles.count) accounts")
        Task {
            for profile in profiles {
                await openAndWait(profile)
            }
        }
    }

    /// Today's minutes in front and the daily limit, for accounts that have
    /// a limit.
    func dailyLimitProgress(for profile: Profile) -> (used: Int, limit: Int)? {
        guard let limit = profile.dailyLimitMinutes, limit > 0 else { return nil }
        return (Int(frontSeconds(for: profile.id, days: 1) / 60), limit)
    }

    /// Posts a reminder once a day when an account passes its daily limit.
    private func checkDailyLimits(now: Date) {
        let today = FrontTimeLog.dayKey(now)
        for profile in library.profiles {
            guard let limit = profile.dailyLimitMinutes, limit > 0, limitRemindedOn[profile.id] != today else { continue }
            if frontSeconds(for: profile.id, days: 1) >= Double(limit * 60) {
                limitRemindedOn[profile.id] = today
                Notifier.post(.dailyLimit, body: String(localized: "\(profile.name) bugün \(IdleQuitPolicy.describe(minutes: limit)) önde kaldı."), force: true)
            }
        }
    }

    /// Posts a warning when the open accounts together pass the memory
    /// limit set in Settings, at most once an hour.
    private func checkMemory(now: Date) {
        let limit = UserDefaults.standard.double(forKey: Preferences.Key.memoryAlertGigabytes)
        guard limit > 0, Double(totalMemoryBytes) >= limit * 1_073_741_824 else { return }
        if let last = lastMemoryAlert, now.timeIntervalSince(last) < 3600 { return }
        lastMemoryAlert = now
        let memory = ByteCountFormatter.string(fromByteCount: Int64(clamping: totalMemoryBytes), countStyle: .memory)
        Notifier.post(.memoryHigh, body: String(localized: "Açık hesaplar toplam \(memory) bellek kullanıyor."), force: true)
    }

    /// The last 30 days of time in front as CSV, for a spreadsheet.
    func frontTimeCSV() -> String {
        frontTime.csv(accounts: library.profiles.map { (id: $0.id, name: $0.name) }, days: FrontTimeLog.keptDays, now: Date())
    }

    // MARK: Moving the account list

    /// Writes the account list and scenes, without any sign-in data.
    func exportLibrary(to url: URL) throws {
        try LibraryExport(library: library).encoded().write(to: url, options: .atomic)
        Log.app.info("Exported \(self.library.profiles.count) accounts")
    }

    /// Adds the accounts and scenes from an exported file that aren't here
    /// yet. Returns a line describing what happened.
    func importLibrary(from url: URL) -> String {
        do {
            let export = try LibraryExport.decode(Data(contentsOf: url))
            let result = export.merge(into: library)
            guard result.addedProfiles + result.addedScenes > 0 else {
                return String(localized: "Dosyadaki her şey zaten burada, hiçbir şey eklenmedi.")
            }
            library = result.library
            save()
            refreshCloneStatuses()
            Log.app.info("Imported \(result.addedProfiles) accounts and \(result.addedScenes) scenes")
            return String(localized: "\(result.addedProfiles) hesap ve \(result.addedScenes) sahne eklendi. Her hesapta yeniden giriş yapman gerekecek.")
        } catch {
            return String(localized: "İçe aktarılamadı: \(error.localizedDescription)")
        }
    }

    // MARK: Instances

    func refreshInstances() {
        if claude == nil {
            claude = ClaudeInstallation.find(paths: paths)
            // Claude may have been installed after Lanes started.
            if claude != nil {
                Task { await stepAsideFromSignInIfNeeded() }
            }
        }
        instances = RunningInstanceScanner.scan(knownBundles: knownBundlePaths, library: library, paths: paths)
        monitor.watchExits(of: Set(instances.map(\.pid)))
        // A closed account's last reading must not linger until the next sample.
        let openIDs = Set(instances.compactMap(\.profileID))
        if resourceUsage.keys.contains(where: { !openIDs.contains($0) }) {
            resourceUsage = resourceUsage.filter { openIDs.contains($0.key) }
        }
        // A Claude that just started may be a new version: Claude updates
        // itself and relaunches.
        let pids = Set(instances.map(\.pid))
        if !pids.subtracting(knownPIDs).isEmpty, let found = ClaudeInstallation.find(paths: paths), found != claude {
            if let old = claude?.version, old != found.version {
                Log.app.info("Claude changed from \(old, privacy: .public) to \(found.version ?? "?", privacy: .public)")
                Notifier.post(.claudeUpdated, body: String(localized: "\(old) sürümünden \(found.version ?? "?") sürümüne. Klonlar bir sonraki açılışta yenilenir."))
            }
            claude = found
            refreshCloneStatuses()
        }
        knownPIDs = pids
        refreshClaudeCodeAccounts()
        rememberOpenAccounts()
        warnAboutStrayClones()
        for id in pendingCloneRemovals {
            // An account that uses a clone again keeps it.
            if profile(withID: id).map(CloneCheck.usesClone) == true {
                pendingCloneRemovals.remove(id)
            } else {
                removeClone(of: id)
            }
        }
        Log.instances.debug("Scan: \(self.instances.count) running, \(self.instances.filter { $0.profileID == nil }.count) outside Lanes")
    }

    /// Re-reads which account Claude Code is signed in to for every profile.
    /// Only `oauthAccount`'s email, display name, organization name and
    /// account number are read from each `.claude.json`; nothing that signs
    /// in is touched. The Claude app's account number is read alongside,
    /// only `lastKnownAccountUuid` from its `config.json`.
    func refreshClaudeCodeAccounts() {
        var found: [ProfileID: ClaudeCodeAccount] = [:]
        var desktop: [ProfileID: String] = [:]
        for profile in library.profiles {
            if let account = ClaudeCodeAccount.read(from: paths.claudeCodeAccountFile(for: profile)) {
                found[profile.id] = account
            }
            if let uuid = DesktopAccount.readAccountUuid(from: paths.desktopConfigFile(for: profile)) {
                desktop[profile.id] = uuid
            }
        }
        let changed = found != claudeCodeAccounts || desktop != desktopAccountUuids
        if found != claudeCodeAccounts {
            claudeCodeAccounts = found
        }
        if desktop != desktopAccountUuids {
            desktopAccountUuids = desktop
        }
        if changed { publishExtensionAccounts() }
        warnAboutIdentityMismatches()
        applyReadGuard()
    }

    /// Hands the account list to the Safari, Chrome and Edge extensions,
    /// with each account's e-mail and claude.ai account number so they can
    /// match their accounts to Lanes's on their own.
    func publishExtensionAccounts() {
        var identities: [ProfileID: BrowserNativeHost.Identity] = [:]
        for profile in library.activeProfiles {
            let codeUuid = accountMatch(for: profile) == .different ? nil : claudeCodeAccounts[profile.id]?.accountUuid
            identities[profile.id] = BrowserNativeHost.Identity(
                email: email(for: profile),
                accountUuid: desktopAccountUuids[profile.id] ?? codeUuid
            )
        }
        SafariExtensionBridge.publish(library.activeProfiles, identities: identities)
        BrowserExtensionBridge.publish(library.activeProfiles, identities: identities, paths: paths)
    }

    /// Raises the account's Claude worktree cleanup to a year while it is
    /// closed, so it never deletes a worktree another account is using
    /// (anthropics/claude-code#104732). Only `preferences.ccWorktreeReapAfterHours`
    /// changes; a config Lanes can't read is left alone.
    func protectWorktrees(of profile: Profile) {
        guard UserDefaults.standard.object(forKey: Preferences.Key.protectsWorktrees) as? Bool ?? true else { return }
        let folder = paths.effectiveDesktopDataDirectory(for: profile)
        guard FileManager.default.fileExists(atPath: folder.path) else { return }
        let file = folder.appendingPathComponent("claude_desktop_config.json", isDirectory: false)
        let exists = FileManager.default.fileExists(atPath: file.path)
        let data = try? Data(contentsOf: file)
        guard !exists || data != nil, let updated = WorktreeReapGuard.protected(data) else { return }
        do {
            try updated.write(to: file, options: .atomic)
            Log.instances.info("Worktree cleanup raised to a year for an account")
        } catch {
            Log.instances.error("Worktree guard not written: \(error.localizedDescription)")
        }
    }

    /// Lanes accounts signed in to the same claude.ai account in the
    /// Claude app, each group in library order.
    var duplicateAccountGroups: [[Profile]] {
        DuplicateAccounts.groups(desktopAccountUuids, order: library.profiles.map(\.id))
            .map { $0.compactMap(profile(withID:)) }
    }

    /// Whether Claude Code is signed in to the same account as the Claude
    /// app for this profile.
    func accountMatch(for profile: Profile) -> AccountMatch {
        AccountMatch(
            claudeCodeUuid: claudeCodeAccounts[profile.id]?.accountUuid,
            desktopUuid: desktopAccountUuids[profile.id]
        )
    }

    // MARK: Kimlik Bekçisi

    /// The address Claude Code is signed in with when it is not one the
    /// account expects; nil when it matches, no domain is set, or Claude
    /// Code has not been signed in.
    func identityMismatch(for profile: Profile) -> String? {
        guard !profile.expectedEmailDomains.isEmpty,
              let email = claudeCodeAccounts[profile.id]?.email,
              !profile.expectsEmail(email) else { return nil }
        return email
    }

    /// The mismatches already told about, so each shows once.
    @ObservationIgnored private var reportedMismatches: [ProfileID: String] = [:]
    /// The "Dikkat" banner shown on opening Claude Code with a mismatch,
    /// taken down once the mismatch is gone.
    @ObservationIgnored private var identityNotice: (id: UUID, profileID: ProfileID)?

    /// Posts a notification the first time an account's Claude Code is seen
    /// signed in with an unexpected address. The user set the domain up,
    /// so it shows whatever the notification settings say.
    private func warnAboutIdentityMismatches() {
        var current: [ProfileID: String] = [:]
        for profile in library.profiles where !profile.isArchived {
            if let email = identityMismatch(for: profile) { current[profile.id] = email }
        }
        for id in current.keys where reportedMismatches[id] != current[id] {
            guard let profile = profile(withID: id) else { continue }
            Notifier.post(.identityMismatch, body: String(localized: "\(profile.name) hesabının Claude Code'u beklenmeyen bir hesapla giriş yapmış. Ayrıntılar hesabın Kimlik sekmesinde."), force: true)
        }
        reportedMismatches = current
        if let shown = identityNotice, current[shown.profileID] == nil {
            if notice?.id == shown.id { notice = nil }
            identityNotice = nil
        }
    }

    /// The account's email. Claude Code's address only stands for the
    /// account when it is signed in to the same account as the Claude app;
    /// when they differ only what the user typed is used. When either side
    /// is not known: Claude Code's address, else what the user typed.
    func email(for profile: Profile) -> String? {
        if accountMatch(for: profile) == .different { return profile.email }
        return claudeCodeAccounts[profile.id]?.email ?? profile.email
    }

    /// Claude.app and every clone on disk, including old builds' clones in
    /// the old folder, so none of them passes for Claude itself.
    var knownBundlePaths: [String] {
        var bundles: [String] = []
        if let claude { bundles.append(claude.url.path) }
        let fileManager = FileManager.default
        let folders = (try? fileManager.contentsOfDirectory(at: paths.clonesDirectory, includingPropertiesForKeys: nil)) ?? []
        for folder in folders {
            if let bundle = CloneMaker.existingBundle(in: folder) {
                bundles.append(bundle.path)
            }
        }
        let legacy = (try? fileManager.contentsOfDirectory(at: paths.legacyClonesDirectory, includingPropertiesForKeys: nil)) ?? []
        bundles += legacy.filter { $0.pathExtension == "app" }.map(\.path)
        return bundles
    }

    /// Clones opened from Finder, Spotlight or the Dock, without their
    /// account's folder.
    var strayClones: [RunningInstance] {
        instances.filter(\.isStrayClone)
    }

    private func warnAboutStrayClones() {
        let stray = strayClones
        unredirectablePIDs.formIntersection(stray.map(\.pid))
        if stray.isEmpty, let id = strayNoticeID {
            if notice?.id == id {
                notice = nil
            }
            strayNoticeID = nil
        }
        warnedStrayPIDs.formIntersection(stray.map(\.pid))
        // The scan can see a stray clone before its launch is reported (it
        // comes forward first). It is reopened properly rather than warned
        // about; only one that cannot be redirected gets the warning.
        let unhandled = stray.filter { instance in
            guard !redirectingStrayPIDs.contains(instance.pid), !warnedStrayPIDs.contains(instance.pid) else { return false }
            guard let app = NSRunningApplication(processIdentifier: instance.pid) else { return true }
            return !redirectStrayClone(app)
        }
        guard let first = unhandled.first else { return }
        warnedStrayPIDs.insert(first.pid)
        let name = paths.profileID(forCloneBundle: first.applicationBundlePath).flatMap { profile(withID: $0)?.name }
            ?? URL(fileURLWithPath: first.applicationBundlePath).deletingPathExtension().lastPathComponent
        Log.instances.info("A clone was opened without its folder")
        Notifier.post(.strayClone, body: String(localized: "\(name) klonu Claude uygulamasının verileriyle çalışıyor. Kapatıp Lanes'ten aç."))
        let warning = Notice(kind: .warning, message: String(localized: "\(name) klonu Lanes dışından açıldı ve Claude uygulamasının verileriyle çalışıyor. Kapatıp Lanes'ten aç."))
        notice = warning
        strayNoticeID = warning.id
    }

    /// A clone opened from Finder, Spotlight, Launchpad or the Dock starts
    /// without its account's folder and would run on the Claude app's data.
    /// Lanes asks it to quit, like ⌘Q, and opens the account properly, so
    /// a clone always ends up on its own account wherever it was opened.
    /// Only the process's command line is read, as for the account list.
    /// Returns whether the clone is being reopened.
    @discardableResult
    private func redirectStrayClone(_ app: NSRunningApplication) -> Bool {
        if redirectingStrayPIDs.contains(app.processIdentifier) { return true }
        // One that refused to quit once is left to the warning.
        if unredirectablePIDs.contains(app.processIdentifier) { return false }
        guard let bundle = app.bundleURL?.path, paths.isClonePath(bundle),
              let id = paths.profileID(forCloneBundle: bundle),
              let profile = profile(withID: id), !profile.isArchived,
              !launchesInProgress.contains(id) else { return false }
        let pid = app.processIdentifier
        guard let arguments = ProcessInspector.arguments(of: pid),
              !arguments.isHelperProcess, arguments.userDataDirectory == nil else { return false }
        redirectingStrayPIDs.insert(pid)
        Log.instances.notice("A clone opened outside Lanes; reopening it on its own account")
        app.terminate()
        Task {
            // Claude may still be saving; it gets a few seconds to close.
            for _ in 0..<20 where !app.isTerminated {
                try? await Task.sleep(nanoseconds: 250_000_000)
            }
            if !app.isTerminated {
                Log.instances.error("A clone opened outside Lanes did not quit; leaving the warning to the user")
                unredirectablePIDs.insert(pid)
                redirectingStrayPIDs.remove(pid)
                refreshInstances()
                return
            }
            redirectingStrayPIDs.remove(pid)
            await openAndWait(profile)
        }
        return true
    }

    func instance(for profile: Profile) -> RunningInstance? {
        instances.first { $0.profileID == profile.id }
    }

    func isRunning(_ profile: Profile) -> Bool {
        instance(for: profile) != nil
    }

    var runningCount: Int {
        Set(instances.compactMap(\.profileID)).count
    }

    func cloneURLIfPresent(for profile: Profile) -> URL? {
        CloneMaker.existingBundle(in: paths.cloneFolder(for: profile.id))
    }

    // MARK: Clones

    func refreshCloneStatuses() {
        var statuses: [ProfileID: CloneStatus] = [:]
        for profile in library.profiles where CloneCheck.usesClone(profile) {
            let folder = paths.cloneFolder(for: profile.id)
            statuses[profile.id] = CloneCheck.status(
                for: profile,
                bundleName: CloneMaker.existingBundle(in: folder)?.lastPathComponent,
                record: CloneRecord.read(from: paths.cloneRecordFile(for: profile.id)),
                claudeVersion: claude?.version
            )
        }
        if statuses != cloneStatuses {
            cloneStatuses = statuses
        }
    }

    /// Makes or renews the account's clone when it needs it and the account
    /// is closed, and returns the clone to open. A running clone is never
    /// replaced. Returns nil when the account opens with Claude itself or
    /// the clone could not be made; `notice` then says why.
    @discardableResult
    func prepareClone(for profile: Profile) async -> URL? {
        if let running = cloneTasks[profile.id] {
            return await running.value
        }
        let task = Task { await makeClone(for: profile) }
        cloneTasks[profile.id] = task
        let url = await task.value
        cloneTasks[profile.id] = nil
        return url
    }

    private func makeClone(for profile: Profile) async -> URL? {
        guard CloneCheck.usesClone(profile), let claude else { return nil }
        refreshCloneStatuses()
        let existing = cloneURLIfPresent(for: profile)
        guard let status = cloneStatuses[profile.id], status.needsWork, !isRunning(profile) else { return existing }
        clonesInProgress.insert(profile.id)
        defer { clonesInProgress.remove(profile.id) }

        let folder = paths.cloneFolder(for: profile.id)
        let destination = paths.cloneBundle(for: profile)
        let source = claude.url
        let clonePaths = self.paths
        let start = Date()
        do {
            CloneMaker.removeLeftovers(in: folder)
            let temporary = try await Task.detached(priority: .userInitiated) {
                try CloneMaker.copyForRenewal(of: source, into: folder, paths: clonePaths)
            }.value
            // The account may have opened while the copy ran.
            guard !isRunning(profile) else {
                try? FileManager.default.removeItem(at: temporary)
                return existing
            }
            // Or it may have been removed: no clone for an account that is gone.
            guard let current = self.profile(withID: profile.id) else {
                try? FileManager.default.removeItem(at: temporary)
                return nil
            }
            if current.needsOwnBundleID {
                // Signing again takes a few seconds, so it runs off the main thread.
                let bundleIdentifier = CloneRecord.bundleIdentifier(for: current.id)
                let iconData = CloneMaker.icnsData(from: MonogramIcon.image(for: current, size: 1024))
                let displayName = current.name
                let hide = current.hidesFromDock
                // A clone with its own identifier shows nothing until it has
                // permission, hidden ones included.
                let helper = CloneMaker.bundledNotificationHelper
                try await Task.detached(priority: .userInitiated) {
                    try CloneMaker.signWithOwnIdentity(temporary, bundleIdentifier: bundleIdentifier, displayName: displayName, iconData: iconData, hideFromDock: hide, notificationHelper: helper)
                }.value
                guard self.profile(withID: profile.id) != nil else {
                    try? FileManager.default.removeItem(at: temporary)
                    return nil
                }
            }
            // A signed-again clone carries its icon inside; Finder's custom
            // icon would break its signature.
            let finderIcon = current.needsOwnBundleID ? nil : MonogramIcon.image(for: current)
            try CloneMaker.install(temporary, as: paths.cloneBundle(for: current), icon: finderIcon, paths: paths)
            try CloneRecord(profile: current, claudeVersion: claude.version).write(to: paths.cloneRecordFile(for: profile.id))
            if current.needsOwnBundleID {
                // Not awaited: the prompt may wait for the user, the account
                // opens meanwhile.
                Task { await askForNotificationPermission(for: current) }
            }
            Log.app.info("Clone ready in \(Date().timeIntervalSince(start), format: .fixed(precision: 1), privacy: .public) s")
            refreshCloneStatuses()
            Notifier.post(.cloneRenewed, body: String(localized: "\(current.name) klonu hazır."))
            return CloneMaker.existingBundle(in: folder) ?? destination
        } catch {
            CloneMaker.removeLeftovers(in: folder)
            // Removing the account trashes the folder the copy writes into;
            // that is no error to report.
            guard self.profile(withID: profile.id) != nil else { return nil }
            Log.app.error("Clone failed: \(error.localizedDescription, privacy: .public)")
            notice = Notice(kind: .error, message: String(localized: "\(profile.name) için klon hazırlanamadı. \(CloneMaker.explanation(for: error))"))
            Notifier.post(.cloneRenewed, body: String(localized: "\(profile.name) için klon hazırlanamadı."))
            refreshCloneStatuses()
            return existing
        }
    }

    /// Runs the clone's permission helper, which shows macOS's prompt under
    /// the account's name the first time. A refusal is explained once.
    private func askForNotificationPermission(for profile: Profile) async {
        guard let bundle = CloneMaker.existingBundle(in: paths.cloneFolder(for: profile.id)) else { return }
        let result = await Task.detached(priority: .userInitiated) {
            CloneMaker.requestNotificationPermission(for: bundle)
        }.value
        Log.app.info("Clone notification permission: \(result.rawValue, privacy: .public)")
        switch result {
        case .authorized, .provisional, .timeout:
            break
        case .denied:
            notice = Notice(kind: .warning, message: String(localized: "\(profile.name) için bildirimlere izin verilmedi. Sistem Ayarları > Bildirimler'de \(profile.name) adını bulup açabilirsin."))
        case .notDetermined, .error, .unavailable:
            notice = Notice(kind: .warning, message: String(localized: "\(profile.name) için bildirim izni istenemedi, bu hesabın bildirimleri görünmeyebilir."))
        }
    }

    /// Moves an account's clone folder to the Trash. A running clone stays
    /// until the account closes; refreshInstances then removes it.
    private func removeClone(of id: ProfileID) {
        let folder = paths.cloneFolder(for: id)
        guard FileManager.default.fileExists(atPath: folder.path) else {
            pendingCloneRemovals.remove(id)
            return
        }
        // Matched by the bundle's folder, since a removed account's running
        // clone no longer maps to a profile.
        if instances.contains(where: { paths.profileID(forCloneBundle: $0.applicationBundlePath) == id }) {
            pendingCloneRemovals.insert(id)
            return
        }
        pendingCloneRemovals.remove(id)
        do {
            try FileManager.default.trashItem(at: folder, resultingItemURL: nil)
        } catch {
            Log.app.error("Could not trash a clone: \(error.localizedDescription, privacy: .public)")
        }
        refreshCloneStatuses()
    }

    /// Old builds put their clones in ~/Applications, where Spotlight finds
    /// them and opens them without an account folder.
    var legacyClones: [URL] {
        let items = (try? FileManager.default.contentsOfDirectory(at: paths.legacyClonesDirectory, includingPropertiesForKeys: nil)) ?? []
        return items.filter { $0.pathExtension == "app" }
    }

    func trashLegacyClones() {
        for clone in legacyClones where !instances.contains(where: { $0.applicationBundlePath == InstanceMatcher.normalize(clone.path) }) {
            try? FileManager.default.trashItem(at: clone, resultingItemURL: nil)
        }
    }

    /// Closes a clone opened without its folder. It only asks the app to
    /// quit, like ⌘Q, so Claude can save what it needs.
    func quitStrayClone(_ instance: RunningInstance) {
        guard instance.isStrayClone else { return }
        NSRunningApplication(processIdentifier: instance.pid)?.terminate()
    }

    // MARK: Opening

    func open(_ profile: Profile) {
        Task { await openAndWait(profile) }
    }

    /// The panel, the Dock menu, a hotkey and Spotlight open accounts with
    /// no Lanes window on screen, where a notice would go unseen until the
    /// next time one opens. A notification says it there instead.
    private func notifyIfNoWindow(_ message: String) {
        guard !NSApp.windows.contains(where: { $0.isVisible && $0.canBecomeKey }) else { return }
        Notifier.post(.launchFailed, body: message, force: true)
    }

    func openAndWait(_ profile: Profile) async {
        // A removed account is not opened, even from a list made before.
        guard self.profile(withID: profile.id) != nil, !launchesInProgress.contains(profile.id) else { return }
        launchesInProgress.insert(profile.id)
        defer { launchesInProgress.remove(profile.id) }
        lastActiveAt[profile.id] = Date()
        if let id = activationWarningID, notice?.id == id {
            notice = nil
        }
        activationWarningID = nil
        guard let claude else {
            let message = String(localized: "Claude bulunamadı. Uygulamalar klasörüne kurup yeniden dene.")
            notice = Notice(kind: .error, message: message)
            notifyIfNoWindow(message)
            return
        }
        refreshInstances()
        let clone = isRunning(profile) ? nil : await prepareClone(for: profile)
        // The account may have been removed while its clone was made.
        guard self.profile(withID: profile.id) != nil else { return }
        let action = LaunchPlanner.action(
            for: profile,
            running: instances,
            claudeApp: claude.url,
            cloneApp: clone,
            paths: paths
        )
        var stayedBehind: pid_t?
        switch action {
        case let .activate(pid):
            let inFront = await InstanceLauncher.activate(pid: pid)
            Log.instances.info("Bring forward PID \(pid): \(inFront ? "in front" : "stayed behind", privacy: .public)")
            Journal.note(.accounts, "Bring forward PID \(pid): \(inFront ? "in front" : "stayed behind")")
            if !inFront {
                stayedBehind = pid
            }
        case let .launch(plan):
            let launchedAt = Date()
            if plan.fallsBackToClaude {
                notice = Notice(kind: .warning, message: String(localized: "\(profile.name) klonu olmadığı için Claude'un kendisiyle açılıyor. Klonu Sağlık sayfasından yeniden oluşturabilirsin."))
            }
            protectWorktrees(of: profile)
            do {
                try await InstanceLauncher.launch(plan)
                if let folder = paths.desktopDataDirectory(for: profile) {
                    Task { await checkSeparation(of: profile, folder: folder, since: launchedAt) }
                }
                Log.instances.info("Launched \(plan.applicationURL.lastPathComponent == "Claude.app" ? "Claude" : "a clone", privacy: .public) with \(plan.arguments.isEmpty ? "Claude's own folder" : "its own folder", privacy: .public)")
            } catch {
                Log.instances.error("Launch failed: \(error.localizedDescription)")
                let message = String(localized: "\(profile.name) açılamadı: \(error.localizedDescription)")
                notice = Notice(kind: .error, message: message)
                notifyIfNoWindow(message)
            }
        }
        try? await Task.sleep(nanoseconds: 700_000_000)
        refreshInstances()
        // Cmd-Tab only helps while the instance still runs and is still
        // behind. One that quit meanwhile has nothing to switch to.
        if let pid = stayedBehind,
           instance(for: profile)?.pid == pid,
           NSWorkspace.shared.frontmostApplication?.processIdentifier != pid {
            let warning = Notice(kind: .warning, message: String(localized: "\(profile.name) öne getirilemedi."))
            notice = warning
            activationWarningID = warning.id
        }
    }

    /// A Claude that ignored its folder argument would run on the main
    /// account's data. Its own folder changing soon after launch shows that
    /// it did not. Only modification dates are read, no file is opened.
    private func checkSeparation(of profile: Profile, folder: URL, since start: Date) async {
        for _ in 0..<6 {
            try? await Task.sleep(nanoseconds: 5_000_000_000)
            if FolderActivity.changed(folder, since: start) {
                Log.instances.info("Separation check: own folder in use")
                separationResults[profile.id] = SeparationResult(usesOwnFolder: true, checkedAt: Date())
                return
            }
        }
        refreshInstances()
        // A window closed in the meantime proves nothing either way.
        guard isRunning(profile) else { return }
        separationResults[profile.id] = SeparationResult(usesOwnFolder: false, checkedAt: Date())
        Log.instances.error("Separation check: own folder unchanged 30 s after launch")
        notice = Notice(kind: .warning, message: String(localized: "\(profile.name) 30 saniyedir kendi klasörüne yazmadı, Claude uygulamasının verilerini kullanıyor olabilir."))
    }

    func quit(_ profile: Profile) {
        guard let instance = instance(for: profile) else { return }
        InstanceLauncher.terminate(pid: instance.pid)
    }

    /// Opens Claude Code in Terminal, in `folder`, else in the account's
    /// default project folder, else in the home folder.
    /// Returns whether Terminal opened.
    @discardableResult
    func openClaudeCode(_ profile: Profile, in chosen: URL? = nil) -> Bool {
        if let email = identityMismatch(for: profile) {
            let warning = Notice(kind: .warning, message: String(localized: "\(profile.name) hesabının Claude Code'u beklenmeyen bir adresle (\(email)) giriş yapmış."))
            notice = warning
            identityNotice = (id: warning.id, profileID: profile.id)
        }
        let folder = chosen ?? defaultProjectFolder(for: profile)
        if let folder {
            guard FileManager.default.fileExists(atPath: folder.path) else {
                forgetRecentFolder(folder.path, for: profile)
                notice = Notice(kind: .warning, message: String(localized: "\(folder.lastPathComponent) klasörü artık yok, listeden çıkarıldı."))
                return false
            }
            guard profile.allowsFolder(folder.path) else {
                notice = Notice(kind: .warning, message: String(localized: "\(folder.lastPathComponent), \(profile.name) hesabının izin verilen klasörlerinden biri değil. Hesabın Güvenlik sekmesinden ekleyebilirsin."))
                return false
            }
        }
        do {
            try SystemActions.openClaudeCodeInTerminal(for: profile, paths: paths, in: folder, arguments: Toolbox(paths: paths).mcpArguments(for: profile.id) + doneNotices.arguments(for: profile))
            if let folder = chosen {
                var recent = recentFolders[profile.id] ?? RecentFolders()
                recent.use(folder.path)
                recentFolders[profile.id] = recent
                saveRecentFolders()
            }
            return true
        } catch {
            notice = Notice(kind: .error, message: String(localized: "Terminal açılamadı: \(error.localizedDescription)"))
            return false
        }
    }

    /// "Worktree Fırlatıcı": makes a worktree of `repository` on `branch`
    /// and starts Claude Code there with `profile`. Returns an error text
    /// for the sheet, or nil when Terminal opened.
    func launchWorktree(repository: URL, branch: String, with profile: Profile) async -> String? {
        let folder = WorktreePlan.folder(forRepository: repository, branch: branch)
        guard profile.allowsFolder(folder.path) else {
            return String(localized: "\(WorktreePlan.worktreesFolder(forRepository: repository).path), \(profile.name) hesabının izin verilen klasörlerinden biri değil. Hesabın Güvenlik sekmesinden ekleyebilirsin.")
        }
        do {
            let made = try await GitWorktree.add(repository: repository, branch: branch)
            Log.app.info("Made a git worktree for Claude Code")
            guard openClaudeCode(profile, in: made) else {
                return String(localized: "Worktree \(made.path) klasöründe oluşturuldu ama Terminal açılamadı.")
            }
            return nil
        } catch {
            return error.localizedDescription
        }
    }

    /// The account's default project folder, when it still exists and the
    /// account may use it. A missing one is skipped quietly, so Terminal
    /// still opens, in the home folder.
    func defaultProjectFolder(for profile: Profile) -> URL? {
        guard let path = profile.defaultProjectFolder, !path.isEmpty else { return nil }
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory), isDirectory.boolValue,
              profile.allowsFolder(path) else { return nil }
        return URL(fileURLWithPath: path, isDirectory: true)
    }

    func setDefaultProjectFolder(_ folder: URL?, for profile: Profile) {
        guard var updated = self.profile(withID: profile.id) else { return }
        if let folder, !updated.allowsFolder(folder.path) {
            notice = Notice(kind: .warning, message: String(localized: "\(folder.lastPathComponent), \(profile.name) hesabının izin verilen klasörlerinden biri değil. Hesabın Güvenlik sekmesinden ekleyebilirsin."))
            return
        }
        updated.defaultProjectFolder = folder?.path
        updateProfile(updated)
    }

    /// Continues a Claude Code session in Terminal, with the account it
    /// belongs to and in its project folder when that still exists.
    func resume(_ session: ClaudeCodeSessionList.Session, of profile: Profile) {
        resume(session, with: profile, arguments: ["--resume", session.id])
    }

    /// Continues another account's session with `target`: the session file
    /// is copied into the target's Claude Code folder. A session started in
    /// the Claude app's Code tab also gets a record in the target app, so it
    /// continues in the target's Code tab; any other session is resumed in
    /// Terminal as a new session, so the original account's copy stays
    /// untouched. Session files are copied, never opened. Across account
    /// types, or between two client accounts, Lanes asks first.
    func continueSession(_ session: ClaudeCodeSessionList.Session, of source: Profile, with target: Profile) {
        guard source.id != target.id else {
            resume(session, of: source)
            return
        }
        let sourceProjects = paths.effectiveClaudeCodeConfigDirectory(for: source).appendingPathComponent("projects", isDirectory: true)
        let targetProjects = paths.effectiveClaudeCodeConfigDirectory(for: target).appendingPathComponent("projects", isDirectory: true)
        let sharesFolder = SessionHandoff.isSameFolder(sourceProjects, targetProjects)
        // A target without its own folder uses `~/.claude`, which Lanes
        // never writes into.
        guard sharesFolder || paths.claudeCodeConfigDirectory(for: target) != nil else {
            notice = Notice(kind: .warning, message: String(localized: "\(target.name) ~/.claude kullanıyor, oturum oraya kopyalanmaz."))
            return
        }
        // Two accounts sharing `~/.claude` already have the session there,
        // so nothing is copied (and nothing written into `~/.claude`).
        var handoff: SessionHandoff?
        if !sharesFolder {
            handoff = SessionHandoff(sessionID: session.id, projectFolderName: session.projectFolderName, fromProjects: sourceProjects, toProjects: targetProjects)
            guard handoff != nil else {
                notice = Notice(kind: .error, message: String(localized: "Bu oturum başka bir hesaba aktarılamıyor."))
                return
            }
        }
        // The target's folder rules first, so nothing is copied into an
        // account that may not open this project.
        guard resumableFolder(for: session, with: target) != nil else { return }
        // Two client accounts are usually two clients, so they ask too.
        if source.accountClass != target.accountClass || source.accountClass == .client {
            let alert = NSAlert()
            alert.alertStyle = .warning
            alert.messageText = String(localized: "Oturum \(target.name) hesabına geçsin mi?")
            alert.informativeText = String(localized: "\(source.name) (\(source.accountClass.displayName)) hesabındaki konuşmanın bir kopyası \(target.name) (\(target.accountClass.displayName)) hesabına geçer. İçinde müşteri ya da işveren bilgisi varsa o hesapta da durur.")
            alert.addButton(withTitle: String(localized: "Yine de Sürdür"))
            alert.addButton(withTitle: String(localized: "Vazgeç"))
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        // A Code tab session continues in the target's Code tab when the
        // target app has a Code session folder to write into.
        let record = DesktopSessionHandoff.findRecord(cliSessionID: session.id, inDesktopData: paths.effectiveDesktopDataDirectory(for: source))
        let targetData = paths.desktopDataDirectory(for: target)
        let recordsFolder: URL? = record == nil ? nil : targetData.flatMap {
            DesktopSessionHandoff.recordsFolder(inDesktopData: $0, accountUuid: desktopAccountUuids[target.id])
        }
        // Everything Lanes creates in the target, so the move can be undone.
        var created: [String] = []
        if let handoff {
            guard let copied = copySessionFiles(handoff, to: target) else { return }
            created += copied
            if let record, recordsFolder != nil {
                // Earlier parts of the same conversation, when the record
                // names them, so the Code tab shows the whole history.
                let related = DesktopSessionHandoff.relatedSessionIDs(record: record, mainSessionID: session.id)
                let items = SharedSessionCopy.plan(sessionIDs: related, sharedProjects: sourceProjects, targetProjects: targetProjects)
                SharedSessionCopy.copy(items)
                for item in items where FileManager.default.fileExists(atPath: item.handoff.destinationFile.path) {
                    created.append(item.handoff.destinationFile.path)
                    if item.hasFolder { created.append(item.handoff.destinationFolder.path) }
                }
            }
            Log.app.info("Copied a Claude Code session to another account")
        }
        func remember(addedToCodeTab: Bool) {
            guard !created.isEmpty else { return }
            let move = SessionMove(
                date: Date(),
                sourceID: source.id,
                targetID: target.id,
                project: ClaudeCodeProjectName.name(forFolderName: session.projectFolderName),
                title: record?.object["title"] as? String,
                addedToCodeTab: addedToCodeTab,
                created: created
            )
            sessionMoves = SessionMoveLog.adding(move, to: sessionMoves)
            UserDefaults.standard.set(SessionMoveLog.encode(sessionMoves), forKey: Self.sessionMovesKey)
        }
        if let record, let recordsFolder {
            // Moved there before (or back and forth): the target's Code tab
            // already lists the session, and its file is now up to date.
            if let targetData, DesktopSessionHandoff.findRecord(cliSessionID: session.id, inDesktopData: targetData) != nil {
                showInCodeTab(target)
                return
            }
            let localID = UUID()
            do {
                let written = try DesktopSessionHandoff.write(DesktopSessionHandoff.transplant(record.object, localID: localID, now: Date()), localID: localID, into: recordsFolder)
                created.append(written.path)
            } catch {
                remember(addedToCodeTab: false)
                notice = Notice(kind: .error, message: String(localized: "Oturum \(target.name) hesabının Code sekmesine eklenemedi: \(error.localizedDescription)"))
                return
            }
            Log.app.info("Added a Code tab session record to another account")
            remember(addedToCodeTab: true)
            showInCodeTab(target)
            return
        }
        remember(addedToCodeTab: false)
        if record != nil {
            notice = Notice(kind: .info, message: String(localized: "\(target.name) hesabının Claude uygulamasında Code sekmesi henüz hiç açılmamış. Oturum Terminal'de sürüyor. Code sekmesine bir kez girersen sonraki taşımalar orada açılır."))
        }
        resume(session, with: target, arguments: SessionHandoff.resumeArguments(sessionID: session.id))
    }

    /// Copies a session's file and side folder into the target account.
    /// Only a copy Lanes made itself, still as Lanes left it, or an earlier
    /// part of the same conversation is replaced by the newer one; anything
    /// else there is the target's own session, which Lanes never
    /// overwrites. Returns whether the session is in place.
    private func copySessionFiles(_ handoff: SessionHandoff, to target: Profile) -> [String]? {
        let manager = FileManager.default
        do {
            let attributes = try manager.attributesOfItem(atPath: handoff.sourceFile.path)
            guard attributes[.type] as? FileAttributeType == .typeRegular else {
                throw CocoaError(.fileReadUnknown)
            }
            try manager.createDirectory(at: handoff.destinationFile.deletingLastPathComponent(), withIntermediateDirectories: true)
            if let existing = try? manager.attributesOfItem(atPath: handoff.destinationFile.path) {
                // A Code tab session moved back and forth keeps one session
                // number, so the target's file is an earlier part of the
                // source's when nothing went on there since.
                guard isUntouchedHandoffCopy(handoff.destinationFile, attributes: existing)
                    || SessionHandoff.isEarlierPart(handoff.destinationFile, of: handoff.sourceFile) else {
                    notice = Notice(kind: .warning, message: String(localized: "\(target.name) hesabında bu oturumun kaydı zaten var, değiştirilmedi. O hesapta Sürdür ile açabilirsin."))
                    return nil
                }
                try manager.removeItem(at: handoff.destinationFile)
                if (try? manager.attributesOfItem(atPath: handoff.destinationFolder.path)) != nil {
                    try manager.removeItem(at: handoff.destinationFolder)
                }
            } else if (try? manager.attributesOfItem(atPath: handoff.destinationFolder.path)) != nil {
                notice = Notice(kind: .warning, message: String(localized: "\(target.name) hesabında bu oturumun kaydı zaten var, değiştirilmedi. O hesapta Sürdür ile açabilirsin."))
                return nil
            }
            try manager.copyItem(at: handoff.sourceFile, to: handoff.destinationFile)
            var created = [handoff.destinationFile.path]
            var isDirectory: ObjCBool = false
            if manager.fileExists(atPath: handoff.sourceFolder.path, isDirectory: &isDirectory), isDirectory.boolValue,
               (try? manager.destinationOfSymbolicLink(atPath: handoff.sourceFolder.path)) == nil {
                try manager.copyItem(at: handoff.sourceFolder, to: handoff.destinationFolder)
                created.append(handoff.destinationFolder.path)
            }
            rememberHandoffCopy(handoff.destinationFile)
            return created
        } catch {
            notice = Notice(kind: .error, message: String(localized: "Oturum \(target.name) hesabına kopyalanamadı: \(error.localizedDescription)"))
            return nil
        }
    }

    /// Brings the target's Claude app up with the new Code session. The app
    /// reads its Code session list when it starts, so a running app is
    /// restarted, after asking, since it may be busy.
    private func showInCodeTab(_ target: Profile) {
        let done = String(localized: "Oturum \(target.name) hesabının Code sekmesinde, kendi projesinin altında. Geri almak için: Oturumlar > Son Taşımalar.")
        guard isRunning(target) else {
            notice = Notice(kind: .info, message: done)
            open(target)
            return
        }
        let alert = NSAlert()
        alert.messageText = String(localized: "\(target.name) yeniden başlatılsın mı?")
        alert.informativeText = String(localized: "Claude uygulaması Code sekmesindeki oturumları açılırken okur. Taşınan oturumun görünmesi için \(target.name) kapatılıp yeniden açılır.")
        alert.addButton(withTitle: String(localized: "Yeniden Başlat"))
        alert.addButton(withTitle: String(localized: "Sonra"))
        guard alert.runModal() == .alertFirstButtonReturn else {
            notice = Notice(kind: .info, message: String(localized: "Oturum \(target.name) hesabına eklendi. Code sekmesinde görmek için uygulamayı yeniden başlat."))
            return
        }
        quit(target)
        Task {
            for _ in 0..<20 where isRunning(target) {
                try? await Task.sleep(nanoseconds: 500_000_000)
                refreshInstances()
            }
            notice = Notice(kind: .info, message: done)
            await openAndWait(target)
        }
    }

    // MARK: Undoing a move

    nonisolated static let sessionMovesKey = "sessionMoves"

    /// Takes a move back: the files Lanes created in the target account go
    /// to the Trash (never deleted outright), and the target app, which
    /// keeps its Code session list while it runs, is restarted after
    /// asking. The original session in the source account was never
    /// changed, so nothing there needs undoing.
    func undoMove(_ move: SessionMove) {
        guard let target = profile(withID: move.targetID) else {
            forgetMove(move)
            return
        }
        let roots = [paths.claudeCodeConfigDirectory(for: target), paths.desktopDataDirectory(for: target)].compactMap { $0 }
        let removable = move.removablePaths(allowedRoots: roots)
        let alert = NSAlert()
        alert.messageText = String(localized: "Taşıma geri alınsın mı?")
        alert.informativeText = move.addedToCodeTab && isRunning(target)
            ? String(localized: "Lanes'in \(target.name) hesabına kopyaladığı oturum Çöp Sepeti'ne gider. O hesapta oturumda sonradan yazılanlar da onunla gider. \(target.name) kapatılıp yeniden açılır.")
            : String(localized: "Lanes'in \(target.name) hesabına kopyaladığı oturum Çöp Sepeti'ne gider. O hesapta oturumda sonradan yazılanlar da onunla gider. Asıl oturum yerinde kalır.")
        alert.addButton(withTitle: String(localized: "Geri Al"))
        alert.addButton(withTitle: String(localized: "Vazgeç"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let wasRunning = isRunning(target)
        Task {
            // The app would write the record back if it ran meanwhile.
            if move.addedToCodeTab && wasRunning {
                quit(target)
                for _ in 0..<20 where isRunning(target) {
                    try? await Task.sleep(nanoseconds: 500_000_000)
                    refreshInstances()
                }
            }
            var failed = 0
            for path in removable where FileManager.default.fileExists(atPath: path) {
                do {
                    try FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
                } catch {
                    failed += 1
                }
            }
            forgetMove(move)
            Log.app.info("Undid a session move, \(failed, privacy: .public) items failed")
            notice = failed == 0
                ? Notice(kind: .info, message: String(localized: "Taşıma geri alındı. Kopya Çöp Sepeti'nde."))
                : Notice(kind: .warning, message: String(localized: "Taşıma geri alındı ama \(failed) öğe Çöp Sepeti'ne taşınamadı."))
            if move.addedToCodeTab && wasRunning {
                await openAndWait(target)
            }
        }
    }

    func forgetMove(_ move: SessionMove) {
        sessionMoves.removeAll { $0.id == move.id }
        UserDefaults.standard.set(SessionMoveLog.encode(sessionMoves), forKey: Self.sessionMovesKey)
    }

    /// Copies the account's own Claude Code sessions from `~/.claude` into
    /// its own folder. The Claude app keeps listing the Code sessions it
    /// started while the account shared `~/.claude`; without their files in
    /// the new folder it shows "session not found". Only sessions the app's
    /// records name are copied, `~/.claude` is only read, and nothing
    /// already in the account's folder is replaced.
    ///
    /// - Parameter quietWhenNone: No notice when there is nothing to copy,
    ///   as when the shared folder was just turned off.
    func copySharedSessions(for profile: Profile, quietWhenNone: Bool = false) {
        guard let own = paths.claudeCodeConfigDirectory(for: profile),
              let data = paths.desktopDataDirectory(for: profile) else { return }
        let shared = paths.claudeCodeDefaultConfigDirectory.appendingPathComponent("projects", isDirectory: true)
        let target = own.appendingPathComponent("projects", isDirectory: true)
        let name = profile.name
        Task {
            let result = await Task.detached(priority: .userInitiated) {
                let ids = SharedSessionCopy.sessionIDs(inDesktopData: data)
                return SharedSessionCopy.copy(SharedSessionCopy.plan(sessionIDs: ids, sharedProjects: shared, targetProjects: target))
            }.value
            if result.failed > 0 {
                notice = Notice(kind: .warning, message: String(localized: "\(result.failed) oturum kopyalanamadı."))
            } else if result.copied > 0 {
                notice = Notice(kind: .info, message: String(localized: "\(name) hesabının oturumları kendi klasörüne kopyalandı (\(result.copied))."))
            } else if !quietWhenNone {
                notice = Notice(kind: .info, message: String(localized: "Kopyalanacak oturum yok. Bu hesabın oturumları zaten kendi klasöründe."))
            }
            Log.app.info("Copied \(result.copied, privacy: .public) shared Claude Code sessions, \(result.failed, privacy: .public) failed")
        }
    }

    /// Copies Lanes made with "Başka Hesapla Sürdür", by path, with the
    /// file's date right after copying.
    private static let handoffCopiesKey = "sessionHandoffCopies"

    private func rememberHandoffCopy(_ file: URL) {
        var copies = UserDefaults.standard.dictionary(forKey: Self.handoffCopiesKey) as? [String: Double] ?? [:]
        if let date = (try? FileManager.default.attributesOfItem(atPath: file.path))?[.modificationDate] as? Date {
            copies[file.path] = date.timeIntervalSinceReferenceDate
        }
        // Copies whose file is gone are forgotten.
        copies = copies.filter { FileManager.default.fileExists(atPath: $0.key) }
        UserDefaults.standard.set(copies, forKey: Self.handoffCopiesKey)
    }

    private func isUntouchedHandoffCopy(_ file: URL, attributes: [FileAttributeKey: Any]) -> Bool {
        let copies = UserDefaults.standard.dictionary(forKey: Self.handoffCopiesKey) as? [String: Double] ?? [:]
        guard let recorded = copies[file.path],
              attributes[.type] as? FileAttributeType == .typeRegular,
              let date = attributes[.modificationDate] as? Date else { return false }
        return abs(date.timeIntervalSinceReferenceDate - recorded) < 1
    }

    /// The session's project folder when it still exists (nil otherwise,
    /// then Terminal opens in the home folder), wrapped so "allowed" can be
    /// told from "not found". Nil, with a notice, when the account may not
    /// use that folder.
    private func resumableFolder(for session: ClaudeCodeSessionList.Session, with profile: Profile) -> String?? {
        let folder = ClaudeCodeSessionList.projectPath(forFolderName: session.projectFolderName) { path in
            var isDirectory: ObjCBool = false
            return FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory) && isDirectory.boolValue
        }
        if let folder, !profile.allowsFolder(folder) {
            let name = (folder as NSString).lastPathComponent
            notice = Notice(kind: .warning, message: String(localized: "\(name), \(profile.name) hesabının izin verilen klasörlerinden biri değil. Hesabın Güvenlik sekmesinden ekleyebilirsin."))
            return nil
        }
        return .some(folder)
    }

    private func resume(_ session: ClaudeCodeSessionList.Session, with profile: Profile, arguments resumeArguments: [String]) {
        guard let resolved = resumableFolder(for: session, with: profile) else { return }
        let folder = resolved
        do {
            try SystemActions.openClaudeCodeInTerminal(
                for: profile,
                paths: paths,
                in: folder.map { URL(fileURLWithPath: $0, isDirectory: true) },
                arguments: resumeArguments + Toolbox(paths: paths).mcpArguments(for: profile.id) + doneNotices.arguments(for: profile)
            )
            Log.app.info("Resumed a Claude Code session")
        } catch {
            notice = Notice(kind: .error, message: String(localized: "Terminal açılamadı: \(error.localizedDescription)"))
        }
    }

    /// One account's Claude Code sessions, names and dates only.
    func claudeCodeSessions(for profile: Profile) -> ClaudeCodeSessionList {
        let projects = paths.effectiveClaudeCodeConfigDirectory(for: profile).appendingPathComponent("projects", isDirectory: true)
        return ClaudeCodeSessionList.read(projects)
    }

    func recentClaudeCodeFolders(for profile: Profile) -> [URL] {
        (recentFolders[profile.id]?.paths ?? []).map { URL(fileURLWithPath: $0, isDirectory: true) }
    }

    func forgetRecentFolder(_ path: String, for profile: Profile) {
        recentFolders[profile.id]?.forget(path)
        saveRecentFolders()
    }

    func claudeCodeCommand(for profile: Profile) -> String {
        ClaudeCodeCommand.command(for: profile, paths: paths)
    }

    // MARK: Bitti Haberi

    private static func loadDoneNoticeKinds() -> Set<ClaudeCodeHooks.Kind> {
        guard let raw = UserDefaults.standard.stringArray(forKey: Preferences.Key.doneNoticeKinds) else {
            return Set(ClaudeCodeHooks.Kind.allCases)
        }
        return Set(raw.compactMap(ClaudeCodeHooks.Kind.init(rawValue:)))
    }

    /// Turns "Bitti Haberi" on or off. Turning it on asks for notification
    /// permission first; nothing is written when macOS says no.
    func setDoneNotices(enabled: Bool) {
        guard enabled else {
            doneNoticesEnabled = false
            UserDefaults.standard.set(false, forKey: Preferences.Key.doneNoticesEnabled)
            refreshDoneNotices()
            return
        }
        Task {
            let allowed: Bool
            switch await Notifier.authorizationStatus() {
            case .notDetermined: allowed = await Notifier.requestPermission()
            case .denied: allowed = false
            default: allowed = true
            }
            guard allowed else {
                notice = Notice(kind: .warning, message: String(localized: "Bitti Haberi için bildirim izni gerekiyor. Sistem Ayarları > Bildirimler > Lanes'ten açabilirsin."))
                return
            }
            doneNoticesEnabled = true
            UserDefaults.standard.set(true, forKey: Preferences.Key.doneNoticesEnabled)
            refreshDoneNotices()
        }
    }

    func setDoneNoticeKind(_ kind: ClaudeCodeHooks.Kind, enabled: Bool) {
        if enabled { doneNoticeKinds.insert(kind) } else { doneNoticeKinds.remove(kind) }
        UserDefaults.standard.set(doneNoticeKinds.map(\.rawValue).sorted(), forKey: Preferences.Key.doneNoticeKinds)
        refreshDoneNotices()
    }

    func setReadGuard(enabled: Bool) {
        readGuardEnabled = enabled
        UserDefaults.standard.set(enabled, forKey: Preferences.Key.claudeCodeReadGuard)
        applyReadGuard()
    }

    /// Writes or takes out the deny rules in every account's own Claude
    /// Code settings.json to match the setting. Only accounts with their
    /// own Claude Code folder, and only once that folder exists; a file
    /// that is not a JSON object is left alone.
    func applyReadGuard() {
        for profile in library.profiles {
            guard let folder = paths.claudeCodeConfigDirectory(for: profile),
                  FileManager.default.fileExists(atPath: folder.path) else { continue }
            let file = ClaudeCodeAccountHooks.settingsFile(in: folder).resolvingSymlinksInPath()
            let rules = readGuardEnabled
                ? ClaudeCodeReadGuard.rules(forFolders: ClaudeCodeReadGuard.foreignFolders(for: profile, in: library, paths: paths))
                : []
            let exists = FileManager.default.fileExists(atPath: file.path)
            let existing = try? Data(contentsOf: file)
            guard !exists || existing != nil,
                  let updated = ClaudeCodeReadGuard.applying(rules, to: existing, paths: paths) else { continue }
            do {
                let permissions = (try? FileManager.default.attributesOfItem(atPath: file.path))?[.posixPermissions]
                try updated.write(to: file, options: .atomic)
                if let permissions {
                    try? FileManager.default.setAttributes([.posixPermissions: permissions], ofItemAtPath: file.path)
                }
            } catch {
                Log.app.error("Writing an account's Claude Code read rules failed: \(error.localizedDescription, privacy: .public)")
            }
        }
    }

    func setDoneNoticesInAccountFiles(_ enabled: Bool) {
        doneNoticesInAccountFiles = enabled
        UserDefaults.standard.set(enabled, forKey: Preferences.Key.doneNoticesInAccountFiles)
        refreshDoneNotices()
    }

    /// Writes or removes Lanes's hook files to match the setting.
    private func refreshDoneNotices() {
        applyDoneNoticeFiles()
        CommandLineTool.writeMap(library: library, paths: paths, hookSettings: doneNoticeSettingsFiles())
    }

    /// Lanes's own hook folder, and the hook in the accounts' own
    /// settings.json files while that option is on too.
    private func applyDoneNoticeFiles() {
        let inAccountFiles = doneNoticesEnabled && doneNoticesInAccountFiles
        doneNotices.usesAccountFiles = inAccountFiles
        if doneNoticesEnabled {
            doneNotices.install(profiles: library.activeProfiles, kinds: doneNoticeKinds)
        } else {
            doneNotices.uninstall()
        }
        if inAccountFiles {
            // The default account first, so a Claude Code folder it shares
            // with others is named after it.
            let profiles = library.activeProfiles.filter(\.isDefault) + library.activeProfiles.filter { !$0.isDefault }
            doneNotices.installInAccountFiles(profiles.map { (configDirectory: paths.effectiveClaudeCodeConfigDirectory(for: $0), profileID: $0.id) }, kinds: doneNoticeKinds)
        } else {
            doneNotices.removeFromAccountFiles()
        }
    }

    /// The settings file per account for the `lanes` tool to pass on.
    private func doneNoticeSettingsFiles() -> [ProfileID: String] {
        guard doneNoticesEnabled, !doneNoticesInAccountFiles else { return [:] }
        var files: [ProfileID: String] = [:]
        for profile in library.activeProfiles {
            files[profile.id] = doneNotices.settingsFile(for: profile.id).path
        }
        return files
    }

    private func receiveDoneNotice(_ event: ClaudeCodeHooks.Event) {
        guard doneNoticesEnabled, doneNoticeKinds.contains(event.kind),
              let profile = profile(withID: event.profileID), !profile.isArchived else { return }
        if !doneNoticesWhileTerminalInFront,
           let front = NSWorkspace.shared.frontmostApplication?.bundleIdentifier,
           ClaudeCodeHooks.terminalBundleIdentifiers.contains(front) {
            return
        }
        let project = event.projectPath.map { URL(fileURLWithPath: $0).lastPathComponent }
        let title: String
        switch event.kind {
        case .done: title = String(localized: "\(profile.name): Claude bitirdi")
        case .waiting: title = String(localized: "\(profile.name): Claude onay bekliyor")
        }
        let body: String
        if let project, !project.isEmpty {
            body = event.kind == .done
                ? String(localized: "\(project) klasöründeki oturum cevabını tamamladı.")
                : String(localized: "\(project) klasöründeki oturum devam etmek için iznini bekliyor.")
        } else {
            body = event.kind == .done
                ? String(localized: "Claude Code cevabını tamamladı.")
                : String(localized: "Claude Code devam etmek için iznini bekliyor.")
        }
        Notifier.postClaudeCode(title: title, body: body, tty: event.tty, terminalProgram: event.terminalProgram, threadID: profile.id.rawValue)
    }

    // MARK: Editing profiles

    @discardableResult
    func addProfile(name: String, color: ProfileColor, mode: ProfileMode, accountClass: AccountClass) -> Profile? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let profile = Profile(
            name: trimmed.isEmpty ? String(localized: "Yeni hesap") : trimmed,
            color: color,
            mode: mode,
            accountClass: accountClass
        )
        do {
            try library.add(profile)
            save()
            if CloneCheck.usesClone(profile) {
                Task { await prepareClone(for: profile) }
            }
            return profile
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
            return nil
        }
    }

    /// Why an import did not happen, shown in the import sheet itself.
    struct ImportFailure: Error, Equatable {
        var message: String
    }

    /// Takes a Claude data folder another launcher made into Lanes as a new
    /// account. The folder is renamed into `Profiles/<id>/Claude` on the same
    /// volume, so nothing is copied or deleted, and it is moved back if the
    /// account list cannot be saved. Nothing inside it is read. While any
    /// app uses the folder, Lanes refuses and asks the user to quit it; it
    /// never quits anything itself.
    func importClaudeFolder(_ source: URL, name: String, color: ProfileColor, accountClass: AccountClass, sharesClaudeCode: Bool) -> Result<Profile, ImportFailure> {
        let manager = FileManager.default
        func refuse(_ refusal: ClaudeFolderImport.Refusal) -> Result<Profile, ImportFailure> {
            .failure(ImportFailure(message: refusal.message))
        }
        func fail(_ message: String) -> Result<Profile, ImportFailure> {
            .failure(ImportFailure(message: message))
        }
        func usedDirectories() -> [String] {
            refreshInstances()
            return RunningInstanceScanner.userDataDirectories() + instances.compactMap(\.userDataDirectory)
        }

        let source = source.standardizedFileURL
        let values = try? source.resourceValues(forKeys: [.isSymbolicLinkKey, .isDirectoryKey])
        if values?.isSymbolicLink == true { return refuse(.symbolicLink) }
        guard values?.isDirectory == true else { return refuse(.notAFolder) }
        guard ClaudeFolderScanner.looksLikeClaudeData(source) else {
            return fail(String(localized: "Bu bir Claude klasörü değil."))
        }
        if let refusal = ClaudeFolderImport.refusal(for: source.path, paths: paths, library: library, userDataDirectories: usedDirectories()) {
            return refuse(refusal)
        }
        do {
            try manager.createDirectory(at: paths.root, withIntermediateDirectories: true)
        } catch {
            return fail(error.localizedDescription)
        }
        // `moveItem` across volumes copies and then deletes; Lanes only renames.
        guard ClaudeFolderScanner.isSameVolume(source, paths.root) else { return refuse(.otherVolume) }

        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let profile = Profile(
            name: trimmed.isEmpty ? source.lastPathComponent : trimmed,
            color: color,
            mode: .signedClone,
            accountClass: accountClass,
            hidesFromDock: false,
            usesSharedClaudeCode: sharesClaudeCode
        )
        guard let destination = paths.desktopDataDirectory(for: profile), !manager.fileExists(atPath: destination.path) else {
            return fail(String(localized: "Klasör içe aktarılamadı."))
        }
        let profileFolder = paths.profileDirectory(for: profile.id)
        do {
            try manager.createDirectory(at: profileFolder, withIntermediateDirectories: true)
            // Again right before the move: Claude may have started meanwhile.
            if ClaudeFolderImport.isInUse(path: source.path, userDataDirectories: usedDirectories()) {
                removeIfEmpty(profileFolder)
                return refuse(.inUse)
            }
            try manager.moveItem(at: source, to: destination)
        } catch {
            removeIfEmpty(profileFolder)
            Log.app.error("Import move failed: \(error.localizedDescription, privacy: .public)")
            return fail(String(localized: "Klasör içe aktarılamadı: \(error.localizedDescription)"))
        }
        // The folder goes back where it was unless the account is on disk;
        // otherwise it would sit in a folder no saved account points to.
        func moveBack(_ message: String) -> Result<Profile, ImportFailure> {
            do {
                try manager.moveItem(at: destination, to: source)
                removeIfEmpty(profileFolder)
            } catch {
                Log.app.error("Import could not move the folder back: \(error.localizedDescription, privacy: .public)")
            }
            return fail(message)
        }
        do {
            try library.add(profile)
        } catch {
            return moveBack(error.localizedDescription)
        }
        guard save() else {
            try? library.remove(profile.id)
            return moveBack(String(localized: "Hesap listesi kaydedilemedi."))
        }
        Task { await prepareClone(for: profile) }
        Log.app.info("Imported a Claude folder as a new account")
        notice = Notice(kind: .info, message: String(localized: "\(profile.name) içe aktarıldı."))
        return .success(profile)
    }

    /// Removes a folder Lanes just made, only while it is still empty.
    private func removeIfEmpty(_ folder: URL) {
        let manager = FileManager.default
        guard let contents = try? manager.contentsOfDirectory(atPath: folder.path), contents.isEmpty else { return }
        try? manager.removeItem(at: folder)
    }

    /// Whether an old launcher applet is open right now.
    func isLauncherRunning(_ url: URL) -> Bool {
        let target = InstanceMatcher.normalize(url.path)
        return NSWorkspace.shared.runningApplications.contains { app in
            app.bundleURL.map { InstanceMatcher.normalize($0.path) == target } ?? false
        }
    }

    /// Moves an old launcher applet to the Trash, after the user agreed.
    /// Never while it runs, and never deleted outright.
    func trashLauncher(_ url: URL) -> Bool {
        guard !isLauncherRunning(url) else {
            notice = Notice(kind: .warning, message: String(localized: "Önce \(url.deletingPathExtension().lastPathComponent) uygulamasını kapat."))
            return false
        }
        do {
            try FileManager.default.trashItem(at: url, resultingItemURL: nil)
            Log.app.info("Moved an old launcher to the Trash")
            return true
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
            return false
        }
    }

    func updateProfile(_ profile: Profile) {
        let before = self.profile(withID: profile.id)
        do {
            try library.update(profile)
            save()
            if CloneCheck.usesClone(profile) {
                refreshCloneStatuses()
                // A new clone right away; renewing a working one can wait
                // for the next open.
                if before.map(CloneCheck.usesClone) == false || cloneStatuses[profile.id] == .missing {
                    Task { await prepareClone(for: profile) }
                }
            } else if before.map(CloneCheck.usesClone) == true {
                removeClone(of: profile.id)
            }
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
        }
    }

    /// Removes the profile from Lanes. Its data folder stays on disk and its
    /// clone goes to the Trash. Adding
    /// the account again creates a new, empty folder, so the user signs in
    /// again.
    func removeProfile(_ profile: Profile) {
        guard !profile.isDefault else { return }
        Notifier.cancel(identifier: Self.restNotificationID(profile.id))
        do {
            try library.remove(profile.id)
            save()
            removeClone(of: profile.id)
            recentFolders[profile.id] = nil
            saveRecentFolders()
            pruneShortcuts()
            var rules = linkRules
            rules.prune(profiles: Set(library.profiles.map(\.id)))
            if rules != linkRules { setLinkRules(rules) }
            let folderStays = FileManager.default.fileExists(atPath: paths.profileDirectory(for: profile.id).path)
            notice = Notice(kind: .info, message: folderStays
                ? String(localized: "\(profile.name) kaldırıldı. Klasörü Lanes > Profiles altında, Claude kopyası Çöp Sepeti'nde.")
                : String(localized: "\(profile.name) kaldırıldı. Claude kopyası Çöp Sepeti'nde."))
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
        }
    }

    /// Quits the account's Claude, waits up to 10 seconds for it to close,
    /// then removes the account. Returns false, with a notice, when it is
    /// still open, so no Claude is left running on a removed account.
    func quitAndRemoveProfile(_ profile: Profile) async -> Bool {
        quit(profile)
        for _ in 0..<20 where isRunning(profile) {
            try? await Task.sleep(nanoseconds: 500_000_000)
            refreshInstances()
        }
        guard !isRunning(profile) else {
            notice = Notice(kind: .warning, message: String(localized: "\(profile.name) kapanmadığı için kaldırılmadı. Claude'u kapatıp yeniden dene."))
            return false
        }
        removeProfile(profile)
        return true
    }

    /// Moves rows of the sidebar's account list, which shows only the
    /// accounts that are not archived.
    func moveProfiles(fromOffsets source: IndexSet, toOffset destination: Int) {
        var active = library.activeProfiles
        active.move(fromOffsets: source, toOffset: destination)
        library.reorderActive(active.map(\.id))
        save()
    }

    // MARK: Limit Nöbeti

    /// Marks the account as having hit its Claude limit until `date`, or
    /// ends its rest when `date` is nil. A notification says when the rest
    /// is over. Links and sessions stay with the account: Lanes never moves
    /// work to another account because of a usage limit.
    func setLimited(_ profile: Profile, until date: Date?) {
        guard var updated = self.profile(withID: profile.id) else { return }
        updated.limitedUntil = date
        updateProfile(updated)
        let identifier = Self.restNotificationID(profile.id)
        Notifier.cancel(identifier: identifier)
        guard let date else {
            notice = Notice(kind: .info, message: String(localized: "\(profile.name) yeniden kullanımda."))
            return
        }
        let name = profile.name
        Task {
            // Asked here, like the other reminders, so the first rest
            // reminder is not silently dropped.
            if await Notifier.authorizationStatus() == .notDetermined {
                _ = await Notifier.requestPermission()
            }
            Notifier.schedule(.limitReset, identifier: identifier, body: String(localized: "\(name) yeniden kullanılabilir."), at: date)
        }
        let time = date.formatted(date: Calendar.current.isDateInToday(date) ? .omitted : .abbreviated, time: .shortened)
        notice = Notice(kind: .info, message: String(localized: "\(profile.name) \(time) saatine kadar dinleniyor. Bitince haber veririm."))
    }

    // MARK: Command line tool

    func addLinkedFolder(_ folder: URL, to profile: Profile) {
        guard var updated = self.profile(withID: profile.id) else { return }
        let path = folder.standardizedFileURL.path
        if let owner = library.profiles.first(where: { $0.id != profile.id && $0.linkedFolders.contains(path) }) {
            notice = Notice(kind: .warning, message: String(localized: "\(folder.lastPathComponent) zaten \(owner.name) hesabına bağlı. Önce oradan çıkar."))
            return
        }
        guard !updated.linkedFolders.contains(path) else { return }
        updated.linkedFolders.append(path)
        updateProfile(updated)
    }

    func removeLinkedFolder(_ path: String, from profile: Profile) {
        guard var updated = self.profile(withID: profile.id) else { return }
        updated.linkedFolders.removeAll { $0 == path }
        updateProfile(updated)
    }

    static func restNotificationID(_ id: ProfileID) -> String {
        "limit-\(id.rawValue)"
    }

    /// Ends a rest without a notice, for an account leaving the lists.
    private func cancelRest(of profile: Profile) {
        Notifier.cancel(identifier: Self.restNotificationID(profile.id))
        guard var updated = self.profile(withID: profile.id), updated.limitedUntil != nil else { return }
        updated.limitedUntil = nil
        try? library.update(updated)
    }

    /// Clears rests whose time has passed, so the lists stop showing them.
    /// Only the date changes, so this skips updateProfile's clone checks.
    private func expireLimits(now: Date) {
        var changed = false
        for profile in library.profiles {
            if let until = profile.limitedUntil, until <= now {
                var updated = profile
                updated.limitedUntil = nil
                if (try? library.update(updated)) != nil {
                    changed = true
                }
            }
        }
        if changed {
            save()
        }
    }

    /// Puts an account in the archive or takes it out. An archived account
    /// keeps its sign-in and data; it only leaves the lists and ⌘1-9.
    func setArchived(_ profile: Profile, _ archived: Bool) {
        if archived {
            cancelRest(of: profile)
        }
        do {
            try library.setArchived(profile.id, archived)
            save()
            Log.app.info("\(archived ? "Archived" : "Restored", privacy: .public) an account")
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
        }
    }

    // MARK: Scenes

    @discardableResult
    func addScene(name: String, profileIDs: [ProfileID]) -> ProfileScene? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let scene = ProfileScene(name: trimmed.isEmpty ? String(localized: "Yeni sahne") : trimmed, profileIDs: profileIDs)
        do {
            try library.addScene(scene)
            save()
            return scene
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
            return nil
        }
    }

    func updateScene(_ scene: ProfileScene) {
        // A new or changed time first applies to its next occurrence, so
        // saving 09:00 at 10:30 does not open the scene at once.
        if let schedule = scene.schedule, library.scene(withID: scene.id)?.schedule != schedule {
            markScheduleSeen(scene.id)
        }
        do {
            try library.updateScene(scene)
            save()
        } catch {
            notice = Notice(kind: .error, message: error.localizedDescription)
        }
    }

    func removeScene(_ scene: ProfileScene) {
        library.removeScene(scene.id)
        save()
        pruneShortcuts()
    }

    func open(_ scene: ProfileScene) {
        Task { await openAndWait(scene) }
    }

    /// Opens the accounts one after another, so each window comes up before
    /// the next and the last one ends up in front.
    func openAndWait(_ scene: ProfileScene) async {
        let profiles = scene.profiles(in: library)
        guard !profiles.isEmpty else {
            notice = Notice(kind: .info, message: String(localized: "\(scene.name) sahnesinde hesap yok."))
            return
        }
        Log.instances.info("Opening a scene with \(profiles.count) accounts")
        for profile in profiles {
            await openAndWait(profile)
        }
        await applyLayout(of: scene, to: profiles)
    }

    // MARK: Scene layout

    /// Saves where each open account of the scene has its Claude window.
    /// Saves where the scene's windows are now. Returns a line for the
    /// editor sheet to show, since a notice would sit behind the sheet.
    @discardableResult
    func saveLayout(of sceneID: SceneID) -> String {
        guard var scene = library.scene(withID: sceneID) else { return "" }
        guard AccessibilityPermission.isGranted else {
            AccessibilityPermission.request()
            return String(localized: "Pencere yerleşimi için Lanes'e Erişilebilirlik izni ver, sonra yeniden kaydet.")
        }
        refreshInstances()
        var frames: [String: SceneWindowFrame] = [:]
        for profile in scene.profiles(in: library) {
            guard let pid = instance(for: profile)?.pid,
                  let window = ClaudeMainWindows.shared.window(of: pid),
                  !window.isMinimized, !window.isFullScreen,
                  let frame = window.frame else { continue }
            frames[profile.id.rawValue] = SceneWindowFrame(x: frame.minX, y: frame.minY, width: frame.width, height: frame.height)
        }
        guard !frames.isEmpty else {
            return String(localized: "\(scene.name) sahnesinde açık pencere yok.")
        }
        scene.windowFrames = frames
        updateScene(scene)
        Log.instances.info("Saved a scene layout with \(frames.count) windows")
        return String(localized: "Yerleşim kaydedildi.")
    }

    func forgetLayout(of sceneID: SceneID) {
        guard var scene = library.scene(withID: sceneID) else { return }
        scene.windowFrames = [:]
        updateScene(scene)
    }

    /// Puts each account's window where the scene saved it. Windows that
    /// take a moment to appear are waited for, up to a few seconds.
    private func applyLayout(of scene: ProfileScene, to profiles: [Profile]) async {
        guard !scene.windowFrames.isEmpty, AccessibilityPermission.isGranted else { return }
        for profile in profiles {
            guard let saved = scene.windowFrame(for: profile.id) else { continue }
            let frame = CGRect(x: saved.x, y: saved.y, width: saved.width, height: saved.height)
            for _ in 0..<20 {
                refreshInstances()
                if let pid = instance(for: profile)?.pid, let window = ClaudeMainWindows.shared.window(of: pid), !window.isFullScreen {
                    window.setFrame(frame)
                    break
                }
                try? await Task.sleep(nanoseconds: 250_000_000)
            }
        }
    }

    /// Scenes marked to open with Lanes, once per launch.
    func openStartupScenes() {
        let scenes = library.scenes.filter(\.opensWhenLanesStarts)
        guard !scenes.isEmpty else { return }
        Task {
            for scene in scenes {
                await openAndWait(scene)
            }
        }
    }

    // MARK: Shortcuts

    func setShortcut(_ shortcut: KeyShortcut?, for target: ShortcutTarget) throws {
        try shortcuts.set(shortcut, for: target)
        saveShortcuts()
    }

    /// The name of what a shortcut opens, for messages and Settings.
    func name(of target: ShortcutTarget) -> String {
        switch target {
        case .panel: return String(localized: "Menü çubuğu paneli")
        case .nextAccount: return String(localized: "Sonraki açık hesap")
        case .previousAccount: return String(localized: "Önceki açık hesap")
        case .palette: return String(localized: "Komut Paleti")
        case let .profile(id): return profile(withID: id)?.name ?? String(localized: "Silinmiş hesap")
        case let .scene(id): return library.scene(withID: id)?.name ?? String(localized: "Silinmiş sahne")
        }
    }

    private func pruneShortcuts() {
        if shortcuts.prune(profiles: Set(library.profiles.map(\.id)), scenes: Set(library.scenes.map(\.id))) {
            saveShortcuts()
        }
    }

    private static func loadShortcuts() -> ShortcutBindings {
        guard let data = UserDefaults.standard.data(forKey: Preferences.Key.shortcuts) else { return ShortcutBindings() }
        return (try? JSONDecoder().decode(ShortcutBindings.self, from: data)) ?? ShortcutBindings()
    }

    private func saveShortcuts() {
        guard let data = try? JSONEncoder().encode(shortcuts) else { return }
        UserDefaults.standard.set(data, forKey: Preferences.Key.shortcuts)
    }

    private static func loadRecentFolders() -> [ProfileID: RecentFolders] {
        let stored = UserDefaults.standard.dictionary(forKey: Preferences.Key.recentClaudeCodeFolders) as? [String: [String]] ?? [:]
        var result: [ProfileID: RecentFolders] = [:]
        for (id, paths) in stored {
            result[ProfileID(rawValue: id)] = RecentFolders(paths: paths)
        }
        return result
    }

    private func saveRecentFolders() {
        var stored: [String: [String]] = [:]
        for (id, recent) in recentFolders where !recent.paths.isEmpty {
            stored[id.rawValue] = recent.paths
        }
        UserDefaults.standard.set(stored, forKey: Preferences.Key.recentClaudeCodeFolders)
    }

    // MARK: Health

    /// Folders under Profiles that belong to no account. Only names are
    /// listed, nothing inside is read.
    func orphanProfileFolders() -> [URL] {
        let profilesDirectory = paths.root.appendingPathComponent("Profiles", isDirectory: true)
        let names = (try? FileManager.default.contentsOfDirectory(atPath: profilesDirectory.path)) ?? []
        return OrphanProfileFolders.find(folderNames: names, library: library)
            .map { profilesDirectory.appendingPathComponent($0, isDirectory: true) }
    }

    // MARK: Diagnostics

    /// The build and machine Lanes runs on, for the diagnostics report.
    func buildEnvironment() -> BuildEnvironment {
        let version = ProcessInfo.processInfo.operatingSystemVersion
        #if arch(arm64)
        let architecture = "arm64"
        #else
        let architecture = "x86_64"
        #endif
        let info = Bundle.main.infoDictionary
        let lanesVersion = info?["CFBundleShortVersionString"] as? String ?? "?"
        let build = info?["CFBundleVersion"] as? String ?? "?"
        return BuildEnvironment(
            macOSVersion: "\(version.majorVersion).\(version.minorVersion).\(version.patchVersion)",
            architecture: architecture,
            claudeVersion: claude?.version,
            lanesVersion: "\(lanesVersion) (\(build))",
            commit: info?["LanesGitCommit"] as? String,
            commitHasLocalChanges: info?["LanesGitTreeDirty"] as? Bool,
            signing: CodeSignature.current?.kind.reportLabel,
            appPath: (Bundle.main.bundlePath as NSString).abbreviatingWithTildeInPath
        )
    }

    /// The diagnostics report as Markdown, also used by Sorun Bildir.
    func diagnosticsMarkdown() -> String {
        refreshInstances()
        var folderExists: [ProfileID: Bool] = [:]
        for profile in library.profiles {
            folderExists[profile.id] = FileManager.default.fileExists(atPath: paths.profileDirectory(for: profile.id).path)
        }
        let report = DiagnosticsReport(
            environment: buildEnvironment(),
            claudePath: claude?.url.path,
            linkHandlerPath: LinkHandlerRegistry.currentHandler()?.path,
            isTranslocated: isTranslocated,
            updatesEnabled: updater.isAvailable,
            profiles: library.profiles,
            folderExists: folderExists,
            instances: instances,
            generatedAt: Date(),
            homeDirectory: NSHomeDirectory()
        ).markdown()
        return report
    }

    /// Copies the diagnostics report and saves it in the Diagnostics folder.
    /// Returns the saved file, or nil when it could not be written.
    @discardableResult
    func prepareDiagnostics() -> URL? {
        let report = diagnosticsMarkdown()
        SystemActions.copy(report)
        let file = paths.diagnosticsDirectory.appendingPathComponent("lanes-tanilama.md", isDirectory: false)
        do {
            try FileManager.default.createDirectory(at: paths.diagnosticsDirectory, withIntermediateDirectories: true)
            try report.write(to: file, atomically: true, encoding: .utf8)
            Log.app.info("Diagnostics saved")
            return file
        } catch {
            Log.app.error("Diagnostics not saved: \(error.localizedDescription)")
            return nil
        }
    }

    func profile(withID id: ProfileID) -> Profile? {
        library.profile(withID: id)
    }

    func shortcutNumber(for profile: Profile) -> Int? {
        library.shortcutNumber(for: profile.id)
    }

    /// Writes the account list; false when it could not be written.
    @discardableResult
    private func save() -> Bool {
        do {
            let setAside = try store.save(library)
            Log.app.info("Saved \(self.library.profiles.count) accounts")
            SpotlightIndex.update(library.activeProfiles)
            publishExtensionAccounts()
            if doneNoticesEnabled { applyDoneNoticeFiles() }
            applyReadGuard()
            CommandLineTool.writeMap(library: library, paths: paths, hookSettings: doneNoticeSettingsFiles())
            if let setAside {
                notice = Notice(kind: .warning, message: String(localized: "Okunamayan hesap listesi \(setAside.lastPathComponent) adıyla aynı klasörde saklandı."))
            }
            return true
        } catch {
            Log.app.error("Save failed: \(error.localizedDescription)")
            notice = Notice(kind: .error, message: String(localized: "Hesap listesi kaydedilemedi: \(error.localizedDescription)"))
            return false
        }
    }

    // MARK: Links

    /// Lanes declares `claude://` so it can route links. With routing off
    /// it must never keep the default: Claude's own sign-in depends on
    /// receiving those links. With routing on it takes the default back
    /// whenever it lost it.
    func stepAsideFromSignInIfNeeded() async {
        if Preferences.linkRoutingEnabled {
            await takeLinks()
        } else {
            await giveLinksBackToClaude()
        }
    }

    var isLinkRoutingOn: Bool {
        Preferences.linkRoutingEnabled
    }

    func setLinkRouting(_ enabled: Bool) {
        UserDefaults.standard.set(enabled, forKey: Preferences.Key.linkRoutingEnabled)
        Task {
            if enabled {
                await takeLinks()
            } else {
                await giveLinksBackToClaude()
            }
        }
    }

    func setLinkRules(_ rules: LinkRules) {
        linkRules = rules
        if let data = try? JSONEncoder().encode(rules) {
            UserDefaults.standard.set(data, forKey: Preferences.Key.linkRules)
        }
    }

    private static func loadLinkRules() -> LinkRules {
        guard let data = UserDefaults.standard.data(forKey: Preferences.Key.linkRules) else { return LinkRules() }
        return (try? JSONDecoder().decode(LinkRules.self, from: data)) ?? LinkRules()
    }

    /// Claude makes itself the `claude://` handler every time it starts,
    /// and a clone shown in the Dock shares Claude's identifier, so opening
    /// any account hands links straight to the plain Claude app. After such
    /// a launch Lanes looks twice, once Claude has had time to register.
    private func watchLinkDefault(afterLaunchOf app: NSRunningApplication) {
        guard Preferences.linkRoutingEnabled else { return }
        let isClaudeLike = ClaudeInstallation.isClaude(app.bundleIdentifier)
            || app.bundleURL.map { paths.isClonePath($0.path) } == true
        guard isClaudeLike else { return }
        Task { [weak self] in
            for delay: UInt64 in [3, 12] {
                try? await Task.sleep(nanoseconds: delay * 1_000_000_000)
                await self?.reclaimLinksIfLost()
            }
        }
    }

    /// Takes the `claude://` default back when routing is on and something
    /// else took it, except while a held-back link waits for Claude. At most
    /// once a minute, in case macOS asks the user each time.
    func reclaimLinksIfLost() async {
        guard Preferences.linkRoutingEnabled,
              Date() >= linksHeldBackUntil,
              Date().timeIntervalSince(lastLinkReclaim) >= 60,
              claude != nil,
              !LinkHandlerRegistry.lanesIsHandler else { return }
        lastLinkReclaim = Date()
        Log.app.info("Link routing: claude:// default was taken, taking it back")
        await takeLinks()
    }

    func takeLinks() async {
        guard !LinkHandlerRegistry.lanesIsHandler else { return }
        do {
            try await LinkHandlerRegistry.setHandler(Bundle.main.bundleURL)
            Log.app.info("Link routing: Lanes holds the claude:// default")
        } catch {
            Log.app.error("Link routing: could not take the default: \(error.localizedDescription)")
            notice = Notice(kind: .warning, message: String(localized: "Lanes claude:// bağlantılarını üstlenemedi: \(error.localizedDescription)"))
        }
    }

    /// Hands the `claude://` default back to Claude if Lanes holds it.
    func giveLinksBackToClaude() async {
        guard LinkHandlerRegistry.lanesIsHandler, let claude else { return }
        try? await LinkHandlerRegistry.setHandler(claude.url)
    }

    func receive(_ url: URL, senderPID: pid_t? = nil) {
        // A link that launches Lanes arrives before start() has looked for
        // Claude.
        if claude == nil {
            claude = ClaudeInstallation.find(paths: paths)
        }
        let source = linkSourceApp(senderPID: senderPID)
        let link = ClaudeLink(url: url)
        let outcome: String
        switch ClaudeLink.handling(for: url) {
        case .holdBack:
            // A sign-in or connector return goes back to the Lanes account
            // that started it, when that is clear: the last Claude window
            // in front, a Lanes account, still running, in front a few
            // minutes ago. macOS itself would hand it to the plain Claude
            // app, which never asked for it. An unknown Claude link goes
            // there too: holding it back gives `claude://` to the plain
            // app for minutes, and a connector return arriving meanwhile
            // would land there.
            if let link, link.goesBackToStarter, let picked = askForReturnLinkAccount(link) {
                let kind = Self.kindName(link)
                guard let starter = picked else {
                    logLink(ReceivedLink(kind: kind, receivedAt: Date(), outcome: String(localized: "Seçim yapılmadı, iletilmedi."), source: source?.name))
                    return
                }
                Task {
                    do {
                        try await AppleEvents.sendReturnLink(link, toStarter: starter.pid)
                        _ = await InstanceLauncher.activate(pid: starter.pid)
                        logLink(ReceivedLink(kind: kind, receivedAt: Date(), outcome: String(localized: "Seçilen \(starter.profile.name) hesabına iletildi."), target: starter.profile.id, source: source?.name))
                    } catch {
                        Log.app.error("Return link failed: \(error.localizedDescription)")
                        holdBack(link, url: url, source: source)
                    }
                }
                return
            }
            if let link, link.goesBackToStarter, let starter = returnLinkStarter() {
                let kind = Self.kindName(link)
                Task {
                    do {
                        try await AppleEvents.sendReturnLink(link, toStarter: starter.pid)
                        _ = await InstanceLauncher.activate(pid: starter.pid)
                        Log.app.info("Return link sent to the account that started the flow")
                        logLink(ReceivedLink(kind: kind, receivedAt: Date(), outcome: String(localized: "Akışı başlatan \(starter.profile.name) hesabına iletildi."), target: starter.profile.id, source: source?.name))
                    } catch {
                        Log.app.error("Return link failed: \(error.localizedDescription)")
                        holdBack(link, url: url, source: source)
                    }
                }
                return
            }
            holdBack(link, url: url, source: source)
            return
        case .openWithClaude where Preferences.linkRoutingEnabled:
            if let link, case let .routable(route) = link.kind {
                Task { await deliver(link, route: route, source: source) }
                return
            }
            outcome = String(localized: "İletilmedi.")
        case .openWithClaude:
            if let claude {
                outcome = String(localized: "Claude'a iletildi.")
                let configuration = NSWorkspace.OpenConfiguration()
                NSWorkspace.shared.open([url], withApplicationAt: claude.url, configuration: configuration, completionHandler: nil)
            } else {
                outcome = String(localized: "Claude bulunamadı, iletilmedi.")
            }
        }
        logLink(ReceivedLink(kind: Self.kindName(link), receivedAt: Date(), outcome: outcome, source: source?.name))
    }

    /// Keeps a sign-in, OAuth or unknown link back: Lanes gives the
    /// default to Claude, so the next try reaches Claude directly.
    private func holdBack(_ link: ClaudeLink?, url: URL, source: LinkSourceApp?) {
        let outcome: String
        // Whatever the routing setting says: the next try of this link,
        // a sign-in above all, has to reach Claude directly.
        if claude == nil {
            outcome = String(localized: "İletilmedi, Claude bulunamadı.")
            notice = Notice(kind: .warning, message: String(localized: "Bir bağlantı iletilmedi çünkü Claude bulunamadı. Claude'u kurup yeniden dene."))
        } else if link?.mustNotForward == true {
            outcome = String(localized: "İletilmedi, varsayılan Claude'a geri verildi.")
            notice = Notice(kind: .warning, message: String(localized: "Giriş bağlantısı iletilmedi. Bağlantıları artık Claude açacak, girişi yeniden dene."))
        } else {
            outcome = String(localized: "İletilmedi, varsayılan Claude'a geri verildi.")
            notice = Notice(kind: .warning, message: String(localized: "Tanınmayan bir bağlantı iletilmedi. Bağlantıları artık Claude açacak, bağlantıyı yeniden aç."))
        }
        linksHeldBackUntil = Date().addingTimeInterval(180)
        Task {
            await giveLinksBackToClaude()
            // Routing stays on: after a pause long enough to finish
            // signing in, Lanes takes the default again.
            if Preferences.linkRoutingEnabled {
                try? await Task.sleep(nanoseconds: 180_000_000_000)
                if Preferences.linkRoutingEnabled { await takeLinks() }
            }
        }
        logLink(ReceivedLink(kind: Self.kindName(link), receivedAt: Date(), outcome: outcome, source: source?.name))
    }

    /// The Lanes account a sign-in or OAuth return belongs to: the last
    /// Claude window in front, when it is a Lanes account that is still
    /// running and was in front in the last ten minutes. Nil when that is
    /// the plain Claude app or not clear.
    private func returnLinkStarter() -> (profile: Profile, pid: pid_t)? {
        guard let id = lastFrontProfileID,
              let at = lastActiveAt[id], Date().timeIntervalSince(at) < 600,
              let profile = library.profile(withID: id), !profile.isDefault,
              let pid = instance(for: profile)?.pid else { return nil }
        return (profile, pid)
    }

    /// Sends a routable link to the account the rules pick, opening it first
    /// when it is closed.
    private func deliver(_ link: ClaudeLink, route: ClaudeLink.Route, source: LinkSourceApp?) async {
        let kind = Self.kindName(link)
        let focusTarget = focusSettings?.linkProfileID
            .flatMap { library.profile(withID: $0) }
            .flatMap { $0.isArchived ? nil : $0 }
        let decision: (profile: Profile?, reason: LinkReason)
        if let focusTarget {
            decision = (focusTarget, .focus)
        } else {
            decision = linkRules.decide(route: route, sourceApp: source?.bundleIdentifier, now: Date(), frontmost: linkFrontAccountID(), library: library)
        }
        var reason = Self.describe(decision.reason, source: source)
        func log(_ outcome: String, target: ProfileID? = nil) {
            logLink(ReceivedLink(kind: kind, receivedAt: Date(), outcome: outcome, target: target, reason: reason, source: source?.name))
        }
        guard let chosen = decision.profile else {
            // No Lanes account has been in front: the link goes to Claude.app.
            reason = String(localized: "Hiçbir Lanes hesabı öne gelmedi ve varsayılan hesap yok.")
            if let claude {
                NSWorkspace.shared.open([link.url], withApplicationAt: claude.url, configuration: NSWorkspace.OpenConfiguration(), completionHandler: nil)
                log(String(localized: "Claude uygulamasına iletildi."))
            } else {
                log(String(localized: "Hedef hesap yok, iletilmedi."))
            }
            return
        }
        var profile = chosen
        if let picked = askForLinkAccount(reason: decision.reason, kind: kind) {
            guard let account = picked else {
                log(String(localized: "Seçim yapılmadı, iletilmedi."))
                return
            }
            profile = account
            reason = String(localized: "Açık hesaplar arasından seçildi.")
        }
        var justOpened = false
        if !isRunning(profile) {
            await openAndWait(profile)
            justOpened = true
            for _ in 0..<20 where !isRunning(profile) {
                try? await Task.sleep(nanoseconds: 500_000_000)
                refreshInstances()
            }
        }
        guard let pid = instance(for: profile)?.pid else {
            log(openWithClaudeInstead(link, missed: profile) ?? String(localized: "\(profile.name) açılamadı, iletilmedi."), target: profile.id)
            return
        }
        if justOpened {
            // A Claude that just started needs a moment before it takes links.
            try? await Task.sleep(nanoseconds: 2_500_000_000)
        }
        do {
            try await AppleEvents.sendLink(link, to: pid)
            _ = await InstanceLauncher.activate(pid: pid)
            Log.app.info("Link routed to an account")
            Notifier.post(.linkRouted, body: String(localized: "\(kind): \(profile.name)"))
            log(String(localized: "\(profile.name) hesabına iletildi."), target: profile.id)
        } catch {
            Log.app.error("Link routing failed: \(error.localizedDescription)")
            notice = Notice(kind: .warning, message: String(localized: "Bağlantı \(profile.name) hesabına iletilemedi: \(error.localizedDescription)"))
            log(openWithClaudeInstead(link, missed: profile) ?? String(localized: "İletilemedi: \(error.localizedDescription)"), target: profile.id)
        }
    }

    private var linkAlwaysAsks: Bool {
        UserDefaults.standard.bool(forKey: Preferences.Key.linkAlwaysAsks)
    }

    /// Asks which account takes a link, with a menu at the pointer. With
    /// "Her bağlantıda sor" every routable link asks when there are two or
    /// more Lanes accounts, open ones first, closed ones opened on demand.
    /// Otherwise only when "Birden çok hesap açıksa sor" is on, the link was
    /// going to the front account and two or more accounts are open. nil
    /// when Lanes doesn't ask; `.some(nil)` when the menu was closed
    /// without a choice.
    private func askForLinkAccount(reason: LinkReason, kind: String) -> Profile?? {
        let lanesAccounts = library.activeProfiles.filter { !$0.isDefault }
        let open = lanesAccounts.filter { isRunning($0) }
        if linkAlwaysAsks {
            let closed = lanesAccounts.filter { !isRunning($0) }
            guard lanesAccounts.count > 1 else { return nil }
            return .some(popUpAccountMenu(title: String(localized: "\(kind) hangi hesapta açılsın?"), accounts: open + closed, marked: linkFrontAccountID(), closed: Set(closed.map(\.id))))
        }
        guard UserDefaults.standard.bool(forKey: Preferences.Key.linkAsksWhenSeveralOpen) else { return nil }
        switch reason {
        case .frontmost, .defaultAccount: break
        default: return nil
        }
        guard open.count > 1 else { return nil }
        return .some(popUpAccountMenu(title: String(localized: "\(kind) hangi hesapta açılsın?"), accounts: open, marked: nil, closed: []))
    }

    /// Asks which running account a sign-in, connector return or unknown
    /// link belongs to, when either ask setting is on and more than one
    /// Claude is running. The account last in front comes first, marked.
    /// The plain Claude app is offered too when it runs, since a sign-in
    /// there sends its return the same way. nil when Lanes doesn't ask;
    /// `.some(nil)` when the menu was closed without a choice.
    private func askForReturnLinkAccount(_ link: ClaudeLink) -> (profile: Profile, pid: pid_t)?? {
        guard linkAlwaysAsks || UserDefaults.standard.bool(forKey: Preferences.Key.linkAsksWhenSeveralOpen) else { return nil }
        let running = library.activeProfiles.filter { isRunning($0) }
        guard running.count > 1 else { return nil }
        let starterID = returnLinkStarter()?.profile.id
        let ordered = running.filter { $0.id == starterID } + running.filter { $0.id != starterID && !$0.isDefault } + running.filter { $0.isDefault && $0.id != starterID }
        let title = String(localized: "\(Self.kindName(link)) hangi hesaba ait?")
        guard let picked = popUpAccountMenu(title: title, accounts: ordered, marked: starterID, closed: []) else { return .some(nil) }
        guard let pid = instance(for: picked)?.pid else { return .some(nil) }
        return .some((picked, pid))
    }

    /// A menu of accounts at the pointer. `marked` gets "az önce
    /// kullanılan", accounts in `closed` get "kapalı, açılır".
    private func popUpAccountMenu(title: String, accounts: [Profile], marked: ProfileID?, closed: Set<ProfileID>) -> Profile? {
        let menu = NSMenu(title: title)
        menu.autoenablesItems = false
        let header = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        header.isEnabled = false
        menu.addItem(header)
        let picker = LinkAccountPicker()
        for profile in accounts {
            var name = profile.name
            if profile.id == marked {
                name += String(localized: " (az önce kullanılan)")
            } else if closed.contains(profile.id) {
                name += String(localized: " (kapalı, açılır)")
            }
            let item = NSMenuItem(title: name, action: #selector(LinkAccountPicker.pick(_:)), keyEquivalent: "")
            item.target = picker
            item.representedObject = profile.id.rawValue
            item.image = NSImage(systemSymbolName: "circle.fill", accessibilityDescription: nil)?
                .withSymbolConfiguration(.init(paletteColors: [NSColor(profile.color.swatch)]))
            menu.addItem(item)
        }
        NSApp.activate()
        menu.popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
        return picker.picked.flatMap { id in accounts.first { $0.id.rawValue == id } }
    }

    /// The account "Öndeki hesap" means for a link: the Lanes account last
    /// in front, else the Lanes account used most recently. The plain Claude
    /// app is only chosen when no Lanes account was ever used, or when a
    /// rule names it: a link must not fall to it just because it was the
    /// last window touched or Lanes has only just started.
    func linkFrontAccountID() -> ProfileID? {
        func isLanesAccount(_ id: ProfileID) -> Bool {
            guard let profile = library.profile(withID: id) else { return false }
            return !profile.isDefault && !profile.isArchived
        }
        if let id = lastFrontProfileID, isLanesAccount(id) { return id }
        if let recent = lastUsedAt.filter({ isLanesAccount($0.key) }).max(by: { $0.value < $1.value })?.key {
            return recent
        }
        if let running = instances.compactMap(\.profileID).first(where: isLanesAccount) {
            return running
        }
        return lastFrontProfileID
    }

    /// A link the chosen account could not take still opens, in Claude
    /// itself, so the click is never lost. Returns the outcome line, or nil
    /// when Claude is missing.
    private func openWithClaudeInstead(_ link: ClaudeLink, missed profile: Profile) -> String? {
        guard let claude else { return nil }
        NSWorkspace.shared.open([link.url], withApplicationAt: claude.url, configuration: NSWorkspace.OpenConfiguration(), completionHandler: nil)
        return String(localized: "Claude uygulamasına iletildi (\(profile.name) hesabına iletilemedi).")
    }

    /// Adds a link to the 30-day log and saves it.
    private func logLink(_ entry: ReceivedLink) {
        linkLog.add(entry, now: Date())
        receivedLinks = linkLog.entries
        saveLinkLog()
    }

    func clearLinkLog() {
        linkLog.removeAll()
        receivedLinks = []
        saveLinkLog()
    }

    private func saveLinkLog() {
        do {
            try linkLog.save(to: paths.root.appendingPathComponent("LinkLog.json", isDirectory: false))
        } catch {
            Log.app.error("Saving the link log failed: \(error.localizedDescription, privacy: .public)")
        }
    }

    /// The app the link was clicked in: the app that sent the open
    /// request, else the app in front, else the last app other than Lanes
    /// and Claude that was in front. Lanes and Claude windows never count.
    /// Only the app's identifier and name are kept.
    private func linkSourceApp(senderPID: pid_t?) -> LinkSourceApp? {
        let sender = senderPID.flatMap { NSRunningApplication(processIdentifier: $0) }
        for app in [sender, NSWorkspace.shared.frontmostApplication].compactMap({ $0 }) {
            if let source = externalApp(app) { return source }
            // A link from a Claude window has no outside source.
            if isClaude(app) { return nil }
        }
        // Only Lanes itself was in the way: the app before it counts.
        return NSWorkspace.shared.frontmostApplication?.processIdentifier == ProcessInfo.processInfo.processIdentifier
            ? lastExternalFrontApp : nil
    }

    private func isClaude(_ app: NSRunningApplication) -> Bool {
        ClaudeInstallation.isClaude(app.bundleIdentifier)
            || instances.contains(where: { $0.pid == app.processIdentifier })
    }

    /// An app that can be a link's source: a regular app that is neither
    /// Lanes nor a Claude window.
    private func externalApp(_ app: NSRunningApplication) -> LinkSourceApp? {
        guard app.activationPolicy == .regular,
              app.processIdentifier != ProcessInfo.processInfo.processIdentifier,
              !instances.contains(where: { $0.pid == app.processIdentifier }),
              let bundleID = app.bundleIdentifier,
              !ClaudeInstallation.isClaude(bundleID),
              bundleID != Bundle.main.bundleIdentifier else { return nil }
        return LinkSourceApp(bundleIdentifier: bundleID, name: app.localizedName ?? bundleID)
    }

    /// Why a link went where it went, in a sentence for the Bağlantılar log.
    static func describe(_ reason: LinkReason, source: LinkSourceApp?) -> String {
        switch reason {
        case .focus:
            return String(localized: "Açık odak filtresi bu hesabı seçiyor.")
        case let .rule(name):
            if let source {
                return String(localized: "\"\(name)\" kuralı uydu (\(source.name) uygulamasından geldi).")
            }
            return String(localized: "\"\(name)\" kuralı uydu.")
        case let .kind(kind):
            return String(localized: "\(kind.title) bağlantıları için Hesap Haritası kuralı.")
        case .fallback:
            return String(localized: "Hiçbir kural uymadı; \"Kural yoksa\" ayarı bu hesabı seçiyor.")
        case .frontmost:
            return String(localized: "Hiçbir kural uymadı; en son öne gelen hesap seçildi.")
        case .defaultAccount:
            return String(localized: "Hiçbir kural uymadı ve hiçbir hesap öne gelmedi; varsayılan hesap seçildi.")
        }
    }

    /// Names a link's kind without any part of the link.
    static func kindName(_ link: ClaudeLink?) -> String {
        guard let link else { return String(localized: "Claude bağlantısı değil") }
        switch link.kind {
        case .signIn: return String(localized: "Giriş bağlantısı")
        case .oauthCallback: return String(localized: "OAuth dönüşü")
        case .unknown: return String(localized: "Tanınmayan bağlantı")
        case let .routable(route):
            switch route {
            case .newChat: return String(localized: "Yeni sohbet")
            case .newCodeSession: return String(localized: "Yeni Code oturumu")
            case .continueCodeSession: return String(localized: "Code oturumunu sürdür")
            case .codeNeedsInput: return String(localized: "Yanıt bekleyen Code oturumu")
            case .resume: return String(localized: "Sohbeti sürdür")
            case .cowork: return String(localized: "Cowork")
            case .settings: return String(localized: "Ayarlar")
            case .openPage: return String(localized: "Sohbet ya da proje")
            }
        }
    }
}

/// Receives the choice from the link account menu.
private final class LinkAccountPicker: NSObject {
    var picked: String?

    @objc func pick(_ sender: NSMenuItem) {
        picked = sender.representedObject as? String
    }
}
