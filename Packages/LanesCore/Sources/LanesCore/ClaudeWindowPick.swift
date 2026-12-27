import Foundation

/// Which of a Claude's windows is its main window: the one single-window
/// mode, tab mode and scene layouts move. Claude also opens Settings, About
/// and other small or passing windows; those are left where they are.
///
/// The rules, in order:
/// 1. Only standard windows at least `minimumWidth` × `minimumHeight` count.
/// 2. The window picked last time stays picked while it still counts, so a
///    Settings window that takes the focus never takes its place.
/// 3. Otherwise the largest window that is not minimized, then the largest
///    minimized one. Claude's main window is its largest.
public enum ClaudeWindowPick {
    public struct Candidate: Equatable, Sendable {
        public var isStandard: Bool
        public var width: Double
        public var height: Double
        public var isMinimized: Bool
        /// Whether this is the window picked last time.
        public var wasPicked: Bool

        public init(isStandard: Bool, width: Double, height: Double, isMinimized: Bool, wasPicked: Bool = false) {
            self.isStandard = isStandard
            self.width = width
            self.height = height
            self.isMinimized = isMinimized
            self.wasPicked = wasPicked
        }
    }

    public static let minimumWidth: Double = 400
    public static let minimumHeight: Double = 300

    public static func counts(_ candidate: Candidate) -> Bool {
        candidate.isStandard && candidate.width >= minimumWidth && candidate.height >= minimumHeight
    }

    /// The index of the main window among `candidates`, or nil when none counts.
    public static func choose(_ candidates: [Candidate]) -> Int? {
        let counting = candidates.indices.filter { counts(candidates[$0]) }
        if let kept = counting.first(where: { candidates[$0].wasPicked }) {
            return kept
        }
        func area(_ index: Int) -> Double { candidates[index].width * candidates[index].height }
        let shown = counting.filter { !candidates[$0].isMinimized }
        if let largest = shown.max(by: { area($0) < area($1) }) {
            return largest
        }
        return counting.max(by: { area($0) < area($1) })
    }
}
