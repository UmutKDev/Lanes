import AppKit
import LanesCore
import SwiftUI

/// Whether everything Lanes depends on is in place, at a glance. It shows
/// nothing about sign-ins: knowing that would mean looking at login data.
struct HealthPage: View {
    @Environment(AppModel.self) private var model
    @Environment(NavigationModel.self) private var navigation
    @State private var permission: AppleEvents.Permission?
    @State private var claudeCommand: String?
    @State private var lookedForClaudeCommand = false
    @State private var orphans: [URL] = []
    @State private var signatures: [ProfileID: CloneSignatureSummary] = [:]
    @State private var checkingSignatures = false
    /// Bumped after "Yeniden Al", since the link default is not observable.
    @State private var linkHandlerRefresh = 0
    /// Claude's own multi-account flag, read from a running Claude's
    /// helpers. nil while no Claude runs.
    @State private var multiAccountStatus: String?
    @AppStorage(Preferences.Key.protectsWorktrees) private var protectsWorktrees = true

    /// Reveals an orphan folder without creating it. If it is gone (deleted
    /// in Finder since the page opened), beeps and rescans the list.
    private func revealOrphan(_ folder: URL) {
        if FileManager.default.fileExists(atPath: folder.path) {
            NSWorkspace.shared.activateFileViewerSelecting([folder])
        } else {
            NSSound.beep()
            orphans = model.orphanProfileFolders()
        }
    }

    var body: some View {
        Form {
            summarySection

            Section {
                if let claude = model.claude {
                    HealthRow(state: .good, title: String(localized: "Claude \(claude.version ?? "?")")) {
                        DSPathText(url: claude.url)
                    } accessory: {
                        DSRevealButton(url: claude.url)
                    }
                } else {
                    HealthRow(state: .problem, title: String(localized: "Claude bulunamadı")) {
                        Text("Claude'u Uygulamalar klasörüne kur.")
                    }
                }
                linkHandlerRow
                permissionRow
                worktreeRow
                if multiAccountStatus == "supported" {
                    HealthRow(state: .info, title: String(localized: "Claude birden çok hesabı kendisi açabiliyor")) {
                        Text("Claude'un kendi çoklu hesap desteği bu Mac'te açıldı. Lanes'i kullanmaya devam edebilirsin. İstersen Claude'un kendi yolunu da deneyebilirsin.")
                    }
                }
            } header: {
                Text("Claude")
            }

            Section("Açık hesaplar") {
                let open = model.instances.filter { $0.profileID != nil }
                if open.isEmpty {
                    Text("Şu an açık hesap yok.")
                        .foregroundStyle(.secondary)
                }
                ForEach(open, id: \.pid) { instance in
                    if let id = instance.profileID, let profile = model.profile(withID: id) {
                        accountRow(profile)
                    }
                }
                ForEach(model.strayClones, id: \.pid) { instance in
                    HealthRow(state: .problem, title: String(localized: "\(URL(fileURLWithPath: instance.applicationBundlePath).deletingPathExtension().lastPathComponent) Lanes dışından açıldı")) {
                        Text("Hesabın klasörü olmadan, Claude uygulamasının verileriyle çalışıyor.")
                    } accessory: {
                        Button("Kapat") { model.quitStrayClone(instance) }
                            .controlSize(.small)
                            .fixedSize()
                    }
                }
                let outside = model.instances.filter { $0.profileID == nil && !$0.isStrayClone }
                if !outside.isEmpty {
                    HealthRow(state: .warning, title: String(localized: "Lanes'in tanımadığı \(outside.count) Claude açık")) {
                        Text("Claude uygulamasının verilerini kullanıyor olabilir.")
                    }
                }
            }

            cloneSection

            duplicateAccountsSection

            Section("Claude Code") {
                if !lookedForClaudeCommand {
                    HealthRow(state: .loading, title: String(localized: "claude komutu aranıyor…")) {
                        EmptyView()
                    }
                } else if let claudeCommand {
                    HealthRow(state: .good, title: String(localized: "claude komutu kurulu")) {
                        DSPathText(url: URL(fileURLWithPath: claudeCommand))
                    }
                } else {
                    HealthRow(state: .warning, title: String(localized: "claude komutu bulunamadı")) {
                        Text("\"Claude Code'u Terminalde Aç\" için gerekli.")
                    } accessory: {
                        setupButton
                    }
                }
            }

            Section("Lanes klasörleri") {
                if orphans.isEmpty {
                    HealthRow(state: .good, title: String(localized: "Sahipsiz hesap klasörü yok")) {
                        EmptyView()
                    }
                } else {
                    HealthRow(state: .warning, title: String(localized: "\(orphans.count) klasör hiçbir hesaba ait değil")) {
                        Text("Genellikle kaldırılmış hesaplardan kalır ve giriş bilgileri içerebilir. Lanes bunları silmez.")
                    }
                    ForEach(orphans, id: \.self) { folder in
                        HStack(spacing: DS.Space.s) {
                            Text(verbatim: folder.lastPathComponent)
                                .font(DS.Typography.path)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                                .truncationMode(.middle)
                                .textSelection(.enabled)
                                .help(folder.path)
                                .frame(maxWidth: .infinity, alignment: .leading)
                            // Not DSRevealButton: that creates a missing
                            // folder first, which would bring back an orphan
                            // the user just deleted in Finder.
                            DSIconButton("Finder'da Göster", systemImage: "folder") {
                                revealOrphan(folder)
                            }
                        }
                        // Lines up with the titles of the rows above.
                        .padding(.leading, HealthRowMetrics.titleInset)
                    }
                }
            }
        }
        .systemForm()
        .toolbar {
            if !cloneProfiles.isEmpty {
                ToolbarItem(placement: .primaryAction) {
                    Button {
                        let profiles = cloneProfiles
                        Task { await checkSignatures(profiles) }
                    } label: {
                        Label {
                            Text("İmzaları Denetle")
                        } icon: {
                            Image(systemName: "arrow.clockwise")
                                .symbolEffect(.rotate, isActive: checkingSignatures)
                        }
                    }
                    .help("İmzaları Denetle")
                    .disabled(checkingSignatures)
                }
            }
        }
        .task {
            model.refreshInstances()
            orphans = model.orphanProfileFolders()
            model.refreshCloneStatuses()
            permission = await AppleEvents.reopenPermission(bundleIdentifier: ClaudeInstallation.bundleIdentifier)
            claudeCommand = await ClaudeCommandLocator.find()
            lookedForClaudeCommand = true
            multiAccountStatus = DesktopFeatureProbe.multiAccountStatus(of: model.instances.map(\.pid))
        }
    }

    // MARK: Summary

    /// One line on top: everything fine, or how many checks need a look.
    /// The symbol keeps one slot and the count changes in place.
    private var summarySection: some View {
        let failing = failingChecks
        let status: DSStatus = failing.contains(.error) ? .error : (failing.isEmpty ? .ok : .warning)
        let isChecking = permission == nil || !lookedForClaudeCommand
        return Section {
            HStack(spacing: DS.Space.m) {
                ZStack {
                    Image(systemName: DSStatus.ok.symbol).hidden()
                    Image(systemName: DSStatus.warning.symbol).hidden()
                    Image(systemName: DSStatus.error.symbol).hidden()
                    Image(systemName: status.symbol)
                        .symbolRenderingMode(.hierarchical)
                        .foregroundStyle(status.tint)
                        .contentTransition(.symbolEffect(.replace))
                }
                .font(.largeTitle)
                .accessibilityHidden(true)
                Group {
                    if failing.isEmpty {
                        Text("Her şey yolunda")
                    } else {
                        Text("\(failing.count) sorun")
                    }
                }
                .font(DS.Typography.heroTitle)
                .monospacedDigit()
                .contentTransition(.numericText())
                .lineLimit(1)
                .truncationMode(.tail)
                .frame(maxWidth: .infinity, alignment: .leading)
                ProgressView()
                    .controlSize(.small)
                    .opacity(isChecking ? 1 : 0)
                    .accessibilityHidden(!isChecking)
            }
            .padding(.vertical, DS.Space.xs)
            .animation(DS.Motion.standard, value: failing.count)
            .animation(DS.Motion.standard, value: status)
        }
    }

    /// The checks on this page that are not fine, by how serious they are.
    /// Mirrors the rows below, so the count matches what the page shows.
    private var failingChecks: [DSStatus] {
        var failing: [DSStatus] = []
        if model.claude == nil {
            failing.append(.error)
        }
        let handlerStatus = linkHandlerStatus
        if handlerStatus != .ok {
            failing.append(handlerStatus)
        }
        if permission == .denied {
            failing.append(.error)
        }
        for instance in model.instances {
            guard let id = instance.profileID, let profile = model.profile(withID: id), !profile.isDefault,
                  let result = model.separationResults[id], !result.usesOwnFolder
            else { continue }
            failing.append(.error)
        }
        failing += model.strayClones.map { _ in DSStatus.error }
        if model.instances.contains(where: { $0.profileID == nil && !$0.isStrayClone }) {
            failing.append(.warning)
        }
        if lookedForClaudeCommand, claudeCommand == nil {
            failing.append(.warning)
        }
        if !orphans.isEmpty {
            failing.append(.warning)
        }
        if !model.legacyClones.isEmpty {
            failing.append(.warning)
        }
        failing += model.duplicateAccountGroups.map { _ in DSStatus.warning }
        if !protectsWorktrees, model.library.profiles.count > 1 {
            failing.append(.warning)
        }
        return failing
    }

    /// The same decision as `linkHandlerRow`, as a status only.
    private var linkHandlerStatus: DSStatus {
        if model.isLinkRoutingOn, !LinkHandlerRegistry.lanesIsHandler {
            return .warning
        }
        let handler = LinkHandlerRegistry.currentHandler()
        if let handler, let claude = model.claude, handler.standardizedFileURL == claude.url.standardizedFileURL {
            return .ok
        }
        if LinkHandlerRegistry.lanesIsHandler {
            return model.isLinkRoutingOn ? .ok : .warning
        }
        return .warning
    }

    // MARK: Duplicate accounts

    /// Only shown when two Lanes accounts are signed in to one claude.ai
    /// account: they share limits, and links can't tell them apart.
    @ViewBuilder
    private var duplicateAccountsSection: some View {
        let groups = model.duplicateAccountGroups
        if !groups.isEmpty {
            Section("Aynı hesap") {
                ForEach(groups, id: \.first?.id) { group in
                    let names = group.map(\.name).formatted(.list(type: .and))
                    HealthRow(state: .warning, title: String(localized: "\(names) aynı Claude hesabında")) {
                        Text("Bu hesaplar aynı limitleri kullanıyor. Birinden çıkış yapıp başka bir hesapla giriş yapabilirsin.")
                    }
                }
            }
        }
    }

    // MARK: Clones

    private var cloneProfiles: [Profile] {
        model.library.profiles.filter(CloneCheck.usesClone)
    }

    @ViewBuilder
    private var cloneSection: some View {
        let profiles = cloneProfiles
        let legacyClones = model.legacyClones
        if !profiles.isEmpty || !legacyClones.isEmpty {
            Section {
                ForEach(profiles) { profile in
                    VStack(alignment: .leading, spacing: DS.Space.xs) {
                        DSAccountLabel(profile: profile)
                            .font(DS.Typography.rowTitle)
                        CloneStatusRow(profile: profile)
                        if let signature = signatures[profile.id] {
                            Text(signature.summary)
                                .font(DS.Typography.caption)
                                .foregroundStyle(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                                .padding(.leading, HealthRowMetrics.titleInset)
                                .transition(.opacity)
                        }
                    }
                    .animation(DS.Motion.standard, value: signatures[profile.id])
                }
                if !legacyClones.isEmpty {
                    HealthRow(state: .warning, title: String(localized: "Eski sürümlerden kalan \(legacyClones.count) Claude kopyası")) {
                        Text("~/Applications/Lanes Profiles içinde. Spotlight'tan açılırsa Claude uygulamasının verileriyle çalışır.")
                    } accessory: {
                        Button("Çöp Sepeti'ne Taşı") { model.trashLegacyClones() }
                            .controlSize(.small)
                            .fixedSize()
                    }
                }
            } header: {
                Text("Klonlar")
            } footer: {
                if !profiles.isEmpty {
                    Text("Özel simge yüzünden klonlar sıkı imza denetiminden geçmez; bu beklenir.")
                }
            }
        }
    }

    private func checkSignatures(_ profiles: [Profile]) async {
        checkingSignatures = true
        defer { checkingSignatures = false }
        for profile in profiles {
            guard let bundle = model.cloneURLIfPresent(for: profile) else {
                signatures[profile.id] = nil
                continue
            }
            var summary = await CloneSignatureSummary.check(bundle)
            summary.signedHere = CloneRecord.read(from: model.paths.cloneRecordFile(for: profile.id))?.hiddenFromDock == true
            signatures[profile.id] = summary
        }
    }

    // MARK: Rows

    @ViewBuilder
    private var linkHandlerRow: some View {
        let _ = linkHandlerRefresh
        let handler = LinkHandlerRegistry.currentHandler()
        // Claude may take the default back while routing is on. Lanes does
        // not fight it, but says so and offers to take it again.
        if model.isLinkRoutingOn, !LinkHandlerRegistry.lanesIsHandler {
            HealthRow(state: .warning, title: String(localized: "Yönlendirme açık ama claude:// bağlantılarını Lanes açmıyor")) {
                Text("Bağlantılar hesaplara yönlendirilmiyor.")
            } accessory: {
                Button("Yeniden Al") {
                    Task {
                        await model.takeLinks()
                        linkHandlerRefresh += 1
                    }
                }
            }
        } else if let handler, let claude = model.claude, handler.standardizedFileURL == claude.url.standardizedFileURL {
            HealthRow(state: .good, title: String(localized: "claude:// bağlantılarını Claude açıyor")) {
                EmptyView()
            }
        } else if LinkHandlerRegistry.lanesIsHandler, model.isLinkRoutingOn {
            HealthRow(state: .good, title: String(localized: "claude:// bağlantılarını Lanes yönlendiriyor")) {
                Text("Giriş bağlantıları yönlendirilmez.")
            }
        } else if LinkHandlerRegistry.lanesIsHandler {
            HealthRow(state: .warning, title: String(localized: "claude:// bağlantılarını Lanes açıyor")) {
                Text("Yönlendirme kapalı. Lanes açılışta bu görevi Claude'a geri verir.")
            }
        } else {
            HealthRow(state: .warning, title: String(localized: "claude:// bağlantılarını açan: \(handler?.deletingPathExtension().lastPathComponent ?? String(localized: "yok"))")) {
                Text("Girişlerin çalışması için bu bağlantıları Claude'un açması gerekir.")
            }
        }
    }

    /// Claude removes Code tab worktrees it thinks are stale after a day,
    /// also ones another account is using (anthropics/claude-code#104732).
    @ViewBuilder
    private var worktreeRow: some View {
        let toggle = Toggle(String(localized: "Worktree koruması"), isOn: $protectsWorktrees)
            .labelsHidden()
            .toggleStyle(.switch)
            .controlSize(.small)
        if protectsWorktrees {
            HealthRow(state: .good, title: String(localized: "Worktree koruması açık")) {
                Text("Lanes bir hesabı açmadan önce Claude'un worktree temizliğini bir yıla çıkarır. Böylece bir hesap ötekinin worktree'sini silmez.")
            } accessory: { toggle }
        } else {
            HealthRow(state: model.library.profiles.count > 1 ? .warning : .info, title: String(localized: "Worktree koruması kapalı")) {
                Text("İki hesap aynı depoda worktree kullanırsa biri ötekinin bir gün dokunulmamış worktree'sini kaydedilmemiş değişiklikleriyle birlikte silebilir.")
            } accessory: { toggle }
        }
    }

    @ViewBuilder
    private var permissionRow: some View {
        switch permission {
        case nil:
            HealthRow(state: .loading, title: String(localized: "Otomasyon izni denetleniyor…")) {
                EmptyView()
            }
        case .granted?:
            HealthRow(state: .good, title: String(localized: "Otomasyon izni verilmiş")) {
                Text("Lanes açık bir hesabın penceresini öne getirebilir.")
            }
        case .denied?:
            HealthRow(state: .problem, title: String(localized: "Otomasyon izni kapalı")) {
                Text("Açık hesaplar öne getirilemeyebilir. Sistem Ayarları > Gizlilik ve Güvenlik > Otomasyon > Lanes altında Claude'u aç.")
            }
        case .notAskedYet?:
            HealthRow(state: .info, title: String(localized: "Otomasyon izni henüz sorulmadı")) {
                Text("macOS bunu ilk gerektiğinde sorar.")
            } accessory: {
                setupButton
            }
        case .claudeNotRunning?:
            HealthRow(state: .info, title: String(localized: "Otomasyon izni denetlenemedi")) {
                Text("Yalnız bir Claude açıkken denetlenebilir.")
            }
        case let .unknown(code)?:
            HealthRow(state: .info, title: String(localized: "Otomasyon izni bilinmiyor (\(code))")) {
                EmptyView()
            }
        }
    }

    /// Leads from a check to the page that can fix it.
    private var setupButton: some View {
        Button("Kurulum'a Git") {
            navigation.navigate(to: .setup)
        }
        .controlSize(.small)
        .fixedSize()
    }

    /// The folder appears with "~" and its ID cut short, so a narrow window
    /// wraps it between folders, never inside an ID. The tooltip has it whole.
    @ViewBuilder
    private func accountRow(_ profile: Profile) -> some View {
        let folder = model.paths.effectiveDesktopDataDirectory(for: profile)
        let shown = folder.path.shortPath
        if profile.isDefault {
            HealthRow(state: .good, title: profile.name) {
                Text("Claude'un kendi klasörü: \(shown)")
                    .help(folder.path)
            }
        } else if let result = model.separationResults[profile.id], !result.usesOwnFolder {
            HealthRow(state: .problem, title: profile.name) {
                Text("Kendi klasörüne yazmadı, Claude uygulamasının verilerini kullanıyor olabilir.")
            }
        } else if model.separationResults[profile.id]?.usesOwnFolder == true {
            HealthRow(state: .good, title: profile.name) {
                Text("Kendi klasörünü kullanıyor: \(shown)")
                    .help(folder.path)
            }
        } else {
            HealthRow(state: .info, title: profile.name) {
                // The sentence first and the folder on its own line, so the
                // shortened path never reads as part of the sentence.
                VStack(alignment: .leading, spacing: DS.Space.xxs) {
                    Text("Klasör ayrılığı denetlenmedi.")
                    Text(verbatim: shown)
                        .font(DS.Typography.path)
                        .textSelection(.enabled)
                        .help(folder.path)
                }
            }
        }
    }
}

private enum HealthRowMetrics {
    /// Where a row's title starts: past the status icon and its gap.
    static let titleInset: CGFloat = DS.Metrics.statusIcon + DS.Space.m
}

/// A check: fixed status icon column, title, caption detail, and an optional
/// trailing action. Built like `DSStatusRow`, plus a spoken state on the icon.
/// Loading uses the same geometry, so a finished check does not move.
private struct HealthRow<Detail: View, Accessory: View>: View {
    enum Status {
        case good, info, warning, problem, loading
    }

    let state: Status
    let title: String
    private let detail: Detail
    private let accessory: Accessory

    init(
        state: Status,
        title: String,
        @ViewBuilder detail: () -> Detail,
        @ViewBuilder accessory: () -> Accessory
    ) {
        self.state = state
        self.title = title
        self.detail = detail()
        self.accessory = accessory()
    }

    var body: some View {
        HStack(alignment: .top, spacing: DS.Space.m) {
            DSStatusIcon(status: dsStatus)
                .accessibilityElement(children: .ignore)
                .accessibilityLabel(Text(accessibilityState))
                .accessibilityHidden(state == .loading)
            VStack(alignment: .leading, spacing: DS.Space.xxs) {
                Text(title)
                    .font(DS.Typography.rowTitle)
                    .foregroundStyle(state == .loading ? HierarchicalShapeStyle.secondary : HierarchicalShapeStyle.primary)
                    .lineLimit(2)
                    .truncationMode(.tail)
                detail
                    .font(DS.Typography.caption)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            accessory
        }
        .animation(DS.Motion.standard, value: state)
    }

    private var dsStatus: DSStatus {
        switch state {
        case .good: return .ok
        case .info: return .info
        case .warning: return .warning
        case .problem: return .error
        case .loading: return .loading
        }
    }

    private var accessibilityState: String {
        switch state {
        case .good: return String(localized: "Yolunda")
        case .info: return String(localized: "Bilgi")
        case .warning: return String(localized: "Uyarı")
        case .problem: return String(localized: "Sorun")
        case .loading: return title
        }
    }
}

extension HealthRow where Accessory == EmptyView {
    init(state: Status, title: String, @ViewBuilder detail: () -> Detail) {
        self.init(state: state, title: title, detail: detail, accessory: { EmptyView() })
    }
}

private extension String {
    var abbreviatingHome: String {
        (self as NSString).abbreviatingWithTildeInPath
    }

    /// "~" for the home folder, and every folder named by a UUID cut to its
    /// first block ("1A2B3C4D…").
    var shortPath: String {
        abbreviatingHome
            .split(separator: "/", omittingEmptySubsequences: false)
            .map { part -> String in
                let name = String(part)
                guard UUID(uuidString: name) != nil, let head = name.split(separator: "-").first else { return name }
                return "\(head)…"
            }
            .joined(separator: "/")
    }
}

// MARK: - Form layout shared by the system pages

extension View {
    /// Grouped Form for Health, Maintenance and Privacy: `dsForm()`, with
    /// side margins that keep the sections at `DS.Metrics.readableWidth`,
    /// centred, when the window is wide.
    func systemForm() -> some View {
        modifier(SystemFormLayout())
    }
}

struct SystemFormLayout: ViewModifier {
    @State private var width: CGFloat = 0

    func body(content: Content) -> some View {
        content
            .dsForm()
            .contentMargins(.horizontal, sideMargin, for: .scrollContent)
            .onGeometryChange(for: CGFloat.self) { proxy in
                proxy.size.width
            } action: { newValue in
                width = newValue
            }
    }

    /// Nil (the Form's own inset) until the window is wide enough that the
    /// centred column needs a wider margin than that, so a narrow window
    /// never loses the default inset. Same rule as `LibraryFormLayout`.
    private var sideMargin: CGFloat? {
        let margin = ((width - DS.Metrics.readableWidth) / 2).rounded(.down)
        return margin > DS.Space.page ? margin : nil
    }
}

/// What macOS's own tools say about a clone's signature. Run in the
/// background, only when the user asks.
struct CloneSignatureSummary: Equatable {
    var valid: Bool
    var strict: Bool
    var gatekeeper: Bool
    /// The clone was signed again on this Mac to stay out of the Dock.
    var signedHere = false

    static func check(_ bundle: URL) async -> CloneSignatureSummary {
        async let deep = ShellRunner.run("/usr/bin/codesign", ["--verify", "--deep", bundle.path])
        async let strict = ShellRunner.run("/usr/bin/codesign", ["--verify", "--deep", "--strict", bundle.path])
        async let assess = ShellRunner.run("/usr/sbin/spctl", ["--assess", "--type", "execute", bundle.path])
        return await CloneSignatureSummary(valid: deep.status == 0, strict: strict.status == 0, gatekeeper: assess.status == 0)
    }

    var summary: String {
        if signedHere {
            return valid
                ? String(localized: "Bu Mac'te imzalandı, imza geçerli. Gatekeeper'ın kabul etmemesi beklenen bir durum.")
                : String(localized: "İmza geçersiz. Hesap kapalıyken \"Dock'ta gösterme\" ayarını kapat, hesabı bir kez açıp kapat, sonra ayarı yeniden aç.")
        }
        let signature = valid ? String(localized: "İmza geçerli") : String(localized: "İmza geçersiz")
        let gate = gatekeeper ? String(localized: "Gatekeeper kabul ediyor") : String(localized: "Gatekeeper kabul etmiyor")
        let strictText = strict ? String(localized: "sıkı denetim de geçti") : String(localized: "sıkı denetim simge yüzünden geçmedi (beklenen)")
        return "\(signature), \(gate), \(strictText)."
    }
}
