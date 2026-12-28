import SwiftUI

/// The part above the apps that keeps SotaHub itself up to date. It is only there when there is something to do.
struct OwnSection: View {
    let own: OwnModel

    var body: some View {
        switch own.step {
        case .signingIn:
            row("Waiting for GitHub", "Approve SotaHub in your browser. It continues here by itself.") {
                Button("Cancel") { own.cancel() }
            }
        case .loading(let release):
            Section {
                LabeledContent("Downloading SotaHub \(release.version.text)") { Button("Cancel") { own.cancel() } }
                DownloadProgress(bytes: own.bytes, size: release.size)
            }
        case .restarting(let release):
            row("SotaHub \(release.version) is ready", "SotaHub restarts as soon as your other apps are done.") { ProgressView().controlSize(.small) }
        case .removing:
            row("Removing SotaHub", "SotaHub quits when it is done.") { ProgressView().controlSize(.small) }
        case .idle:
            if let error = own.error { Section { ProblemLabel(problem: error) } }
            if let release = own.ready {
                row("SotaHub \(release.version) is ready", "You have \(own.version). SotaHub restarts to update.") {
                    Button("Update SotaHub") { own.updateItself() }.buttonStyle(.borderedProminent)
                }
            }
        }
    }

    private func row(_ title: String, _ text: String, @ViewBuilder buttons: () -> some View) -> some View {
        Section {
            LabeledContent {
                HStack { buttons() }
            } label: {
                Text(title).fontWeight(.semibold)
                Text(text)
            }
        }
    }
}

/// SotaHub > Settings.
struct SettingsView: View {
    let own: OwnModel
    @State private var asksToRemove = false
    @State private var asksForKey = false

    var body: some View {
        Form {
            LabeledContent {
                if own.isSignedIn {
                    Button("Sign Out") { Task {
                        await own.signOut()
                        await own.reloadApps()
                    } }
                } else {
                    Button("Sign In to GitHub") { if own.hasKey { own.signIn() } else { asksForKey = true } }.disabled(own.step != .idle)
                }
            } label: {
                Text("GitHub")
                Text(own.isSignedIn ? "Signed in. SotaHub also shows private apps." : "Only sota needs this, for private apps. All public apps and new versions of SotaHub come without signing in.")
            }
            Section {
                LabeledContent {
                    if own.step == .removing {
                        ProgressView().controlSize(.small)
                    } else {
                        Button("Remove SotaHub…", role: .destructive) { asksToRemove = true }.disabled(own.step != .idle)
                    }
                } label: {
                    Text("Remove from this Mac")
                    Text("Leaves nothing of SotaHub behind. Dragging it to the Trash would leave its settings.")
                }
                if let error = own.error { ProblemLabel(problem: error) }
            }
        }
        .sheet(isPresented: $asksForKey) { KeySheet(own: own) }
        .sheet(isPresented: $asksToRemove) { RemovalSheet(own: own) }
        .formStyle(.grouped)
        .frame(width: 460)
        .fixedSize(horizontal: false, vertical: true)
    }
}

/// Asks what to remove. Only SotaHub is chosen at first, so that a quick click can't take the apps along.
private struct RemovalSheet: View {
    let own: OwnModel
    @Environment(\.dismiss) private var dismiss
    @State private var apps: [AppBundle]?
    @State private var takesApps = false

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Remove SotaHub?").font(.headline)
            if let apps, !apps.isEmpty {
                Picker("What to remove", selection: $takesApps) {
                    Text("Only SotaHub").tag(false)
                    Text("SotaHub and its apps").tag(true)
                }
                .pickerStyle(.radioGroup)
                .labelsHidden()
            }
            Text("Removes SotaHub, its settings and your GitHub sign-in. " + (takesApps
                ? "The apps you installed through SotaHub go to the Trash: \(names). Things you made with them stay."
                : "Your apps stay and keep working."))
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Remove", role: .destructive) {
                    own.remove(with: takesApps ? apps ?? [] : [])
                    dismiss()
                }
                .disabled(apps == nil)
            }
        }
        .padding(20)
        .frame(width: 400)
        .task { apps = await own.installedApps() }
    }

    private var names: String { (apps ?? []).map(\.name).formatted(.list(type: .and)) }
}

/// Asks for the key of the GitHub App, once per Mac.
private struct KeySheet: View {
    let own: OwnModel
    @Environment(\.dismiss) private var dismiss
    @State private var key = ""

    private var plainKey: String { key.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Sign in to see private apps").font(.headline)
            Text("Paste the client secret of the GitHub App “SotaHub by sota”. SotaHub keeps it in this Mac's keychain.")
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            SecureField("Key", text: $key)
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Continue") {
                    own.signIn(key: plainKey)
                    dismiss()
                }
                .keyboardShortcut(.defaultAction)
                .disabled(plainKey.isEmpty)
            }
        }
        .padding(20)
        .frame(width: 400)
    }
}
