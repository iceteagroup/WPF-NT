#!/bin/sh
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Starts wpf-nt serve with the applications in /opt/apps (deploy/Dockerfile), Windows builds on the desktop runtime in
# /opt/wpf-nt-runtime:
#   PORT              the port (8080; Railway sets it)
#   WPFNT_TOKEN       the pages need ?token=<it>; unset, anyone with the address can start sessions
#   WPFNT_SESSIONS    at most this many sessions of each application at once (10)
# The WPFNT_REMOTE_* variables of the container (docs/REMOTE.md) are passed on to the sessions.
set -eu
set -- --host 0.0.0.0 --port "${PORT:-8080}" --max-sessions "${WPFNT_SESSIONS:-10}"
if [ -n "${WPFNT_TOKEN:-}" ]; then
  set -- "$@" --token "$WPFNT_TOKEN"
else
  set -- "$@" --insecure
fi

# Windows builds (ILSpy) run on the WPF NT desktop runtime, when the image has one.
if [ -f /opt/wpf-nt-runtime/wpf-nt.json ]; then
  set -- "$@" --runtime /opt/wpf-nt-runtime
fi

# The application of a folder: the one with a .runtimeconfig.json.
entry() {
  config=$(ls "$1"/*.runtimeconfig.json | head -n 1)
  echo "${config%.runtimeconfig.json}.dll"
}

count=$(ls -d /opt/apps/*/ | wc -l)
if [ "$count" -eq 1 ]; then
  set -- "$@" "$(entry /opt/apps/*/)"
else
  for dir in /opt/apps/*/; do
    name=$(basename "$dir")
    set -- "$@" --app "/$name=$(entry "$dir")"
  done
fi

exec dotnet /opt/wpf-nt/wpf-nt.dll serve "$@"
