import XCTest
@testable import LanesCore

final class ClaudeWindowPickTests: XCTestCase {
    private func window(_ width: Double, _ height: Double, standard: Bool = true, minimized: Bool = false, picked: Bool = false) -> ClaudeWindowPick.Candidate {
        ClaudeWindowPick.Candidate(isStandard: standard, width: width, height: height, isMinimized: minimized, wasPicked: picked)
    }

    func testNoWindowsPicksNothing() {
        XCTAssertNil(ClaudeWindowPick.choose([]))
    }

    func testSmallAndNonStandardWindowsDontCount() {
        // About box and a dialog.
        XCTAssertNil(ClaudeWindowPick.choose([window(300, 200), window(900, 700, standard: false)]))
    }

    func testLargestWindowWins() {
        // Settings (focused, smaller) and the main window.
        XCTAssertEqual(ClaudeWindowPick.choose([window(800, 600), window(1200, 800)]), 1)
    }

    func testPickedWindowStaysWhileItCounts() {
        XCTAssertEqual(ClaudeWindowPick.choose([window(1400, 900), window(1000, 700, picked: true)]), 1)
    }

    func testPickedWindowThatShrankBelowTheMinimumIsReplaced() {
        XCTAssertEqual(ClaudeWindowPick.choose([window(350, 250, picked: true), window(900, 700)]), 1)
    }

    func testShownWindowBeatsLargerMinimizedOne() {
        XCTAssertEqual(ClaudeWindowPick.choose([window(1400, 900, minimized: true), window(900, 700)]), 1)
    }

    func testMinimizedWindowIsPickedWhenItIsTheOnlyOne() {
        XCTAssertEqual(ClaudeWindowPick.choose([window(300, 200), window(1200, 800, minimized: true)]), 1)
    }
}
