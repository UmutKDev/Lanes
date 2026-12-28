import AppKit
import ApplicationServices
import LanesCore

/// The Accessibility permission, which tab mode needs to move and resize
/// Claude's windows. Lanes asks for it only when tab mode is turned on.
enum AccessibilityPermission {
    static var isGranted: Bool {
        AXIsProcessTrusted()
    }

    /// Shows macOS's own prompt, which leads to System Settings.
    static func request() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
    }

    static func openSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }
}

/// One window of another app, through the Accessibility API. Lanes uses it
/// only for the frame of the active account's Claude window: never its
/// contents, titles or text.
struct AccessibilityWindow {
    let element: AXUIElement

    /// All of the app's windows.
    static func all(of pid: pid_t) -> [AccessibilityWindow] {
        let app = AXUIElementCreateApplication(pid)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(app, kAXWindowsAttribute as CFString, &value) == .success,
              let windows = value as? [AXUIElement] else { return [] }
        return windows.map(AccessibilityWindow.init(element:))
    }

    /// Shows or hides the whole app, like Cmd-H. Unlike
    /// `NSRunningApplication.unhide()` it takes effect before it returns.
    @discardableResult
    static func setHidden(_ hidden: Bool, pid: pid_t) -> Bool {
        let app = AXUIElementCreateApplication(pid)
        return AXUIElementSetAttributeValue(app, kAXHiddenAttribute as CFString, hidden as CFBoolean) == .success
    }

    /// Whether the whole app is hidden, read straight from the app, or nil
    /// when the app does not say. `NSRunningApplication.isHidden` catches up
    /// only a moment later.
    static func isHidden(pid: pid_t) -> Bool? {
        let app = AXUIElementCreateApplication(pid)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(app, kAXHiddenAttribute as CFString, &value) == .success else { return nil }
        return value as? Bool
    }

    var subrole: String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXSubroleAttribute as CFString, &value) == .success else { return nil }
        return value as? String
    }

    /// Whether both stand for the same window.
    func isSame(as other: AccessibilityWindow) -> Bool {
        CFEqual(element, other.element)
    }

    /// Top-left origin, like every Accessibility frame.
    var frame: CGRect? {
        guard let position = pointValue(kAXPositionAttribute), let size = sizeValue(kAXSizeAttribute) else { return nil }
        return CGRect(origin: position, size: size)
    }

    var isFullScreen: Bool {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, "AXFullScreen" as CFString, &value) == .success else { return false }
        return (value as? Bool) ?? false
    }

    var isMinimized: Bool {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXMinimizedAttribute as CFString, &value) == .success else { return false }
        return (value as? Bool) ?? false
    }

    @discardableResult
    func setMinimized(_ minimized: Bool) -> Bool {
        AXUIElementSetAttributeValue(element, kAXMinimizedAttribute as CFString, minimized as CFBoolean) == .success
    }

    /// Size, then position, then size again: a window that can't grow past
    /// the screen edge at its old position fits once it has moved.
    @discardableResult
    func setFrame(_ frame: CGRect) -> Bool {
        var size = frame.size
        var origin = frame.origin
        guard let sizeValue = AXValueCreate(.cgSize, &size), let originValue = AXValueCreate(.cgPoint, &origin) else { return false }
        AXUIElementSetAttributeValue(element, kAXSizeAttribute as CFString, sizeValue)
        let moved = AXUIElementSetAttributeValue(element, kAXPositionAttribute as CFString, originValue)
        AXUIElementSetAttributeValue(element, kAXSizeAttribute as CFString, sizeValue)
        return moved == .success
    }

    private static func elementValue(_ element: AXUIElement, _ attribute: String) -> AXUIElement? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, attribute as CFString, &value) == .success,
              let value, CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
        return unsafeBitCast(value, to: AXUIElement.self)
    }

    private func axValue(_ attribute: String) -> AXValue? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, attribute as CFString, &value) == .success,
              let value, CFGetTypeID(value) == AXValueGetTypeID() else { return nil }
        return unsafeBitCast(value, to: AXValue.self)
    }

    private func pointValue(_ attribute: String) -> CGPoint? {
        guard let value = axValue(attribute) else { return nil }
        var point = CGPoint.zero
        return AXValueGetValue(value, .cgPoint, &point) ? point : nil
    }

    private func sizeValue(_ attribute: String) -> CGSize? {
        guard let value = axValue(attribute) else { return nil }
        var size = CGSize.zero
        return AXValueGetValue(value, .cgSize, &size) ? size : nil
    }
}

/// Calls back when a window moves, changes size or closes.
final class AccessibilityWindowObserver {
    private static let notifications = [kAXMovedNotification, kAXResizedNotification, kAXUIElementDestroyedNotification]
    let window: AccessibilityWindow
    private var observer: AXObserver?
    private let element: AXUIElement
    private let onChange: () -> Void

    init?(pid: pid_t, window: AccessibilityWindow, onChange: @escaping () -> Void) {
        self.window = window
        self.element = window.element
        self.onChange = onChange
        var created: AXObserver?
        let status = AXObserverCreate(pid, { _, _, _, refcon in
            guard let refcon else { return }
            let observer = Unmanaged<AccessibilityWindowObserver>.fromOpaque(refcon).takeUnretainedValue()
            observer.onChange()
        }, &created)
        guard status == .success, let created else { return nil }
        observer = created
        let refcon = Unmanaged.passUnretained(self).toOpaque()
        for notification in Self.notifications {
            AXObserverAddNotification(created, element, notification as CFString, refcon)
        }
        CFRunLoopAddSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(created), .defaultMode)
    }

    func stop() {
        guard let observer else { return }
        for notification in Self.notifications {
            AXObserverRemoveNotification(observer, element, notification as CFString)
        }
        CFRunLoopRemoveSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(observer), .defaultMode)
        self.observer = nil
    }

    deinit {
        stop()
    }
}

/// Each account's main Claude window, picked by `ClaudeWindowPick`: the
/// window Lanes moves. Settings, About and dialogs are never picked, and
/// a picked window stays picked while it is open, even when another of
/// Claude's windows takes the focus.
@MainActor
final class ClaudeMainWindows {
    static let shared = ClaudeMainWindows()
    private var picked: [pid_t: AccessibilityWindow] = [:]

    func window(of pid: pid_t) -> AccessibilityWindow? {
        guard NSRunningApplication(processIdentifier: pid) != nil else {
            picked[pid] = nil
            return nil
        }
        let windows = AccessibilityWindow.all(of: pid)
        let previous = picked[pid]
        let candidates = windows.map { window in
            let size = window.frame?.size ?? .zero
            return ClaudeWindowPick.Candidate(
                isStandard: window.subrole == kAXStandardWindowSubrole,
                width: Double(size.width),
                height: Double(size.height),
                isMinimized: window.isMinimized,
                wasPicked: previous.map(window.isSame(as:)) ?? false
            )
        }
        guard let index = ClaudeWindowPick.choose(candidates) else {
            picked[pid] = nil
            return nil
        }
        let window = windows[index]
        if previous.map(window.isSame(as:)) != true {
            Journal.note(.windows, "Picked an account's main window (\(windows.count) windows, PID \(pid))")
        }
        picked[pid] = window
        return window
    }
}

/// Hides accounts' Claudes for single-window mode, tab mode and focus
/// mode, and brings them back. A clone kept out of the Dock runs as an
/// accessory app, which macOS does not hide on request, so its windows go
/// to the Dock instead and come back from there.
@MainActor
final class AccountHider {
    static let shared = AccountHider()
    /// Accounts whose windows Lanes minimized because macOS would not hide them.
    private var minimizedPIDs: Set<pid_t> = []

    func wasMinimized(_ pid: pid_t) -> Bool {
        minimizedPIDs.contains(pid)
    }

    func hide(pid: pid_t) {
        guard let app = NSRunningApplication(processIdentifier: pid) else { return }
        if app.activationPolicy == .regular, app.hide() {
            Journal.note(.windows, "Hid PID \(pid)")
            return
        }
        if AccessibilityWindow.setHidden(true, pid: pid), AccessibilityWindow.isHidden(pid: pid) == true {
            Journal.note(.windows, "Hid PID \(pid) through Accessibility")
            return
        }
        guard AccessibilityPermission.isGranted else {
            Journal.note(.windows, "Could not hide PID \(pid): not hideable and no Accessibility permission")
            return
        }
        var minimized = false
        for window in AccessibilityWindow.all(of: pid) where !window.isMinimized && !window.isFullScreen {
            minimized = window.setMinimized(true) || minimized
        }
        if minimized {
            minimizedPIDs.insert(pid)
            Journal.note(.windows, "Put the windows of PID \(pid) in the Dock: it would not hide")
        }
    }

    /// Undoes `hide`. Synchronous where it can be, so it also works while
    /// Lanes quits.
    func show(pid: pid_t) {
        if !AccessibilityWindow.setHidden(false, pid: pid) {
            NSRunningApplication(processIdentifier: pid)?.unhide()
        }
        guard minimizedPIDs.remove(pid) != nil else { return }
        Journal.note(.windows, "Brought the windows of PID \(pid) back from the Dock")
        for window in AccessibilityWindow.all(of: pid) where window.isMinimized {
            window.setMinimized(false)
        }
    }

    /// Brings back only what Lanes minimized, leaving hidden apps hidden.
    func restoreMinimized(pid: pid_t) {
        guard minimizedPIDs.contains(pid) else { return }
        show(pid: pid)
    }

    /// Lanes is quitting: windows it minimized come back.
    func restoreAll() {
        for pid in minimizedPIDs {
            show(pid: pid)
        }
    }
}
