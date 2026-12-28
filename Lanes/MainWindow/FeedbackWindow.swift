import AppKit
import SwiftUI

/// The Sorun Bildir window: what went wrong, in the user's words, plus
/// everything Lanes saw around that time, saved as one report.
@MainActor
final class FeedbackWindowController: NSWindowController, NSWindowDelegate {
    init(model: AppModel) {
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 520, height: 460),
            styleMask: [.titled, .closable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = String(localized: "Sorun Bildir")
        window.isReleasedWhenClosed = false
        window.isExcludedFromWindowsMenu = true
        super.init(window: window)
        let root = FeedbackView(close: { [weak window] in window?.performClose(nil) })
            .environment(model)
        window.contentViewController = NSHostingController(rootView: root)
        window.setContentSize(NSSize(width: 520, height: 460))
        window.center()
        window.delegate = self
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    func windowWillClose(_ notification: Notification) {
        DockPresence.windowDidClose(window)
    }
}

struct FeedbackView: View {
    @Environment(AppModel.self) private var model
    let close: () -> Void
    @State private var description = ""
    @State private var minutes = 30
    @State private var isWorking = false
    @State private var savedFile: URL?
    @State private var didFinish = false

    var body: some View {
        VStack(alignment: .leading, spacing: DS.Space.m) {
            Text("Ne oldu?")
                .font(.headline)
            Text("Ne yaptığını, ne beklediğini ve ne olduğunu kendi cümlelerinle yaz. Kısa olması sorun değil; Lanes o sırada olanları kendisi ekliyor.")
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            TextEditor(text: $description)
                .font(.body)
                .frame(minHeight: 140)
                .overlay {
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .strokeBorder(Color(nsColor: .separatorColor))
                }
            Picker("Ne zaman oldu?", selection: $minutes) {
                Text("Az önce (son 10 dakika)").tag(10)
                Text("Son yarım saat").tag(30)
                Text("Son 2 saat").tag(120)
                Text("Bugün").tag(24 * 60)
            }
            Text("Rapora hesapların şu anki durumu, pencere ayarları, Lanes'in o süredeki günlüğü ve tanılama bilgisi eklenir. Hesap adları yerine numara yazılır, pencerelerin içi okunmaz. Rapor yalnız sen gönderirsen Mac'inden çıkar.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            if didFinish {
                Label {
                    savedFile == nil
                        ? Text("Rapor panoya kopyalandı, dosyaya yazılamadı.")
                        : Text("Rapor panoya kopyalandı ve Raporlar klasörüne kaydedildi.")
                } icon: {
                    Image(systemName: "checkmark.circle")
                }
                .foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
            HStack {
                Button("GitHub'da Bildir") {
                    if let url = ProblemReport.gitHubIssueURL(description: description, model: model) {
                        NSWorkspace.shared.open(url)
                    }
                }
                .disabled(description.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                .help("GitHub'da yeni bir sorun açar. Rapor dosyasını oraya sürükleyip bırakabilirsin.")
                Spacer()
                if let savedFile {
                    Button("Finder'da Göster") {
                        NSWorkspace.shared.activateFileViewerSelecting([savedFile])
                    }
                }
                Button("Raporu Hazırla") {
                    isWorking = true
                    Task {
                        let result = await ProblemReport.make(model: model, description: description, minutes: minutes)
                        savedFile = result.file
                        didFinish = true
                        isWorking = false
                    }
                }
                .keyboardShortcut(.defaultAction)
                .disabled(isWorking)
            }
        }
        .padding(DS.Space.l)
        .frame(minWidth: 460, minHeight: 420)
        .onAppear {
            // Marks the moment, so the report can be matched to the journal
            // even when the user writes little.
            Journal.note(.feedback, "Sorun Bildir opened")
        }
    }
}
