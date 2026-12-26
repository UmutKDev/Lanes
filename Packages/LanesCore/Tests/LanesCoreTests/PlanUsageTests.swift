import Foundation
import XCTest
@testable import LanesCore

final class PlanUsageTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 2_000_000_000)

    private func file(_ samples: String) -> Data {
        Data(#"{"version":2,"samples":[\#(samples)]}"#.utf8)
    }

    private func ms(_ secondsAgo: TimeInterval) -> Int {
        Int((now.timeIntervalSince1970 - secondsAgo) * 1000)
    }

    func testTakesTheNewestSample() {
        let data = file(#"{"t":\#(ms(600)),"org":"o","u":{"fh":10,"sd":20}},{"t":\#(ms(60)),"org":"o","u":{"fh":42.5,"sd":61}}"#)
        let usage = PlanUsage.latest(from: data, now: now)
        XCTAssertEqual(usage?.fiveHour, 42.5)
        XCTAssertEqual(usage?.week, 61)
        XCTAssertEqual(usage?.recordedAt, Date(timeIntervalSince1970: now.timeIntervalSince1970 - 60))
    }

    func testDropsValuesWhoseWindowHasPassed() {
        let data = file(#"{"t":\#(ms(6 * 3600)),"org":"o","u":{"fh":90,"sd":30}}"#)
        let usage = PlanUsage.latest(from: data, now: now)
        XCTAssertNil(usage?.fiveHour, "the 5-hour window reset since")
        XCTAssertEqual(usage?.week, 30)
        XCTAssertNil(PlanUsage.latest(from: file(#"{"t":\#(ms(8 * 86400)),"org":"o","u":{"fh":90,"sd":30}}"#), now: now))
    }

    func testKeepsToTheNewestOrganization() {
        let data = file(#"{"t":\#(ms(120)),"org":"old","u":{"fh":80,"sd":80}},{"t":\#(ms(60)),"org":"new","u":{"sd":5}}"#)
        let usage = PlanUsage.latest(from: data, now: now)
        XCTAssertNil(usage?.fiveHour, "the old organization's reading is not this account's")
        XCTAssertEqual(usage?.week, 5)
    }

    func testFillsAMissingValueFromAnEarlierSample() {
        let data = file(#"{"t":\#(ms(300)),"org":"o","u":{"fh":12}},{"t":\#(ms(60)),"org":"o","u":{"sd":40}}"#)
        let usage = PlanUsage.latest(from: data, now: now)
        XCTAssertEqual(usage?.fiveHour, 12)
        XCTAssertEqual(usage?.week, 40)
    }

    func testToleratesBadInput() {
        XCTAssertNil(PlanUsage.latest(from: Data("not json".utf8), now: now))
        XCTAssertNil(PlanUsage.latest(from: Data(#"{"samples":"x"}"#.utf8), now: now))
        XCTAssertNil(PlanUsage.latest(from: file(#"{"org":"o","u":{"fh":1}}"#), now: now), "no time")
        XCTAssertNil(PlanUsage.latest(from: file(#"{"t":\#(ms(1)),"u":{"fh":true,"sd":"9"}}"#), now: now))
        XCTAssertEqual(PlanUsage.latest(from: file(#"{"t":\#(ms(1)),"u":{"fh":140}}"#), now: now)?.fiveHour, 100)
    }
}
