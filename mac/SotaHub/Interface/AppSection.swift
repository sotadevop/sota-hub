import AppKit
import SwiftUI

/// One app: what it is, the button that installs, updates or opens it, and which version to have.
struct AppSection: View {
    @Bindable var model: AppModel
    @State private var asksToUninstall = false

    private var app: HubApp { model.app }

    var body: some View {
        Section {
            HStack(spacing: 14) {
                icon
                VStack(alignment: .leading, spacing: 2) {
                    Text(app.name).font(.title3.weight(.semibold))
                    if !app.summary.isEmpty { Text(app.summary).foregroundStyle(.secondary) }
                    Text(model.status)
                }
                .accessibilityElement(children: .combine)
                Spacer(minLength: 8)
                buttons
            }
            .padding(.vertical, 4)

            if let download = model.download { DownloadProgress(bytes: download.bytes, size: download.release.size) }
            if let error = model.error { ProblemLabel(problem: error) }

            Picker("Version", selection: $model.choice) {
                Text(newest("Newest stable", app.newestStable)).tag(VersionChoice.newestStable)
                Text(newest("Newest beta", app.newestBeta)).tag(VersionChoice.newestBeta)
                Divider()
                ForEach(app.releases, id: \.version.text) { release in
                    Text("Stay on \(release.version)" + (release.isPrerelease ? " (beta)" : ""))
                        .tag(VersionChoice.stay(release.version.text))
                }
                if case .stay(let version) = model.choice, app.release(version) == nil {
                    Text("Stay on \(version) (no longer exists)").tag(model.choice)
                }
            }
            .disabled(model.isBusy)

            Toggle("Update by itself", isOn: $model.updatesByItself)
                .disabled(model.choice.isFixed)
        }
        .confirmationDialog("Uninstall \(app.name)?", isPresented: $asksToUninstall) {
            Button("Uninstall", role: .destructive) { model.uninstall() }
        } message: {
            Text("The app goes to the Trash. Things you made with it stay.")
        }
    }

    private var icon: some View {
        Group {
            if let picture = model.icon {
                Image(nsImage: picture).resizable().scaledToFill()
            } else {
                Image(systemName: "app").resizable().scaledToFit().padding(12).foregroundStyle(.secondary)
            }
        }
        .frame(width: 56, height: 56)
        .clipShape(.rect(cornerRadius: 13, style: .continuous))
        .accessibilityHidden(true)
    }

    @ViewBuilder private var buttons: some View {
        if model.installed != nil, model.next != .open, !model.isBusy {
            Button("Open") { model.open() }
        }
        if model.download != nil {
            Button("Cancel") { model.cancel() }
        } else {
            switch model.next {
            case .nothing: Button("Not Available") {}.disabled(true)
            case .install: action("Install").buttonStyle(.borderedProminent)
            case .update: action("Update").buttonStyle(.borderedProminent)
            case .goBack(let release): action("Go Back to \(release.version)")
            case .open: action("Open")
            }
        }
        Menu("More", systemImage: "ellipsis") {
            Link("Show on GitHub", destination: app.page)
            if let installed = model.installed {
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([installed.location]) }
                Divider()
                Button("Uninstall…", role: .destructive) { asksToUninstall = true }
                    .disabled(model.isBusy)
            }
        }
        .labelStyle(.iconOnly)
        .menuIndicator(.hidden)
        .fixedSize()
        .accessibilityLabel("More options for \(app.name)")
    }

    private func action(_ title: String) -> some View {
        Button(title) { model.act() }
            .disabled(model.isBusy)
            .accessibilityLabel("\(title) \(app.name)")
    }

    private func newest(_ title: String, _ release: AppRelease?) -> String {
        "\(title) (\(release?.version.text ?? "none right now"))"
    }
}

struct DownloadProgress: View {
    let bytes: Int64
    let size: Int64

    var body: some View {
        ProgressView(value: min(Double(bytes), Double(size)), total: Double(max(1, size))) {
            EmptyView()
        } currentValueLabel: {
            HStack {
                Text(bytes < size ? "Downloading" : "Installing")
                Spacer()
                Text("\(bytes.formatted(.byteCount(style: .file))) of \(size.formatted(.byteCount(style: .file)))").monospacedDigit()
            }
        }
        .accessibilityLabel("Download")
    }
}
