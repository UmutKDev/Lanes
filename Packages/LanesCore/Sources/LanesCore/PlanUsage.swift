import Foundation

/// The 5-hour and weekly plan usage the Claude app records for itself in
/// each account's folder, `plan-usage-history.json`. Lanes only reads the
/// percentages and their time; nothing in the file signs in, and Lanes
/// never asks claude.ai or the keychain for them.
///
/// The file looks like
/// `{"version":2,"samples":[{"t":<ms>,"org":"<uuid>","u":{"fh":<%>,"sd":<%>}}]}`,
/// where `fh` is the 5-hour window and `sd` the weekly one. Both may be
/// missing.
public struct PlanUsage: Equatable, Sendable {
    public static let fileName = "plan-usage-history.json"
    public static let fiveHourWindow: TimeInterval = 5 * 3600
    public static let weekWindow: TimeInterval = 7 * 86400

    /// When Claude recorded the reading.
    public var recordedAt: Date
    /// Percent of the 5-hour window used, or nil when unknown or when the
    /// window has passed since the reading.
    public var fiveHour: Double?
    /// Percent of the weekly window used, nil when unknown or stale.
    public var week: Double?

    public init(recordedAt: Date, fiveHour: Double?, week: Double?) {
        self.recordedAt = recordedAt
        self.fiveHour = fiveHour
        self.week = week
    }

    struct Sample {
        var time: Date
        var org: String?
        var fiveHour: Double?
        var week: Double?
    }

    /// The latest reading in the file, for the organization of the newest
    /// sample (an account that changed organization keeps old samples).
    /// A value older than its window is dropped: the window has reset since.
    /// nil when the file is missing, unreadable or holds no usable sample.
    public static func latest(from data: Data, now: Date) -> PlanUsage? {
        guard case let .object(root)? = try? JSONDecoder().decode(JSONValue.self, from: data),
              case let .array(items)? = root["samples"] else { return nil }
        let samples: [Sample] = items.compactMap { item in
            guard case let .object(sample) = item, let millis = number(sample["t"]) else { return nil }
            var usage: [String: JSONValue] = [:]
            if case let .object(values)? = sample["u"] { usage = values }
            var org: String?
            if case let .string(value)? = sample["org"] { org = value }
            return Sample(
                time: Date(timeIntervalSince1970: millis / 1000),
                org: org,
                fiveHour: percent(usage["fh"]),
                week: percent(usage["sd"])
            )
        }
        guard let newest = samples.max(by: { $0.time < $1.time }) else { return nil }
        let sameOrg = samples.filter { $0.org == newest.org }
        let fiveHour = sameOrg.filter { $0.fiveHour != nil }.max(by: { $0.time < $1.time })
        let week = sameOrg.filter { $0.week != nil }.max(by: { $0.time < $1.time })
        let usage = PlanUsage(
            recordedAt: newest.time,
            fiveHour: fiveHour.flatMap { now.timeIntervalSince($0.time) < fiveHourWindow ? $0.fiveHour : nil },
            week: week.flatMap { now.timeIntervalSince($0.time) < weekWindow ? $0.week : nil }
        )
        return usage.fiveHour == nil && usage.week == nil ? nil : usage
    }

    /// Reads the file in an account's Claude folder.
    public static func read(fromDataDirectory folder: URL, now: Date) -> PlanUsage? {
        guard let data = try? Data(contentsOf: folder.appendingPathComponent(fileName)) else { return nil }
        return latest(from: data, now: now)
    }

    private static func number(_ value: JSONValue?) -> Double? {
        switch value {
        case let .integer(number)?: Double(number)
        case let .unsignedInteger(number)?: Double(number)
        case let .number(number)?: number.isFinite ? number : nil
        default: nil
        }
    }

    private static func percent(_ value: JSONValue?) -> Double? {
        number(value).map { min(max($0, 0), 100) }
    }
}
