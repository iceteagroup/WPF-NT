#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Writes skills/wpf-nt-import.zip, the download of the wpf-nt-import skill (the folder skills/wpf-nt-import, zipped).
# Run it after every change to skills/wpf-nt-import/SKILL.md: the import tests fail when the two differ.
set -euo pipefail
cd "$(dirname "$0")/../../../skills"
# Python's zipfile, with a fixed date: the same text gives the same bytes.
python3 -I - <<'PY'
import zipfile
name = "wpf-nt-import/SKILL.md"
with open(name, "rb") as text, zipfile.ZipFile("wpf-nt-import.zip", "w", zipfile.ZIP_DEFLATED) as archive:
    entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
    entry.compress_type = zipfile.ZIP_DEFLATED
    entry.external_attr = 0o644 << 16
    archive.writestr(entry, text.read().replace(b"\r\n", b"\n"))
PY
echo "skills/wpf-nt-import.zip"
