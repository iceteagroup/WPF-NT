// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The other side of tests/WPF-NT/Apps/HelloWindow/scripts/macos-probe.py: real input posted to the window server
// (CGEvent: mouse moves, clicks, double clicks, drags, the wheel, keys and typed text), the windows of a process
// (CGWindowList), the accessibility tree of an application and its actions (the AXUIElement API VoiceOver uses), and
// the pasteboard's types. Coordinates are global display points (top left of the main display).
// Build: swiftc -O macprobe.swift -o macprobe
import AppKit
import ApplicationServices
import CoreGraphics
import Foundation

let args = CommandLine.arguments
func arg(_ i: Int) -> String { i < args.count ? args[i] : "" }
func num(_ i: Int) -> Double { Double(arg(i)) ?? 0 }
func pause(_ ms: Double) { usleep(useconds_t(ms * 1000)) }
func post(_ e: CGEvent?) { e?.post(tap: .cghidEventTap) }

func mouse(_ type: CGEventType, _ x: Double, _ y: Double, _ button: CGMouseButton = .left, clicks: Int64 = 1) {
    let e = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: CGPoint(x: x, y: y), mouseButton: button)
    e?.setIntegerValueField(.mouseEventClickState, value: clicks)
    post(e)
}

func click(_ x: Double, _ y: Double, right: Bool, count: Int) {
    mouse(.mouseMoved, x, y)
    pause(60)
    for n in 1...count {
        mouse(right ? .rightMouseDown : .leftMouseDown, x, y, right ? .right : .left, clicks: Int64(n))
        pause(40)
        mouse(right ? .rightMouseUp : .leftMouseUp, x, y, right ? .right : .left, clicks: Int64(n))
        pause(60)
    }
}

func flags(_ names: String) -> CGEventFlags {
    var f = CGEventFlags()
    for n in names.split(separator: ",") {
        switch n {
        case "cmd": f.insert(.maskCommand)
        case "shift": f.insert(.maskShift)
        case "opt", "alt": f.insert(.maskAlternate)
        case "ctrl": f.insert(.maskControl)
        default: break
        }
    }
    return f
}

func key(_ code: CGKeyCode, _ modifiers: CGEventFlags) {
    // Modifier keys go down and up around the key, as a person types them.
    let mods: [(CGEventFlags, CGKeyCode)] = [(.maskCommand, 0x37), (.maskShift, 0x38), (.maskAlternate, 0x3A), (.maskControl, 0x3B)]
    var held = CGEventFlags()
    for (flag, mcode) in mods where modifiers.contains(flag) {
        held.insert(flag)
        let e = CGEvent(keyboardEventSource: nil, virtualKey: mcode, keyDown: true)
        e?.type = .flagsChanged
        e?.flags = held
        post(e)
        pause(20)
    }
    let down = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true)
    down?.flags = modifiers
    post(down)
    pause(30)
    let up = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: false)
    up?.flags = modifiers
    post(up)
    pause(20)
    for (flag, mcode) in mods.reversed() where modifiers.contains(flag) {
        held.remove(flag)
        let e = CGEvent(keyboardEventSource: nil, virtualKey: mcode, keyDown: false)
        e?.type = .flagsChanged
        e?.flags = held
        post(e)
        pause(20)
    }
}

// US layout key codes of the characters the probe types.
let usKeys: [Character: (CGKeyCode, Bool)] = {
    var m: [Character: (CGKeyCode, Bool)] = [:]
    let letters: [Character: CGKeyCode] = ["a": 0x00, "s": 0x01, "d": 0x02, "f": 0x03, "h": 0x04, "g": 0x05, "z": 0x06, "x": 0x07,
        "c": 0x08, "v": 0x09, "b": 0x0B, "q": 0x0C, "w": 0x0D, "e": 0x0E, "r": 0x0F, "y": 0x10, "t": 0x11, "o": 0x1F,
        "u": 0x20, "i": 0x22, "p": 0x23, "l": 0x25, "j": 0x26, "k": 0x28, "n": 0x2D, "m": 0x2E]
    for (c, k) in letters {
        m[c] = (k, false)
        m[Character(c.uppercased())] = (k, true)
    }
    let others: [Character: (CGKeyCode, Bool)] = ["1": (0x12, false), "2": (0x13, false), "3": (0x14, false), "4": (0x15, false),
        "5": (0x17, false), "6": (0x16, false), "7": (0x1A, false), "8": (0x1C, false), "9": (0x19, false), "0": (0x1D, false),
        " ": (0x31, false), ".": (0x2F, false), ",": (0x2B, false), "-": (0x1B, false), "!": (0x12, true), "?": (0x2C, true)]
    for (c, v) in others { m[c] = v }
    return m
}()

func typeText(_ text: String) {
    for c in text {
        if let (code, shift) = usKeys[c] {
            key(code, shift ? .maskShift : CGEventFlags())
        } else {
            var utf16 = Array(String(c).utf16)
            let down = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: true)
            down?.keyboardSetUnicodeString(stringLength: utf16.count, unicodeString: &utf16)
            post(down)
            let up = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: false)
            up?.keyboardSetUnicodeString(stringLength: utf16.count, unicodeString: &utf16)
            post(up)
            pause(30)
        }
    }
}

// --- Accessibility -------------------------------------------------------------------------------------------------

func attr(_ e: AXUIElement, _ name: String) -> AnyObject? {
    var value: AnyObject?
    return AXUIElementCopyAttributeValue(e, name as CFString, &value) == .success ? value : nil
}

func text(_ v: AnyObject?) -> String {
    guard let v = v else { return "" }
    if let s = v as? String { return s }
    if let n = v as? NSNumber { return n.stringValue }
    return ""
}

func frame(_ e: AXUIElement) -> CGRect {
    var p = CGPoint.zero, s = CGSize.zero
    if let v = attr(e, kAXPositionAttribute) { AXValueGetValue(v as! AXValue, .cgPoint, &p) }
    if let v = attr(e, kAXSizeAttribute) { AXValueGetValue(v as! AXValue, .cgSize, &s) }
    return CGRect(origin: p, size: s)
}

func children(_ e: AXUIElement) -> [AXUIElement] { (attr(e, kAXChildrenAttribute) as? [AXUIElement]) ?? [] }

var dumped = 0
func dump(_ e: AXUIElement, _ depth: Int) {
    if depth > 16 || dumped > 3000 { return }
    dumped += 1
    let f = frame(e)
    let role = text(attr(e, kAXRoleAttribute)), sub = text(attr(e, kAXSubroleAttribute))
    let line = String(repeating: "  ", count: depth) + role + (sub.isEmpty ? "" : "/" + sub)
        + " title=\"\(text(attr(e, kAXTitleAttribute)))\" label=\"\(text(attr(e, kAXDescriptionAttribute)))\""
        + " value=\"\(text(attr(e, kAXValueAttribute)))\" enabled=\(text(attr(e, kAXEnabledAttribute)))"
        + " focused=\(text(attr(e, kAXFocusedAttribute))) frame=\(Int(f.minX)),\(Int(f.minY)),\(Int(f.width))x\(Int(f.height))"
    print(line)
    for c in children(e) { dump(c, depth + 1) }
}

func find(_ e: AXUIElement, _ label: String, _ depth: Int = 0) -> AXUIElement? {
    if depth > 16 { return nil }
    if text(attr(e, kAXDescriptionAttribute)) == label || text(attr(e, kAXTitleAttribute)) == label { return e }
    for c in children(e) { if let hit = find(c, label, depth + 1) { return hit } }
    return nil
}

func window(_ pid: pid_t) -> AXUIElement? {
    let app = AXUIElementCreateApplication(pid)
    if let w = attr(app, kAXFocusedWindowAttribute) { return (w as! AXUIElement) }
    return ((attr(app, kAXWindowsAttribute) as? [AXUIElement]) ?? []).first
}

switch arg(1) {
case "move":
    mouse(.mouseMoved, num(2), num(3))
case "click":
    click(num(2), num(3), right: arg(4) == "right", count: Int(arg(5)) ?? 1)
case "down":
    mouse(.leftMouseDown, num(2), num(3))
case "up":
    mouse(.leftMouseUp, num(2), num(3))
case "drag":
    // Press, move in steps (dragged events), hold, release.
    let (x1, y1, x2, y2) = (num(2), num(3), num(4), num(5))
    let steps = Int(arg(6)) ?? 30
    mouse(.mouseMoved, x1, y1)
    pause(100)
    mouse(.leftMouseDown, x1, y1)
    pause(150)
    for s in 1...steps {
        let t = Double(s) / Double(steps)
        mouse(.leftMouseDragged, x1 + (x2 - x1) * t, y1 + (y2 - y1) * t)
        pause(40)
    }
    pause(Double(arg(7)) ?? 600)
    mouse(.leftMouseUp, x2, y2)
case "scroll":
    mouse(.mouseMoved, num(2), num(3))
    pause(80)
    let e = CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 2, wheel1: Int32(num(4)), wheel2: Int32(num(5)), wheel3: 0)
    post(e)
case "pixelscroll":
    mouse(.mouseMoved, num(2), num(3))
    pause(80)
    for _ in 0..<10 {
        post(CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1, wheel1: Int32(num(4)), wheel2: 0, wheel3: 0))
        pause(16)
    }
case "key":
    key(CGKeyCode(UInt16(arg(2)) ?? 0), flags(arg(3)))
case "type":
    typeText(arg(2))
case "trusted":
    print(AXIsProcessTrusted() ? "trusted" : "not trusted")
case "activate":
    NSRunningApplication(processIdentifier: pid_t(arg(2)) ?? 0)?.activate(options: [.activateIgnoringOtherApps])
case "frontmost":
    // The process of the active application (where the window server sends keys).
    print(NSWorkspace.shared.frontmostApplication?.processIdentifier ?? 0)
case "windows":
    // The on-screen windows of a process: layer x y width height name.
    let list = (CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: AnyObject]]) ?? []
    for w in list where (w[kCGWindowOwnerPID as String] as? Int) == Int(arg(2)) {
        let b = w[kCGWindowBounds as String] as? [String: Double] ?? [:]
        print("\(w[kCGWindowLayer as String] as? Int ?? 0) \(Int(b["X"] ?? 0)) \(Int(b["Y"] ?? 0)) \(Int(b["Width"] ?? 0)) \(Int(b["Height"] ?? 0)) \(w[kCGWindowName as String] as? String ?? "")")
    }
case "alphas":
    // The on-screen windows of a process with their alpha (NSWindow.alphaValue): alpha x y width height name.
    let list = (CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: AnyObject]]) ?? []
    for w in list where (w[kCGWindowOwnerPID as String] as? Int) == Int(arg(2)) {
        let b = w[kCGWindowBounds as String] as? [String: Double] ?? [:]
        let alpha = (w[kCGWindowAlpha as String] as? Double) ?? -1
        print(String(format: "%.4f", alpha) + " \(Int(b["X"] ?? 0)) \(Int(b["Y"] ?? 0)) \(Int(b["Width"] ?? 0)) \(Int(b["Height"] ?? 0)) \(w[kCGWindowName as String] as? String ?? "")")
    }
case "pixel":
    // The screen's color at a point (screencapture of one point), in sRGB: r g b (0 to 255).
    let path = NSTemporaryDirectory() + "macprobe-pixel-\(getpid()).png"
    let capture = Process()
    capture.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
    capture.arguments = ["-x", "-R", "\(Int(num(2))),\(Int(num(3))),1,1", path]
    try? capture.run()
    capture.waitUntilExit()
    if let data = try? Data(contentsOf: URL(fileURLWithPath: path)), let rep = NSBitmapImageRep(data: data),
       let c = rep.colorAt(x: 0, y: 0)?.usingColorSpace(.sRGB) {
        print("\(Int((c.redComponent * 255).rounded())) \(Int((c.greenComponent * 255).rounded())) \(Int((c.blueComponent * 255).rounded()))")
    } else {
        print("-1 -1 -1")
    }
    try? FileManager.default.removeItem(atPath: path)
case "ax":
    let app = AXUIElementCreateApplication(pid_t(arg(2)) ?? 0)
    dump(app, 0)
case "axpress":
    let app = AXUIElementCreateApplication(pid_t(arg(2)) ?? 0)
    if let e = find(app, arg(3)) {
        print(AXUIElementPerformAction(e, kAXPressAction as CFString) == .success ? "pressed" : "press failed")
    } else {
        print("not found")
    }
case "axtext":
    // The parameterized text attributes of the first element with a role: what VoiceOver reads by character and line.
    // axtext <pid> <role> <start> <length>: selects the range when a fifth argument says so.
    func firstWith(_ e: AXUIElement, _ role: String, _ depth: Int = 0) -> AXUIElement? {
        if depth > 16 { return nil }
        if text(attr(e, kAXRoleAttribute)) == role { return e }
        for c in children(e) { if let hit = firstWith(c, role, depth + 1) { return hit } }
        return nil
    }
    func parameterized(_ e: AXUIElement, _ name: String, _ parameter: AnyObject) -> AnyObject? {
        var value: AnyObject?
        let error = AXUIElementCopyParameterizedAttributeValue(e, name as CFString, parameter, &value)
        return error == .success ? value : "error \(error.rawValue)" as NSString
    }
    func rangeText(_ v: AnyObject?) -> String {
        var r = CFRange()
        guard let v = v, CFGetTypeID(v) == AXValueGetTypeID(), AXValueGetValue(v as! AXValue, .cfRange, &r) else { return text(v) }
        return "\(r.location),\(r.length)"
    }
    let app = AXUIElementCreateApplication(pid_t(arg(2)) ?? 0)
    guard let w = window(pid_t(arg(2)) ?? 0) ?? Optional(app), let e = firstWith(w, arg(3)) else { print("not found"); break }
    var range = CFRange(location: Int(arg(4)) ?? 0, length: Int(arg(5)) ?? 1)
    let value = AXValueCreate(.cfRange, &range)!
    if arg(6) == "select" {
        let set = AXUIElementSetAttributeValue(e, kAXSelectedTextRangeAttribute as CFString, value)
        pause(500)
        print("set=\(set.rawValue)")
    }
    print("count=\(text(attr(e, kAXNumberOfCharactersAttribute))) selected=\(rangeText(attr(e, kAXSelectedTextRangeAttribute))) selectedtext=\"\(text(attr(e, kAXSelectedTextAttribute)))\" visible=\(rangeText(attr(e, kAXVisibleCharacterRangeAttribute)))")
    print("string=\"\(text(parameterized(e, kAXStringForRangeParameterizedAttribute, value)))\"")
    let line = parameterized(e, kAXLineForIndexParameterizedAttribute, range.location as NSNumber)
    print("line=\(text(line)) linerange=\(rangeText(parameterized(e, kAXRangeForLineParameterizedAttribute, (line as? NSNumber) ?? 0)))")
    var bounds = CGRect.zero
    if let b = parameterized(e, kAXBoundsForRangeParameterizedAttribute, value), CFGetTypeID(b) == AXValueGetTypeID() { AXValueGetValue(b as! AXValue, .cgRect, &bounds) }
    print("bounds=\(Int(bounds.minX)),\(Int(bounds.minY)),\(Int(bounds.width))x\(Int(bounds.height)) frame=\(Int(frame(e).minX)),\(Int(frame(e).minY)),\(Int(frame(e).width))x\(Int(frame(e).height))")
    var middle = CGPoint(x: bounds.minX + 2, y: bounds.midY)
    print("position=\(rangeText(parameterized(e, kAXRangeForPositionParameterizedAttribute, AXValueCreate(.cgPoint, &middle)!)))")
    let attributed = parameterized(e, kAXAttributedStringForRangeParameterizedAttribute, value) as? NSAttributedString
    print("attributes=\(attributed.map { $0.attributes(at: 0, effectiveRange: nil).keys.map { $0.rawValue }.sorted().joined(separator: ",") } ?? "none")")
case "axwindow":
    // The focused window: title, frame, minimized, zoomed, full screen.
    if let w = window(pid_t(arg(2)) ?? 0) {
        let f = frame(w)
        print("title=\"\(text(attr(w, kAXTitleAttribute)))\" frame=\(Int(f.minX)),\(Int(f.minY)),\(Int(f.width))x\(Int(f.height)) minimized=\(text(attr(w, kAXMinimizedAttribute))) fullscreen=\(text(attr(w, "AXFullScreen"))) modal=\(text(attr(w, kAXModalAttribute)))")
    } else {
        print("no window")
    }
case "axbutton":
    // Presses a button of the focused window: close, zoom, minimize.
    let names = ["close": kAXCloseButtonAttribute, "zoom": kAXZoomButtonAttribute, "minimize": kAXMinimizeButtonAttribute]
    if let w = window(pid_t(arg(2)) ?? 0), let name = names[arg(3)], let b = attr(w, name) {
        print(AXUIElementPerformAction(b as! AXUIElement, kAXPressAction as CFString) == .success ? "pressed" : "press failed")
    } else {
        print("no button")
    }
case "axunminimize":
    let app = AXUIElementCreateApplication(pid_t(arg(2)) ?? 0)
    for w in (attr(app, kAXWindowsAttribute) as? [AXUIElement]) ?? [] {
        AXUIElementSetAttributeValue(w, kAXMinimizedAttribute as CFString, kCFBooleanFalse)
    }
case "pbtypes":
    for t in NSPasteboard.general.types ?? [] { print(t.rawValue) }
case "pbget":
    print(NSPasteboard.general.string(forType: NSPasteboard.PasteboardType(arg(2))) ?? "")
case "pbset":
    // pbset <type> <string>: one item with a string of a type (and plain text).
    NSPasteboard.general.clearContents()
    let item = NSPasteboardItem()
    item.setString(arg(3), forType: NSPasteboard.PasteboardType(arg(2)))
    item.setString(arg(4).isEmpty ? arg(3) : arg(4), forType: .string)
    NSPasteboard.general.writeObjects([item])
case "pbsetfile":
    NSPasteboard.general.clearContents()
    NSPasteboard.general.writeObjects([URL(fileURLWithPath: arg(2)) as NSURL])
case "pbsetpng":
    NSPasteboard.general.clearContents()
    let item = NSPasteboardItem()
    item.setData(try! Data(contentsOf: URL(fileURLWithPath: arg(2))), forType: .png)
    NSPasteboard.general.writeObjects([item])
default:
    print("usage: macprobe move|click|down|up|drag|scroll|pixelscroll|key|type|trusted|activate|windows|alphas|pixel|ax|axpress|axtext|axwindow|axbutton|axunminimize|pbtypes|pbget|pbset|pbsetfile|pbsetpng ...")
    exit(2)
}
