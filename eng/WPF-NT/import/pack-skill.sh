#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Writes the wpf-nt-import skill (skills/wpf-nt-import/SKILL.md) as the website serves it: the page an agent can read and
# the download. The same text is embedded in the tool (wpf-nt-import install-skill).
#
#   pack-skill.sh <folder>    writes <folder>/wpf-nt-import/SKILL.md and <folder>/wpf-nt-import.zip (the same folder zipped)
set -euo pipefail
[ $# -eq 1 ] || { echo "usage: pack-skill.sh <folder>" >&2; exit 1; }
root="$(cd "$(dirname "$0")/../../.." && pwd)"
mkdir -p "$1/wpf-nt-import"
out="$(cd "$1" && pwd)"
cp "$root/skills/wpf-nt-import/SKILL.md" "$out/wpf-nt-import/SKILL.md"
# Python's zipfile, with a fixed date: the same text gives the same bytes.
python3 -I - "$out" <<'PY'
import sys, zipfile
out = sys.argv[1]
name = "wpf-nt-import/SKILL.md"
with open(f"{out}/{name}", "rb") as text, zipfile.ZipFile(f"{out}/wpf-nt-import.zip", "w", zipfile.ZIP_DEFLATED) as archive:
    entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
    entry.compress_type = zipfile.ZIP_DEFLATED
    entry.external_attr = 0o644 << 16
    archive.writestr(entry, text.read())
PY
echo "$out/wpf-nt-import/SKILL.md, $out/wpf-nt-import.zip"
