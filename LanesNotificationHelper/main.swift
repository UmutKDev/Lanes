import Foundation
import UserNotifications

// lanes-notification-permission: asks macOS, on behalf of a Lanes clone,
// whether the clone may show notifications.
//
// Claude never asks for notification permission itself, and macOS accepts
// notifications only from code whose signing identifier is the app's
// bundle identifier. A clone with "Ayrı bildirimler" on gets its own
// bundle identifier, so Lanes copies this tool into the clone's
// Contents/MacOS, signs it with the clone's identifier and runs it once.
// macOS then takes it for the clone, shows its permission prompt, and
// lists the clone under its own name in System Settings > Notifications.
//
// Usage: lanes-notification-permission request|status
// Prints one word: authorized, denied, notDetermined, provisional or
// error. Exits 0 when notifications may show, 1 otherwise.

func name(of status: UNAuthorizationStatus) -> String {
    switch status {
    case .authorized: return "authorized"
    case .denied: return "denied"
    case .notDetermined: return "notDetermined"
    case .provisional: return "provisional"
    case .ephemeral: return "ephemeral"
    @unknown default: return "unknown"
    }
}

let command = CommandLine.arguments.dropFirst().first ?? "request"
let center = UNUserNotificationCenter.current()
var finished = false
var allowed = false

func finish(_ word: String, _ ok: Bool) {
    print(word)
    allowed = ok
    finished = true
}

switch command {
case "status":
    center.getNotificationSettings { settings in
        let status = settings.authorizationStatus
        finish(name(of: status), status == .authorized || status == .provisional)
    }
default:
    center.requestAuthorization(options: [.alert, .sound, .badge]) { granted, error in
        if let error {
            FileHandle.standardError.write(Data("\(error)\n".utf8))
            finish("error", false)
        } else {
            finish(granted ? "authorized" : "denied", granted)
        }
    }
}

// The prompt waits for the user; give them two minutes.
let deadline = Date().addingTimeInterval(120)
while !finished && Date() < deadline {
    RunLoop.current.run(mode: .default, before: Date().addingTimeInterval(0.2))
}
if !finished { print("timeout") }
exit(allowed ? 0 : 1)
