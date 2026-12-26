import Darwin
import LanesCore

/// Reads Claude's own multi-account flag from the command line of a
/// running Claude's helper processes. Only command lines are read.
enum DesktopFeatureProbe {
    static func multiAccountStatus(of pids: [pid_t]) -> String? {
        for pid in pids {
            var children = [pid_t](repeating: 0, count: 512)
            let result = children.withUnsafeMutableBytes { raw in
                proc_listchildpids(pid, raw.baseAddress, Int32(raw.count))
            }
            guard result > 0 else { continue }
            for child in children where child > 0 {
                if let arguments = ProcessInspector.arguments(of: child),
                   let status = DesktopFeatures.multiAccountStatus(in: arguments.arguments) {
                    return status
                }
            }
        }
        return nil
    }
}
