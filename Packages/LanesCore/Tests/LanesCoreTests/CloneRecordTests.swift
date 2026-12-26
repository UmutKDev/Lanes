import Foundation
import XCTest
@testable import LanesCore

final class CloneRecordTests: XCTestCase {
    let profile = Profile(id: ProfileID(rawValue: "c"), name: "İş", color: .purple, mode: .signedClone)

    func testStandardAndMainAccountNeedNoClone() {
        let standard = Profile(name: "Standart", color: .blue)
        XCTAssertEqual(CloneCheck.status(for: standard, bundleName: nil, record: nil, claudeVersion: "1"), .notNeeded)
        let main = Profile(name: "Ana", color: .blue, mode: .signedClone, isDefault: true)
        XCTAssertEqual(CloneCheck.status(for: main, bundleName: nil, record: nil, claudeVersion: "1"), .notNeeded)
    }

    func testMissingAndReady() {
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: nil, record: nil, claudeVersion: "1"), .missing)
        let record = CloneRecord(profile: profile, claudeVersion: "1")
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: "Claude – İş.app", record: record, claudeVersion: "1"), .ready)
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: "Claude – İş.app", record: record, claudeVersion: nil), .ready,
                       "an unknown Claude version is no reason to renew")
    }

    func testRenewalReasons() {
        let record = CloneRecord(claudeVersion: "1", name: "Eski", color: .red, monogram: "E")
        XCTAssertEqual(
            CloneCheck.status(for: profile, bundleName: "Claude – Eski.app", record: record, claudeVersion: "2"),
            .needsRenewal([.claudeUpdated(from: "1", to: "2"), .renamed, .iconChanged])
        )
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: "Claude – İş.app", record: nil, claudeVersion: "2"), .needsRenewal([.unknownOrigin]))
        XCTAssertTrue(CloneStatus.missing.needsWork)
        XCTAssertFalse(CloneStatus.ready.needsWork)
    }

    func testDockSettingChangeRenewsTheClone() throws {
        let shown = CloneRecord(profile: profile, claudeVersion: "1")
        XCTAssertNil(shown.hiddenFromDock, "a clone in the Dock writes no flag, like older records")
        var hidden = profile
        hidden.hidesFromDock = true
        XCTAssertEqual(CloneCheck.status(for: hidden, bundleName: "Claude – İş.app", record: shown, claudeVersion: "1"), .needsRenewal([.dockSettingChanged]))
        let hiddenRecord = CloneRecord(profile: hidden, claudeVersion: "1")
        XCTAssertEqual(hiddenRecord.hiddenFromDock, true)
        XCTAssertEqual(CloneCheck.status(for: hidden, bundleName: "Claude – İş.app", record: hiddenRecord, claudeVersion: "1"), .ready)
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: "Claude – İş.app", record: hiddenRecord, claudeVersion: "1"), .needsRenewal([.dockSettingChanged]))
    }

    func testHiddenClonesGetTheirOwnBundleID() {
        var hidden = profile
        hidden.hidesFromDock = true
        var old = CloneRecord(profile: hidden, claudeVersion: "1")
        XCTAssertEqual(old.ownBundleID, true)
        old.ownBundleID = nil
        XCTAssertEqual(CloneCheck.status(for: hidden, bundleName: "Claude – İş.app", record: old, claudeVersion: "1"), .needsRenewal([.sharedBundleID]))
        XCTAssertNil(CloneRecord(profile: profile, claudeVersion: "1").ownBundleID, "a clone in the Dock keeps Claude's identifier")
        XCTAssertEqual(
            CloneRecord.bundleIdentifier(for: ProfileID(rawValue: "D6997C6C-fa22 x/ç")),
            "com.anthropic.claudefordesktop.lanes.d6997c6c-fa22x"
        )
    }

    func testOwnNotificationsGiveTheCloneItsOwnBundleID() throws {
        var separate = profile
        separate.ownNotifications = true
        XCTAssertTrue(separate.needsOwnBundleID)
        XCTAssertFalse(profile.needsOwnBundleID)
        let shown = CloneRecord(profile: profile, claudeVersion: "1")
        XCTAssertNil(shown.ownNotifications)
        XCTAssertEqual(CloneCheck.status(for: separate, bundleName: "Claude – İş.app", record: shown, claudeVersion: "1"), .needsRenewal([.notificationSettingChanged]))
        let separateRecord = CloneRecord(profile: separate, claudeVersion: "1")
        XCTAssertEqual(separateRecord.ownBundleID, true)
        XCTAssertNil(separateRecord.hiddenFromDock, "it stays in the Dock")
        XCTAssertEqual(CloneCheck.status(for: separate, bundleName: "Claude – İş.app", record: separateRecord, claudeVersion: "1"), .ready)
        XCTAssertEqual(CloneCheck.status(for: profile, bundleName: "Claude – İş.app", record: separateRecord, claudeVersion: "1"), .needsRenewal([.notificationSettingChanged]))

        let plain = String(data: try JSONEncoder().encode(profile), encoding: .utf8) ?? ""
        XCTAssertFalse(plain.contains("ownNotifications"))
        let decoded = try JSONDecoder().decode(Profile.self, from: try JSONEncoder().encode(separate))
        XCTAssertTrue(decoded.ownNotifications)
    }

    func testHidesFromDockIsWrittenOnlyWhenSet() throws {
        let plain = String(data: try JSONEncoder().encode(profile), encoding: .utf8) ?? ""
        XCTAssertFalse(plain.contains("hidesFromDock"))
        var hidden = profile
        hidden.hidesFromDock = true
        let decoded = try JSONDecoder().decode(Profile.self, from: try JSONEncoder().encode(hidden))
        XCTAssertTrue(decoded.hidesFromDock)
    }

    func testRecordRoundTrips() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let url = folder.appendingPathComponent("clone.json")
        let record = CloneRecord(profile: profile, claudeVersion: "1.2", madeAt: Date(timeIntervalSince1970: 1_800_000_000))
        try record.write(to: url)
        XCTAssertEqual(CloneRecord.read(from: url), record)
        XCTAssertNil(CloneRecord.read(from: folder.appendingPathComponent("yok.json")))
    }
}

final class RetiredInsideLanesModeTests: XCTestCase {
    func testOldWebAccountsOpenAsClones() throws {
        let json = #"{"id": "p1", "name": "Web", "color": "teal", "mode": "lanes"}"#
        let profile = try JSONDecoder().decode(Profile.self, from: Data(json.utf8))
        XCTAssertEqual(profile.mode, .signedClone)
        XCTAssertTrue(CloneCheck.usesClone(profile))
        let saved = String(decoding: try JSONEncoder().encode(profile), as: UTF8.self)
        XCTAssertTrue(saved.contains(#""mode":"signedClone""#), saved)
        XCTAssertFalse(ProfileMode.allCases.map(\.rawValue).contains("lanes"))
    }
}
