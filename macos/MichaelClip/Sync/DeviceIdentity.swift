import Foundation
#if os(watchOS)
import WatchKit
#endif
#if canImport(UIKit)
import UIKit
#endif

// MARK: - Device identity, mirrors com.crosspaste.utils.DesktopDeviceUtils

enum DeviceIdentity {
    static let appInstanceId: String = {
        if let existing = UserDefaults.standard.string(forKey: "mc.appInstanceId") {
            return existing
        }
        // Mirrors DesktopDeviceUtils.createAppInstanceId(): an upper-cased UUID.
        let id = UUID().uuidString.uppercased()
        UserDefaults.standard.set(id, forKey: "mc.appInstanceId")
        return id
    }()

    static var deviceId: String {
        if let existing = UserDefaults.standard.string(forKey: "mc.deviceId") {
            return existing
        }
        let id = UUID().uuidString
        UserDefaults.standard.set(id, forKey: "mc.deviceId")
        return id
    }

    static var deviceName: String {
        #if os(macOS)
        return Host.current().localizedName ?? "Mac"
        #elseif os(watchOS)
        return WKInterfaceDevice.current().name
        #else
        return UIDevice.current.name
        #endif
    }
}

