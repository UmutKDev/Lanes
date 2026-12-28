import AppKit
import LanesCore
import os

/// Lanes's event journal on disk (`Logs/` in Lanes's folder, one file a
/// day, 7 days), with every line also in the system log. The window and
/// account events written here are what a problem report shows. Lines
/// name accounts only by their place in the list, never by name.
final class Journal: @unchecked Sendable {
    enum Category: String {
        case windows
        case accounts
        case desktops
        case app
        case feedback
    }

    static let shared = Journal()
    private static let subsystem = "com.umutkdev.Lanes"

    private let queue = DispatchQueue(label: "com.umutkdev.Lanes.journal")
    private var directory: URL?
    /// Lines written before `start`, kept until the folder is known.
    private var pending: [(Date, String, String)] = []
    private var openName: String?
    private var handle: FileHandle?
    private var bytesInOpenFile = 0
    private var capNoted = false

    /// Writes `message` to the journal and the system log.
    static func note(_ category: Category, _ message: String) {
        Logger(subsystem: subsystem, category: category.rawValue).notice("\(message, privacy: .public)")
        shared.write(Date(), category.rawValue, message)
    }

    var logsDirectory: URL? {
        queue.sync { directory }
    }

    /// Starts writing into `directory` and removes files older than a week.
    func start(directory: URL) {
        queue.async {
            try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            self.directory = directory
            let names = (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []
            for name in JournalFormat.filesToRemove(names, now: Date()) {
                try? FileManager.default.removeItem(at: directory.appendingPathComponent(name))
            }
            let waiting = self.pending
            self.pending = []
            for (date, category, message) in waiting {
                self.append(date, category, message)
            }
        }
    }

    private func write(_ date: Date, _ category: String, _ message: String) {
        queue.async {
            guard self.directory != nil else {
                if self.pending.count < 500 { self.pending.append((date, category, message)) }
                return
            }
            self.append(date, category, message)
        }
    }

    /// On `queue` only.
    private func append(_ date: Date, _ category: String, _ message: String) {
        guard let directory else { return }
        let name = JournalFormat.fileName(for: date)
        if name != openName {
            try? handle?.close()
            handle = nil
            openName = name
            capNoted = false
            let url = directory.appendingPathComponent(name)
            if !FileManager.default.fileExists(atPath: url.path) {
                FileManager.default.createFile(atPath: url.path, contents: nil)
            }
            handle = try? FileHandle(forWritingTo: url)
            bytesInOpenFile = Int((try? handle?.seekToEnd()) ?? 0)
        }
        guard let handle else { return }
        var line = JournalFormat.line(at: date, category: category, message: message)
        if bytesInOpenFile >= JournalFormat.maxBytesPerDay {
            guard !capNoted else { return }
            capNoted = true
            line = JournalFormat.line(at: date, category: "app", message: "Journal full for today; further lines go to the system log only")
        }
        let data = Data(line.utf8)
        try? handle.write(contentsOf: data)
        bytesInOpenFile += data.count
    }

    /// The journal's lines since `since` (today's and yesterday's files),
    /// at most `limit` of the newest.
    func recentLines(since: Date, limit: Int = 2000) -> [String] {
        queue.sync {
            guard let directory else { return [] }
            let now = Date()
            let days = [now.addingTimeInterval(-86_400), now]
            let text = days.map { day -> String in
                let url = directory.appendingPathComponent(JournalFormat.fileName(for: day))
                return (try? String(contentsOf: url, encoding: .utf8)) ?? ""
            }
            .joined()
            return JournalFormat.lines(in: text, since: since, limit: limit).map(String.init)
        }
    }
}

/// Writes what happens to windows, desktops and accounts into the journal:
/// which app came forward, desktop switches with where each account's
/// window is at that moment, accounts hidden, shown, opened and closed,
/// displays changing, sleep and wake. Only places in the list, process
/// numbers and other apps' bundle identifiers are written.
@MainActor
final class WindowEventRecorder {
    private let model: AppModel
    private var observers: [(NotificationCenter, NSObjectProtocol)] = []

    init(model: AppModel) {
        self.model = model
    }

    func start() {
        guard observers.isEmpty else { return }
        let workspace = NSWorkspace.shared.notificationCenter
        observe(workspace, NSWorkspace.activeSpaceDidChangeNotification) { recorder, _ in
            Journal.note(.desktops, "Desktop changed. Front: \(recorder.frontDescription()). \(recorder.stateSummary())")
        }
        observe(workspace, NSWorkspace.didActivateApplicationNotification) { recorder, app in
            guard let app else { return }
            Journal.note(.windows, "Came forward: \(recorder.describe(app))")
        }
        observe(workspace, NSWorkspace.didHideApplicationNotification) { recorder, app in
            guard let app, let label = recorder.accountLabel(app.processIdentifier) else { return }
            Journal.note(.accounts, "\(label) hidden")
        }
        observe(workspace, NSWorkspace.didUnhideApplicationNotification) { recorder, app in
            guard let app, let label = recorder.accountLabel(app.processIdentifier) else { return }
            Journal.note(.accounts, "\(label) shown")
        }
        observe(workspace, NSWorkspace.didLaunchApplicationNotification) { recorder, app in
            guard let app, ClaudeInstallation.isClaude(app.bundleIdentifier) else { return }
            // The account list catches up a moment later.
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 1_500_000_000)
                recorder.model.refreshInstances()
                Journal.note(.accounts, "\(recorder.accountLabel(app.processIdentifier) ?? "Claude (PID \(app.processIdentifier))") opened")
            }
        }
        observe(workspace, NSWorkspace.didTerminateApplicationNotification) { recorder, app in
            guard let app, ClaudeInstallation.isClaude(app.bundleIdentifier) else { return }
            Journal.note(.accounts, "\(recorder.accountLabel(app.processIdentifier) ?? "Claude (PID \(app.processIdentifier))") closed")
        }
        observe(workspace, NSWorkspace.willSleepNotification) { _, _ in
            Journal.note(.app, "Mac going to sleep")
        }
        observe(workspace, NSWorkspace.didWakeNotification) { recorder, _ in
            Journal.note(.app, "Mac woke. \(recorder.stateSummary())")
        }
        observe(NotificationCenter.default, NSApplication.didChangeScreenParametersNotification) { recorder, _ in
            Journal.note(.desktops, "Displays changed: \(NSScreen.screens.count) displays. \(recorder.stateSummary())")
        }
        let info = Bundle.main.infoDictionary
        let version = info?["CFBundleShortVersionString"] as? String ?? "?"
        Journal.note(.app, "Lanes \(version) started. \(settingsSummary()). \(stateSummary())")
    }

    private func observe(_ center: NotificationCenter, _ name: Notification.Name, _ handler: @escaping (WindowEventRecorder, NSRunningApplication?) -> Void) {
        let token = center.addObserver(forName: name, object: nil, queue: .main) { [weak self] notification in
            let app = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                guard let self else { return }
                handler(self, app)
            }
        }
        observers.append((center, token))
    }

    /// "account 2", or nil for an app that is no Lanes account.
    func accountLabel(_ pid: pid_t) -> String? {
        guard let instance = model.instances.first(where: { $0.pid == pid }) else { return nil }
        guard let id = instance.profileID, let index = model.library.profiles.firstIndex(where: { $0.id == id }) else {
            return instance.isStrayClone ? "stray clone (PID \(pid))" : "Claude without account (PID \(pid))"
        }
        return "account \(index + 1)"
    }

    private func describe(_ app: NSRunningApplication) -> String {
        if app.processIdentifier == ProcessInfo.processInfo.processIdentifier { return "Lanes" }
        if let label = accountLabel(app.processIdentifier) { return label }
        return "other app (\(app.bundleIdentifier ?? "?"))"
    }

    private func frontDescription() -> String {
        guard let front = NSWorkspace.shared.frontmostApplication else { return "nothing" }
        return describe(front)
    }

    /// Each open account: shown or hidden, whether Lanes put its windows in
    /// the Dock, and how many windows it has on the desktop in view.
    func stateSummary() -> String {
        let parts = model.instances.compactMap { instance -> String? in
            guard instance.profileID != nil, let label = accountLabel(instance.pid),
                  let app = NSRunningApplication(processIdentifier: instance.pid) else { return nil }
            var state = app.isHidden ? "hidden" : "shown"
            if app.activationPolicy != .regular { state += ", not in Dock" }
            if AccountHider.shared.wasMinimized(instance.pid) { state += ", windows in Dock by Lanes" }
            state += ", \(ClaudeWindowList.windowCount(pid: instance.pid)) windows on this desktop"
            return "\(label): \(state)"
        }
        return parts.isEmpty ? "No account open." : "Accounts: " + parts.joined(separator: "; ")
    }

    func settingsSummary() -> String {
        let defaults = UserDefaults.standard
        func flag(_ key: String) -> String { defaults.bool(forKey: key) ? "on" : "off" }
        return [
            "focus mode \(flag(Preferences.Key.focusModeEnabled))",
            "tabs \(flag(Preferences.Key.tabModeEnabled)) (\(Preferences.tabLayout.rawValue))",
            "account frame \(flag(Preferences.Key.accountFrameEnabled))",
            "clipboard guard \(flag(Preferences.Key.clipboardGuardEnabled))",
            "Accessibility \(AccessibilityPermission.isGranted ? "granted" : "not granted")",
        ].joined(separator: ", ")
    }
}
