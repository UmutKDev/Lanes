import XCTest
@testable import LanesCore

final class DuplicateAccountsTests: XCTestCase {
    private let a = ProfileID(rawValue: "a"), b = ProfileID(rawValue: "b")
    private let c = ProfileID(rawValue: "c"), d = ProfileID(rawValue: "d")

    func testGroupsAccountsOnTheSameClaudeAccount() {
        let uuids = [a: "U1", b: "u2", c: "u1", d: "u2"]
        XCTAssertEqual(DuplicateAccounts.groups(uuids, order: [a, b, c, d]), [[a, c], [b, d]])
    }

    func testIgnoresUnknownAndSingleAccounts() {
        XCTAssertEqual(DuplicateAccounts.groups([a: "u1", b: "", c: "u3"], order: [a, b, c, d]), [])
    }
}
