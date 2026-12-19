#!/usr/bin/env python3
"""Extracts the Wisej responsive profiles of the original Northwind Dashboard into Data/responsive-profiles.json.

The Wisej designer stores each control's per-profile values in the form's .resx file as
<data name="control.ResponsiveProfiles[N]" type="Wisej.Base.ResponsiveProfile, ..."> whose value is base64 of XML like
<ResponsiveProfile Name="Phone"><Visible Type="System.Boolean">False</Visible><Size Type="Size">232, 900</Size></ResponsiveProfile>.

Usage (from the repository root):
    python3 -I samples/NorthwindDashboard/tools/extract_responsive_profiles.py \
        /path/to/wisej.net-northwinddashboard samples/NorthwindDashboard/Data/responsive-profiles.json

Output: { "<Form>": { "<control>": { "<Profile>": { "<Property>": "<value as in the XML>", ... } } } },
the form being the .resx file name (MainPage, OrdersView, OrderDialog, ...).
"""
import base64
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path


def main(source: str, target: str) -> None:
    result = {}
    for resx in sorted(Path(source).rglob("*.resx")):
        if {"packages", "bin", "obj"} & set(resx.parts):
            continue
        form = {}
        root = ET.parse(resx).getroot()
        for data in root.iter("data"):
            match = re.fullmatch(r"(.+)\.ResponsiveProfiles\d*", data.get("name", ""))
            if not match or "ResponsiveProfile" not in (data.get("type") or ""):
                continue
            xml = base64.b64decode("".join(data.findtext("value").split())).decode("utf-8")
            profile = ET.fromstring(xml)
            values = {child.tag: (child.text or "") for child in profile}
            form.setdefault(match.group(1), {})[profile.get("Name")] = values
        if form:
            result[resx.stem] = form
    Path(target).write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(f"{sum(len(f) for f in result.values())} controls in {len(result)} forms -> {target}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
