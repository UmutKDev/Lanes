import XCTest
@testable import LanesCore

final class ClaudeCodeAccountHooksTests: XCTestCase {
    let script = "/Users/u/Library/Application Support/Lanes/ClaudeCodeHooks/lanes-hook"
    let id = ProfileID(rawValue: "abc-1")

    private func object(_ data: Data) throws -> [String: Any] {
        try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
    }

    func testAddsHooksToANewFile() throws {
        let added = try XCTUnwrap(ClaudeCodeAccountHooks.adding(to: nil, scriptPath: script, profileID: id, kinds: [.done, .waiting]))
        XCTAssertTrue(added.setChannel)
        let result = try object(added.data)
        XCTAssertEqual(result["preferredNotifChannel"] as? String, "terminal_bell")
        let hooks = try XCTUnwrap(result["hooks"] as? [String: Any])
        XCTAssertEqual(Set(hooks.keys), ["Stop", "Notification"])
        XCTAssertTrue(ClaudeCodeAccountHooks.containsLanesHooks(added.data))
    }

    func testKeepsTheUsersOwnSettingsAndHooks() throws {
        let existing = Data("""
        {"model": "opus", "preferredNotifChannel": "iterm2",
         "hooks": {"Stop": [{"hooks": [{"type": "command", "command": "say done"}]}]}}
        """.utf8)
        let added = try XCTUnwrap(ClaudeCodeAccountHooks.adding(to: existing, scriptPath: script, profileID: id, kinds: [.done]))
        XCTAssertFalse(added.setChannel, "the user's own channel choice stays")
        let result = try object(added.data)
        XCTAssertEqual(result["model"] as? String, "opus")
        XCTAssertEqual(result["preferredNotifChannel"] as? String, "iterm2")
        let stop = try XCTUnwrap((result["hooks"] as? [String: Any])?["Stop"] as? [[String: Any]])
        XCTAssertEqual(stop.count, 2, "the user's hook and Lanes's")

        let removed = try XCTUnwrap(ClaudeCodeAccountHooks.removing(from: added.data, channelSetByLanes: false))
        let back = try object(removed)
        XCTAssertEqual(back["preferredNotifChannel"] as? String, "iterm2")
        let stopBack = try XCTUnwrap((back["hooks"] as? [String: Any])?["Stop"] as? [[String: Any]])
        XCTAssertEqual(stopBack.count, 1)
        XCTAssertEqual((stopBack.first?["hooks"] as? [[String: Any]])?.first?["command"] as? String, "say done")
        XCTAssertFalse(ClaudeCodeAccountHooks.containsLanesHooks(removed))
    }

    func testAddingTwiceDoesNotDoubleTheHooks() throws {
        let once = try XCTUnwrap(ClaudeCodeAccountHooks.adding(to: nil, scriptPath: script, profileID: id, kinds: [.done]))
        let twice = try XCTUnwrap(ClaudeCodeAccountHooks.adding(to: once.data, scriptPath: script, profileID: id, kinds: [.done]))
        XCTAssertEqual(once.data, twice.data)
        XCTAssertFalse(twice.setChannel, "the channel was already there")
    }

    func testRemovingPutsANewFileBackToEmpty() throws {
        let added = try XCTUnwrap(ClaudeCodeAccountHooks.adding(to: nil, scriptPath: script, profileID: id, kinds: [.done, .waiting]))
        let removed = try XCTUnwrap(ClaudeCodeAccountHooks.removing(from: added.data, channelSetByLanes: true))
        XCTAssertTrue(try object(removed).isEmpty)
    }

    func testChannelTheUserChangedStays() throws {
        let existing = Data(#"{"preferredNotifChannel": "kitty", "hooks": {"Stop": [{"hooks": [{"type": "command", "command": "/bin/sh '/x/ClaudeCodeHooks/lanes-hook' abc-1 done"}]}]}}"#.utf8)
        let removed = try XCTUnwrap(ClaudeCodeAccountHooks.removing(from: existing, channelSetByLanes: true))
        XCTAssertEqual(try object(removed)["preferredNotifChannel"] as? String, "kitty")
    }

    func testLeavesFilesItCannotReadAlone() {
        XCTAssertNil(ClaudeCodeAccountHooks.adding(to: Data("[1, 2]".utf8), scriptPath: script, profileID: id, kinds: [.done]))
        XCTAssertNil(ClaudeCodeAccountHooks.adding(to: Data("{broken".utf8), scriptPath: script, profileID: id, kinds: [.done]))
        XCTAssertNil(ClaudeCodeAccountHooks.removing(from: Data("{broken".utf8), channelSetByLanes: true))
        XCTAssertNil(ClaudeCodeAccountHooks.removing(from: Data(#"{"model": "opus"}"#.utf8), channelSetByLanes: true), "nothing of Lanes's")
    }
}
