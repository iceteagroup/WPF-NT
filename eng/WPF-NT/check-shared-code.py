#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""
Reports where the code that WPF-NT and MAUI-NT share as copies (the platform layer, the runner, the MCP server, ...)
has drifted apart, so that a fix made in one of them is not forgotten in the other.

    eng/WPF-NT/check-shared-code.py                  compare with the MAUI-NT checkout next to this one
    eng/WPF-NT/check-shared-code.py --diff PATH      show how one file differs (PATH as the report names it)
    eng/WPF-NT/check-shared-code.py --accept PATH..  the difference of these files is intended: record it
    eng/WPF-NT/check-shared-code.py --accept-all     record every file as it is now

--maui DIR (or MAUI_NT_ROOT) names another MAUI-NT checkout. Exit code: 0 no drift, 1 drift, 2 the check cannot run.

Two files are a pair when they have the same path below the project folder, with WpfNt and MauiNt read as the same name.
shared-with-maui.txt records the pairs and the difference each may have (a hash of the lines that differ). A change made
in both files leaves that difference as it is; a change made in one of them does not, and is reported. A file with less
than 60% in common with its namesake is not a copy and is left out.

Both checkouts are compared as they are on disk: update them first. No workflow runs this.
"""
import argparse
import difflib
import hashlib
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RECORD = os.path.join(ROOT, 'eng', 'WPF-NT', 'shared-with-maui.txt')
EXTENSIONS = ('.cs', '.js', '.c', '.h', '.m', '.java', '.kt', '.html')
PRODUCT = re.compile(r'(wpf|maui)([ _-]?)nt', re.IGNORECASE)
PROJECT = re.compile(r'(?:^|/)((?:Wpf|Maui)Nt[^/]*/.*)$')
COPY = 0.6

HEADER = '''\
# The files that WPF-NT and MAUI-NT share as copies: a hash of the lines that differ, how many differ, the path.
# Written by eng/WPF-NT/check-shared-code.py (--accept, --accept-all).
'''


def git(root, *arguments):
    return subprocess.run(['git', '-C', root, *arguments], capture_output=True, text=True, check=True).stdout


def files(root):
    """The source files of the NT projects of a checkout: the shared path to the real one."""
    found = {}
    for path in git(root, 'ls-files').splitlines():
        match = PROJECT.search(path)
        if match and path.endswith(EXTENSIONS) and '/tests/' not in f'/{path}' and os.path.isfile(os.path.join(root, path)):
            found[PRODUCT.sub('NT', match.group(1))] = path
    return found


def read(root, path):
    with open(os.path.join(root, path), encoding='utf-8-sig', errors='replace') as file:
        return PRODUCT.sub('NT', file.read()).splitlines()


def difference(a, b):
    """The lines that differ, without their positions: a change made on both sides does not alter it."""
    lines = list(difflib.unified_diff(a, b, n=0, lineterm=''))[2:]
    return [line for line in lines if not line.startswith('@@')]


def digest(lines):
    return hashlib.sha256('\n'.join(lines).encode()).hexdigest()[:12] if lines else '-' * 12


def is_copy(a, b):
    return difflib.SequenceMatcher(None, a, b, False).ratio() >= COPY


def last_change(root, path):
    return git(root, 'log', '-1', '--format=%as %h %s', '--', path).strip()[:90]


def load():
    record = {}
    if os.path.isfile(RECORD):
        with open(RECORD, encoding='utf-8') as file:
            for line in file:
                if line.strip() and not line.startswith('#'):
                    value, count, path = line.split(None, 2)
                    record[path.strip()] = (value, int(count))
    return record


def save(record):
    with open(RECORD, 'w', encoding='utf-8', newline='\n') as file:
        file.write(HEADER)
        for path in sorted(record):
            file.write(f'{record[path][0]} {record[path][1]:4} {path}\n')


def main():
    parser = argparse.ArgumentParser(description='Reports where the copies shared by WPF-NT and MAUI-NT have drifted apart.')
    parser.add_argument('--maui', default=os.environ.get('MAUI_NT_ROOT') or os.path.join(os.path.dirname(ROOT), 'MAUI-NT'))
    parser.add_argument('--diff', metavar='PATH')
    parser.add_argument('--accept', metavar='PATH', nargs='+')
    parser.add_argument('--accept-all', action='store_true')
    options = parser.parse_args()
    maui = os.path.abspath(options.maui)
    if not os.path.isdir(os.path.join(maui, 'src', 'NT')):
        print(f'No MAUI-NT checkout in {maui}: name it with --maui DIR or MAUI_NT_ROOT.', file=sys.stderr)
        return 2

    ours, theirs, record = files(ROOT), files(maui), load()
    for path in ([options.diff] if options.diff else options.accept or []):
        if path not in ours or path not in theirs:
            print(f'{path} is not in both checkouts.', file=sys.stderr)
            return 2

    if options.diff:
        path = options.diff
        print('\n'.join(difflib.unified_diff(read(ROOT, ours[path]), read(maui, theirs[path]),
                                             'WPF-NT/' + ours[path], 'MAUI-NT/' + theirs[path], lineterm='')))
        return 0

    drift, pairs = [], {}
    for path in sorted(set(ours) & set(theirs)):
        a, b = read(ROOT, ours[path]), read(maui, theirs[path])
        lines = difference(a, b)
        value = (digest(lines), len(lines))
        if path not in record and lines and not is_copy(a, b):
            continue

        pairs[path] = value
        if path in record and record[path] != value or path not in record and lines:
            drift.append(path)

    removed = sorted(set(record) - set(pairs))
    if options.accept_all:
        save(pairs)
        print(f'Recorded {len(pairs)} shared files, {sum(1 for v in pairs.values() if v[1])} of them with differences.')
        return 0

    if options.accept:
        for path in options.accept:
            a, b = read(ROOT, ours[path]), read(maui, theirs[path])
            lines = difference(a, b)
            record[path] = (digest(lines), len(lines))
        save(record)
        print(f'Recorded {len(options.accept)} file(s).')
        return 0

    print(f'WPF-NT {git(ROOT, "log", "-1", "--format=%h %as").strip()}, MAUI-NT {git(maui, "log", "-1", "--format=%h %as").strip()}: '
          f'{len(pairs)} shared files.')
    for path in drift:
        before = f'{record[path][1]} lines differed, now {pairs[path][1]}' if path in record else f'new pair, {pairs[path][1]} lines differ'
        print(f'\n{path}: {before}\n  WPF-NT   {last_change(ROOT, ours[path])}\n  MAUI-NT  {last_change(maui, theirs[path])}')
    for path in removed:
        print(f'\n{path}: no longer in {"MAUI-NT" if path in ours else "WPF-NT"}')
    if drift or removed:
        print(f'\n{len(drift) + len(removed)} file(s) drifted. Bring the change to the other repository, or record it with --accept '
              '(for a removed file --accept-all).')
        return 1

    print('No drift.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
