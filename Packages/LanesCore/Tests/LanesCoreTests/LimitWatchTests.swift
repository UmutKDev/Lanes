import Foundation
import XCTest
@testable import LanesCore

final class LimitWatchTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 2_000_000)

    func testRestEndsAtItsTime() {
        var a = Profile(name: "A", color: .blue)
        a.limitedUntil = now
        XCTAssertFalse(a.isResting(at: now))
        XCTAssertTrue(a.isResting(at: now.addingTimeInterval(-1)))
    }

    func testPresetRoundsUpToTheMinute() {
        let start = Date(timeIntervalSinceReferenceDate: 600 + 10)
        XCTAssertEqual(LimitWatch.until(hours: 1, from: start).timeIntervalSinceReferenceDate, 600 + 3600 + 60)
    }

    func testLimitedUntilRoundTrips() throws {
        var a = Profile(name: "A", color: .blue)
        a.limitedUntil = now
        let decoded = try JSONDecoder().decode(Profile.self, from: JSONEncoder().encode(a))
        XCTAssertEqual(decoded.limitedUntil, now)
    }
}
