// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import UIKit
import XCTest

/// Drives the Northwind Dashboard's input test page (samples/NorthwindDashboard.Android/InputTestWindow.cs, launched
/// with `--test input`) with real input in the iOS Simulator: taps, the soft keyboard (keys, marked text), a tap
/// outside a text box, drag to scroll and a fling, pinch, the context menu and the clipboard, a combo box popup,
/// rotation, and the accessibility tree that VoiceOver reads. The page reports its state in its status text (an
/// accessibility element, identifier "status"). Each scenario writes PASS/FAIL/SKIP to results.txt and screenshots
/// to the folder in WPFNT_SHOTS (TEST_RUNNER_WPFNT_SHOTS for xcodebuild); a failed scenario also fails the test.
final class InputTests: XCTestCase {
    private let app = XCUIApplication(bundleIdentifier: "org.wpfnt.northwind")
    private let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
    private lazy var outDir: URL? = ProcessInfo.processInfo.environment["WPFNT_SHOTS"].map { URL(fileURLWithPath: $0) }

    override func setUpWithError() throws {
        continueAfterFailure = true
        if let dir = outDir {
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        }

        XCUIDevice.shared.orientation = .portrait
        // The keyboards as user defaults of the argument domain (the app's keyboard reads AppleKeyboards from its
        // defaults): English first, a Japanese (romaji) one for the marked-text scenario. The simulator's settings
        // cannot add a keyboard from the command line (the workflow tries its preference files too).
        app.launchArguments = ["--test", "input",
                               "-AppleKeyboards", "(\"en_US@sw=QWERTY;hw=Automatic\", \"ja_JP-Romaji@sw=QWERTY-Japanese;hw=Automatic\")",
                               "-AppleKeyboardsExpanded", "1"]
        app.launch()
    }

    // MARK: Helpers

    private func element(_ id: String) -> XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "identifier == %@", id)).firstMatch
    }

    private func labeled(_ label: String) -> XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "label == %@", label)).firstMatch
    }

    private var status: String {
        let e = element("status")
        return e.exists ? e.label : ""
    }

    /// Waits until the status contains the text.
    @discardableResult
    private func waitStatus(_ text: String, _ timeout: TimeInterval = 15) -> Bool {
        let end = Date().addingTimeInterval(timeout)
        repeat {
            if status.contains(text) {
                return true
            }

            // The runner's run loop keeps running while it waits (it provides the pasteboard data it wrote when the
            // app reads it).
            RunLoop.current.run(until: Date().addingTimeInterval(0.3))
        } while Date() < end
        return false
    }

    /// A value of the status ("scroll: 120" -> "120").
    private func statusValue(_ key: String) -> String? {
        for part in status.components(separatedBy: "; ") where part.hasPrefix(key + ": ") {
            return String(part.dropFirst(key.count + 2))
        }

        return nil
    }

    private func waitGone(_ e: XCUIElement, _ timeout: TimeInterval) -> Bool {
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: e)
        return XCTWaiter.wait(for: [expectation], timeout: timeout) == .completed
    }

    private var keyboard: XCUIElement { app.keyboards.firstMatch }

    private func record(_ name: String, _ ok: Bool?, _ detail: String) {
        let line = "\(ok == nil ? "SKIP" : ok! ? "PASS" : "FAIL") \(name) - \(detail)\n"
        print(line, terminator: "")
        if let dir = outDir, let data = line.data(using: .utf8) {
            let url = dir.appendingPathComponent("results.txt")
            if let handle = try? FileHandle(forWritingTo: url) {
                handle.seekToEndOfFile()
                handle.write(data)
                try? handle.close()
            } else {
                try? data.write(to: url)
            }
        }

        if ok == false {
            XCTFail("\(name): \(detail)")
        }
    }

    private func shot(_ name: String) {
        let png = XCUIScreen.main.screenshot().pngRepresentation
        let attachment = XCTAttachment(data: png, uniformTypeIdentifier: "public.png")
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
        if let dir = outDir {
            try? png.write(to: dir.appendingPathComponent("\(name).png"))
        }
    }

    private func save(_ name: String, _ text: String) {
        if let dir = outDir {
            try? text.write(to: dir.appendingPathComponent(name), atomically: true, encoding: .utf8)
        }
    }

    /// Types with the soft keyboard's keys (each key is tapped).
    private func typeKeys(_ text: String) -> Bool {
        for ch in text {
            let key = keyboard.keys[String(ch)]
            guard key.waitForExistence(timeout: 5) else {
                return false
            }

            key.tap()
        }

        return true
    }

    /// The "Allow Paste" alert iOS shows when an app reads what another app copied.
    private func allowPaste() {
        let allow = springboard.buttons["Allow Paste"]
        if allow.waitForExistence(timeout: 4) {
            allow.tap()
        }
    }

    private func longPressMenu(_ target: XCUIElement, _ dx: CGFloat) -> Bool {
        target.coordinate(withNormalizedOffset: CGVector(dx: dx, dy: 0.5)).press(forDuration: 1.2)
        return labeled("Paste").waitForExistence(timeout: 8) || labeled("Copy").exists
    }

    // MARK: The scenarios (one launch)

    func testInput() throws {
        let tap = element("tap")
        guard tap.waitForExistence(timeout: 180) else {
            save("hierarchy-launch.txt", app.debugDescription)
            shot("00-launch-failed")
            record("launch", false, "the input page did not appear")
            return
        }

        _ = waitStatus("Focus:", 30)
        let fullSize = statusValue("size") ?? ""
        shot("01-ready")
        save("hierarchy-ready.txt", app.debugDescription)

        // The accessibility tree that VoiceOver reads: elements, their kinds (traits) and values.
        // (The list's scroll viewer is a container: VoiceOver visits its rows, not the viewer itself.)
        let input = element("input"), second = element("second"), empty = element("empty")
        var missing: [String] = []
        for id in ["input", "second", "tap", "choice", "pinch", "empty", "status"] where !element(id).exists {
            missing.append(id)
        }

        record("accessibility-tree", missing.isEmpty, missing.isEmpty ? "every element found by its automation id" : "missing: \(missing)")
        record("accessibility-button", app.buttons["Tap me"].exists, "Tap me is a button: \(app.buttons["Tap me"].exists)")
        record("accessibility-text-value", input.label == "Input box" && (input.value as? String ?? "").contains("alpha beta gamma"),
               "label '\(input.label)', value '\(input.value as? String ?? "")'")
        record("accessibility-static-text", labeled("Row 1").exists, "Row 1 is an element: \(labeled("Row 1").exists)")

        // What VoiceOver reads and does beyond XCUITest's reach: the app calls its elements' text input (text, words,
        // places, selection), lines and scroll as VoiceOver does (AppDelegate.AccessibilityProbe). The selection and
        // the scroll reach the WPF controls.
        let rich = element("rich")
        record("accessibility-rich-text", (rich.value as? String ?? "").contains("rich text here"), "value '\(rich.value as? String ?? "")'")
        element("read").tap()
        record("accessibility-reading", waitStatus("reading: ok"), statusValue("reading") ?? status)
        record("accessibility-select", waitStatus("selection: Input-box 'alpha'"), statusValue("selection") ?? status)
        let accessibilityScroll = Double(statusValue("scroll") ?? "0") ?? 0
        record("accessibility-scroll", accessibilityScroll > 40, "scrolled to \(accessibilityScroll)")

        // Tap.
        tap.tap()
        record("tap", waitStatus("clicks: 1"), status)

        // A tap on a text box focuses it and shows the soft keyboard.
        input.tap()
        record("focus", waitStatus("Focus: Input-box"), status)
        let shown = keyboard.waitForExistence(timeout: 10)
        record("keyboard-show", shown, shown ? "soft keyboard shown" : "no keyboard")
        shot("02-keyboard-open")
        if shown {
            save("hierarchy-keyboard.txt", app.debugDescription)
        }

        // Typing on the soft keyboard's keys.
        if shown {
            let typed = typeKeys("hi")
            record("type-keys", typed && waitStatus("hi'"), typed ? status : "keys not found")
        } else {
            record("type-keys", nil, "no keyboard")
        }

        // A tap on the empty area takes the focus from the text box and hides the keyboard.
        empty.tap()
        record("tap-outside-focus", waitStatus("Focus: none"), status)
        let hidden = waitGone(keyboard, 10)
        record("tap-outside-keyboard", hidden, hidden ? "soft keyboard hidden" : "keyboard still shown")
        // The window grows back to the full screen once the keyboard is gone.
        record("keyboard-inset-restored", waitStatus("size: \(fullSize);", 10), "size \(statusValue("size") ?? "?") (full: \(fullSize))")
        shot("03-tap-outside")

        // From one text box to the other: the keyboard stays.
        input.tap()
        _ = waitStatus("Focus: Input-box")
        second.tap()
        let switched = waitStatus("Focus: Second-box")
        record("focus-switch", switched && keyboard.waitForExistence(timeout: 5), status)

        // Marked text: a Japanese (romaji) keyboard composes "ka" into a kana before it is committed.
        let globe = keyboard.buttons["Next keyboard"]
        var composed = false
        if globe.exists {
            for _ in 0..<3 {
                globe.tap()
                Thread.sleep(forTimeInterval: 1)
                if keyboard.buttons["空白"].exists || keyboard.keys["空白"].exists || keyboard.buttons["確定"].exists {
                    break
                }
            }

            save("hierarchy-keyboard-ja.txt", app.debugDescription)
            if typeKeys("ka") {
                composed = waitStatus("composition: update", 8)
                shot("04-marked-text")
                let confirm = keyboard.buttons["確定"].exists ? keyboard.buttons["確定"] : keyboard.buttons["Return"]
                if confirm.exists {
                    confirm.tap()
                }

                let committed = waitStatus("composition: text input", 8)
                record("marked-text", composed && committed, status)
            } else {
                record("marked-text", nil, "no romaji keys on the keyboard")
            }

            // Back to the English keyboard for the rest.
            for _ in 0..<3 where !keyboard.keys["q"].exists {
                globe.tap()
                Thread.sleep(forTimeInterval: 1)
            }
        } else {
            record("marked-text", nil, "one keyboard only (no Next keyboard button)")
        }

        // Marked text through the text input view's UITextInput entry points (setMarkedText:selectedRange:, then
        // unmarkText), the calls UIKit makes for a kana keyboard: "Compose" is not focusable, so the box keeps the focus.
        let compose = element("compose")
        if compose.exists {
            input.tap()
            _ = waitStatus("Focus: Input-box")
            compose.tap()
            let updated = waitStatus("composition: update 'かな'", 8)
            shot("04b-marked-text-probe")
            let committed = waitStatus("composition: text input 'かな'", 8)
            record("marked-text-probe", updated && committed && (statusValue("input") ?? "").contains("かな"), status)
        } else {
            record("marked-text-probe", nil, "no Compose button")
        }

        empty.tap()
        _ = waitGone(keyboard, 10)

        // Drag to scroll (no fling: held at the end) and a fling.
        let before = Double(statusValue("scroll") ?? "0") ?? 0
        // The list fills the lower part of the screen.
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.86))
        let end = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.56))
        start.press(forDuration: 0.05, thenDragTo: end, withVelocity: .slow, thenHoldForDuration: 0.5)
        Thread.sleep(forTimeInterval: 2)
        let dragged = (Double(statusValue("scroll") ?? "0") ?? 0) - before
        let distance = Double(app.frame.height) * 0.3
        record("drag-scroll", dragged > distance * 0.6 && dragged < distance * 1.4,
               String(format: "scrolled %.0f pt for a %.0f pt drag", dragged, distance))
        shot("05-dragged")
        let beforeFling = Double(statusValue("scroll") ?? "0") ?? 0
        start.press(forDuration: 0.01, thenDragTo: end, withVelocity: .fast, thenHoldForDuration: 0)
        Thread.sleep(forTimeInterval: 3)
        let flung = (Double(statusValue("scroll") ?? "0") ?? 0) - beforeFling
        record("fling", flung > distance * 1.2, String(format: "scrolled %.0f pt for a %.0f pt swipe", flung, distance))
        shot("06-fling")

        // Pinch (WPF manipulation; the scale must pass 1.3). WPF scales only while the fingers are at least 40 units
        // apart (ManipulationProcessor2D's MinimumScaleRotateRadius, 20 units from their center, as in Microsoft's WPF).
        // XCUITest's pinch keeps its fingers close in the simulator whatever the element's size: 10-28 points apart on
        // the 120x96 point card (run 44643727145), 8-41 on a 302x746 point area with scale 3 (run 44669617684). It is
        // tried first with a larger scale (information only: SKIP when it stays below 1.3). The check is a wide pinch
        // injected at the backend's touch entry point (IosHostView.InjectTouch, the path UIKit's touches take: WPF touch
        // devices and the manipulation), as the Android script injects raw multi-touch events: a tap on the card runs
        // the app's pinch probe, two fingers that go down 80 points apart and spread to 260.
        let card = element("pinch")
        card.pinch(withScale: 8.0, velocity: 4)
        Thread.sleep(forTimeInterval: 2)
        let xcScale = Double(statusValue("pinch") ?? "1") ?? 1
        let xcDetail = "XCUITest pinch: scale \(xcScale), touch moves: \(statusValue("pinch moves") ?? "?"), "
            + "manipulation deltas: \(statusValue("pinch deltas") ?? "?"), finger distance (first-last delta): \(statusValue("pinch span") ?? "?")"
        record("pinch-xcuitest", xcScale > 1.3 ? true : nil, xcDetail)
        let pinchBefore = Double(statusValue("pinch") ?? "1") ?? 1
        card.tap()
        var pinchScale = pinchBefore
        let pinchDeadline = Date().addingTimeInterval(10)
        repeat {
            RunLoop.current.run(until: Date().addingTimeInterval(0.3))
            pinchScale = Double(statusValue("pinch") ?? "1") ?? 1
        } while pinchScale / pinchBefore <= 1.3 && Date() < pinchDeadline
        Thread.sleep(forTimeInterval: 1)
        pinchScale = Double(statusValue("pinch") ?? "1") ?? 1
        record("pinch", pinchScale / pinchBefore > 1.3, "injected pinch: scale \(pinchBefore) -> \(pinchScale), touches: \(statusValue("pinch touches") ?? "?"), "
               + "touch moves: \(statusValue("pinch moves") ?? "?"), manipulation deltas: \(statusValue("pinch deltas") ?? "?"), "
               + "finger distance (first-last delta): \(statusValue("pinch span") ?? "?")")
        shot("07-pinched")

        // Media: the test clips through AVFoundation. "Play media" opens bars.mp4 in a MediaElement, checks the SMPTE
        // bars in a rendering of it after 0.8 s, plays it to the end, then plays tone.wav (audio only).
        let play = element("playmedia")
        if play.exists {
            play.tap()
            let opened = waitStatus("media: opened", 20) || waitStatus("media: bars", 1)
            let failed = statusValue("media") == "failed"
            record("media-open", opened && !failed, status)
            let bars = waitStatus("media: bars", 15)
            shot("07b-media")
            record("media-frame", bars && statusValue("media") == "bars ok", statusValue("media") ?? status)
            record("media-ended", waitStatus("media: ended", 15) || waitStatus("media: audio", 1), statusValue("media") ?? status)
            record("media-audio", waitStatus("media: audio ended", 15), statusValue("media") ?? status)
        } else {
            record("media-open", false, "no Play media button")
        }

        // Combo box: the popup opens on a tap, an item is chosen by a tap.
        element("choice").tap()
        let three = labeled("Three")
        if three.waitForExistence(timeout: 8) {
            shot("08-combo-open")
            three.tap()
            record("combo", waitStatus("combo: Three"), status)
        } else {
            record("combo", false, "the popup's items did not appear")
        }

        // Clipboard: a double tap selects a word, a long press opens the context menu, Copy; Paste in the other box.
        input.coordinate(withNormalizedOffset: CGVector(dx: 0.25, dy: 0.5)).doubleTap()
        let selected = waitStatus("selection: Input-box '", 5)
        record("double-tap-select", selected, statusValue("selection") ?? status)
        let word = statusValue("selection")?.components(separatedBy: "'").dropFirst().first ?? ""
        if longPressMenu(input, 0.25) {
            shot("09-context-menu")
            let copy = labeled("Copy")
            if copy.exists {
                copy.tap()
                second.tap()
                _ = waitStatus("Focus: Second-box")
                if longPressMenu(second, 0.5) {
                    labeled("Paste").tap()
                    allowPaste()
                    record("clipboard-copy-paste", !word.isEmpty && waitStatus("second: '", 5) && (statusValue("second") ?? "").contains(word),
                           "copied '\(word)': \(statusValue("second") ?? status)")
                } else {
                    record("clipboard-copy-paste", false, "no context menu on the second box")
                }
            } else {
                record("clipboard-copy-paste", false, "no Copy in the context menu")
            }
        } else {
            record("long-press-menu", false, "no context menu after a long press")
        }

        dismissMenus()

        // Text copied by another app (the test runner) pasted into the box.
        UIPasteboard.general.string = "from the test runner"
        second.tap()
        if longPressMenu(second, 0.5) {
            labeled("Paste").tap()
            allowPaste()
            record("clipboard-external", waitStatus("from the test runner", 8), statusValue("second") ?? status)
            shot("10-pasted")
        } else {
            record("clipboard-external", false, "no context menu")
        }

        dismissMenus()
        empty.tap()
        _ = waitGone(keyboard, 10)

        // Rotation: the window follows; input still lands where it should.
        XCUIDevice.shared.orientation = .landscapeLeft
        Thread.sleep(forTimeInterval: 3)
        let size = statusValue("size") ?? ""
        let parts = size.split(separator: "x").compactMap { Double($0) }
        record("rotate-landscape", parts.count == 2 && parts[0] > parts[1], "size \(size)")
        shot("11-landscape")
        let clicks = statusValue("clicks") ?? ""
        tap.tap()
        record("tap-landscape", waitStatus("clicks: \((Int(clicks) ?? 0) + 1);"), status)
        XCUIDevice.shared.orientation = .portrait
        Thread.sleep(forTimeInterval: 3)
        let size2 = statusValue("size") ?? ""
        let parts2 = size2.split(separator: "x").compactMap { Double($0) }
        record("rotate-portrait", parts2.count == 2 && parts2[0] < parts2[1], "size \(size2)")

        // A hardware keyboard (pressesBegan with UIKeys): Command+A selects all (Command acts as Control), a letter
        // replaces the selection. XCUIElement.typeKey(_:modifierFlags:) sends the simulator's keyboard events; it is
        // called through the Objective-C runtime so the test also builds where the SDK does not declare it for iOS.
        second.tap()
        _ = waitStatus("Focus: Second-box")
        if typeKey(second, "a", command: true) {
            let selectedAll = waitStatus("selection: Second-box 'beta from the test runner'", 5)
            _ = typeKey(second, "z", command: false)
            let replaced = waitStatus("second: 'z'", 5)
            record("hardware-keyboard", selectedAll && replaced, status)
        } else {
            record("hardware-keyboard", nil, "XCUIElement.typeKey(_:modifierFlags:) is not available")
        }

        save("hierarchy-end.txt", app.debugDescription)
        shot("12-end")
    }

    /// Types one key with the hardware keyboard (XCUIElement.typeKey(_:modifierFlags:), Command when asked).
    private func typeKey(_ target: XCUIElement, _ key: String, command: Bool) -> Bool {
        let selector = NSSelectorFromString("typeKey:modifierFlags:")
        guard target.responds(to: selector) else {
            return false
        }

        typealias TypeKey = @convention(c) (AnyObject, Selector, NSString, UInt) -> Void
        let function = unsafeBitCast(target.method(for: selector), to: TypeKey.self)
        // XCUIKeyModifierFlags: Command is 1 << 4.
        function(target, selector, key as NSString, command ? 1 << 4 : 0)
        return true
    }

    private func dismissMenus() {
        // A tap on the header text closes an open context menu without changing the focus.
        if labeled("Paste").exists || labeled("Copy").exists {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.02)).withOffset(CGVector(dx: 0, dy: 70)).tap()
            Thread.sleep(forTimeInterval: 1)
        }
    }
}
