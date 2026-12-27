#!/usr/bin/env python3
# Prints "<iphone-udid> <ipad-udid>": an available iPhone and iPad simulator of the newest iOS runtime (CI, see
# tools/ios/smoke.sh). Creates them when the runtime has no device of that kind.
import json
import re
import subprocess


def simctl(*args):
    return subprocess.run(["xcrun", "simctl", *args], check=True, capture_output=True, text=True).stdout


def version(runtime):
    return tuple(int(p) for p in re.findall(r"\d+", runtime.get("version", "0")))


runtimes = [r for r in json.loads(simctl("list", "runtimes", "-j"))["runtimes"]
            if r.get("isAvailable") and r.get("platform", r.get("name", "")).startswith("iOS")]
if not runtimes:
    raise SystemExit("no iOS simulator runtime")
runtime = max(runtimes, key=version)
devices = json.loads(simctl("list", "devices", "available", "-j"))["devices"].get(runtime["identifier"], [])


def pick(prefix, preferred):
    candidates = [d for d in devices if d["name"].startswith(prefix)]
    for name in preferred:
        for d in candidates:
            if re.fullmatch(name, d["name"]):
                return d["udid"]
    if candidates:
        return candidates[0]["udid"]
    types = [t for t in runtime.get("supportedDeviceTypes", []) if t["name"].startswith(prefix)]
    if not types:
        raise SystemExit(f"no {prefix} device type for {runtime['name']}")
    return simctl("create", f"WinForms-NT {prefix}", types[-1]["identifier"], runtime["identifier"]).strip()


iphone = pick("iPhone", [r"iPhone \d+ Pro", r"iPhone \d+"])
ipad = pick("iPad", [r"iPad Pro 11-inch.*", r"iPad Pro.*", r"iPad Air.*", r"iPad.*"])
print(iphone, ipad, runtime["name"].replace(" ", "_"))
