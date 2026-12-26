import Foundation

/// Lanes accounts that are signed in to the same claude.ai account in the
/// Claude app. Two folders on one account work, but they look like two
/// accounts in Lanes, share one set of limits and confuse link routing, so
/// Lanes points them out.
public enum DuplicateAccounts {
    /// Groups of two or more accounts with the same account number, in
    /// `order`. Accounts with no known number are left out.
    public static func groups(_ uuids: [ProfileID: String], order: [ProfileID]) -> [[ProfileID]] {
        var byUuid: [String: [ProfileID]] = [:]
        var firstSeen: [String] = []
        for id in order {
            guard let uuid = uuids[id]?.lowercased(), !uuid.isEmpty else { continue }
            if byUuid[uuid] == nil { firstSeen.append(uuid) }
            byUuid[uuid, default: []].append(id)
        }
        return firstSeen.compactMap { byUuid[$0] }.filter { $0.count > 1 }
    }
}
