// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import SwiftUI

/// The UI test bundle's target application (Xcode needs one); the tests drive the Northwind Dashboard instead.
@main
struct HostApp: App {
    var body: some Scene {
        WindowGroup {
            Text("WPF NT UI test host")
        }
    }
}
