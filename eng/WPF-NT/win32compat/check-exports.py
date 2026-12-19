#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""
Checks that a built libwpfnt_win32compat exports every name the runtime will ask it for (docs/COMPATIBILITY.md, "The
native library"):

  check-exports.py <libwpfnt_win32compat.so | .dylib> [...]     exits 1 and lists the names a library lacks
  check-exports.py --list <library>                             prints the names the library exports

The names are the rows of Exports.tsv (ordinals as #135: an import with EntryPoint = "#135" is bound with
dlsym(library, "#135") outside Windows), the names of SystemNative.txt and the library's own wpfnt_win32compat_*
functions. What dlsym finds is read from the file itself, per object format, with no tool of the platform:

  ELF      the dynamic symbol table (.dynsym): defined global or weak symbols, by their name
  Mach-O   the export trie (LC_DYLD_INFO or LC_DYLD_EXPORTS_TRIE), which is what dyld's dlsym searches: dlsym(name)
           looks for "_" + name, so an export counts under its name without the leading underscore

A symbol name that is not a C identifier is easy to get wrong (a compiler that takes an assembler label verbatim
makes the quotes of "#135" part of the name), and nothing fails until an application imports it: build-native.sh runs
this after each build.
"""
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.join(HERE, "..", "..", "..", "src", "Microsoft.DotNet.Wpf", "src", "WpfNt.Win32Compat")
OWN = ["wpfnt_win32compat_bind", "wpfnt_win32compat_set_trace", "wpfnt_win32compat_count", "wpfnt_win32compat_dll",
       "wpfnt_win32compat_export", "wpfnt_win32compat_impl", "wpfnt_win32compat_is_bound", "wpfnt_win32compat_address",
       "wpfnt_win32compat_forward_count", "wpfnt_win32compat_forward_name", "wpfnt_win32compat_forward_set"]


def expected():
    names = []
    with open(os.path.join(PROJECT, "Exports.tsv"), encoding="utf-8") as f:
        for line in f:
            if line.strip() and not line.startswith("#"):
                names.append(line.split("\t")[1])
    with open(os.path.join(PROJECT, "SystemNative.txt"), encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if line and not line.startswith("#"):
                names.append(line)
    return names + OWN


def cstring(data, at):
    end = data.index(b"\0", at)
    return data[at:end].decode("utf-8", "replace")


def elf_exports(data):
    if data[4] != 2 or data[5] != 1:
        raise ValueError("not a 64-bit little-endian ELF file")
    shoff, = struct.unpack_from("<Q", data, 0x28)
    shentsize, shnum = struct.unpack_from("<HH", data, 0x3A)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, shoff + i * shentsize) for i in range(shnum)]
    names = set()
    for section in sections:
        if section[1] != 11:  # SHT_DYNSYM
            continue
        offset, size, link, entsize = section[4], section[5], section[6], section[9]
        strings = sections[link][4]
        for at in range(offset, offset + size, entsize):
            name, info, _, shndx = struct.unpack_from("<IBBH", data, at)
            if shndx != 0 and (info >> 4) in (1, 2):  # defined; STB_GLOBAL or STB_WEAK
                names.add(cstring(data, strings + name))
    return names


def uleb(data, at):
    value = shift = 0
    while True:
        byte = data[at]
        at += 1
        value |= (byte & 0x7F) << shift
        shift += 7
        if not byte & 0x80:
            return value, at


def macho_exports(data):
    magic, = struct.unpack_from("<I", data, 0)
    if magic != 0xFEEDFACF:
        raise ValueError("not a 64-bit little-endian Mach-O file (a universal file is not read)")
    ncmds, = struct.unpack_from("<I", data, 16)
    at = 32
    trie = None
    for _ in range(ncmds):
        cmd, size = struct.unpack_from("<II", data, at)
        if cmd in (0x22, 0x80000022):  # LC_DYLD_INFO, LC_DYLD_INFO_ONLY: export_off, export_size
            trie = struct.unpack_from("<II", data, at + 40)
        elif cmd == 0x80000033:  # LC_DYLD_EXPORTS_TRIE: a linkedit_data_command
            trie = struct.unpack_from("<II", data, at + 8)
        at += size
    if trie is None or trie[1] == 0:
        raise ValueError("the Mach-O file has no export trie")
    start, size = trie
    names = set()
    stack = [(0, "")]
    while stack:
        node, prefix = stack.pop()
        at = start + node
        if node >= size:
            raise ValueError("the export trie is damaged")
        terminal, at = uleb(data, at)
        if terminal:
            names.add(prefix)
        at += terminal
        children = data[at]
        at += 1
        for _ in range(children):
            end = data.index(b"\0", at)
            label = data[at:end].decode("utf-8", "replace")
            child, at = uleb(data, end + 1)
            stack.append((child, prefix + label))
    # dlsym(name) searches "_" + name: a symbol without the underscore is not reachable by a name.
    return {name[1:] for name in names if name.startswith("_")}


def exports(path):
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] == b"\x7fELF":
        return "ELF", elf_exports(data)
    return "Mach-O", macho_exports(data)


def main():
    arguments = sys.argv[1:]
    if arguments[:1] == ["--list"]:
        for name in sorted(exports(arguments[1])[1]):
            print(name)
        return
    if not arguments:
        sys.exit(__doc__)
    names = expected()
    failed = False
    for path in arguments:
        try:
            kind, found = exports(path)
        except (OSError, ValueError, IndexError, struct.error) as e:
            print(f"check-exports: {path}: {e}", file=sys.stderr)
            failed = True
            continue
        missing = [name for name in names if name not in found]
        if missing:
            failed = True
            print(f"check-exports: {path} ({kind}) does not export {len(missing)} of {len(names)} names:", file=sys.stderr)
            for name in missing[:20]:
                near = sorted(other for other in found if name.strip("#") and name in other)[:3]
                print(f"  {name}" + (f"   (it has: {', '.join(near)})" if near else ""), file=sys.stderr)
            if len(missing) > 20:
                print(f"  ... and {len(missing) - 20} more", file=sys.stderr)
        else:
            ordinals = sum(1 for name in names if name.startswith("#"))
            print(f"check-exports: {path} ({kind}): {len(names)} names, {ordinals} of them ordinals")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
