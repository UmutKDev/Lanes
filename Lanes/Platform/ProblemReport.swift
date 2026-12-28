import AppKit
import LanesCore
import OSLog

/// "Sorun Bildir": one Markdown file with what the user wrote, the
/// settings that shape windows, where every account's windows are now,
/// Lanes's journal and system log for the chosen stretch of time, and the
/// diagnostics report. Saved in `Reports/` and copied; it leaves the Mac
/// only if the user sends it.
@MainActor
enum ProblemReport {
    struct Result {
        var file: URL?
        var markdown: String
    }

    static func make(model: AppModel, description: String, minutes: Int) async -> Result {
        let now = Date()
        let since = now.addingTimeInterval(-Double(minutes) * 60)
        Journal.note(.feedback, "Problem report made (last \(minutes) minutes)")
        model.refreshInstances()
        let journal = Journal.shared.recentLines(since: since)
        let systemLog = await Task.detached(priority: .userInitiated) { systemLogLines(since: since) }.value
        let settings = model.windowEvents?.settingsSummary() ?? ""
        let state = model.windowEvents?.stateSummary() ?? ""
        let diagnostics = model.diagnosticsMarkdown()

        let stamp: String = {
            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.dateFormat = "yyyy-MM-dd HH:mm:ss"
            return formatter.string(from: now)
        }()
        let trimmed = description.trimmingCharacters(in: .whitespacesAndNewlines)
        var text = "# Lanes sorun bildirimi\n\n"
        text += "Zaman: \(stamp)\n\n"
        text += "## Ne oldu\n\n\(trimmed.isEmpty ? "(açıklama yazılmadı)" : trimmed)\n\n"
        text += "## Ayarlar\n\n\(settings)\n\n"
        text += "## Hesapların şimdiki durumu\n\n\(state)\n\n"
        text += "## Lanes günlüğü (son \(minutes) dakika, \(journal.count) satır)\n\n```\n\(journal.joined(separator: "\n"))\n```\n\n"
        text += "## Sistem günlüğü (son \(minutes) dakika, yalnız Lanes, \(systemLog.count) satır)\n\n```\n\(systemLog.joined(separator: "\n"))\n```\n\n"
        text += "## Tanılama\n\n\(diagnostics)\n"

        SystemActions.copy(text)
        let directory = model.paths.reportsDirectory
        let name = "lanes-sorun-" + stamp.replacingOccurrences(of: " ", with: "-").replacingOccurrences(of: ":", with: "") + ".md"
        let file = directory.appendingPathComponent(name, isDirectory: false)
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try text.write(to: file, atomically: true, encoding: .utf8)
            return Result(file: file, markdown: text)
        } catch {
            Log.app.error("Problem report not saved: \(error.localizedDescription)")
            return Result(file: nil, markdown: text)
        }
    }

    /// Lanes's own lines in the system log since `since`, at most 1500.
    /// Reading this process's log needs no permission.
    nonisolated static func systemLogLines(since: Date) -> [String] {
        guard let store = try? OSLogStore(scope: .currentProcessIdentifier),
              let entries = try? store.getEntries(at: store.position(date: since)) else { return [] }
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "HH:mm:ss.SSS"
        var lines: [String] = []
        for case let entry as OSLogEntryLog in entries where entry.subsystem == "com.umutkdev.Lanes" {
            lines.append("\(formatter.string(from: entry.date)) [\(entry.category)] \(entry.composedMessage)")
        }
        return Array(lines.suffix(1500))
    }

    /// A new GitHub issue with the user's words and the versions; the
    /// report file is attached by hand, since a link can't carry it.
    static func gitHubIssueURL(description: String, model: AppModel) -> URL? {
        let environment = model.buildEnvironment()
        let body = """
        \(description.trimmingCharacters(in: .whitespacesAndNewlines))

        ---
        Lanes \(environment.lanesVersion), macOS \(environment.macOSVersion), Claude \(environment.claudeVersion ?? "?")

        (Sorun Bildir'in hazırladığı rapor dosyasını buraya sürükleyip bırakabilirsin.)
        """
        var components = URLComponents(string: "https://github.com/UmutKDev/Lanes/issues/new")
        components?.queryItems = [
            URLQueryItem(name: "title", value: String(description.prefix(80)).replacingOccurrences(of: "\n", with: " ")),
            URLQueryItem(name: "body", value: String(body.prefix(4000))),
        ]
        return components?.url
    }
}
