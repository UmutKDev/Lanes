import Foundation
import XCTest
@testable import LanesCore

final class DesktopFeaturesTests: XCTestCase {
    func testReadsTheMultiAccountStatus() {
        let arguments = ["Claude Helper", "--type=renderer", #"--desktop-features={"launch":{"status":"supported"},"multiAccount":{"status":"unavailable"}}"#]
        XCTAssertEqual(DesktopFeatures.multiAccountStatus(in: arguments), "unavailable")
        XCTAssertNil(DesktopFeatures.multiAccountStatus(in: ["Claude Helper", "--type=gpu-process"]))
        XCTAssertNil(DesktopFeatures.multiAccountStatus(in: [#"--desktop-features={"launch":{}}"#]))
        XCTAssertNil(DesktopFeatures.multiAccountStatus(in: ["--desktop-features=not json"]))
    }

    func testWorktreeGuardKeepsOtherSettings() throws {
        let original = Data(#"{"preferences":{"menuBarEnabled":true},"mcpServers":{"x":{"command":"/bin/x"}}}"#.utf8)
        XCTAssertFalse(WorktreeReapGuard.isProtected(original))
        let updated = try XCTUnwrap(WorktreeReapGuard.protected(original))
        XCTAssertTrue(WorktreeReapGuard.isProtected(updated))
        let root = try XCTUnwrap(JSONSerialization.jsonObject(with: updated) as? [String: Any])
        let preferences = try XCTUnwrap(root["preferences"] as? [String: Any])
        XCTAssertEqual(preferences["menuBarEnabled"] as? Bool, true)
        XCTAssertEqual(preferences["ccWorktreeReapAfterHours"] as? Int, 8760)
        XCTAssertEqual((root["mcpServers"] as? [String: Any])?.keys.sorted(), ["x"])
        XCTAssertNil(WorktreeReapGuard.protected(updated), "nothing left to change")
    }

    func testWorktreeGuardCreatesAMissingFileButNeverOverwritesABadOne() throws {
        XCTAssertTrue(WorktreeReapGuard.isProtected(WorktreeReapGuard.protected(nil)))
        XCTAssertNil(WorktreeReapGuard.protected(Data("{broken".utf8)))
        XCTAssertNil(WorktreeReapGuard.protected(Data("[1]".utf8)))
        XCTAssertTrue(WorktreeReapGuard.isProtected(Data(#"{"preferences":{"ccWorktreeReapAfterHours":10000}}"#.utf8)))
    }
}
