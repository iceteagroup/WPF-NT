#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# End-to-end test of WPF NT's MCP (docs/MCP.md): starts the test application McpProbe (tests/WPF-NT/Apps/McpProbe)
# headless and drives it
#   - through the command line (wpf-nt mcp <tool>): launch, tree, find, properties, input, a modal dialog and a dialog
#     of the dialog, a nested frame, exceptions, screenshots, display, run (steps and a script), restart, terminate;
#   - through the stdio MCP server (wpf-nt mcp), as an AI agent does: initialize, tools/list, two instances of the
#     application (McpProbe, McpProbe#2), a modal dialog, image content;
#   - in any start order (an application started before and after the waiting client), over the loopback bridge,
#     read-only;
#   - and the script options of the application itself (--script, --do, --shot: exit codes 0, 3, 5; wpf-nt run).
#
# usage: tests/mcp/run.sh [--no-build]   (Linux and macOS; needs a .NET 10 SDK, or the outputs of a build with --no-build)
# Outputs: artifacts/mcp-test (pictures, logs). Exit code: the number of failed checks (0: all passed).
set -uo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
platform="${WPFNT_BUILD_PLATFORM:-x64}"
out="$root/artifacts/mcp-test"
rm -rf "$out"; mkdir -p "$out"

if [ "${1:-}" != "--no-build" ]; then
  "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Runner" -c Release -v:q -nologo || exit 100
  "$dotnet" build "$root/tests/WPF-NT/Apps/McpProbe" -c Release -p:Platform="$platform" -v:q -nologo || exit 100
fi

app="$root/artifacts/bin/McpProbe/$platform/Release/net10.0/McpProbe.dll"
runner="$root/artifacts/bin/WpfNt.Runner/Release/net10.0/wpf-nt.dll"
[ -f "$app" ] && [ -f "$runner" ] || { echo "run.sh: build first ($app, $runner)" >&2; exit 100; }

# An isolated registry, headless applications.
export WPF_NT_MCP_DIR="$out/registry"
export WPFNT_PLATFORM=Headless
unset DISPLAY WAYLAND_DISPLAY WPF_NT_MCP WPF_NT_MCP_READONLY WPF_NT_MCP_BRIDGE

failed=0
passed=0
pids=()
cleanup() {
  for pid in "${pids[@]}"; do kill "$pid" 2>/dev/null; done
  pkill -f "$app" 2>/dev/null
  true
}
trap cleanup EXIT

wpfnt() { timeout 120 "$dotnet" "$runner" "$@"; }

# check <name> <expected text> <command...>: the command's output (stdout and stderr) must contain the text.
check() {
  local name="$1" expected="$2"; shift 2
  local output
  output="$("$@" 2>&1)"
  if [[ "$output" == *"$expected"* ]]; then
    passed=$((passed + 1)); echo "ok   $name"
  else
    failed=$((failed + 1)); echo "FAIL $name: expected '$expected' in:"; echo "$output" | head -20 | sed 's/^/     /'
  fi
  printf '%s\n' "$output" > "$out/$(echo "$name" | tr -c 'A-Za-z0-9._-' '_').log"
}

# exits <name> <code> <command...>: the command must end with that exit code.
exits() {
  local name="$1" code="$2"; shift 2
  "$@" > "$out/$(echo "$name" | tr -c 'A-Za-z0-9._-' '_').log" 2>&1
  local actual=$?
  if [ "$actual" = "$code" ]; then
    passed=$((passed + 1)); echo "ok   $name (exit $code)"
  else
    failed=$((failed + 1)); echo "FAIL $name: exit $actual, expected $code"; tail -5 "$out/$(echo "$name" | tr -c 'A-Za-z0-9._-' '_').log" | sed 's/^/     /'
  fi
}

echo "== the command line"
check "no application yet" "No WPF NT application with MCP is running" wpfnt mcp list
check "the bare form names run" "wpf-nt run" wpfnt "$app"
check "launch headless" '"platform":"Headless"' wpfnt mcp launch "$app" --raw
check "list" "McpProbe" wpfnt mcp list
check "app_info" '"window_scale":1' wpfnt mcp info --raw
check "windows_list" '"kind":"window"' wpfnt mcp windows --raw
check "tree (logical)" '"name":"greetButton"' wpfnt mcp tree --depth 20 --raw
check "tree (visual)" '"type":"ContentPresenter"' wpfnt mcp tree greetButton --visual --raw
check "find by text" '"name":"greetButton"' wpfnt mcp find Greet --raw
check "find by type" '"type":"CheckBox"' wpfnt mcp find type:CheckBox --raw
check "find by path" '"name":"nameBox"' wpfnt mcp find mainWindow/tabs/nameBox --raw
check "props_list" '"name":"IsChecked"' wpfnt mcp props agreeBox --raw
check "props_set" '"value":"Ada"' wpfnt mcp set nameBox Text Ada --raw
check "props_set a dependency property" '"value":"#FFFF0000"' wpfnt mcp set nameBox Foreground Red --raw
check "props_get an attached property" '"value":"Bottom"' wpfnt mcp get status "(DockPanel.Dock)" --raw
check "click (real input)" '"done":"click"' wpfnt mcp invoke greetButton click --raw
check "the click ran the handler" '"Hello, Ada!"' wpfnt mcp get status Text --raw
check "toggle pattern" '"done":"toggle"' wpfnt mcp invoke agreeBox toggle --raw
check "mouse click with a modifier" '"done":"click"' wpfnt mcp mouse click agreeBox --modifiers Control --raw
check "check a check box by real clicks" '"checked":true' wpfnt mcp invoke agreeBox check --raw
check "a check box's own actions" '"name":"uncheck"' wpfnt mcp actions agreeBox --raw
check "select in a combo box" '"value":"Blue"' sh -c "\"$dotnet\" \"$runner\" mcp invoke colorBox select Blue >/dev/null && \"$dotnet\" \"$runner\" mcp get colorBox SelectedItem --raw"
check "select a tab" '"done":"select"' wpfnt mcp invoke tabs select Lists --raw
check "select in a list" '"Fruit: Cherry"' sh -c "\"$dotnet\" \"$runner\" mcp invoke fruitList select Cherry >/dev/null && \"$dotnet\" \"$runner\" mcp get status --raw"
check "select in a tree" '"Reports"' sh -c "\"$dotnet\" \"$runner\" mcp invoke folderTree select Documents/Reports >/dev/null && \"$dotnet\" \"$runner\" mcp get folderTree SelectedItem.Header --raw"
check "data of a list" '"rows":[["Apple",false]' wpfnt mcp data fruitList --limit 2 --raw
check "data of a tree, as flat rows" '"0/1","Reports",1' wpfnt mcp data folderTree --raw
check "data of a tab control" '"Orders"' wpfnt mcp data tabs --raw
check "actions of a grid" '"name":"sort"' wpfnt mcp actions ordersGrid --raw
check "data of a grid" '"kind":"grid"' sh -c "\"$dotnet\" \"$runner\" mcp invoke tabs click_tab Orders >/dev/null && \"$dotnet\" \"$runner\" mcp data ordersGrid --values --raw"
check "sort a grid with a real header click" '"rows":[["Alfreds"' sh -c "\"$dotnet\" \"$runner\" mcp invoke ordersGrid sort --json '{\"arguments\":{\"column\":\"Customer\"}}' >/dev/null && \"$dotnet\" \"$runner\" mcp data ordersGrid --columns Customer --raw"
check "edit a cell" '"Around the Corner"' sh -c "\"$dotnet\" \"$runner\" mcp invoke ordersGrid edit_cell --json '{\"arguments\":{\"row\":0,\"column\":\"Customer\",\"text\":\"Around the Corner\"}}' >/dev/null && \"$dotnet\" \"$runner\" mcp data ordersGrid --raw"
check "a control's failure is the tool's error" 'out of range' wpfnt mcp invoke ordersGrid select --value 99
check "published actions first" '"name":"AddOrder","description":"Adds an order."' wpfnt mcp actions mainWindow --raw
check "invoke a published action" '"result":"added Ernst"' wpfnt mcp invoke mainWindow AddOrder --json '{"arguments":{"customer":"Ernst","amount":250}}' --raw
check "published data" '"source":"LargeOrders"' wpfnt mcp data mainWindow --raw
check "the published data follows the application" 'Ernst' wpfnt mcp data mainWindow --raw
check "the tree marks what is published" '"actions":"published"' wpfnt mcp tree mainWindow --depth 0 --raw
check "find all of a type" '"type":"TabItem"' wpfnt mcp find mainWindow/type:TabItem --all --raw
check "the control's errors are not the application's exceptions" '"exceptions":[]' wpfnt mcp exceptions --raw
wpfnt mcp invoke tabs click_tab General > /dev/null 2>&1
check "keyboard: focus and type" '"text":"Grace"' sh -c "\"$dotnet\" \"$runner\" mcp invoke tabs select General >/dev/null && \"$dotnet\" \"$runner\" mcp keyboard Control+A Delete --target nameBox >/dev/null && \"$dotnet\" \"$runner\" mcp keyboard --text Grace --raw"
check "keyboard: typed text reaches the handler" '"Hello, Grace!"' sh -c "\"$dotnet\" \"$runner\" mcp invoke greetButton click >/dev/null && \"$dotnet\" \"$runner\" mcp get status --raw"
check "modal dialog: the call answers" '"modal":{"id"' wpfnt mcp invoke dialogButton click --raw
check "modal dialog: windows_list shows it" '"kind":"dialog"' wpfnt mcp windows --raw
check "modal dialog: a dialog of the dialog" '"modal"' wpfnt mcp invoke moreButton click --raw
check "the nested dialog is shown" '"condition":"window"' wpfnt mcp wait window --target More --raw
check "screenshot of all windows" '"windows":3' wpfnt mcp screenshot -o "$out/dialogs.png" --raw
check "the nested dialog closes" '"done"' wpfnt mcp keyboard Enter --raw
check "the dialog takes typing" '"text":"7"' sh -c "\"$dotnet\" \"$runner\" mcp set valueBox Text '' >/dev/null && \"$dotnet\" \"$runner\" mcp keyboard --text 7 --target valueBox --raw"
check "the dialog closes with OK" '"done":"click"' wpfnt mcp invoke okButton click --raw
check "the dialog's result" '"Settings: saved 7"' wpfnt mcp get status --raw
check "menu opens the dialog" '"modal"' wpfnt mcp invoke --action menu --value "File > Settings..." --raw
check "Escape cancels it" '"Settings: cancelled"' sh -c "\"$dotnet\" \"$runner\" mcp keyboard Escape >/dev/null && \"$dotnet\" \"$runner\" mcp wait no_window --target settingsWindow >/dev/null && \"$dotnet\" \"$runner\" mcp get status --raw"
# json <path> reads a value of the JSON on standard input (python3): json modal.message_box.buttons.0.id
json() { python3 -c 'import json,sys
v=json.load(sys.stdin)
for k in sys.argv[1].split("."): v=v[int(k)] if isinstance(v,list) else v[k]
print(v if not isinstance(v,(dict,list)) else json.dumps(v))' "$1"; }
wpfnt mcp invoke --action menu --value "File > About" --raw > "$out/about.json" 2>&1
check "a blocking message box answers modal with its details" '"icon":"Information"' cat "$out/about.json"
check "its caption, text and buttons" '"caption":"About MCP Probe","text":"MCP Probe 1.0"' cat "$out/about.json"
ok="$(json modal.message_box.buttons.0.id < "$out/about.json" 2>/dev/null)"
check "its OK button by id" '"done":"click"' wpfnt mcp invoke "#$ok" click --raw
check "the application got OK" '"Answer: OK"' wpfnt mcp get status --raw
wpfnt mcp invoke askButton click --raw > "$out/ask.json" 2>&1
check "an async message box is in opened" '"icon":"Question"' cat "$out/ask.json"
check "its default and cancel buttons" '"result":"No","default":true' cat "$out/ask.json"
no="$(json opened.0.message_box.buttons.1.id < "$out/ask.json" 2>/dev/null)"
check "No by id closes it" '"closed"' wpfnt mcp invoke "#$no" click --raw
check "the application got No" '"Asked: No"' wpfnt mcp get status --raw
check "a toast is in added" '"text":"Saved"' wpfnt mcp invoke toastButton click --raw
check "a nested frame without a window" '"type":"modal-loop"' wpfnt mcp invoke frameButton click --raw
check "wait for a property" '"condition":"property"' wpfnt mcp wait property --target status --path Text --value "Frame ended" --timeout 5000 --raw
check "an exception of the application" 'the probe threw on purpose' wpfnt mcp invoke throwButton click
check "exceptions" '"type":"System.InvalidOperationException"' wpfnt mcp exceptions --raw
check "screenshot of an element" '"source":"surface"' wpfnt mcp screenshot greetButton -o "$out/greet.png" --raw
check "screenshot, scaled down" '"width":200' wpfnt mcp screenshot --max-size 200 -o "$out/small.png" --raw
check "display: run-time DPI" '"window_scale":2' wpfnt mcp display --scale 2 --raw
check "the picture follows the DPI" '"width":1304' wpfnt mcp screenshot -o "$out/scale2.png" --raw
check "display: two virtual screens" '"x":1280' wpfnt mcp display --json '{"scale":1,"screens":[{"x":0,"y":0,"width":1280,"height":800},{"x":1280,"y":0,"width":1024,"height":768,"scale":1.5}]}' --raw
check "display: theme" '"theme":"Dark"' wpfnt mcp display --theme Dark --raw
check "run: steps" '"failed":0' wpfnt mcp run --json '{"steps":[{"tool":"props_set","args":{"target":"nameBox","path":"Text","value":"Linus"}},{"tool":"invoke","args":{"target":"greetButton","action":"click"}}]}' --raw
printf 'expect status Text Hello, Linus!\nselect tabs Notes\nexpect-text notesBox Line one\nprint fruitList Items.Count\n' > "$out/steps.script"
check "run: a script" '4 steps passed' wpfnt mcp run "$out/steps.script"
exits "run: a failing script" 3 wpfnt mcp run --script "expect status Text nope"
check "logs" 'ARGS=' wpfnt mcp logs --raw
pid1="$(wpfnt mcp info --raw | sed -n 's/.*"pid":\([0-9]*\).*/\1/p')"
check "restart" '"restarted":"McpProbe"' wpfnt mcp restart --raw
pid2="$(wpfnt mcp info --raw | sed -n 's/.*"pid":\([0-9]*\).*/\1/p')"
if [ -n "$pid1" ] && [ -n "$pid2" ] && [ "$pid1" != "$pid2" ]; then passed=$((passed + 1)); echo "ok   restart: a new process ($pid1 -> $pid2)"; else failed=$((failed + 1)); echo "FAIL restart: pid $pid1 -> $pid2"; fi
check "terminate" '"ended":"exit"' wpfnt mcp terminate --raw
check "an ended application's exit record" 'ended: McpProbe' wpfnt mcp list
check "exceptions after the end" '"exit_code":0' wpfnt mcp exceptions --app McpProbe --raw

echo "== any start order"
WPF_NT_MCP=Early "$dotnet" "$app" > "$out/early.log" 2>&1 & pids+=($!)
check "an application started first is found" '"name":"Early"' wpfnt mcp wait-app Early --timeout 30000 --raw
(sleep 3; WPF_NT_MCP=Late exec "$dotnet" "$app" > "$out/late.log" 2>&1) & pids+=($!)
check "an application started later is waited for" '"name":"Late"' wpfnt mcp wait-app Late --timeout 30000 --raw
check "Application.EnableMcp" '"name":"Probe"' sh -c "(\"$dotnet\" \"$app\" --enable > \"$out/enable.log\" 2>&1 &) ; \"$dotnet\" \"$runner\" mcp wait-app Probe --timeout 30000 --raw"
check "three applications" 'Probe' wpfnt mcp list
check "without app: say which" '3 applications are running' wpfnt mcp info
wpfnt mcp terminate --app Early > /dev/null 2>&1
wpfnt mcp terminate --app Late > /dev/null 2>&1
wpfnt mcp terminate --app Probe > /dev/null 2>&1

echo "== read-only"
WPF_NT_MCP=Reader WPF_NT_MCP_READONLY=1 "$dotnet" "$app" > "$out/reader.log" 2>&1 & pids+=($!)
wpfnt mcp wait-app Reader --timeout 30000 > /dev/null 2>&1
check "read-only: reading works" '"Ready"' wpfnt mcp get status --app Reader --raw
check "read-only: changing is refused" 'read-only' wpfnt mcp set nameBox Text x --app Reader
wpfnt mcp terminate --app Reader > /dev/null 2>&1

echo "== the stdio MCP server (two instances, a modal dialog)"
coproc SERVER { WPF_NT_MCP_DIR="$WPF_NT_MCP_DIR" "$dotnet" "$runner" mcp 2> "$out/server.log"; }
request() { # request <id> <json>: sends a request, prints its response
  printf '%s\n' "$2" >&"${SERVER[1]}"
  local line
  while IFS= read -r -t 120 line <&"${SERVER[0]}"; do
    if [[ "$line" == *"\"id\":$1,"* || "$line" == *"\"id\":$1}"* ]]; then printf '%s\n' "$line"; return 0; fi
  done
  echo "(no answer to request $1)"
}
call() { # call <id> <tool> <arguments json>
  request "$1" "{\"jsonrpc\":\"2.0\",\"id\":$1,\"method\":\"tools/call\",\"params\":{\"name\":\"$2\",\"arguments\":$3}}"
}
check "initialize" '"serverInfo":{"name":"wpf-nt"' request 1 '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"run.sh","version":"1"}}}'
printf '%s\n' '{"jsonrpc":"2.0","method":"notifications/initialized"}' >&"${SERVER[1]}"
check "tools/list" '"name":"apps_launch"' request 2 '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
check "apps_launch (first)" '\"app\":\"McpProbe\"' call 3 apps_launch "{\"path\":\"$app\",\"platform\":\"headless\"}"
check "apps_launch (second instance)" '\"app\":\"McpProbe#2\"' call 4 apps_launch "{\"path\":\"$app\",\"platform\":\"headless\",\"screen\":\"1280x800\"}"
check "apps_list: two instances" 'McpProbe#2' call 5 apps_list '{}'
check "the second instance's own screen" '\"width\":1280' call 6 app_info '{"app":"McpProbe#2"}'
check "modal dialog in the second instance" '\"modal\":{' call 7 invoke '{"app":"McpProbe#2","target":"dialogButton","action":"click"}'
check "screenshot as image content" '"type":"image"' call 8 screenshot '{"app":"McpProbe#2"}'
check "the first instance is not modal" '\"modal_depth\":1' call 9 app_info '{"app":"McpProbe"}'
check "the dialog closes" '\"done\":\"click\"' call 10 invoke '{"app":"McpProbe#2","target":"okButton","action":"click"}'
check "the second instance's result" 'Settings: saved 42' call 11 props_get '{"app":"McpProbe#2","target":"status"}'
check "a tool error is isError" '"isError":true' call 12 props_get '{"app":"McpProbe","target":"noSuchElement"}'
check "run a script" '\"failed\":0' call 13 run '{"app":"McpProbe","script":"set nameBox Mary\nclick greetButton\nexpect status Text Hello, Mary!"}'
check "terminate the first" '\"ended\":\"exit\"' call 14 apps_terminate '{"app":"McpProbe"}'
check "terminate the second" '\"ended\":\"exit\"' call 15 apps_terminate '{"app":"McpProbe"}'
exec {SERVER[1]}>&-
wait "$SERVER_PID" 2>/dev/null

echo "== the attached server (wpf-nt mcp --app)"
# attached <app> <requests...>: runs the attached server with the requests on its standard input, prints the answers.
attached() {
  local spec="$1"; shift
  printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}' "$@" \
    | WPF_NT_MCP_DIR="$WPF_NT_MCP_DIR" timeout 60 "$dotnet" "$runner" mcp --app "$spec" 2>> "$out/attached.log"
}
tool() { printf '{"jsonrpc":"2.0","id":%s,"method":"tools/call","params":{"name":"%s","arguments":%s}}' "$1" "$2" "$3"; }
# The application starts after the server: its first call waits for it to register.
(sleep 3; WPF_NT_MCP=Attached timeout 120 "$dotnet" "$app" > "$out/attached-app.log" 2>&1) & pids+=($!)
attached Attached "$(tool 2 app_info '{}')" > "$out/attached-wait.json"
check "the first call waits for the application" '\"name\":\"Attached\"' cat "$out/attached-wait.json"
apid="$(wpfnt mcp info --app Attached --raw | sed -n 's/.*"pid":\([0-9]*\).*/\1/p')"
attached "$apid" '{"jsonrpc":"2.0","id":2,"method":"tools/list"}' "$(tool 3 apps_list '{}')" "$(tool 4 app_info '{"app":"McpProbe"}')" "$(tool 5 props_get '{"target":"status"}')" > "$out/attached.json"
check "the instructions name the application" "attached to one application ($apid)" cat "$out/attached.json"
check "the tool list has no apps_* tools" 'no apps' sh -c "grep -q '\"name\":\"apps_' \"$out/attached.json\" || echo 'no apps'"
check "the schemas have no app argument" 'no app' sh -c "grep '\"id\":2,' \"$out/attached.json\" | grep -q '\"app\":{' || echo 'no app'"
check "apps_* are refused" "'apps_list' is not available" cat "$out/attached.json"
check "another application is refused" "attached to $apid, not McpProbe" cat "$out/attached.json"
check "every tool acts on it" '\"text\":\"Ready\"' cat "$out/attached.json"
check "the CLI's default application (WPF_NT_MCP_APP)" '"name":"Attached"' env WPF_NT_MCP_APP=Attached "$dotnet" "$runner" mcp info --raw
kill -TERM "$apid"; sleep 2
check "kill -TERM writes the exit record" '"exit_code":143' wpfnt mcp exceptions --app Attached --raw
check "kill -TERM removes the entry" 'ended: Attached' wpfnt mcp list
check "an ended pid fails at once" "with pid $apid is not running: it ended" attached "$apid" "$(tool 2 app_info '{}')"
check "exceptions still answer for it" '\"exit_code\":143' attached "$apid" "$(tool 2 exceptions '{}')"

echo "== the loopback bridge"
"$dotnet" "$runner" mcp bridge > "$out/bridge.out" 2> "$out/bridge.log" < <(sleep 600) & bridge=$!; pids+=($bridge)
for _ in $(seq 50); do grep -q '^ws://' "$out/bridge.out" 2>/dev/null && break; sleep 0.2; done
address="$(head -1 "$out/bridge.out")"
check "the bridge prints its address" 'ws://127.0.0.1:' echo "$address"
WPF_NT_MCP=Bridged WPF_NT_MCP_BRIDGE="$address" "$dotnet" "$app" > "$out/bridged.log" 2>&1 & pids+=($!)
check "a bridged application registers" '"name":"Bridged"' wpfnt mcp wait-app Bridged --timeout 30000 --raw
check "it is listed as bridged" '"bridge":true' wpfnt mcp list --raw
check "tools reach it" '"Ready"' wpfnt mcp get status --app Bridged --raw
check "a modal dialog over the bridge" '"modal"' wpfnt mcp invoke dialogButton click --app Bridged --raw
check "and its OK" '"done":"click"' wpfnt mcp invoke okButton click --app Bridged --raw
port="$(echo "$address" | sed 's#ws://127.0.0.1:\([0-9]*\)/.*#\1#')"
check "a wrong token is refused" '403' sh -c "printf 'GET /wrong HTTP/1.1\r\nHost: x\r\n\r\n' | timeout 5 bash -c 'exec 3<>/dev/tcp/127.0.0.1/$port; cat >&3; head -1 <&3' 2>&1 || true"
wpfnt mcp terminate --app Bridged > /dev/null 2>&1
kill "$bridge" 2>/dev/null

echo "== the X11 backend (under Xvfb, when it is installed)"
if command -v Xvfb > /dev/null; then
  Xvfb :93 -screen 0 1280x900x24 > /dev/null 2>&1 & xvfb=$!; pids+=($xvfb)
  sleep 1
  check "launch on X11" '"platform":"X11"' env DISPLAY=:93 WPFNT_PLATFORM=X11 timeout 120 "$dotnet" "$runner" mcp launch "$app" --platform x11 --name OnX11 --raw
  check "X11: input through the window" '"done":"click"' wpfnt mcp invoke greetButton click --app OnX11 --raw
  check "X11: the handler ran" '"Hello, nobody!"' wpfnt mcp get status --app OnX11 --raw
  check "X11: a modal dialog" '"modal"' wpfnt mcp invoke dialogButton click --app OnX11 --raw
  check "X11: the rendered frames" '"source":"surface"' wpfnt mcp screenshot --app OnX11 -o "$out/x11-surface.png" --raw
  check "X11: the screen read back" '"source":"screen"' wpfnt mcp screenshot --source screen --app OnX11 -o "$out/x11-screen.png" --raw
  check "X11: Escape closes the dialog" '"Settings: cancelled"' sh -c "\"$dotnet\" \"$runner\" mcp keyboard Escape --app OnX11 >/dev/null && \"$dotnet\" \"$runner\" mcp wait no_window --target settingsWindow --app OnX11 >/dev/null && \"$dotnet\" \"$runner\" mcp get status --app OnX11 --raw"
  wpfnt mcp terminate --app OnX11 > /dev/null 2>&1
  kill "$xvfb" 2>/dev/null
else
  echo "skipped: no Xvfb"
fi

echo "== the Wayland backend (under Weston's headless backend, when it is installed)"
if command -v weston > /dev/null; then
  # A private runtime folder for the compositor's socket.
  wlrun="$out/wayland-runtime"; mkdir -p "$wlrun"; chmod 700 "$wlrun"
  XDG_RUNTIME_DIR="$wlrun" weston --backend=headless --socket=wpfnt-mcp --width=1280 --height=900 --renderer=pixman --idle-time=0 \
    --log="$out/weston.log" > /dev/null 2>&1 & weston=$!; pids+=($weston)
  for _ in $(seq 50); do [ -S "$wlrun/wpfnt-mcp" ] && break; sleep 0.1; done
  wl() { env XDG_RUNTIME_DIR="$wlrun" WAYLAND_DISPLAY=wpfnt-mcp "$@"; }
  check "launch on Wayland" '"platform":"Wayland"' wl WPFNT_PLATFORM=Wayland timeout 120 "$dotnet" "$runner" mcp launch "$app" --platform wayland --name OnWayland --raw
  check "Wayland: input through the window" '"done":"click"' wpfnt mcp invoke greetButton click --app OnWayland --raw
  check "Wayland: the handler ran" '"Hello, nobody!"' wpfnt mcp get status --app OnWayland --raw
  check "Wayland: a modal dialog" '"modal"' wpfnt mcp invoke dialogButton click --app OnWayland --raw
  check "Wayland: the rendered frames" '"source":"surface"' wpfnt mcp screenshot --app OnWayland -o "$out/wayland-surface.png" --raw
  check "Wayland: no screen read back" 'cannot read the screen back' wpfnt mcp screenshot --source screen --app OnWayland -o "$out/wayland-screen.png" --raw
  check "Wayland: Escape closes the dialog" '"Settings: cancelled"' sh -c "\"$dotnet\" \"$runner\" mcp keyboard Escape --app OnWayland >/dev/null && \"$dotnet\" \"$runner\" mcp wait no_window --target settingsWindow --app OnWayland >/dev/null && \"$dotnet\" \"$runner\" mcp get status --app OnWayland --raw"
  wpfnt mcp terminate --app OnWayland > /dev/null 2>&1
  # Picked by itself on a Wayland session (WAYLAND_DISPLAY set, no WPFNT_PLATFORM).
  check "Wayland: chosen on a Wayland session" '"platform":"Wayland"' wl env -u WPFNT_PLATFORM timeout 120 "$dotnet" "$runner" mcp launch "$app" --name WaylandSession --raw
  wpfnt mcp terminate --app WaylandSession > /dev/null 2>&1
  kill "$weston" 2>/dev/null
else
  echo "skipped: no weston"
fi

echo "== the feature switches (WpfNtMcp=false, WpfNtScripts=false)"
# The switches as the MSBuild properties write them into the runtimeconfig.json.
off="$out/switches-off.runtimeconfig.json"
sed 's/"configProperties": {/"configProperties": {\n      "System.Windows.Mcp.IsSupported": false,\n      "System.Windows.Scripts.IsSupported": false,/' \
  "${app%.dll}.runtimeconfig.json" > "$off"
WPF_NT_MCP=Switched timeout 20 "$dotnet" exec --runtimeconfig "$off" "$app" --do "exit" > "$out/switched.log" 2>&1 &
check "MCP off: the variable does nothing" 'no application' wpfnt mcp wait-app Switched --timeout 8000
sleep 1
check "scripts off: the options are the application's" 'ARGS=--do exit' cat "$out/switched.log"
pkill -f "$off" 2>/dev/null

echo "== launch options"
check "launch with a theme" '"theme":"Dark"' sh -c "\"$dotnet\" \"$runner\" mcp launch \"$app\" --platform headless --theme Dark --name Themed >/dev/null && \"$dotnet\" \"$runner\" mcp info --app Themed --raw"
check "launch with a scale" '"window_scale":1.5' sh -c "\"$dotnet\" \"$runner\" mcp launch \"$app\" --platform headless --scale 1.5 --name Scaled >/dev/null && \"$dotnet\" \"$runner\" mcp info --app Scaled --raw"
check "launch with published actions only" 'PublishedActionsOnly' sh -c "\"$dotnet\" \"$runner\" mcp launch \"$app\" --platform headless --name Strict --json '{\"env\":{\"WPF_NT_MCP_ACTIONS\":\"published\"}}' >/dev/null; \"$dotnet\" \"$runner\" mcp invoke mainWindow Activate --app Strict"
check "published actions run with it" '"result":"added Strict"' wpfnt mcp invoke mainWindow AddOrder --app Strict --json '{"arguments":{"customer":"Strict"}}' --raw
wpfnt mcp terminate --app Strict > /dev/null 2>&1
wpfnt mcp terminate --app Themed > /dev/null 2>&1
wpfnt mcp terminate --app Scaled > /dev/null 2>&1

echo "== the application's own script options"
printf 'expect-title MCP Probe\nclick dialogButton\nexpect-window settingsWindow\nset valueBox 5\nclick okButton\nexpect status Text Settings: saved 5\nshot $OUT/script.png\n' > "$out/app.script"
exits "--script passes" 0 timeout 120 "$dotnet" "$app" --script "$out/app.script" --out "$out"
check "--script: the picture" 'script.png' ls "$out"
exits "--do with a failing step: exit 3" 3 timeout 120 "$dotnet" "$app" --do "expect status Text nope"
exits "--timeout: exit 5" 5 timeout 120 "$dotnet" "$app" --do "wait 10000" --timeout 3
exits "--script of a missing file: exit 2" 2 timeout 60 "$dotnet" "$app" --script "$out/missing.script"
check "--shot" 'screenshot:' timeout 120 "$dotnet" "$app" --shot "$out/shot.png"
check "the script options are not the application's arguments" 'ARGS=mine' timeout 120 "$dotnet" "$app" mine --do "expect-title MCP Probe"
exits "wpf-nt run --do: exit 3" 3 timeout 120 "$dotnet" "$runner" run --do "expect status Text nope" "$app"
check "wpf-nt run --mcp registers" '"name":"ViaRun"' sh -c "(timeout 120 \"$dotnet\" \"$runner\" run --mcp=ViaRun \"$app\" > \"$out/viarun.log\" 2>&1 &); \"$dotnet\" \"$runner\" mcp wait-app ViaRun --timeout 30000 --raw"
wpfnt mcp terminate --app ViaRun > /dev/null 2>&1

echo
echo "$passed passed, $failed failed (outputs: $out)"
exit "$failed"
