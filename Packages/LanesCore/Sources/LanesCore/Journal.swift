import Foundation

/// Lanes's own event journal: one text file per day under
/// `Logs/lanes-YYYY-MM-DD.log`, kept for `keepDays` days and capped at
/// `maxBytesPerDay`. Unlike the system log it survives restarts, needs no
/// Terminal to read, and goes into a problem report as it is.
///
/// Lines carry no account names, paths or links: accounts are written as
/// "hesap N" (their place in the list).
public enum JournalFormat {
    public static let keepDays = 7
    public static let maxBytesPerDay = 4 * 1024 * 1024
    public static let filePrefix = "lanes-"
    public static let fileSuffix = ".log"

    private static func dayFormatter() -> DateFormatter {
        let formatter = DateFormatter()
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone.current
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter
    }

    private static func timeFormatter() -> DateFormatter {
        let formatter = DateFormatter()
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone.current
        formatter.dateFormat = "yyyy-MM-dd HH:mm:ss.SSS"
        return formatter
    }

    /// The file a line written at `date` goes into, in local time.
    public static func fileName(for date: Date) -> String {
        filePrefix + dayFormatter().string(from: date) + fileSuffix
    }

    /// One line: local time, category, message. Line breaks in the message
    /// become spaces, so every entry stays one line.
    public static func line(at date: Date, category: String, message: String) -> String {
        let flat = message.replacingOccurrences(of: "\r", with: " ").replacingOccurrences(of: "\n", with: " ")
        return "\(timeFormatter().string(from: date)) [\(category)] \(flat)\n"
    }

    /// The time a line was written, or nil for a line Lanes did not write.
    public static func date(ofLine line: Substring) -> Date? {
        date(ofLine: line, formatter: timeFormatter())
    }

    private static func date(ofLine line: Substring, formatter: DateFormatter) -> Date? {
        guard line.count >= 23 else { return nil }
        return formatter.date(from: String(line.prefix(23)))
    }

    /// Journal files among `names` older than `keepDays` days before `now`.
    public static func filesToRemove(_ names: [String], now: Date, calendar: Calendar = .current) -> [String] {
        let formatter = dayFormatter()
        guard let cutoff = calendar.date(byAdding: .day, value: -keepDays, to: calendar.startOfDay(for: now)) else { return [] }
        return names.filter { name in
            guard name.hasPrefix(filePrefix), name.hasSuffix(fileSuffix) else { return false }
            let day = String(name.dropFirst(filePrefix.count).dropLast(fileSuffix.count))
            guard let date = formatter.date(from: day) else { return false }
            return date < cutoff
        }
    }

    /// The lines of `text` written at or after `since`, oldest first, at
    /// most `limit` of them (the newest).
    public static func lines(in text: String, since: Date, limit: Int) -> [Substring] {
        let all = text.split(separator: "\n", omittingEmptySubsequences: true)
        let formatter = timeFormatter()
        let recent = all.filter { line in (date(ofLine: line, formatter: formatter) ?? .distantPast) >= since }
        return Array(recent.suffix(limit))
    }
}
