import SwiftUI

// MARK: - watchOS companion host
// A watchOS app must be embedded in an iOS app, so this target exists only to
// carry the watch bundle. It is never shown to the user.

@main
struct MichaelClipWatchHostApp: App {
    var body: some Scene {
        WindowGroup {
            ContentView()
        }
    }
}

struct ContentView: View {
    var body: some View {
        VStack {
            Image(systemName: "applewatch")
                .font(.system(size: 48))
            Text("MichaelClip")
                .font(.title2)
            Text("Run the MichaelClip app on Apple Watch.")
                .font(.subheadline)
                .foregroundStyle(.secondary)
        }
        .padding()
    }
}

