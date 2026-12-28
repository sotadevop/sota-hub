import SwiftUI

struct ContentView: View {
    @Bindable var hub: HubModel
    @FocusState private var isSearching: Bool

    var body: some View {
        Form {
            OwnSection(own: hub.own)
            if let problem = hub.problem {
                Section { ProblemLabel(problem: problem) }
            }
            ForEach(hub.shown) { AppSection(model: $0) }
        }
        .formStyle(.grouped)
        .overlay { placeholder }
        .navigationTitle("Apps")
        .searchable(text: $hub.search, prompt: "Search Apps")
        .searchFocused($isSearching)
        .background {
            Button("Find") { isSearching = true }.keyboardShortcut("f").hidden()
        }
        .toolbar {
            Button("Check for Updates", systemImage: "arrow.clockwise") { Task { await hub.refresh() } }
                .disabled(hub.isRefreshing)
                .help("Check for updates")
        }
    }

    @ViewBuilder private var placeholder: some View {
        if !hub.search.isEmpty, hub.shown.isEmpty {
            ContentUnavailableView.search(text: hub.search)
        } else if !hub.hasLoaded, hub.problem == nil {
            ProgressView()
        } else if hub.hasLoaded, hub.apps.isEmpty {
            ContentUnavailableView(
                "No Apps for the Mac Yet", systemImage: "square.grid.2x2",
                description: Text("An app appears here when a release on GitHub has a .dmg file."))
        }
    }
}

/// A problem in words, with the way out when macOS has one.
struct ProblemLabel: View {
    let problem: HubError

    var body: some View {
        LabeledContent {
            if let permission = problem.permission {
                Link("Open System Settings", destination: URL(string: "x-apple.systempreferences:com.apple.preference.security?\(permission.rawValue)")!)
                    .buttonStyle(.bordered)
            }
        } label: {
            Label(problem.message, systemImage: "exclamationmark.triangle.fill")
                .symbolRenderingMode(.multicolor)
        }
    }
}
