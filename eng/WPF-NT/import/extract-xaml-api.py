#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""Extracts the public XAML surface of a XAML UI framework from its C# sources, as data for wpf-nt-import.

    extract-xaml-api.py --style selector|winui <source folder>... > api.json

Reads only declarations (names), never implementation code: for every class, its base class and the names of its
dependency/styled/direct properties, attached properties and events, as the framework's C# declares them:

  selector  public static readonly StyledProperty<T> NameProperty / DirectProperty<O, T> / AttachedProperty<T>;
            public static readonly RoutedEvent<T> NameEvent; public event ... Name
  winui     public static DependencyProperty NameProperty { get; } (also the field form); public event ... Name

Output: {"types": {"Button": {"base": "ButtonBase", "properties": [...], "attached": [...], "events": [...]}}}, sorted.
The result is compared with WPF NT's own types by eng/WPF-NT/import/generate-source-api.py.
"""
import json
import os
import re
import sys

CLASS = re.compile(r"^\s*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|unsafe|new)\s+)+class\s+(\w+)(?:<[^>{]*>)?\s*(?::\s*([\w.:<>, ]+?))?\s*(?:where\b|\{|$)", re.M)
SELECTOR_PROP = re.compile(r"public\s+static\s+readonly\s+(Styled|Direct|Attached)Property<[^;=]*?>\s+(\w+)Property\b")
SELECTOR_EVENT = re.compile(r"public\s+static\s+readonly\s+RoutedEvent(?:<[^;=]*?>)?\s+(\w+)Event\b")
WINUI_PROP = re.compile(r"public\s+static\s+(?:readonly\s+)?(?:global::)?(?:[\w.]+\.)?DependencyProperty\s+(\w+)Property\b")
CLR_EVENT = re.compile(r"public\s+(?:virtual\s+|override\s+|new\s+)?event\s+[\w.<>?,\s:]+?\s+(\w+)\s*(?:;|\{|$)", re.M)


def base_name(text):
    if not text:
        return None
    first = text.split(",")[0].strip()
    first = re.sub(r"<.*", "", first).split(".")[-1].replace("global::", "")
    # Interfaces only (I + capital): no base class.
    return None if re.match(r"I[A-Z]", first) else first


def scan(path, style, types):
    try:
        text = open(path, encoding="utf-8", errors="replace").read()
    except OSError:
        return
    classes = []
    for m in CLASS.finditer(text):
        # The class's body: from its opening brace to the matching closing one (braces in strings and comments are rare
        # enough in these declarations to be ignored).
        open_brace = text.find("{", m.end(1))
        if open_brace < 0:
            continue
        depth, end = 0, len(text)
        for i in range(open_brace, len(text)):
            c = text[i]
            if c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
                if depth == 0:
                    end = i
                    break
        classes.append((open_brace, end, m.group(1), base_name(m.group(2))))
    if not classes:
        return

    def owner(pos):
        # The innermost class whose body contains the position.
        inside = [c for c in classes if c[0] < pos < c[1]]
        return (max(inside)[2], None) if inside else None

    for start, end, name, base in classes:
        entry = types.setdefault(name, {"base": None, "properties": set(), "attached": set(), "events": set()})
        if base and not entry["base"]:
            entry["base"] = base

    if style == "selector":
        for m in SELECTOR_PROP.finditer(text):
            o = owner(m.start())
            if o:
                types[o[0]]["attached" if m.group(1) == "Attached" else "properties"].add(m.group(2))
        for m in SELECTOR_EVENT.finditer(text):
            o = owner(m.start())
            if o:
                types[o[0]]["events"].add(m.group(1))
    else:
        for m in WINUI_PROP.finditer(text):
            o = owner(m.start())
            if o:
                # WinUI declares attached properties with Get/Set accessors, not as instance properties.
                attached = re.search(r"\bpublic\s+static\s+[\w.<>?:]+\s+Get" + m.group(1) + r"\s*\(", text) is not None
                types[o[0]]["attached" if attached else "properties"].add(m.group(1))
    for m in CLR_EVENT.finditer(text):
        o = owner(m.start())
        if o:
            types[o[0]]["events"].add(m.group(1))


def main(argv):
    if len(argv) < 3 or argv[1] != "--style" or argv[2] not in ("selector", "winui"):
        sys.exit(__doc__)
    style, roots = argv[2], argv[3:]
    types = {}
    for root in roots:
        for folder, dirs, files in os.walk(root):
            dirs[:] = [d for d in dirs if d not in ("bin", "obj", "tests", "Tests", "samples", "Samples")]
            for f in files:
                if f.endswith(".cs"):
                    scan(os.path.join(folder, f), style, types)
    out = {name: {"base": t["base"], "properties": sorted(t["properties"]), "attached": sorted(t["attached"]), "events": sorted(t["events"])}
           for name, t in sorted(types.items()) if t["properties"] or t["attached"] or t["events"] or t["base"]}
    json.dump({"types": out}, sys.stdout, indent=1, sort_keys=True)


if __name__ == "__main__":
    main(sys.argv)
