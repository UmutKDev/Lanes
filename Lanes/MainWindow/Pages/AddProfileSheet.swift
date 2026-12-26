import LanesCore
import SwiftUI

/// Adds an account. Signing in then happens in Claude's own window, which
/// Lanes opens with the new account's empty folder.
struct AddProfileSheet: View {
    @Environment(AppModel.self) private var model
    @Environment(NavigationModel.self) private var navigation
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var color: ProfileColor = .blue
    @State private var accountClass: AccountClass = .personal
    @State private var opensAfterAdding = true
    /// "Mevcut Claude klasörünü içe aktar" replaces the sheet's content,
    /// without animation; its sign-in is already in the folder.
    @State private var isImporting = false

    var body: some View {
        if isImporting {
            ImportClaudeFolderSheet()
        } else {
            addForm
        }
    }

    private var addForm: some View {
        Form {
            Section {
                // Label above a full-width field: a labelled field in a
                // grouped Form aligns its text and placeholder to the right.
                VStack(alignment: .leading, spacing: DS.Space.s) {
                    Text("Ad")
                    TextField("Ad", text: $name, prompt: Text("Örneğin İş ya da Müşteri A"))
                        .labelsHidden()
                        .textFieldStyle(.roundedBorder)
                }
                // Label above the swatches, as on the account page, so the
                // wrapping grid gets the full row width and stays aligned.
                VStack(alignment: .leading, spacing: DS.Space.s) {
                    Text("Renk")
                    ColorChooser(selection: $color)
                }
            } header: {
                // Hero preview of the new account's monogram, no background.
                MonogramView(profile: preview, size: DS.Monogram.hero)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, DS.Space.s)
            }
            Section {
                Picker("Hesap türü", selection: $accountClass) {
                    ForEach(AccountClass.allCases, id: \.self) { kind in
                        Label(kind.displayName, systemImage: kind.symbol).tag(kind)
                    }
                }
            }
            Section {
                Toggle("Ekledikten sonra bu hesabı aç", isOn: $opensAfterAdding)
            }
            Section("Yeni pencerede giriş") {
                // The return link of a Google or email link sign-in
                // reaches the main Claude, not the new window. Typing the
                // emailed code works in any window.
                SignInStep(number: 1, text: "Google ya da Apple yerine e-posta adresinle devam et.")
                SignInStep(number: 2, text: "E-postadaki bağlantıyı telefonunda aç. Bu Mac'te açarsan ana Claude penceresinde açılır.")
                SignInStep(number: 3, text: "Doğrulama kodunu yeni pencereye yaz.")
            }
            .help("Giriş Claude'un penceresinde yapılır, Lanes giriş bilgilerini görmez.")
            Section {
                Button("Mevcut Claude klasörünü içe aktar…") {
                    isImporting = true
                }
                .buttonStyle(.link)
            }
        }
        .formStyle(.grouped)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) {
                Button("Vazgeç", role: .cancel) {
                    dismiss()
                }
                .keyboardShortcut(.cancelAction)
            }
            ToolbarItem(placement: .confirmationAction) {
                Button("Hesap Ekle") {
                    add()
                }
                .keyboardShortcut(.defaultAction)
                .disabled(!canAdd)
            }
        }
        // Just tall enough for the content, so the buttons sit right below
        // the sign-in steps; the sheet still scrolls on a short screen.
        .frame(minWidth: 480, idealWidth: 520, minHeight: 400, idealHeight: 540)
        .presentationSizing(.fitted)
        .onAppear {
            color = nextFreeColor()
        }
    }

    private var canAdd: Bool {
        !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    private var preview: Profile {
        Profile(name: name.isEmpty ? "?" : name, color: color, accountClass: accountClass)
    }

    private func nextFreeColor() -> ProfileColor {
        let used = Set(model.library.profiles.map(\.color))
        return ProfileColor.allCases.first { !used.contains($0) } ?? .blue
    }

    private func add() {
        guard canAdd else { return }
        guard let profile = model.addProfile(name: name, color: color, mode: .signedClone, accountClass: accountClass) else { return }
        dismiss()
        navigation.navigate(to: .account(profile.id))
        if opensAfterAdding {
            model.open(profile)
        }
    }
}

private struct SignInStep: View {
    let number: Int
    let text: LocalizedStringKey

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: DS.Space.s) {
            Text("\(number).")
                .monospacedDigit()
                .foregroundStyle(.secondary)
            Text(text)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

struct ColorChooser: View {
    @Binding var selection: ProfileColor

    /// Fixed 28-pt cells, packed from the leading edge; wraps when narrow.
    private var columns: [GridItem] {
        [GridItem(.adaptive(minimum: DS.Metrics.iconButton, maximum: DS.Metrics.iconButton), spacing: DS.Space.xs + 2)]
    }

    var body: some View {
        LazyVGrid(columns: columns, alignment: .leading, spacing: DS.Space.xs + 2) {
            ForEach(ProfileColor.allCases, id: \.self) { color in
                Button {
                    selection = color
                } label: {
                    ZStack {
                        // The selection ring is drawn inside the cell, so it
                        // never touches a neighbour or gets clipped.
                        Circle()
                            .strokeBorder(Color.primary.opacity(0.7), lineWidth: 2)
                            .opacity(selection == color ? 1 : 0)
                        Circle()
                            .fill(color.swatch.gradient)
                            .frame(width: DS.Monogram.small, height: DS.Monogram.small)
                    }
                    .frame(width: DS.Metrics.iconButton, height: DS.Metrics.iconButton)
                    .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .help(color.displayName)
                .accessibilityLabel(Text(color.displayName))
                .accessibilityAddTraits(selection == color ? .isSelected : [])
            }
        }
        .animation(DS.Motion.hover, value: selection)
    }
}
