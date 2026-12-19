# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# End-to-end check of WPF NT's AT-SPI2 bridge with the real accessibility stack (libatspi through pyatspi, as Orca and
# accerciser use it): finds the application, dumps its tree, checks roles, names and states, clicks a button and
# toggles a check box through the Action interface, reads and edits text, and watches for events.
# Run by eng/WPF-NT/atspi/atspi-e2e.sh. Usage: atspi-check.py <application name>
import sys
import time

import pyatspi
from gi.repository import GLib

app_name = sys.argv[1] if len(sys.argv) > 1 else "HelloWindow"
failures = []
events = []


def check(condition, message):
    print(("ok   " if condition else "FAIL ") + message, flush=True)
    if not condition:
        failures.append(message)


def on_event(event):
    events.append(f"{event.type}:{event.detail1}:{getattr(event.source, 'name', '')}")


def pump(seconds):
    end = time.time() + seconds
    context = GLib.MainContext.default()
    while time.time() < end:
        while context.pending():
            context.iteration(False)
        time.sleep(0.02)


for event_type in ("object:state-changed", "object:text-changed", "object:property-change:accessible-name", "focus:", "object:children-changed"):
    pyatspi.Registry.registerEventListener(on_event, event_type)

app = None
for _ in range(100):
    desktop = pyatspi.Registry.getDesktop(0)
    app = next((a for a in desktop if a is not None and a.name == app_name), None)
    if app is not None and app.childCount > 0:
        break
    pump(0.2)

check(app is not None, f"application '{app_name}' on the desktop")
if app is None:
    sys.exit(1)

nodes = []


def walk(node, depth):
    try:
        states = node.getState().getStates()
    except Exception:
        states = []
    line = f"{'  ' * depth}{node.getRoleName()}: {node.name!r} {[pyatspi.stateToString(s) for s in states if s in (pyatspi.STATE_FOCUSED, pyatspi.STATE_CHECKED, pyatspi.STATE_ACTIVE, pyatspi.STATE_EDITABLE)]}"
    print(line)
    nodes.append(node)
    for child in node:
        if child is not None:
            walk(child, depth + 1)


walk(app, 0)
check(app.getRoleName() == "application", "the root is an application")
frame = app[0]
check(frame.getRoleName() == "frame" and frame.name == "Hello from WPF NT", "the window is a frame with its title")


def find(role, name=None):
    return next((n for n in nodes if n.getRoleName() == role and (name is None or n.name == name)), None)


button = find("push button", "Click me")
check(button is not None, "push button 'Click me'")
check(find("check box", "Check me") is not None, "check box 'Check me'")
check(find("slider") is not None, "slider")
check(find("radio button", "One") is not None, "radio button 'One'")
check(find("combo box") is not None, "combo box")
entry = find("entry")
check(entry is not None, "entry")

if button is not None:
    extents = button.queryComponent().getExtents(pyatspi.DESKTOP_COORDS)
    check(extents.width > 10 and extents.height > 10, f"button extents {extents.x},{extents.y} {extents.width}x{extents.height}")
    action = button.queryAction()
    check(action.nActions >= 1 and action.getName(0) == "click", "button action 'click'")
    action.doAction(0)
    pump(1.0)
    label = next((n for n in pyatspi.utils.findAllDescendants(frame, lambda n: n.getRoleName() == "label" and n.name.startswith("Clicked"))), None)
    check(label is not None and label.name == "Clicked 1 time", f"click through AT-SPI changed the label ({label.name if label else None})")

check_box = find("check box", "Check me")
if check_box is not None:
    check_box.queryAction().doAction(0)
    pump(1.0)
    check(check_box.getState().contains(pyatspi.STATE_CHECKED), "check box checked through AT-SPI")
    check(any(e.startswith("object:state-changed:checked:1") for e in events), "object:state-changed:checked event")

if entry is not None:
    text = entry.queryText()
    check(text.getText(0, -1) == "Type here", f"entry text '{text.getText(0, -1)}'")
    entry.queryEditableText().setTextContents("Hello AT-SPI")
    pump(1.0)
    check(entry.queryText().getText(0, -1) == "Hello AT-SPI", "entry text set through EditableText")
    check(any(e.startswith("object:text-changed:insert") for e in events), "object:text-changed:insert event")
    entry.queryComponent().grabFocus()
    pump(1.0)
    check(entry.getState().contains(pyatspi.STATE_FOCUSED), "entry focused through Component.grabFocus")
    check(any(e.startswith("object:state-changed:focused:1") for e in events), "object:state-changed:focused event")

slider = find("slider")
if slider is not None:
    value = slider.queryValue()
    check(abs(value.currentValue - 40) < 0.01 and value.maximumValue == 100, f"slider value {value.currentValue} of {value.maximumValue}")

print("events:", events[:20])
print("RESULT:", "PASS" if not failures else f"FAIL ({len(failures)})")
sys.exit(1 if failures else 0)
