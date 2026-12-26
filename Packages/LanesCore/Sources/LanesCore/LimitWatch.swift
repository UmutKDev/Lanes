import Foundation

/// Limit Nöbeti: the user marks an account as limited until a time they
/// choose, and Lanes reminds them when it is usable again. Nothing is read
/// from Claude; the times are the user's own.
///
/// Lanes never moves work, links or sessions to another account because an
/// account reached its limit. Anthropic's terms forbid getting around usage
/// limits, and other multi-account tools refuse the same for that reason.
public enum LimitWatch {
    /// Ready-made rest lengths, in hours, for the menus.
    public static let presetHours = [1, 3, 5, 24]

    /// The rest end for a preset, rounded up to the next whole minute.
    public static func until(hours: Int, from now: Date) -> Date {
        let end = now.addingTimeInterval(TimeInterval(hours) * 3600)
        return Date(timeIntervalSinceReferenceDate: (end.timeIntervalSinceReferenceDate / 60).rounded(.up) * 60)
    }
}
