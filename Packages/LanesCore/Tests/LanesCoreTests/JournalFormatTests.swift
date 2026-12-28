import XCTest
@testable import LanesCore

final class JournalFormatTests: XCTestCase {
    private func date(_ string: String) -> Date {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone.current
        formatter.dateFormat = "yyyy-MM-dd HH:mm:ss"
        return formatter.date(from: string)!
    }

    func testFileNameIsTheLocalDay() {
        XCTAssertEqual(JournalFormat.fileName(for: date("2026-12-28 10:30:00")), "lanes-2026-12-28.log")
    }

    func testLineIsOneLineAndReadsBack() {
        let when = date("2026-12-28 10:30:01")
        let line = JournalFormat.line(at: when, category: "windows", message: "a\nb")
        XCTAssertEqual(line, "2026-12-28 10:30:01.000 [windows] a b\n")
        XCTAssertEqual(JournalFormat.date(ofLine: Substring(line)), when)
    }

    func testOldFilesAreRemovedOthersKept() {
        let names = ["lanes-2026-12-28.log", "lanes-2026-12-21.log", "lanes-2026-12-20.log", "notes.txt", "lanes-x.log"]
        XCTAssertEqual(JournalFormat.filesToRemove(names, now: date("2026-12-28 10:00:00")), ["lanes-2026-12-20.log"])
    }

    func testLinesSinceKeepsTheNewest() {
        let text = [
            JournalFormat.line(at: date("2026-12-28 10:00:00"), category: "a", message: "1"),
            JournalFormat.line(at: date("2026-12-28 10:10:00"), category: "a", message: "2"),
            JournalFormat.line(at: date("2026-12-28 10:20:00"), category: "a", message: "3"),
            JournalFormat.line(at: date("2026-12-28 10:30:00"), category: "a", message: "4"),
        ].joined()
        let lines = JournalFormat.lines(in: text, since: date("2026-12-28 10:05:00"), limit: 2)
        XCTAssertEqual(lines.map { String($0.suffix(1)) }, ["3", "4"])
    }
}
