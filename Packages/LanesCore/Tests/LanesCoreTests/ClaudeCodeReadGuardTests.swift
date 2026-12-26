import Foundation
import XCTest
@testable import LanesCore

final class ClaudeCodeReadGuardTests: XCTestCase {
    private let paths = ProfilePaths.standard(home: URL(fileURLWithPath: "/Users/umut", isDirectory: true))
    private let root = "/Users/umut/Library/Application Support/Lanes/Profiles"

    private func library() -> ProfileLibrary {
        var library = ProfileLibrary()
        library.profiles = [
            Profile(id: ProfileID(rawValue: "main"), name: "Claude", color: .blue, isDefault: true),
            Profile(id: ProfileID(rawValue: "a"), name: "İş", color: .orange),
            Profile(id: ProfileID(rawValue: "b"), name: "Kişisel", color: .green),
        ]
        return library
    }

    func testDeniesEveryOtherLanesAccount() {
        let library = library()
        let folders = ClaudeCodeReadGuard.foreignFolders(for: library.profiles[1], in: library, paths: paths)
        XCTAssertEqual(ClaudeCodeReadGuard.rules(forFolders: folders), ["Read(/\(root)/b/**)", "Edit(/\(root)/b/**)"])
    }

    func testKeepsTheUsersOwnSettingsAndRules() throws {
        let existing = Data(#"{"model":"opus","permissions":{"allow":["Bash(ls)"],"deny":["Read(./.env)","Read(/\#(root)/old/**)"]}}"#.utf8)
        let rules = ["Read(/\(root)/b/**)"]
        let updated = try XCTUnwrap(ClaudeCodeReadGuard.applying(rules, to: existing, paths: paths))
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: updated) as? [String: Any])
        XCTAssertEqual(object["model"] as? String, "opus")
        let permissions = try XCTUnwrap(object["permissions"] as? [String: Any])
        XCTAssertEqual(permissions["allow"] as? [String], ["Bash(ls)"])
        XCTAssertEqual(permissions["deny"] as? [String], ["Read(./.env)", "Read(/\(root)/b/**)"], "a stale Lanes rule goes")
        XCTAssertNil(ClaudeCodeReadGuard.applying(rules, to: updated, paths: paths), "nothing left to change")
    }

    func testTurningOffPutsTheFileBack() throws {
        let original = Data(#"{"model":"opus"}"#.utf8)
        let on = try XCTUnwrap(ClaudeCodeReadGuard.applying(["Read(/\(root)/b/**)"], to: original, paths: paths))
        let off = try XCTUnwrap(ClaudeCodeReadGuard.applying([], to: on, paths: paths))
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: off) as? [String: Any])
        XCTAssertEqual(object.keys.sorted(), ["model"])
    }

    func testLeavesOddFilesAlone() {
        XCTAssertNil(ClaudeCodeReadGuard.applying(["Read(/x/**)"], to: Data("[1]".utf8), paths: paths))
        XCTAssertNil(ClaudeCodeReadGuard.applying([], to: nil, paths: paths), "no file is made just to stay empty")
        XCTAssertNotNil(ClaudeCodeReadGuard.applying(["Read(/x/**)"], to: nil, paths: paths))
    }
}
