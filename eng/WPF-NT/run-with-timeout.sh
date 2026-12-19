#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Runs a command with a time limit, for the probes of the CI workflows and of tests/WPF-NT/Runner/test-runner.sh: an
# application that waits forever (for a window that is never shown, for input, for a child process) must cost
# minutes, not the job's whole time.
#
#   run-with-timeout.sh <seconds> <command> [arguments...]
#
# Exit code: the command's; 124 when it was still running after <seconds>. Then "timed out after <seconds>s: <command>"
# is written to standard error, with what can be said about the process (on macOS a sample of its threads, and a
# screenshot in $RUN_TIMEOUT_SCREENSHOT_DIR when that is set: a dialog in front of the window shows there), and the
# process is ended: its process group where the shell gives it one, SIGTERM and five seconds later SIGKILL.
#
# The watcher writes nothing and holds no pipe of the caller (its output goes to /dev/null) and ends within a second
# of the command, so a caller that captures the output ("$(...)") or a CI step waits for the command only. macOS has
# no timeout(1), which is why this is a script.
set -u
if [ $# -lt 2 ]; then echo "usage: run-with-timeout.sh <seconds> <command> [arguments...]" >&2; exit 2; fi
limit="$1"; shift
case "$limit" in ''|*[!0-9]*) echo "run-with-timeout: <seconds> must be a number, not \"$limit\"" >&2; exit 2 ;; esac

marker="$(mktemp "${TMPDIR:-/tmp}/run-with-timeout.XXXXXX")" || exit 125
rm -f "$marker"
# With job control the command is the leader of a process group of its own, so its children can be ended with it.
set -m 2>/dev/null || true
"$@" &
pid=$!
set +m 2>/dev/null || true

(
  elapsed=0
  while [ "$elapsed" -lt "$limit" ]; do
    sleep 1
    kill -0 "$pid" 2>/dev/null || exit 0
    elapsed=$((elapsed + 1))
  done
  : > "$marker"
  if [ "$(uname -s)" = Darwin ]; then
    if [ -n "${RUN_TIMEOUT_SCREENSHOT_DIR:-}" ] && command -v screencapture >/dev/null 2>&1; then
      mkdir -p "$RUN_TIMEOUT_SCREENSHOT_DIR" && screencapture -x "$RUN_TIMEOUT_SCREENSHOT_DIR/timed-out-$pid.png"
    fi
    if command -v sample >/dev/null 2>&1; then sample "$pid" 2 -file "$marker.sample"; fi
  fi
  kill -TERM -- "-$pid" 2>/dev/null || kill -TERM "$pid" 2>/dev/null
  waited=0
  while [ "$waited" -lt 5 ] && kill -0 "$pid" 2>/dev/null; do sleep 1; waited=$((waited + 1)); done
  kill -KILL -- "-$pid" 2>/dev/null || kill -KILL "$pid" 2>/dev/null
) >/dev/null 2>&1 </dev/null &
watcher=$!

wait "$pid" 2>/dev/null
status=$?
wait "$watcher" 2>/dev/null
if [ -e "$marker" ]; then
  echo "run-with-timeout: timed out after ${limit}s: $*" >&2
  if [ -s "$marker.sample" ]; then
    echo "run-with-timeout: the main thread of process $pid when it was ended (sample):" >&2
    sed -n '/^Call graph:/,/^$/p' "$marker.sample" | head -n 60 >&2
  fi
  rm -f "$marker" "$marker.sample"
  exit 124
fi
exit "$status"
