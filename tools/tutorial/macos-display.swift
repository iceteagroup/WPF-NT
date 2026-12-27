// The display modes of the main display of this Mac, and a switch to one that holds the 1440x900 page of the Northwind
// screenshot set (docs/NORTHWIND-SHOTS.md) with its frame under the menu bar, when the display has one:
//
//   swift tools/shots/macos-display.swift [min-width min-height]      (default 1600 1000)
//
// Lists every mode (points, pixels, refresh rate), then switches to the smallest mode at scale 1 that is at least the
// size asked (a HiDPI mode only when there is no other), for this login session only. Public CoreGraphics API
// (CGDisplayCopyAllDisplayModes, CGDisplaySetDisplayMode). Exits 0 whatever happens: with no such mode (the virtual
// display of a CI runner usually has few) `NorthwindDashboard --shots` composes the pictures from the windows' own
// drawing instead of reading the screen.
import CoreGraphics
import Foundation

let arguments = CommandLine.arguments
let minWidth = arguments.count > 2 ? (Int(arguments[1]) ?? 1600) : 1600
let minHeight = arguments.count > 2 ? (Int(arguments[2]) ?? 1000) : 1000

func describe(_ mode: CGDisplayMode) -> String {
    return "\(mode.width)x\(mode.height) points, \(mode.pixelWidth)x\(mode.pixelHeight) pixels, \(Int(mode.refreshRate)) Hz"
}

let display = CGMainDisplayID()
let options = [kCGDisplayShowDuplicateLowResolutionModes as String: true] as CFDictionary
let modes = (CGDisplayCopyAllDisplayModes(display, options) as? [CGDisplayMode]) ?? []
let current = CGDisplayCopyDisplayMode(display)
print("display \(display): \(modes.count) modes; current: \(current.map(describe) ?? "unknown")")
for mode in modes {
    print("  mode \(describe(mode))\(mode.isUsableForDesktopGUI() ? "" : " (not for the desktop)")")
}

if let current = current, current.width >= minWidth, current.height >= minHeight {
    print("the current mode is at least \(minWidth)x\(minHeight): kept")
    exit(0)
}

let fitting = modes.filter { $0.isUsableForDesktopGUI() && $0.width >= minWidth && $0.height >= minHeight }
let sorted = fitting.sorted { a, b in
    let aScaled = a.pixelWidth != a.width
    let bScaled = b.pixelWidth != b.width
    if aScaled != bScaled {
        return !aScaled
    }

    return a.width * a.height < b.width * b.height
}

guard let chosen = sorted.first else {
    print("no mode of at least \(minWidth)x\(minHeight): the display stays as it is")
    exit(0)
}

let result = CGDisplaySetDisplayMode(display, chosen, nil)
if result == .success {
    sleep(2)
    print("switched to \(describe(chosen)); now: \(CGDisplayCopyDisplayMode(display).map(describe) ?? "unknown")")
} else {
    print("the switch to \(describe(chosen)) failed: CGError \(result.rawValue)")
}

exit(0)
