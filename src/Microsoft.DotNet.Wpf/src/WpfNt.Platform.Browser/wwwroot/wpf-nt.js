// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The page side of the WPF NT browser backend (WpfNt.Platform.Browser, docs/WASM.md).
//
// - Windows: every platform window is an element absolutely positioned in a desktop <div> that fills the page, with a
//   <canvas> (and a title bar for decorated floating windows); the browser composes them.
// - Pixels: BrowserWindow.Present converts the dirty rectangles of a frame, in bands of at most 1 MB, into an RGBA buffer
//   in WebAssembly memory that all windows share; present() wraps a band in an ImageData (no copy) and putImageData
//   copies it to the canvas. No window keeps a copy of its pixels besides the renderer's back buffer and its canvas.
// - Input: DOM events are queued here as numbers and read by the dispatcher loop (takeEvents); nothing runs WPF code
//   from inside a DOM event handler.
// - The loop: with JavaScript Promise Integration (JSPI) the dispatcher loop runs inside one call made through
//   WebAssembly.promising and waits by calling an import wrapped with WebAssembly.Suspending; without JSPI the page
//   calls one pass of the dispatcher (the Pump export) for each event, wake-up and due timer.
//
// JSPI needs no native build: installHooks() wraps an import the runtime already has, env.mono_wasm_console_clear
// (Console.Clear(), which a WPF application has no use for), and keeps the raw export mono_wasm_invoke_jsexport to
// enter the loop without the runtime's JavaScript wrapper (which would restore the shadow stack pointer under the
// suspended frames).

const EV = {
  POINTER: 1, WHEEL: 2, LEAVE: 3, KEY: 4, TEXT: 5, COMPOSITION: 6, RESIZE: 7, CLIPBOARD: 8, PAGEFOCUS: 9, VISIBILITY: 10,
  WINDOWMOVE: 11, WINDOWCLOSE: 12, COLORSCHEME: 13, TOUCH: 14, TOUCHUI: 15, WEBVIEW: 16, TEXTEDIT: 17, TEXTSELECT: 18,
  TEXTSCROLL: 19, A11Y: 20,
};
// A finger that moves less than this (CSS pixels) between down and up is a tap (the soft keyboard rule below).
const TAP_SLOP = 10;
const SLOT = 8;
const TITLE_BAR = 30;

const state = {
  runtime: null,
  exports: null,       // the [JSExport] methods of WpfNt.Platform.Browser
  heap: null,
  rawInvoke: null,     // the raw export mono_wasm_invoke_jsexport
  suspendingImport: false,
  waitKind: 0,         // 2: WPF NT's own import (native build), 1: the import behind Console.Clear()
  capture: false,      // the next call of the entry export is captured (its method handle), not run
  entryMethod: 0,
  pendingWait: null,   // the promise the suspending import returns next
  wake: null,
  wakePending: false,
  waitTimer: 0,
  inLoop: false,       // the loop's promising call is running or suspended
  suspended: false,
  eventDriven: false,
  pumpScheduled: false,
  pumpTimer: 0,
  pumping: false,
  pumpChannel: null,
  events: [],
  texts: [],
  files: [],
  picked: [],          // the files of the last file picker: { name, data }
  saveHandles: new Map(), // id -> the file handle of a save picker
  saveHandleId: 0,
  lazyFetches: new Map(), // assembly name -> the promise of its download
  lazyBytes: new Map(),   // assembly name -> its bytes, until the runtime has loaded it
  windows: new Map(),
  desktop: null,
  input: null,
  composing: false,
  heldPaste: null,
  stats: { presents: 0, presentPixels: 0, presentMs: 0, waits: 0, pumps: 0, latencies: [] },
  marks: {},           // startup marks: name -> milliseconds after navigation (mark())
  inputTime: 0,        // when the oldest pointer or wheel event not yet followed by a frame was queued
  touch: null,         // the primary finger while it is down: { id, x, y, moved }
  touchTarget: null,   // .NET's answer for the finger down now: { id, editable, mode, hint }
  editing: null,       // the focused element takes text (.NET, setKeyboard): { mode, hint, capitalize }
  keyboard: false,     // the soft keyboard was asked for (the input was focused for it inside a gesture)
  keyboardLog: [],     // when the input was focused for the soft keyboard: { at, event, mode, active } (tests)
  audio: null,         // the AudioContext of the system sounds (playSystemSound), made at the first sound
  sounds: [],          // the system sounds played: { at, sound } (tests)
  lastPointerType: '',
};

globalThis.__wpfnt = state;

// ?trace: the calls of the backend in the console.
function trace(...args) {
  if (state.trace) {
    console.log('WPFNT-TRACE', ...args);
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// JavaScript Promise Integration
// ---------------------------------------------------------------------------------------------------------------------

/**
 * Whether the browser has JSPI. globalThis.__wpfntNoJspi = true (set before installHooks; the samples set it for
 * ?nojspi) makes the backend behave as in a browser without it.
 */
export function jspiSupported() {
  return !globalThis.__wpfntNoJspi && typeof WebAssembly.Suspending === 'function' && typeof WebAssembly.promising === 'function';
}

/**
 * Hooks WebAssembly.instantiate(Streaming): wraps the import env.mono_wasm_console_clear with WebAssembly.Suspending
 * and keeps the raw export mono_wasm_invoke_jsexport. Call before dotnet.create().
 */
export function installHooks() {
  if (globalThis.__wpfntHooked) {
    return;
  }

  globalThis.__wpfntHooked = true;
  const takeWait = () => {
    const pending = state.pendingWait;
    state.pendingWait = null;
    return pending;
  };
  const wrapImports = (imports) => {
    if (!imports || !jspiSupported()) {
      return imports;
    }

    // A native build (AOT, or a publish with the wasm-tools workload) links WPF NT's own wait: the import marked by
    // wpfnt_browser.lib.js, whatever its name is after the link.
    for (const module of Object.values(imports)) {
      if (!module || typeof module !== 'object') {
        continue;
      }

      for (const [name, value] of Object.entries(module)) {
        if (typeof value === 'function' && value.__wpfntSuspending) {
          module[name] = new WebAssembly.Suspending(takeWait);
          state.suspendingImport = true;
          state.waitKind = 2;
          return imports;
        }
      }
    }

    // The runtime as it ships: the import behind Console.Clear().
    const env = imports.env;
    if (!env || typeof env.mono_wasm_console_clear !== 'function') {
      return imports;
    }

    const clear = env.mono_wasm_console_clear;
    env.mono_wasm_console_clear = new WebAssembly.Suspending((...args) => takeWait() ?? clear(...args));
    state.suspendingImport = true;
    state.waitKind = 1;
    return imports;
  };
  const keep = (result) => {
    const instance = result && (result.instance ?? result);
    const raw = instance && instance.exports && instance.exports.mono_wasm_invoke_jsexport;
    if (typeof raw !== 'function' || !state.suspendingImport) {
      return result;
    }

    // The runtime calls exports through this object: the entry export is intercepted once, to learn the method
    // handle of BrowserInterop.Entry, which startLoop then calls itself through WebAssembly.promising.
    state.rawInvoke = raw;
    const exports = {};
    for (const [name, value] of Object.entries(instance.exports)) {
      exports[name] = value;
    }

    exports.mono_wasm_invoke_jsexport = (method, args) => {
      if (state.capture) {
        state.capture = false;
        state.entryMethod = method;
        return;
      }

      return raw(method, args);
    };
    const patched = { exports };
    return result.instance ? { instance: patched, module: result.module } : patched;
  };
  const instantiate = WebAssembly.instantiate;
  WebAssembly.instantiate = (source, imports) => instantiate.call(WebAssembly, source, wrapImports(imports)).then(keep);
  const streaming = WebAssembly.instantiateStreaming;
  if (streaming) {
    WebAssembly.instantiateStreaming = (source, imports) => streaming.call(WebAssembly, source, wrapImports(imports)).then(keep);
  }
}

/** "jspi" when the loop can suspend, else "none". */
export function blockingMode() {
  return jspiSupported() && state.suspendingImport && state.rawInvoke ? 'jspi' : 'none';
}

/**
 * How the loop suspends: 2 through WPF NT's own import (a native build: BrowserInterop calls wpfnt_wait), 1 through the
 * import behind Console.Clear() (the runtime as it ships), 0 not at all.
 */
export function waitKind() {
  return blockingMode() === 'jspi' ? state.waitKind : 0;
}

/** Whether the calling code is on the loop's stack, which can suspend. */
export function canSuspend() {
  return blockingMode() === 'jspi' && state.inLoop && !state.suspended;
}

/**
 * Arms a wait: 1 when the caller must now call the suspending import (BrowserInterop.Suspend), 0 when events or a wake-up
 * are pending (nothing waits), -1 when the stack cannot suspend here.
 */
export function armWait(milliseconds) {
  if (state.events.length > 0 || state.wakePending) {
    state.wakePending = false;
    return 0;
  }

  if (!canSuspend()) {
    return -1;
  }

  state.stats.waits++;
  state.suspended = true;
  state.pendingWait = new Promise((resolve) => {
    const done = () => {
      if (state.waitTimer) {
        clearTimeout(state.waitTimer);
        state.waitTimer = 0;
      }

      state.wake = null;
      state.suspended = false;
      resolve();
    };
    state.wake = done;
    if (milliseconds >= 0) {
      state.waitTimer = setTimeout(done, milliseconds);
    }
  });
  return 1;
}

/**
 * Arms a zero-delay suspension: a loop that never waits (a nested frame that is always busy, a test pumping the
 * dispatcher) yields to the browser now and then, so that the runtime's timers and thread pool, the network and the
 * page's rendering progress. Returns 1 when the caller must now call the suspending import, 0 when it cannot suspend.
 */
export function armYield() {
  if (!canSuspend()) {
    return 0;
  }

  state.stats.yields = (state.stats.yields || 0) + 1;
  state.suspended = true;
  state.pendingWait = new Promise((resolve) => {
    if (!state.yieldChannel) {
      state.yieldChannel = new MessageChannel();
      state.yieldChannel.port1.onmessage = () => {
        const done = state.yieldDone;
        state.yieldDone = null;
        if (done) {
          done();
        }
      };
    }

    // A macrotask after the timers that are due (setTimeout(0) lets them run first; the channel has no 4 ms clamp).
    state.yieldDone = () => {
      state.suspended = false;
      resolve();
    };
    setTimeout(() => state.yieldChannel.port2.postMessage(0), 0);
  });
  return 1;
}

function wake() {
  if (state.wake) {
    state.wake();
  } else {
    state.wakePending = true;
    if (state.eventDriven) {
      schedulePump(0);
    }
  }
}

/** Makes a pending or the next wait return; without JSPI, schedules a pass of the dispatcher. */
export function wakeup() {
  wake();
}

// Without JSPI the browser's event loop drives the dispatcher: every event, wake-up and due timer runs one pass (the
// Pump export), which returns when the next pass is needed: 0 at once, n > 0 in n milliseconds, -1 on the next event.
// Passes are queued through a MessageChannel (no 4 ms clamp of nested timeouts), so the browser renders and handles
// input between them.
function schedulePump(milliseconds) {
  if (milliseconds > 0) {
    if (state.pumpTimer) {
      clearTimeout(state.pumpTimer);
    }

    state.pumpTimer = setTimeout(() => {
      state.pumpTimer = 0;
      schedulePump(0);
    }, milliseconds);
    return;
  }

  if (state.pumpScheduled) {
    return;
  }

  state.pumpScheduled = true;
  if (!state.pumpChannel) {
    state.pumpChannel = new MessageChannel();
    state.pumpChannel.port1.onmessage = runPump;
  }

  state.pumpChannel.port2.postMessage(0);
}

function runPump() {
  state.pumpScheduled = false;
  if (state.pumping) {
    return;
  }

  let next = -1;
  trace('pump');
  state.pumping = true;
  state.wakePending = false;
  state.stats.pumps++;
  try {
    next = state.exports.Pump();
  } catch (e) {
    console.error('WPF NT: the dispatcher pass failed', e);
  } finally {
    state.pumping = false;
  }

  if (next >= 0) {
    schedulePump(next);
  }
}

/**
 * Runs the application's Main inside the loop (the Entry export), after the current task. With JSPI the call is made
 * through WebAssembly.promising and returns when the application has exited; without it, it returns when Main does
 * (await application.RunAsync(...) leaves the application running) and the page's events drive the dispatcher.
 */
export function startLoop() {
  setTimeout(async () => {
    if (blockingMode() === 'jspi') {
      // Learn the method handle of Entry (the call is captured by the patched export, not run), then call it raw:
      // a zeroed argument frame as the runtime's wrapper makes for a method without arguments or result.
      state.capture = true;
      state.exports.Entry();
      if (state.capture || !state.entryMethod) {
        state.capture = false;
        state.suspendingImport = false; // the runtime did not go through the patched export: no blocking mode
      }
    }

    if (blockingMode() === 'jspi') {
      const module = state.runtime.Module;
      const frame = module._malloc(256);
      state.heap().fill(0, frame, frame + 256);
      state.inLoop = true;
      try {
        await WebAssembly.promising(state.rawInvoke)(state.entryMethod, frame);
      } catch (e) {
        console.error('WPF NT: the loop failed', e);
        fatal('WPF NT: the loop failed.\n' + e);
      } finally {
        state.inLoop = false;
        module._free(frame);
      }

      return;
    }

    try {
      state.exports.Entry();
    } catch (e) {
      console.error('WPF NT: Main failed', e);
    }

    state.eventDriven = true;
    schedulePump(0);
  }, 0);
}

/** Shows the text of a failure that ends the application on the page (and in the console). */
export function fatal(text) {
  console.error(text);
  const box = document.createElement('pre');
  box.className = 'wpfnt-fatal';
  box.textContent = text;
  box.style.cssText = 'position:absolute;left:16px;top:16px;right:16px;max-height:80%;overflow:auto;margin:0;padding:12px 16px;white-space:pre-wrap;'
    + 'font:13px/1.4 system-ui,sans-serif;color:#7f1d1d;background:#fef2f2;border:1px solid #fecaca;border-radius:6px;z-index:2147483647';
  document.body.appendChild(box);
}

/**
 * Records a startup mark (milliseconds after navigation), once per name: globalThis.__wpfnt.marks, and the browser's
 * performance timeline ("wpfnt:<name>"). The backend marks runtime-ready, main, loop-entered, first-window and
 * first-frame; an application adds its own with BrowserApplication.Mark.
 */
export function mark(name) {
  if (!(name in state.marks)) {
    state.marks[name] = performance.now();
    try { performance.mark('wpfnt:' + name); } catch { /* no User Timing */ }
  }
}

export function traceEnabled() {
  return !!state.trace;
}

export function log(text) {
  console.log(text);
}

export function now() {
  return performance.now();
}

// ---------------------------------------------------------------------------------------------------------------------
// Events
// ---------------------------------------------------------------------------------------------------------------------

function push(type, a = 0, b = 0, c = 0, d = 0, e = 0, f = 0, g = 0) {
  if ((type === EV.POINTER || type === EV.WHEEL || type === EV.KEY) && !state.inputTime) {
    state.inputTime = performance.now();
  }

  state.events.push(type, a, b, c, d, e, f, g);
  wake();
}

function pushText(type, text, a = 0) {
  state.texts.push(text);
  push(type, a, state.texts.length - 1);
}

export function eventCount() {
  return state.events.length;
}

/** The queued events (8 numbers each); clears the queue. */
export function takeEvents() {
  const events = state.events;
  state.events = [];
  return events;
}

/** The strings the events taken last refer to. */
export function takeTexts() {
  const texts = state.texts;
  state.texts = [];
  return texts;
}

function modifiers(e) {
  return (e.altKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.shiftKey ? 4 : 0) | (e.metaKey ? 8 : 0);
}

// ---------------------------------------------------------------------------------------------------------------------
// Desktop and windows
// ---------------------------------------------------------------------------------------------------------------------

/** Creates the desktop (the element that holds the windows) and the input element; hooks the DOM events. */
export async function init(runtime) {
  state.runtime = runtime;
  const module = runtime.Module;
  state.heap = () => module.HEAPU8;
  state.exports = (await runtime.getAssemblyExports('WpfNt.Platform.Browser')).WpfNt.Platform.Browser.BrowserInterop;

  let desktop = document.getElementById('wpf-nt-desktop');
  if (!desktop) {
    desktop = document.createElement('div');
    desktop.id = 'wpf-nt-desktop';
    document.body.appendChild(desktop);
  }

  Object.assign(desktop.style, { position: 'fixed', inset: '0', overflow: 'hidden', touchAction: 'none', userSelect: 'none', webkitUserSelect: 'none', outline: 'none' });
  // Safari on iPhone and iPad starts its own pinch with a second finger, whatever touch-action says, and cancels the
  // pointers: the application would never see the pinch (docs/TOUCH.md). Its gesture events and a touchmove of two or
  // more fingers are cancelled here, while the application owns the page (the end screen zooms as a page does).
  const ownsTouch = () => desktop.isConnected;
  for (const type of ['gesturestart', 'gesturechange', 'gestureend']) {
    document.addEventListener(type, (e) => {
      if (ownsTouch()) {
        e.preventDefault();
      }
    }, { passive: false });
  }

  desktop.addEventListener('touchmove', (e) => {
    if (e.touches.length > 1 && ownsTouch()) {
      e.preventDefault();
    }
  }, { passive: false });
  state.desktop = desktop;

  // The text input: a hidden textarea that keeps the keyboard focus (keys, text, IME compositions, paste).
  const input = document.createElement('textarea');
  input.id = 'wpf-nt-input';
  // inputmode "none" at rest: no soft keyboard until a text box is tapped (the soft keyboard, below).
  for (const [name, value] of Object.entries({ autocomplete: 'off', autocorrect: 'off', autocapitalize: 'off', spellcheck: 'false', 'aria-hidden': 'true', tabindex: '-1', inputmode: 'none' })) {
    input.setAttribute(name, value);
  }

  Object.assign(input.style, {
    position: 'absolute', left: '0px', top: '0px', width: '1px', height: '1px', opacity: '0', padding: '0', border: '0',
    margin: '0', resize: 'none', overflow: 'hidden', zIndex: '-1', caretColor: 'transparent', fontSize: '16px',
  });
  desktop.appendChild(input);
  state.input = input;

  hookInput(input);
  hookMirror(input);

  // Mouse and pen: pointer events as the mouse (EV.POINTER). Touch: every finger as EV.TOUCH, which the backend turns
  // into WPF touch, the mouse, or a pan of the scroll viewer under the finger (BrowserTouchInput.cs). The desktop has
  // touch-action: none, so the browser neither scrolls nor zooms the page for a finger and sends no pointercancel.
  desktop.addEventListener('pointerdown', (e) => {
    state.lastPointerType = e.pointerType;
    if (onMirror(e)) {
      // The textarea over a text box: the browser's caret, long press and selection handles.
      return;
    }

    if (e.pointerType === 'touch') {
      if (e.isPrimary) {
        state.touch = { id: e.pointerId, x: e.clientX, y: e.clientY, moved: false };
        state.touchTarget = null;
      }

      try { desktop.setPointerCapture(e.pointerId); } catch { /* the pointer is gone */ }
      push(EV.TOUCH, 1, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0);
      e.preventDefault();
      return;
    }

    focusInput();
    if (e.pointerType === 'mouse' || e.isPrimary) {
      try { desktop.setPointerCapture(e.pointerId); } catch { /* the pointer is gone */ }
      push(EV.POINTER, 1, e.clientX, e.clientY, e.button, modifiers(e), e.timeStamp | 0, pointerType(e));
    }

    e.preventDefault();
  });
  desktop.addEventListener('pointermove', (e) => {
    if (onMirror(e)) {
      return;
    }

    if (e.pointerType === 'touch') {
      const touch = state.touch;
      if (touch && touch.id === e.pointerId && Math.abs(e.clientX - touch.x) + Math.abs(e.clientY - touch.y) > TAP_SLOP) {
        touch.moved = true;
      }

      // Coalesced per finger: only its last position before the loop reads the queue matters.
      const n = state.events.length;
      if (n >= SLOT && state.events[n - SLOT] === EV.TOUCH && state.events[n - SLOT + 1] === 0 && state.events[n - SLOT + 4] === e.pointerId) {
        state.events[n - SLOT + 2] = e.clientX;
        state.events[n - SLOT + 3] = e.clientY;
        state.events[n - SLOT + 6] = e.timeStamp | 0;
        wake();
      } else {
        push(EV.TOUCH, 0, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0);
      }

      return;
    }

    if (e.pointerType === 'mouse' || e.isPrimary) {
      // Moves are coalesced: only the last position before the loop reads the queue matters.
      const n = state.events.length;
      if (n >= SLOT && state.events[n - SLOT] === EV.POINTER && state.events[n - SLOT + 1] === 0) {
        state.events[n - SLOT + 2] = e.clientX;
        state.events[n - SLOT + 3] = e.clientY;
        state.events[n - SLOT + 5] = modifiers(e);
        state.events[n - SLOT + 6] = e.timeStamp | 0;
        wake();
      } else {
        push(EV.POINTER, 0, e.clientX, e.clientY, -1, modifiers(e), e.timeStamp | 0, pointerType(e));
      }
    }
  });
  const up = (kind) => (e) => {
    if (onMirror(e)) {
      return;
    }

    if (e.pointerType === 'touch') {
      push(EV.TOUCH, kind, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0);
      if (state.touch && state.touch.id === e.pointerId) {
        state.endedTouch = { id: e.pointerId, at: performance.now() };
        if (kind === 2) {
          // Still inside the user's gesture: the only moment a mobile browser opens the soft keyboard for a focus.
          touchEnded('pointerup');
        }

        state.touch = null;
      }

      return;
    }

    if (e.pointerType === 'mouse' || e.isPrimary) {
      push(EV.POINTER, kind, e.clientX, e.clientY, e.button, modifiers(e), e.timeStamp | 0, pointerType(e));
    }
  };
  desktop.addEventListener('pointerup', up(2));
  desktop.addEventListener('pointercancel', up(3));
  // iOS Safari counts touchend (not pointerup in every version) as the gesture that may open the keyboard: the same
  // decision again there (it does nothing when pointerup already focused the input for the keyboard).
  desktop.addEventListener('touchend', (e) => {
    if (!onMirror(e)) {
      touchEnded('touchend');
    }
  }, { passive: true });
  desktop.addEventListener('pointerleave', () => push(EV.LEAVE));
  desktop.addEventListener('wheel', (e) => {
    // A notch of a mouse wheel is 100 CSS pixels (deltaMode 0) or 3 lines; WPF takes notches, positive away from the user.
    const unit = e.deltaMode === 1 ? 3 : e.deltaMode === 2 ? 1 : 100;
    push(EV.WHEEL, 0, e.clientX, e.clientY, -e.deltaX / unit, -e.deltaY / unit, modifiers(e));
    e.preventDefault();
  }, { passive: false });
  desktop.addEventListener('contextmenu', (e) => {
    // The browser's edit menu over a text box (setTextMirror); none elsewhere.
    if (!onMirror(e)) {
      e.preventDefault();
    }
  });
  desktop.addEventListener('dragstart', (e) => e.preventDefault());

  window.addEventListener('resize', () => push(EV.RESIZE));
  watchVisualViewport();
  watchTouchUi();
  window.addEventListener('focus', () => {
    focusInput();
    push(EV.PAGEFOCUS, 1);
  });
  window.addEventListener('blur', () => push(EV.PAGEFOCUS, 0));
  document.addEventListener('visibilitychange', () => push(EV.VISIBILITY, document.visibilityState === 'visible' ? 1 : 0));
  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => push(EV.COLORSCHEME));
  window.matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change', () => push(EV.COLORSCHEME));
  window.matchMedia('(prefers-reduced-transparency: reduce)').addEventListener('change', () => push(EV.COLORSCHEME));
  window.addEventListener('beforeunload', onBeforeUnload);
  watchScale();
  focusInput();
}

/** Hooks the keys, the text, the IME compositions and the paste of a hidden text field. */
function hookInput(input) {
  input.addEventListener('keydown', onKeyDown);
  input.addEventListener('keyup', onKeyUp);
  input.addEventListener('input', onInput);
  // Soft keyboards send Backspace and Delete as "Unidentified" keys (keyCode 229) followed by an edit of the textarea,
  // which is empty: the edit is the key.
  input.addEventListener('beforeinput', (e) => {
    const vk = e.inputType === 'deleteContentBackward' ? 8 : e.inputType === 'deleteContentForward' ? 46 : 0;
    if (vk === 0 || state.composing || e.isComposing || input.value) {
      return;
    }

    e.preventDefault();
    push(EV.KEY, 1, vk, 0, 0);
    push(EV.KEY, 0, vk, 0, 0);
  });
  input.addEventListener('compositionstart', () => {
    state.composing = true;
    if (state.mirror) {
      return;
    }

    pushText(EV.COMPOSITION, '', 0);
  });
  input.addEventListener('compositionupdate', (e) => {
    if (!state.mirror) {
      pushText(EV.COMPOSITION, e.data ?? '', 1);
    }
  });
  input.addEventListener('compositionend', (e) => {
    state.composing = false;
    if (state.mirror) {
      // The composed text is in the textarea already (TEXTEDIT as it was typed).
      mirrorInput();
      return;
    }

    pushText(EV.COMPOSITION, e.data ?? '', 2);
    input.value = '';
  });
  input.addEventListener('paste', onPaste);
  input.addEventListener('blur', () => setTimeout(() => {
    a11yHideInput(input);
    if (document.hasFocus() && (document.activeElement === document.body || !document.activeElement)) {
      focusInput();
    }
  }, 0));
}

function pointerType(e) {
  return e.pointerType === 'touch' ? 1 : e.pointerType === 'pen' ? 2 : 0;
}

let lastRatio = 0;
function watchScale() {
  const check = () => {
    if (window.devicePixelRatio !== lastRatio) {
      const first = lastRatio === 0;
      lastRatio = window.devicePixelRatio;
      window.matchMedia(`(resolution: ${lastRatio}dppx)`).addEventListener('change', check, { once: true });
      if (!first) {
        push(EV.RESIZE);
      }
    }
  };
  check();
  setInterval(check, 500); // an emulated ratio raises no event
}

/**
 * [width, height, devicePixelRatio, prefers dark, prefers reduced motion, touch-first device, prefers reduced
 * transparency] of the page. The height is the visible part of the page (the visual viewport, which the soft keyboard shrinks) when it is not zoomed.
 */
export function screenInfo() {
  return [
    window.innerWidth, visibleArea().height, window.devicePixelRatio || 1,
    window.matchMedia('(prefers-color-scheme: dark)').matches ? 1 : 0,
    window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 1 : 0,
    touchUiDetected() ? 1 : 0,
    window.matchMedia('(prefers-reduced-transparency: reduce)').matches ? 1 : 0,
  ];
}

// The visible part of the page. On iOS (and in Chrome on Android unless the page's viewport says
// interactive-widget=resizes-content) the soft keyboard shrinks the visual viewport only, not the window: the desktop
// then follows the visual viewport, so that WPF lays the page out above the keyboard. A zoomed page (scale not 1) keeps
// the window's size.
function visibleArea() {
  const vv = window.visualViewport;
  if (vv && Math.abs(vv.scale - 1) < 0.01 && vv.height > 0) {
    return { top: Math.max(0, vv.offsetTop), height: Math.min(window.innerHeight, Math.round(vv.height)) };
  }

  return { top: 0, height: window.innerHeight };
}

function watchVisualViewport() {
  const vv = window.visualViewport;
  if (!vv) {
    return;
  }

  let last = '';
  const apply = () => {
    const area = visibleArea();
    const desktop = state.desktop;
    const key = `${area.top},${area.height},${window.innerHeight}`;
    if (!desktop || key === last) {
      return;
    }

    last = key;
    if (area.top > 0 || area.height < window.innerHeight) {
      Object.assign(desktop.style, { top: `${area.top}px`, height: `${area.height}px`, bottom: 'auto' });
    } else {
      Object.assign(desktop.style, { top: '0px', height: '', bottom: '0px' });
    }

    push(EV.RESIZE);
  };
  vv.addEventListener('resize', apply);
  vv.addEventListener('scroll', apply);
}

/**
 * Whether the device is touch-first (a phone or a tablet): its primary pointer is coarse and cannot hover, or the
 * browser says it is mobile. A laptop with a touch screen (a fine primary pointer) is not. The backend then uses the
 * mobile scroll bars (thin, over the content, shown while scrolling); BrowserApplication.TouchUserInterface overrides it.
 */
function touchUiDetected() {
  const coarse = window.matchMedia('(pointer: coarse)').matches;
  const noHover = window.matchMedia('(hover: none)').matches;
  return (coarse && noHover) || navigator.userAgentData?.mobile === true;
}

/** Whether the page was detected as touch-first (BrowserApplication.TouchUserInterface). */
export function touchUi() {
  return touchUiDetected();
}

// A tablet that gets a mouse (or loses it) changes its primary pointer: the backend follows.
function watchTouchUi() {
  for (const query of ['(pointer: coarse)', '(hover: none)']) {
    window.matchMedia(query).addEventListener('change', () => push(EV.TOUCHUI));
  }
}

/** Creates a window element (hidden): kind 0 top-level, 1 popup. */
export function createWindow(id, kind, transparent, decorated, title) {
  trace('createWindow', id, kind, transparent, decorated, title);
  const element = document.createElement('div');
  element.className = kind === 1 ? 'wpfnt-window wpfnt-popup' : 'wpfnt-window';
  element.dataset.wpfntWindow = String(id);
  Object.assign(element.style, { position: 'absolute', left: '0px', top: '0px', display: 'none' });
  const canvas = document.createElement('canvas');
  Object.assign(canvas.style, { position: 'absolute', left: '0px', top: '0px', width: '100%', height: '100%', display: 'block' });
  const context = canvas.getContext('2d', { alpha: transparent, desynchronized: false });
  const win = { id, kind, element, canvas, context, transparent, decorated: false, title, x: 0, y: 0, titleBar: null, titleText: null };
  element.appendChild(canvas);
  state.desktop.appendChild(element);
  state.windows.set(id, win);
  if (decorated) {
    setDecorated(id, true);
  }
}

/**
 * Gives a floating top-level window its frame (a shadow, and a title bar with the title and a close button, drawn by
 * the page: WPF NT expects decorations from the platform), or takes it away (the window became the page).
 */
export function setDecorated(id, decorated) {
  const win = state.windows.get(id);
  if (!win || win.decorated === decorated) {
    return;
  }

  win.decorated = decorated;
  const element = win.element;
  if (!decorated) {
    element.style.boxShadow = '';
    if (win.titleBar) {
      win.titleBar.remove();
      win.titleBar = null;
      win.titleText = null;
    }

    return;
  }

  element.style.boxShadow = '0 8px 32px rgba(0,0,0,.28), 0 0 0 1px rgba(0,0,0,.18)';
  const bar = document.createElement('div');
  bar.className = 'wpfnt-titlebar';
  bar.setAttribute('aria-hidden', 'true'); // the window's element has its title (accessibility)
  Object.assign(bar.style, {
    position: 'absolute', left: '0px', right: '0px', top: `${-TITLE_BAR}px`, height: `${TITLE_BAR}px`, display: 'flex', alignItems: 'center',
    background: '#ffffff', color: '#1f1f1f', font: '12px "Segoe UI", system-ui, sans-serif', boxShadow: '0 0 0 1px rgba(0,0,0,.18)',
    cursor: 'default', boxSizing: 'border-box',
  });
  const text = document.createElement('span');
  Object.assign(text.style, { flex: '1', padding: '0 10px', overflow: 'hidden', whiteSpace: 'nowrap', textOverflow: 'ellipsis', pointerEvents: 'none' });
  text.textContent = win.title;
  const close = document.createElement('div');
  close.className = 'wpfnt-close';
  close.textContent = '\u2715';
  Object.assign(close.style, { width: '44px', height: '100%', display: 'flex', alignItems: 'center', justifyContent: 'center', fontSize: '11px' });
  close.addEventListener('pointerenter', () => { close.style.background = '#c42b1c'; close.style.color = '#fff'; });
  close.addEventListener('pointerleave', () => { close.style.background = ''; close.style.color = ''; });
  close.addEventListener('pointerdown', (e) => e.stopPropagation());
  close.addEventListener('click', (e) => {
    e.stopPropagation();
    push(EV.WINDOWCLOSE, id);
  });
  bar.appendChild(text);
  bar.appendChild(close);
  hookTitleBar(win, bar);
  element.insertBefore(bar, win.canvas);
  win.titleBar = bar;
  win.titleText = text;
}

// The title bar moves its window: the page does it (no repaint), and tells WPF the new position.
function hookTitleBar(win, bar) {
  let drag = null;
  bar.addEventListener('pointerdown', (e) => {
    e.stopPropagation();
    e.preventDefault();
    focusInput();
    if (e.button !== 0) {
      return;
    }

    drag = { x: e.clientX - win.x, y: e.clientY - win.y };
    bar.setPointerCapture(e.pointerId);
  });
  bar.addEventListener('pointermove', (e) => {
    e.stopPropagation();
    if (drag) {
      const x = Math.min(window.innerWidth - 48, Math.max(48 - win.element.offsetWidth, e.clientX - drag.x));
      const y = Math.min(window.innerHeight - 24, Math.max(TITLE_BAR, e.clientY - drag.y));
      win.x = Math.round(x);
      win.y = Math.round(y);
      win.element.style.left = `${win.x}px`;
      win.element.style.top = `${win.y}px`;
      if (state.mirror?.id === win.id) {
        placeMirror();
      }

      push(EV.WINDOWMOVE, win.id, win.x, win.y);
    }
  });
  const end = (e) => {
    e.stopPropagation();
    drag = null;
  };
  bar.addEventListener('pointerup', end);
  bar.addEventListener('pointercancel', end);
}

export function destroyWindow(id) {
  const win = state.windows.get(id);
  if (win) {
    win.element.remove();
    state.windows.delete(id);
    a11yRemove(id);
  }
}

/** Position and size in CSS pixels; the canvas size in device pixels. */
export function setBounds(id, x, y, width, height, surfaceWidth, surfaceHeight) {
  trace('setBounds', id, x, y, width, height, surfaceWidth, surfaceHeight);
  const win = state.windows.get(id);
  if (!win) {
    return;
  }

  win.x = x;
  win.y = y;
  Object.assign(win.element.style, { left: `${x}px`, top: `${y}px`, width: `${width}px`, height: `${height}px` });
  if (state.mirror?.id === id) {
    placeMirror();
  }
  if (win.canvas.width !== surfaceWidth || win.canvas.height !== surfaceHeight) {
    // Keep what is shown until the next frame: a resized canvas is cleared.
    let keep = null;
    if (win.canvas.width > 0 && win.canvas.height > 0 && win.presented) {
      try { keep = win.context.getImageData(0, 0, Math.min(win.canvas.width, surfaceWidth), Math.min(win.canvas.height, surfaceHeight)); } catch { keep = null; }
    }

    win.canvas.width = surfaceWidth;
    win.canvas.height = surfaceHeight;
    if (keep) {
      win.context.putImageData(keep, 0, 0);
    }
  }
}

export function setVisible(id, visible) {
  trace('setVisible', id, visible);
  const win = state.windows.get(id);
  if (win) {
    win.element.style.display = visible ? 'block' : 'none';
  }
}

export function setOpacity(id, opacity) {
  const win = state.windows.get(id);
  if (win) {
    win.element.style.opacity = opacity >= 1 ? '' : String(opacity);
  }
}

/** The windows bottom to top. */
export function setZOrder(ids) {
  for (let i = 0; i < ids.length; i++) {
    const win = state.windows.get(ids[i]);
    if (win) {
      // Two apart: the textarea over a text box lies just above its window (setTextMirror).
      win.element.style.zIndex = String(2 * i + 1);
    }
  }

  placeMirror();
}

export function setTitle(id, title, page) {
  if (page) {
    document.title = title;
  }

  const win = state.windows.get(id);
  if (win) {
    win.title = title;
    if (win.titleText) {
      win.titleText.textContent = title;
    }
  }
}

/** The page's icon (the tab's): the icon of the window that is the page, 32-bit RGBA pixels. */
export function setPageIcon(data, width, height) {
  try {
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    canvas.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(data), width, height), 0, 0);
    let link = document.querySelector('link[rel~="icon"]');
    if (!link) {
      link = document.createElement('link');
      link.rel = 'icon';
      document.head.appendChild(link);
    }

    link.type = 'image/png';
    link.href = canvas.toDataURL('image/png');
  } catch (e) {
    console.warn('WPF NT: the page icon could not be set', e);
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// The end of the application, and the page being closed
// ---------------------------------------------------------------------------------------------------------------------

/**
 * The application has ended (its main window, the page, was closed by code, or it shut down). The tab is closed when
 * the browser allows it (only tabs a script opened); otherwise the page navigates to exitUrl when there is one, or
 * shows a neutral page with the text.
 */
export function endApplication(text, exitUrl) {
  if (state.ended) {
    return;
  }

  state.ended = true;
  mark('ended');
  try { window.close(); } catch { /* not allowed */ }
  setTimeout(() => {
    if (window.closed) {
      return;
    }

    if (exitUrl) {
      location.replace(exitUrl);
      return;
    }

    a11yRemove();
    if (state.desktop) {
      state.desktop.remove();
    }

    document.getElementById('wpf-nt-loading')?.remove();
    const page = document.createElement('div');
    page.id = 'wpf-nt-ended';
    page.textContent = text;
    page.style.cssText = 'position:fixed;inset:0;display:flex;align-items:center;justify-content:center;padding:24px;text-align:center;'
      + 'font:15px/1.5 system-ui,sans-serif;color:#4b5563;background:#f3f4f6';
    document.body.appendChild(page);
  }, 150);
}

// The user closes the tab or leaves the page: Window.Closing is raised on the main window (the BeforeUnload export);
// a handler that cancels gets the browser's own "Leave site?" prompt, which is all a page may do.
function onBeforeUnload(e) {
  if (state.ended || !state.exports || !state.exports.BeforeUnload) {
    return;
  }

  let cancel = false;
  try {
    cancel = state.exports.BeforeUnload();
  } catch (error) {
    console.error('WPF NT: the Closing handler failed', error);
  }

  if (cancel) {
    e.preventDefault();
    e.returnValue = '';
  }
}

// The system sounds (Win32's MessageBeep types: 0 beep, 0x10 hand, 0x20 question, 0x30 exclamation, 0x40 asterisk),
// as short tones: the page has no access to the system's sound scheme. Browsers start an AudioContext only after a
// user gesture; a beep usually answers a key press, and before any gesture it is silent. Returns whether it played.
const SOUND_TONES = {
  0: [[880, 0.12]],
  0x10: [[330, 0.12], [262, 0.18]],
  0x20: [[660, 0.1], [880, 0.14]],
  0x30: [[740, 0.1], [587, 0.16]],
  0x40: [[988, 0.08], [1319, 0.14]],
};

export function playSystemSound(sound) {
  state.sounds.push({ at: performance.now(), sound });
  const tones = SOUND_TONES[sound] || SOUND_TONES[0];
  try {
    const Context = globalThis.AudioContext || globalThis.webkitAudioContext;
    if (!Context) {
      return false;
    }

    const audio = state.audio || (state.audio = new Context());
    if (audio.state === 'suspended') {
      audio.resume().catch(() => {});
    }

    let start = audio.currentTime + 0.01;
    for (const [frequency, duration] of tones) {
      const oscillator = audio.createOscillator();
      const gain = audio.createGain();
      oscillator.type = 'sine';
      oscillator.frequency.value = frequency;
      gain.gain.setValueAtTime(0.0001, start);
      gain.gain.exponentialRampToValueAtTime(0.2, start + 0.01);
      gain.gain.exponentialRampToValueAtTime(0.0001, start + duration);
      oscillator.connect(gain).connect(audio.destination);
      oscillator.start(start);
      oscillator.stop(start + duration + 0.02);
      start += duration;
    }

    return audio.state !== 'closed';
  } catch {
    return false;
  }
}

/** The system sounds played so far (tests): [{ at, sound }]. */
export function soundLog() {
  return state.sounds.slice();
}

export function setCursor(css) {
  if (state.desktop.style.cursor !== css) {
    state.desktop.style.cursor = css;
  }
}

export function setCapture() {
  // The desktop element takes the pointer capture on every press: the windows' capture is WPF's own routing.
}

/**
 * Puts a rectangle of a window's pixels on its canvas: x, y, w, h of the surface (width x height); the RGBA pixels of
 * the rectangle (w x h, nothing else) are at ptr in WebAssembly memory, in a band buffer all windows share
 * (BrowserWindow.Present, PresentBands), wrapped in an ImageData without a copy.
 */
export function present(id, ptr, width, height, x, y, w, h) {
  const win = state.windows.get(id);
  if (!win) {
    return;
  }

  trace('present', id, ptr, width, height, x, y, w, h);
  const t0 = performance.now();
  if (win.canvas.width !== width || win.canvas.height !== height) {
    win.canvas.width = width;
    win.canvas.height = height;
  }

  win.context.putImageData(new ImageData(new Uint8ClampedArray(state.heap().buffer, ptr, w * h * 4), w, h), x, y);
  win.presented = true;
  state.stats.presents++;
  state.stats.presentPixels += w * h;
  state.stats.presentMs += performance.now() - t0;
  if (!state.firstFrame) {
    state.firstFrame = performance.now();
    mark('first-frame');
  }

  // Input to frame: from the first pointer, wheel or key event queued since the last frame to this one (the last 256).
  if (state.inputTime) {
    const latencies = state.stats.latencies;
    latencies.push(performance.now() - state.inputTime);
    if (latencies.length > 256) {
      latencies.shift();
    }

    state.inputTime = 0;
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Keyboard and text input
// ---------------------------------------------------------------------------------------------------------------------

const CODES = {
  Backspace: 8, Tab: 9, Enter: 13, NumpadEnter: 13, ShiftLeft: 160, ShiftRight: 161, ControlLeft: 162, ControlRight: 163,
  AltLeft: 164, AltRight: 165, Pause: 19, CapsLock: 20, Escape: 27, Space: 32, PageUp: 33, PageDown: 34, End: 35,
  Home: 36, ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, PrintScreen: 44, Insert: 45, Delete: 46,
  MetaLeft: 91, MetaRight: 92, OSLeft: 91, OSRight: 92, ContextMenu: 93,
  Numpad0: 96, Numpad1: 97, Numpad2: 98, Numpad3: 99, Numpad4: 100, Numpad5: 101, Numpad6: 102, Numpad7: 103,
  Numpad8: 104, Numpad9: 105, NumpadMultiply: 106, NumpadAdd: 107, NumpadSubtract: 109, NumpadDecimal: 110,
  NumpadDivide: 111, NumLock: 144, ScrollLock: 145,
  Semicolon: 186, Equal: 187, Comma: 188, Minus: 189, Period: 190, Slash: 191, Backquote: 192, BracketLeft: 219,
  Backslash: 220, BracketRight: 221, Quote: 222, IntlBackslash: 226,
};

/** The Windows virtual key of a DOM keyboard event. */
function virtualKey(e) {
  if (e.key && e.key.length === 1) {
    const k = e.key.toUpperCase();
    if (k >= 'A' && k <= 'Z') {
      return k.charCodeAt(0);
    }
  }

  const code = e.code || '';
  if (code.startsWith('Key') && code.length === 4) {
    return code.charCodeAt(3);
  }

  if (code.startsWith('Digit') && code.length === 6) {
    return code.charCodeAt(5);
  }

  if (/^F\d{1,2}$/.test(code)) {
    return 111 + Number(code.substring(1));
  }

  if (code in CODES) {
    return CODES[code];
  }

  // Keys without a code (some virtual keyboards): from the key value.
  const byKey = { Backspace: 8, Tab: 9, Enter: 13, Escape: 27, ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, Delete: 46, Home: 36, End: 35, Shift: 160, Control: 162, Alt: 164 };
  return byKey[e.key] ?? 0;
}

function onKeyDown(e) {
  if (e.isComposing || e.keyCode === 229 || state.composing) {
    return;
  }

  const vk = virtualKey(e);
  if (vk === 0) {
    return;
  }

  const ctrl = e.ctrlKey || e.metaKey;
  const altGr = e.getModifierState && e.getModifierState('AltGraph');
  // Paste: the key goes to WPF after the paste event has updated the clipboard (Ctrl+V, Shift+Insert).
  if ((ctrl && vk === 86) || (e.shiftKey && vk === 45)) {
    state.heldPaste = { vk, repeat: e.repeat ? 1 : 0, modifiers: modifiers(e) | (e.metaKey ? 2 : 0) };
    setTimeout(releasePaste, 80);
    return;
  }

  push(EV.KEY, 1, vk, e.repeat ? 1 : 0, modifiers(e) | (e.metaKey ? 2 : 0));
  const printable = e.key && e.key.length === 1 && (!ctrl || altGr) && !(e.altKey && !altGr);
  if (!printable) {
    // Keys that would make the browser act (Tab, arrows, F keys, Ctrl+letter, Alt): WPF's alone.
    e.preventDefault();
  }
}

function releasePaste() {
  const held = state.heldPaste;
  if (held) {
    state.heldPaste = null;
    push(EV.KEY, 1, held.vk, held.repeat, held.modifiers);
  }
}

function onKeyUp(e) {
  const vk = virtualKey(e);
  if (vk !== 0) {
    push(EV.KEY, 0, vk, 0, modifiers(e) | (e.metaKey ? 2 : 0));
  }
}

function onInput(e) {
  if (state.mirror) {
    mirrorInput();
    return;
  }

  if (state.composing || e.isComposing) {
    return;
  }

  const input = state.input;
  const text = input.value;
  input.value = '';
  if (text) {
    pushText(EV.TEXT, text, 0);
  }
}

function onPaste(e) {
  const data = e.clipboardData;
  pushText(EV.CLIPBOARD, (data ? data.getData('text/plain') : '') ?? '', 0);
  if (state.mirror && !state.heldPaste) {
    // Paste of the browser's edit menu over a text box: the textarea takes it (TEXTEDIT).
    return;
  }

  e.preventDefault();
  releasePaste();
}

/** Where text is entered (CSS pixels of the page): input methods place their candidate window there. */
export function setTextInput(x, y, height) {
  const input = state.input;
  if (input) {
    if (!state.mirror) {
      input.style.left = `${x}px`;
      input.style.top = `${y}px`;
      input.style.height = `${Math.max(1, height)}px`;
    }

    focusInput();
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// The soft keyboard (phones and tablets)
// ---------------------------------------------------------------------------------------------------------------------
//
// Mobile browsers open the on-screen keyboard only for a focus made inside the handler of the user's gesture (iOS:
// synchronously in touchend/pointerup/click; Chrome on Android: while the page has the user's activation). The hidden
// textarea keeps the focus all the time (keys of a hardware keyboard), so a second focus() does nothing: for the
// keyboard it is blurred and focused again inside the gesture. Whether the finger landed on something that takes text
// is .NET's answer (setTouchTarget), given while the finger is down (the loop handles the touch's down event long
// before a tap is lifted); the pointerup/touchend handler then focuses synchronously. Focus changes made otherwise (by
// code, by the keyboard) open it while the user's activation lasts (Chrome) and close it when no text is taken.
// At rest inputmode is "none": the focused textarea shows no keyboard.

/** .NET's answer for the finger now down (pointer id): whether what is under it takes text, and the keyboard kind. */
export function setTouchTarget(id, editable, mode, hint) {
  state.touchTarget = { id, editable, mode, hint };
}

function touchEnded(event) {
  const ended = state.endedTouch;
  const target = state.touchTarget;
  if (!ended || performance.now() - ended.at > 1000 || !target || target.id !== ended.id || !target.editable) {
    return;
  }

  showKeyboard(target.mode, target.hint, event);
}

function applyKeyboardAttributes(input, mode, hint) {
  input.setAttribute('inputmode', mode || 'text');
  input.setAttribute('enterkeyhint', hint || 'enter');
  input.setAttribute('autocapitalize', state.editing?.capitalize || 'off');
}

function showKeyboard(mode, hint, event) {
  const input = state.input;
  if (!input) {
    return;
  }

  const same = state.keyboard && document.activeElement === input && input.getAttribute('inputmode') === (mode || 'text');
  applyKeyboardAttributes(input, mode, hint);
  if (same) {
    return;
  }

  if (document.activeElement === input) {
    input.blur();
  }

  input.focus({ preventScroll: true });
  state.keyboard = true;
  const log = state.keyboardLog;
  log.push({
    at: performance.now(), event, mode: mode || 'text', focused: document.activeElement === input,
    active: navigator.userActivation ? navigator.userActivation.isActive : null,
  });
  if (log.length > 32) {
    log.shift();
  }
}

function hideKeyboard() {
  const input = state.input;
  if (!input) {
    return;
  }

  input.setAttribute('inputmode', 'none');
  if (state.keyboard) {
    // A blur closes the keyboard; the focus comes back at once for a hardware keyboard (inputmode none: no keyboard).
    state.keyboard = false;
    input.blur();
    focusInput();
  }
}

/**
 * The keyboard focus moved (.NET): editing when the focused element takes text (mode: the inputmode, hint: the
 * enterkeyhint, capitalize: autocapitalize). A focus moved by a tap is handled by the tap (touchEnded); one moved
 * otherwise after a touch opens the keyboard while the user's activation lasts.
 */
export function setKeyboard(editing, mode, hint, capitalize) {
  state.editing = editing ? { mode, hint, capitalize } : null;
  const input = state.input;
  if (!input) {
    return;
  }

  if (!editing) {
    hideKeyboard();
    return;
  }

  if (state.keyboard) {
    showKeyboard(mode, hint, 'focus');
    return;
  }

  applyKeyboardAttributes(input, mode, hint);
  if (state.lastPointerType !== 'touch' || state.touch) {
    // A mouse or a hardware keyboard: no soft keyboard asked for. A finger still down: its pointerup decides.
    return;
  }

  if (!navigator.userActivation || navigator.userActivation.isActive) {
    showKeyboard(mode, hint, 'focus-after-gesture');
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Text selection on a phone or tablet (NativeUI.TextSelection): while a text box has the focus, the hidden textarea
// lies over it with the same text, selection, font and scroll position, its text and selection invisible. The browser's
// own long press, selection handles and edit menu (Cut, Copy, Paste, Select all) work on it; its edits (TEXTEDIT),
// selection (TEXTSELECT) and scroll (TEXTSCROLL) go to WPF, which draws the box and sends its state back
// (setTextMirror). The page keeps its own text while edits it sent are on their way: the state applies once WPF
// has seen them all (ack).
// ---------------------------------------------------------------------------------------------------------------------

/** The style the textarea has away from a text box (restored when the mirror ends). */
let inputStyle = '';

/** Whether an event is on the textarea while it lies over a text box (the browser handles it there, not WPF). */
function onMirror(e) {
  return !!state.mirror && e.target === state.input;
}

function mirrorStyleSheet() {
  if (!document.getElementById('wpf-nt-mirror-style')) {
    const style = document.createElement('style');
    style.id = 'wpf-nt-mirror-style';
    style.textContent = '#wpf-nt-input.wpfnt-mirror::selection{background:transparent;color:transparent}'
      + '#wpf-nt-input.wpfnt-mirror::-webkit-scrollbar{display:none}';
    document.head.appendChild(style);
  }
}

/** Places the textarea over the box: the window's position plus the box's area, just above the window. */
function placeMirror() {
  const m = state.mirror;
  const input = state.input;
  const w = m && state.windows.get(m.id);
  if (!m || !input) {
    return;
  }

  if (!w) {
    input.style.display = 'none';
    return;
  }

  input.style.display = '';
  input.style.left = `${w.x + m.x}px`;
  input.style.top = `${w.y + m.y}px`;
  input.style.zIndex = String((Number(w.element.style.zIndex) || 1) + 1);
}

/**
 * The focused text box of window id, or none (values[0] 0): values are active, x, y, width, height (window CSS pixels),
 * selection start and end, backward, multiline, word wrap, read-only, right to left, font size (CSS pixels), line height,
 * scroll x and y, ack (the edits and selections of the page that WPF has applied).
 */
export function setTextMirror(id, values, text, font) {
  if (values[0] && a11y.password && state.input === a11y.password) {
    a11yReleaseField();
  }

  const input = state.input;
  if (!input) {
    return;
  }

  if (!values[0]) {
    if (state.mirror) {
      state.mirror = null;
      input.classList.remove('wpfnt-mirror');
      input.style.cssText = inputStyle;
      input.value = '';
      input.removeAttribute('readonly');
      a11yMirrorHidden();
    }

    return;
  }

  const [, x, y, width, height, start, end, backward, multiline, wrap, readOnly, rtl, size, lineHeight, scrollX, scrollY, ack] = values;
  if (!state.mirror || state.mirror.id !== id) {
    if (!state.mirror) {
      mirrorStyleSheet();
      inputStyle = input.style.cssText;
    }

    // The window's count of the page's edits and selections it has applied: the page's own count starts from it.
    state.mirrorSent = ack;
    state.mirrorText = input.value = '';
    input.classList.add('wpfnt-mirror');
  }

  state.mirror = { id, x, y };
  Object.assign(input.style, {
    width: `${Math.max(1, width)}px`, height: `${Math.max(1, height)}px`, opacity: '1', color: 'transparent',
    webkitTextFillColor: 'transparent', caretColor: 'transparent', background: 'transparent', textShadow: 'none',
    font: `${size}px "${font}"`, lineHeight: `${lineHeight}px`, letterSpacing: 'normal', textAlign: 'start',
    whiteSpace: multiline ? (wrap ? 'pre-wrap' : 'pre') : 'pre', overflowWrap: multiline && wrap ? 'break-word' : 'normal',
    overflow: multiline ? 'auto' : 'hidden', scrollbarWidth: 'none', userSelect: 'text', webkitUserSelect: 'text',
    webkitTouchCallout: 'default', touchAction: 'pan-x pan-y', direction: rtl ? 'rtl' : 'ltr', outline: 'none',
    // There for a screen reader only (accessibility, with a mouse): the pointer works on the drawn box.
    pointerEvents: window.matchMedia('(pointer: coarse)').matches ? 'auto' : 'none', forcedColorAdjust: 'none',
  });
  placeMirror();
  input.toggleAttribute('readonly', !!readOnly);
  if (ack < state.mirrorSent) {
    // Edits or selections of the page are still on their way: its own text and selection stand.
    return;
  }

  state.mirrorText = text;
  if (input.value !== text) {
    input.value = text;
  }

  const direction = backward ? 'backward' : 'forward';
  if (input.selectionStart !== start || input.selectionEnd !== end || (start !== end && input.selectionDirection !== direction)) {
    input.setSelectionRange(start, end, direction);
  }

  state.mirrorSelection = [input.selectionStart, input.selectionEnd, input.selectionDirection];
  if (input.scrollLeft !== scrollX || input.scrollTop !== scrollY) {
    input.scrollLeft = scrollX;
    input.scrollTop = scrollY;
  }

  state.mirrorScroll = [input.scrollLeft, input.scrollTop];
}

/** An edit of the textarea (typed, deleted, pasted, a keyboard's suggestion): the changed range, as TEXTEDIT. */
function mirrorInput() {
  const before = state.mirrorText;
  const after = state.input.value;
  if (before === after) {
    return;
  }

  let start = 0;
  while (start < before.length && start < after.length && before[start] === after[start]) {
    start++;
  }

  let tail = 0;
  while (tail < before.length - start && tail < after.length - start && before[before.length - 1 - tail] === after[after.length - 1 - tail]) {
    tail++;
  }

  state.mirrorText = after;
  state.mirrorSent++;
  state.texts.push(after.substring(start, after.length - tail));
  push(EV.TEXTEDIT, start, state.texts.length - 1, before.length - tail);
  mirrorSelection();
}

/** The selection of the textarea changed (a tap, a long press, the handles): TEXTSELECT with the anchor and the caret. */
function mirrorSelection() {
  const input = state.input;
  if (!state.mirror || document.activeElement !== input) {
    return;
  }

  const selection = [input.selectionStart, input.selectionEnd, input.selectionDirection];
  const last = state.mirrorSelection;
  if (last && last[0] === selection[0] && last[1] === selection[1] && (selection[0] === selection[1] || last[2] === selection[2])) {
    return;
  }

  state.mirrorSelection = selection;
  state.mirrorSent++;
  const backward = selection[2] === 'backward';
  push(EV.TEXTSELECT, backward ? selection[1] : selection[0], backward ? selection[0] : selection[1]);
}

/** The textarea was scrolled (a drag in a multiline box, the handles): TEXTSCROLL. */
function mirrorScroll() {
  const input = state.input;
  const last = state.mirrorScroll;
  if (!state.mirror || (last && last[0] === input.scrollLeft && last[1] === input.scrollTop)) {
    return;
  }

  state.mirrorScroll = [input.scrollLeft, input.scrollTop];
  push(EV.TEXTSCROLL, input.scrollLeft, input.scrollTop);
}

function hookMirror(input) {
  document.addEventListener('selectionchange', mirrorSelection);
  input.addEventListener('scroll', mirrorScroll);
  input.addEventListener('pointerup', (e) => {
    // A tap on the box after the user closed the keyboard: it opens again (inside the tap, as browsers require).
    if (state.mirror && e.pointerType === 'touch' && !state.keyboard && state.editing) {
      showKeyboard(state.editing.mode, state.editing.hint, 'pointerup');
    }
  });
}

/** Whether the soft keyboard was asked for (tests and diagnostics). */
export function keyboardState() {
  return { keyboard: state.keyboard, editing: state.editing, inputMode: state.input?.getAttribute('inputmode') ?? '' };
}

/** WPF ended the composition: the input method starts over. */
export function resetTextInput() {
  const input = state.input;
  if (input && state.composing) {
    state.composing = false;
    input.value = '';
    input.blur();
    focusInput();
  }
}

/** What the accessibility block below needs of this script. */
const A11Y_HOST = {
  prefix: 'wpf-nt',
  /** The element of a window that gets the pointer: the accessible elements go above its canvas. */
  layer: (id) => state.windows.get(id)?.element,
  /** An assistive technology is about to activate an element. */
  beforeActivate: () => {
    if (window.matchMedia('(pointer: coarse)').matches) {
      state.lastPointerType = 'touch';
    }
  },
};

// ---------------------------------------------------------------------------------------------------------------------
// Accessibility (ARIA). The windows are drawings: assistive technologies read a tree of transparent elements laid over
// each canvas, one for each control, with its role, name, value, states and place. .NET keeps the tree and sends the
// differences (accessibilityUpdate). The element of the control that has the focus has the focus of the page, so that a
// screen reader follows it; the keys it gets go to .NET as those of the hidden text field do. A focused text box is
// represented by that text field itself, which lies over the box with the same text, caret and selection. What an
// assistive technology does with an element (a click, a focus) is queued as an A11Y event: kind, window id, node id.
//
// The elements are made only while accessibility is on. A page cannot know whether a screen reader runs, so by default
// a button that only assistive technologies find, the first element of the page, turns it on (the choice is kept in
// localStorage); accessibilityStart has the mode the application chose.
//
// This block is the same in WinForms-NT, WPF-NT and MAUI-NT, except for A11Y_HOST above it: change them together.
// ---------------------------------------------------------------------------------------------------------------------

const A11Y_MODE = { ONREQUEST: 0, ALWAYS: 1, NEVER: 2 };
const A11Y_KIND = { ENABLED: 0, ACTIVATE: 1, FOCUS: 2 };
const A11Y_FLAG = { FOCUSABLE: 1, TEXTFIELD: 2, PASSWORD: 4, CLICKABLE: 8 };

const a11y = {
  on: false,
  mode: A11Y_MODE.NEVER,
  windows: new Map(),  // window id -> { root, nodes: Map(node id -> { id, el, text, data, attributes }) }
  focus: { window: 0, node: 0 },
  field: null,         // the node the hidden text field stands for
  fieldAttributes: [],
  textarea: null,      // the hidden text field (state.input is the password field while one has the focus)
  password: null,
  focusing: false,     // the focus is being moved by this script
  pointer: -10000,     // when a pointer was last pressed or lifted: clicks that follow are the application's already
  button: null,
  live: null,
  pending: [[], []],
};

/** Starts accessibility in the mode the application chose (A11Y_MODE); returns whether it is on. */
export function accessibilityStart(mode) {
  a11y.mode = mode;
  if (mode === A11Y_MODE.NEVER) {
    return false;
  }

  a11y.textarea = state.input;
  for (const type of ['pointerdown', 'pointerup']) {
    document.addEventListener(type, () => { a11y.pointer = performance.now(); }, true);
  }

  if (mode === A11Y_MODE.ONREQUEST) {
    const button = document.createElement('button');
    button.id = `${A11Y_HOST.prefix}-a11y-button`;
    button.type = 'button';
    // One transparent pixel, rather than hidden: what is not rendered is not read either.
    Object.assign(button.style, {
      position: 'fixed', left: '0', top: '0', width: '1px', height: '1px', padding: '0', border: '0', margin: '0',
      overflow: 'hidden', opacity: '0', whiteSpace: 'nowrap', zIndex: '2147483647',
    });
    button.addEventListener('click', () => {
      accessibilitySet(!a11y.on);
      try {
        localStorage.setItem(`${A11Y_HOST.prefix}-accessibility`, a11y.on ? '1' : '0');
      } catch {
        // No storage: asked again the next time.
      }
    });
    document.body.prepend(button);
    a11y.button = button;
  }

  let on = mode === A11Y_MODE.ALWAYS;
  try {
    on ||= localStorage.getItem(`${A11Y_HOST.prefix}-accessibility`) === '1';
  } catch {
    // No storage.
  }

  accessibilitySet(on);
  return on;
}

function accessibilitySet(on) {
  a11y.on = on;
  if (a11y.button) {
    a11y.button.textContent = on ? 'Turn off accessibility' : 'Turn on accessibility';
  }

  if (on) {
    a11yLabelInput(null);
    if (!a11y.live) {
      a11y.live = ['polite', 'assertive'].map((politeness) => {
        const region = document.createElement('div');
        region.setAttribute('aria-live', politeness);
        region.dataset.a11yLive = politeness;
        Object.assign(region.style, { position: 'fixed', left: '0', top: '0', width: '1px', height: '1px', overflow: 'hidden', clipPath: 'inset(50%)' });
        document.body.appendChild(region);
        return region;
      });
    }
  } else {
    a11yReleaseField();
    for (const a of a11y.windows.values()) {
      a.root.remove();
    }

    a11y.windows.clear();
    a11y.focus = { window: 0, node: 0 };
    a11yLabelInput('This application is drawn as a picture. To use it with a screen reader, press the button Turn on accessibility at the start of the page.');
  }

  push(EV.A11Y, A11Y_KIND.ENABLED, on ? 1 : 0);
  if (on) {
    focusInput();
  }
}

/** The hidden text field when it stands for no text box: what it says (accessibility is off), or nothing at all. */
function a11yLabelInput(label) {
  const input = a11y.textarea;
  if (label) {
    input.removeAttribute('aria-hidden');
    input.setAttribute('aria-label', label);
  } else {
    input.removeAttribute('aria-label');
    a11yHideInput(input);
  }
}

/** Hides a text field that stands for no text box from assistive technologies: not while it has the focus of the page. */
function a11yHideInput(input) {
  if (a11y.on && document.activeElement !== input && !(a11y.field && state.input === input)) {
    input.setAttribute('aria-hidden', 'true');
  }
}

/** The element that has the focus of the page while accessibility is on; null: the hidden text field. */
function a11yFocusTarget() {
  if (!a11y.on) {
    return null;
  }

  const a = a11y.windows.get(a11y.focus.window);
  const node = a && (a.nodes.get(a11y.focus.node) ?? a.nodes.get(a.id));
  return node && node !== a11y.field ? node.el : null;
}

/** Gives the focus of the page to the element of the focused control, or to the hidden text field. */
function focusInput() {
  const target = a11yFocusTarget() ?? state.input;
  if (target && document.activeElement !== target) {
    a11y.focusing = true;
    target.focus({ preventScroll: true });
    a11y.focusing = false;
  }
}

function a11yWindow(id) {
  let a = a11y.windows.get(id);
  const layer = A11Y_HOST.layer(id);
  if (a || !layer) {
    return a;
  }

  const root = document.createElement('div');
  root.dataset.a11y = String(id);
  // Transparent, but rendered; overflow "clip": an assistive technology that scrolls to an element must not move it.
  Object.assign(root.style, {
    position: 'absolute', inset: '0', overflow: 'clip', filter: 'opacity(0%)', color: 'transparent', forcedColorAdjust: 'none',
    font: '12px sans-serif', whiteSpace: 'pre-wrap',
  });
  a = { id: 0, root, nodes: new Map() };
  a11y.windows.set(id, a);
  const nodeOf = (e, flags) => {
    for (let el = e.target; el && el !== root; el = el.parentElement) {
      const node = a.nodes.get(Number(el.dataset.a11yNode));
      if (node && (!flags || (node.data.f & flags))) {
        return node;
      }
    }

    return null;
  };

  root.addEventListener('click', (e) => {
    // A click made by a pointer went to the window under it already.
    if (performance.now() - a11y.pointer < 1000) {
      return;
    }

    const node = nodeOf(e, A11Y_FLAG.CLICKABLE | A11Y_FLAG.FOCUSABLE);
    if (node) {
      A11Y_HOST.beforeActivate();
      push(EV.A11Y, A11Y_KIND.ACTIVATE, id, node.id);
    }
  });
  // The browser must not focus the element under the mouse: the application decides what a press focuses.
  root.addEventListener('mousedown', (e) => e.preventDefault());
  root.addEventListener('focusin', (e) => {
    if (a11y.focusing) {
      return;
    }

    const node = nodeOf(e, A11Y_FLAG.FOCUSABLE);
    if (node && (a11y.focus.window !== id || a11y.focus.node !== node.id)) {
      push(EV.A11Y, A11Y_KIND.FOCUS, id, node.id);
    }
  });
  root.addEventListener('focusout', a11yKeepFocus);
  root.addEventListener('keydown', (e) => {
    onKeyDown(e);
    const altGr = e.getModifierState && e.getModifierState('AltGraph');
    if (e.key && e.key.length === 1 && !e.isComposing && ((!e.ctrlKey && !e.metaKey && !e.altKey) || altGr)) {
      // The element is not a text field: the character of the key.
      e.preventDefault();
      pushText(EV.TEXT, e.key);
    }
  });
  root.addEventListener('keyup', onKeyUp);
  root.addEventListener('paste', onPaste);
  layer.appendChild(root);
  return a;
}

/** The focused element went away: the focus goes to the one the application has it on. */
function a11yKeepFocus() {
  setTimeout(() => {
    if (a11y.on && document.hasFocus() && document.activeElement === document.body) {
      focusInput();
    }
  }, 0);
}

/**
 * Changes the elements of a window (JSON): r the id of the root node, g the ids that are gone, n the new and changed
 * nodes: i id, r role, t text, b bounds in the parent, f flags (A11Y_FLAG), a attributes, c the ids of the children.
 */
export function accessibilityUpdate(windowId, json) {
  const a = a11y.on ? a11yWindow(windowId) : null;
  if (!a) {
    return;
  }

  const update = JSON.parse(json);
  a.id = update.r;
  for (const data of update.n) {
    let node = a.nodes.get(data.i);
    if (!node) {
      const el = document.createElement('div');
      el.id = `${A11Y_HOST.prefix}-a11y-${windowId}-${data.i}`;
      el.dataset.a11yNode = String(data.i);
      Object.assign(el.style, { position: 'absolute', overflow: 'clip', outline: 'none' });
      node = { id: data.i, window: windowId, el, text: null, attributes: [] };
      a.nodes.set(data.i, node);
    }

    node.data = data;
    a11yApply(node);
  }

  for (const id of update.g) {
    const node = a.nodes.get(id);
    if (node) {
      if (a11y.field === node) {
        a11yReleaseField();
      }

      node.el.remove();
      a.nodes.delete(id);
    }
  }

  const root = a.nodes.get(update.r);
  if (root && root.el.parentElement !== a.root) {
    a.root.replaceChildren(root.el);
  }

  for (const data of update.n) {
    const node = a.nodes.get(data.i);
    let next = node?.text ? node.text.nextSibling : node?.el.firstChild;
    for (const id of data.c ?? []) {
      const child = a.nodes.get(id);
      if (!child) {
        continue;
      }

      if (child.el === next) {
        next = next.nextSibling;
      } else {
        node.el.insertBefore(child.el, next ?? null);
      }
    }
  }

  if (document.activeElement === document.body) {
    a11yKeepFocus();
  }
}

function a11yApply(node) {
  const { el, data } = node;
  const [x, y, width, height] = data.b;
  Object.assign(el.style, { left: `${x}px`, top: `${y}px`, width: `${width}px`, height: `${height}px` });
  const field = a11y.field === node;
  const attributes = field ? { role: 'none', 'aria-owns': state.input.id } : { ...data.a };
  if (!field && data.r) {
    attributes.role = data.r;
  }

  const focused = a11y.focus.window === node.window && a11y.focus.node === node.id;
  if (!field && focused) {
    attributes.tabindex = '0';
  } else if (!field && ((data.f & A11Y_FLAG.FOCUSABLE) || a11y.windows.get(node.window)?.id === node.id)) {
    attributes.tabindex = '-1';
  }

  node.attributes = a11yAttributes(el, attributes, node.attributes);
  const text = field ? '' : data.t ?? '';
  if (text && !node.text) {
    node.text = document.createElement('span');
    el.prepend(node.text);
  }

  if (node.text && node.text.textContent !== text) {
    node.text.textContent = text;
  }

  if (field) {
    a11yDescribeField();
  }
}

/** Sets the attributes and removes those set before that are not among them; returns the names set. */
function a11yAttributes(el, attributes, before) {
  for (const name of before) {
    if (!(name in attributes)) {
      el.removeAttribute(name);
    }
  }

  for (const [name, value] of Object.entries(attributes)) {
    if (el.getAttribute(name) !== value) {
      el.setAttribute(name, value);
    }
  }

  return Object.keys(attributes);
}

/** The control that has the focus: a node of a window (0: the window itself). */
export function accessibilityFocus(windowId, nodeId) {
  if (!a11y.on) {
    return;
  }

  const before = a11y.windows.get(a11y.focus.window)?.nodes.get(a11y.focus.node);
  a11y.focus = { window: windowId, node: nodeId };
  const node = a11y.windows.get(windowId)?.nodes.get(nodeId);
  if (a11y.field && a11y.field !== node) {
    a11yReleaseField();
  }

  if (before && before !== node) {
    a11yApply(before);
  }

  if (node && (node.data.f & A11Y_FLAG.TEXTFIELD)) {
    a11yUseField(node);
  } else if (node) {
    a11yApply(node);
  }

  // Not while the focus is in a web view, or in something of the page that is not the application's.
  const active = document.activeElement;
  if (active === document.body || active === a11y.textarea || active === a11y.password || active?.closest('[data-a11y]')) {
    focusInput();
  }
}

/** The hidden text field stands for the text box: a password field for one whose characters are not spoken. */
function a11yUseField(node) {
  const input = (node.data.f & A11Y_FLAG.PASSWORD) && !state.mirror ? a11yPassword() : a11y.textarea;
  if (a11y.field === node && state.input === input) {
    a11yApply(node);
    return;
  }

  a11yReleaseField();
  if (state.input !== input) {
    input.style.cssText = state.input.style.cssText;
    input.style.display = '';
    input.value = '';
    state.input = input;
  }

  a11y.field = node;
  a11yApply(node);
}

/** The mirror of the last text box has gone: only now can a password field stand for the next one. */
function a11yMirrorHidden() {
  if (a11y.field) {
    a11yUseField(a11y.field);
    if (document.activeElement === a11y.textarea) {
      focusInput();
    }
  }
}

/** What the text field says: the role, the name and the states of the text box, and its text where it has not got it. */
function a11yDescribeField() {
  const { data } = a11y.field;
  const attributes = { ...data.a };
  if (data.r && data.r !== 'textbox') {
    attributes.role = data.r;
  }

  if (data.t && !state.mirror) {
    attributes['aria-description'] = [data.t, attributes['aria-description']].filter((t) => t).join(', ');
  }

  state.input.removeAttribute('aria-hidden');
  a11y.fieldAttributes = a11yAttributes(state.input, attributes, a11y.fieldAttributes);
}

function a11yReleaseField() {
  const node = a11y.field;
  if (!node) {
    return;
  }

  a11y.field = null;
  a11yAttributes(state.input, {}, a11y.fieldAttributes);
  a11y.fieldAttributes = [];
  a11yHideInput(state.input);
  if (state.input === a11y.password) {
    a11y.textarea.style.cssText = a11y.password.style.cssText;
    a11y.password.style.display = 'none';
    a11y.password.value = '';
    state.input = a11y.textarea;
  }

  a11yApply(node);
}

function a11yPassword() {
  if (!a11y.password) {
    const input = document.createElement('input');
    input.type = 'password';
    input.id = `${a11y.textarea.id}-password`;
    input.setAttribute('autocomplete', 'off');
    input.setAttribute('aria-hidden', 'true');
    a11y.textarea.after(input);
    hookInput(input);
    a11y.password = input;
  }

  return a11y.password;
}

/** The elements of a window that .NET shows no longer (its next update makes them again). */
export function accessibilityRemove(windowId) {
  const a = a11y.windows.get(windowId);
  a11yRemove(windowId);
  a?.root.remove();
}

/** Whether a window takes no input: a modal dialog is open above it. */
export function accessibilityBlocked(windowId, blocked) {
  const a = a11y.windows.get(windowId);
  if (a) {
    a.root.inert = blocked;
  }
}

/** Has the assistive technology speak a text: when it has finished (polite), or at once. */
export function accessibilityAnnounce(text, assertive) {
  if (!a11y.on || !text) {
    return;
  }

  const i = assertive ? 1 : 0;
  const region = a11y.live[i];
  a11y.pending[i].push(text);
  if (a11y.pending[i].length > 1) {
    return;
  }

  // Emptied first: the same text twice is a change too.
  region.textContent = '';
  setTimeout(() => {
    region.textContent = a11y.pending[i].join('\n');
    a11y.pending[i] = [];
  }, 50);
}

/** The window is gone (or, without an id, the application). */
function a11yRemove(id) {
  if (a11y.field && (id === undefined || a11y.field.window === id)) {
    a11yReleaseField();
  }

  if (id === undefined) {
    a11y.on = false;
    a11y.windows.clear();
    a11y.button?.remove();
    a11y.password?.remove();
    a11y.live?.forEach((region) => region.remove());
    return;
  }

  a11y.windows.delete(id);
  if (a11y.on) {
    a11yKeepFocus();
  }
}

// (end of the accessibility block)

/** Written with the asynchronous Clipboard API (from the key or click that copied: the user activation is valid). */
export function clipboardWriteText(text) {
  try {
    const result = navigator.clipboard && navigator.clipboard.writeText(text);
    if (result && result.catch) {
      result.catch(() => { /* no permission: the text stays in the application */ });
    }
  } catch {
    // No Clipboard API (an insecure origin): the text stays in the application.
  }
}

/**
 * Reads the system clipboard for a paste that no paste key started (the browser may ask the user), then queues a
 * CLIPBOARD event with its text: an empty text when the read is refused or not possible, so the paste still runs.
 */
export function clipboardRefresh() {
  try {
    const read = navigator.clipboard && navigator.clipboard.readText && navigator.clipboard.readText();
    if (read && read.then) {
      read.then((text) => pushText(EV.CLIPBOARD, text ?? '', 0), () => pushText(EV.CLIPBOARD, '', 0));
      return;
    }
  } catch {
    // No Clipboard API (an insecure origin).
  }

  pushText(EV.CLIPBOARD, '', 0);
}

// ---------------------------------------------------------------------------------------------------------------------
// Files
// ---------------------------------------------------------------------------------------------------------------------

/** Downloads files; resolves to the index of the first (fileData(index + i)); a failed one has no bytes. */
export async function fetchFiles(urls) {
  const first = state.files.length;
  const loaded = await Promise.all(urls.map(async (url) => {
    try {
      const response = await fetch(url);
      return response.ok ? new Uint8Array(await response.arrayBuffer()) : new Uint8Array(0);
    } catch {
      return new Uint8Array(0);
    }
  }));
  state.files.push(...loaded);
  return first;
}

export function fileData(index) {
  return state.files[index] ?? new Uint8Array(0);
}

export function filesDone() {
  state.files = [];
}

// ---------------------------------------------------------------------------------------------------------------------
// Assemblies loaded after startup
// ---------------------------------------------------------------------------------------------------------------------
//
// The assemblies an application rarely needs (the other themes, printing and XPS, UI Automation's client, ...;
// WpfNtBrowserLazyAssembly in the project, the runtime's "lazy assemblies") are not part of the startup download.
// The page downloads them in the background once the runtime runs (preloadLazy) and keeps their bytes; the runtime
// loads one from those bytes when code first needs it (BrowserApplication's assembly resolver), synchronously. Code
// that needs one before its download has finished waits for it where the loop can suspend (JavaScript Promise
// Integration: armFetch), and elsewhere awaits BrowserApplication.LoadAssembliesAsync first.

function lazyAssets() {
  const lazy = state.runtime && state.runtime.getConfig && state.runtime.getConfig().resources?.lazyAssembly;
  const assets = new Map();
  for (const asset of lazy || []) {
    const path = asset.virtualPath || asset.name || '';
    if (/\.(dll|wasm)$/.test(path)) {
      assets.set(path.replace(/\.(dll|wasm)$/, ''), asset);
    }
  }

  return assets;
}

/** The names of the assemblies that are loaded after startup. */
export function lazyAssemblies() {
  return [...lazyAssets().keys()];
}

/** Downloads one of them (once); resolves to false when it cannot be downloaded. */
export function fetchAssembly(name) {
  let download = state.lazyFetches.get(name);
  if (!download) {
    const asset = lazyAssets().get(name);
    download = !asset ? Promise.resolve(false) : (async () => {
      try {
        const url = asset.resolvedUrl || new URL('_framework/' + asset.name, document.baseURI).href;
        const response = await fetch(url, asset.hash ? { integrity: asset.hash } : undefined);
        if (!response.ok) {
          throw new Error(`HTTP ${response.status}`);
        }

        state.lazyBytes.set(name, new Uint8Array(await response.arrayBuffer()));
        return true;
      } catch (e) {
        console.error(`WPF NT: the assembly ${name} could not be downloaded`, e);
        state.lazyFetches.delete(name);
        return false;
      }
    })();
    state.lazyFetches.set(name, download);
  }

  return download;
}

/** The downloaded bytes of one of them (empty when it is not downloaded yet). */
export function assemblyData(name) {
  return state.lazyBytes.get(name) ?? new Uint8Array(0);
}

/** The runtime has loaded the assembly: its bytes are no longer needed here. */
export function releaseAssembly(name) {
  state.lazyBytes.delete(name);
}

/** Arms a suspension until the assembly is downloaded: 1 when the caller must now call the suspending import, 0 when the stack cannot suspend here. */
export function armFetch(name) {
  if (!canSuspend()) {
    return 0;
  }

  state.suspended = true;
  state.pendingWait = fetchAssembly(name).then(() => {
    state.suspended = false;
  });
  return 1;
}

async function preloadLazy() {
  for (const name of lazyAssemblies()) {
    await fetchAssembly(name);
  }

  mark('lazy-assemblies-downloaded');
}

// ---------------------------------------------------------------------------------------------------------------------
// Files the user picks (OpenFileDialog, SaveFileDialog: BrowserDialogs)
// ---------------------------------------------------------------------------------------------------------------------

// A picker opens only while the user's action that asked for it is still "active" (a click or key a moment ago).
function userActive() {
  return navigator.userActivation ? navigator.userActivation.isActive : true;
}

export function canPickFiles() {
  return userActive();
}

/** The browser's file picker; resolves to the number of files picked (0: canceled), kept for pickedName/pickedData. */
export function pickFiles(accept, multiple) {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = accept;
  input.multiple = multiple;
  input.style.display = 'none';
  document.body.appendChild(input);
  return new Promise((resolve) => {
    const done = async (files) => {
      input.remove();
      state.picked = [];
      for (const file of files) {
        try {
          state.picked.push({ name: file.name, data: new Uint8Array(await file.arrayBuffer()) });
        } catch (e) {
          console.error(`WPF NT: ${file.name} could not be read`, e);
        }
      }

      focusInput();
      resolve(state.picked.length);
    };
    input.addEventListener('change', () => done([...input.files]), { once: true });
    input.addEventListener('cancel', () => done([]), { once: true });
    input.click();
  });
}

export function pickedName(index) {
  return state.picked[index]?.name ?? '';
}

export function pickedData(index) {
  return state.picked[index]?.data ?? new Uint8Array(0);
}

export function pickedDone() {
  state.picked = [];
}

/** Whether the browser has a save picker (the File System Access API: Chromium) and may open it now. */
export function canPickSaveFile() {
  return typeof window.showSaveFilePicker === 'function' && userActive();
}

/** The browser's save picker; resolves to "<handle id>|<file name>", or "" when canceled. */
export async function pickSaveFile(suggestedName, description, extensions) {
  try {
    const options = {};
    if (suggestedName) {
      options.suggestedName = suggestedName;
    }

    const list = extensions ? extensions.split(',').filter((e) => /^\.[\w+.-]+$/.test(e)) : [];
    if (list.length > 0) {
      options.types = [{ description: description || undefined, accept: { 'application/octet-stream': list } }];
    }

    const handle = await window.showSaveFilePicker(options);
    const id = ++state.saveHandleId;
    state.saveHandles.set(id, handle);
    focusInput();
    return `${id}|${handle.name}`;
  } catch (e) {
    if (!e || e.name !== 'AbortError') {
      console.error('WPF NT: the save picker failed', e);
    }

    focusInput();
    return '';
  }
}

/** Writes the content the application saved to the file of a save picker. */
export function writeSaveFile(id, data) {
  const handle = state.saveHandles.get(id);
  if (!handle) {
    return;
  }

  const bytes = new Uint8Array(data);
  (async () => {
    const writable = await handle.createWritable();
    await writable.write(bytes);
    await writable.close();
  })().catch((e) => console.error(`WPF NT: ${handle.name} could not be written`, e));
}

/** Has the browser download bytes as a file. */
export function download(name, data, type) {
  const url = URL.createObjectURL(new Blob([data], { type: type || 'application/octet-stream' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}

export function openUri(uri) {
  window.open(uri, '_blank', 'noopener');
}

/** What the browser says about itself and the page (Browser.Info), as JSON: {ua, url, ref, os, langs, tz, mobile, caps}. */
export function browserInfo() {
  const data = navigator.userAgentData;
  let tz = '';
  try {
    tz = Intl.DateTimeFormat().resolvedOptions().timeZone ?? '';
  } catch {
    // no Intl time zone
  }

  return JSON.stringify({
    ua: navigator.userAgent,
    url: location.href,
    ref: document.referrer,
    os: data?.platform || navigator.platform || '',
    langs: [...(navigator.languages ?? [navigator.language])],
    tz,
    mobile: data ? !!data.mobile : /Mobi|Android|iPhone|iPad/.test(navigator.userAgent),
    caps: [
      ...(typeof navigator.vibrate === 'function' ? ['vibrate'] : []),
      ...(typeof navigator.share === 'function' ? ['share'] : []),
      ...('geolocation' in navigator ? ['geolocation'] : []),
    ],
  });
}

/**
 * Browser.EvalAsync: runs a script in the page's global scope (an indirect eval); resolves with {ok: true, v: the value
 * of its last statement (awaited when it is a promise) as JSON, or null for undefined} or {ok: false, e: why}, as JSON.
 */
export async function evalScript(script) {
  try {
    const value = await (0, eval)(script);
    if (value === undefined) {
      return JSON.stringify({ ok: true, v: null });
    }

    const json = JSON.stringify(value);
    return JSON.stringify(json === undefined ? { ok: false, e: `The value of the script cannot be returned (${typeof value}).` } : { ok: true, v: json });
  } catch (error) {
    return JSON.stringify({ ok: false, e: String(error?.message ?? error) });
  }
}

// The application's part of localStorage (Browser.Storage): its keys are prefixed with the application's path, so the
// applications of one site do not share them.
const STORAGE_PREFIX = `wpf-nt:${location.pathname}:`;

function storageOk() {
  try {
    return typeof localStorage !== 'undefined' && localStorage !== null;
  } catch {
    return false;   // blocked (third-party frames, some private modes)
  }
}

export function storageGet(key) {
  return storageOk() ? localStorage.getItem(STORAGE_PREFIX + key) : null;
}

export function storageSet(key, value) {
  if (!storageOk()) {
    return;
  }

  try {
    if (value === null || value === undefined) {
      localStorage.removeItem(STORAGE_PREFIX + key);
    } else {
      localStorage.setItem(STORAGE_PREFIX + key, value);
    }
  } catch (error) {
    console.warn('WPF NT: localStorage is full or blocked', error);
  }
}

export function storageKeys() {
  const keys = [];
  if (storageOk()) {
    for (let i = 0; i < localStorage.length; i++) {
      const key = localStorage.key(i);
      if (key?.startsWith(STORAGE_PREFIX)) {
        keys.push(key.slice(STORAGE_PREFIX.length));
      }
    }
  }

  return JSON.stringify(keys);
}

/**
 * Starts a WPF NT application: installs the hooks, creates the runtime (dotnet is the export of
 * ./_framework/dotnet.js), registers this module for [JSImport], creates the desktop and runs Main. The query string
 * is passed to Main as arguments (?view=Sales -> --view Sales). mainAssemblyName defaults to the application's.
 */
export async function start(dotnet, self, mainAssemblyName) {
  const scriptStart = performance.now();
  globalThis.__wpfntNoJspi = globalThis.__wpfntNoJspi || new URLSearchParams(location.search).has('nojspi');
  state.trace = new URLSearchParams(location.search).has('trace');
  installHooks();
  const query = new URLSearchParams(location.search);
  if (query.has('nojiterpreter')) {
    // The interpreter alone (diagnostics): no traces compiled to WebAssembly at run time.
    dotnet.withRuntimeOptions(['--no-jiterpreter-traces-enabled', '--no-jiterpreter-interp-entry-enabled', '--no-jiterpreter-jit-call-enabled']);
  }

  if (query.has('rtopt')) {
    dotnet.withRuntimeOptions(query.getAll('rtopt'));
  }

  // ?env.NAME=value sets an environment variable of the application (WPFNT_* switches, diagnostics).
  for (const [key, value] of query) {
    if (key.startsWith('env.')) {
      dotnet.withEnvironmentVariable(key.substring(4), value);
    }
  }

  const runtime = await dotnet.create();
  runtime.setModuleImports('wpf-nt', self);
  await init(runtime);
  state.times = { scriptStart, runtimeReady: performance.now() };
  state.marks['script-start'] = scriptStart;
  mark('runtime-ready');
  document.getElementById('wpf-nt-loading')?.remove();
  const args = [];
  for (const [key, value] of query) {
    if (key.startsWith('env.')) {
      continue;
    }

    args.push(`--${key}`);
    if (value) {
      args.push(value);
    }
  }

  if (!globalThis.__wpfntNoLazyPreload) {
    preloadLazy();
  }

  try {
    await runtime.runMain(mainAssemblyName || runtime.getConfig().mainAssemblyName, args);
  } catch (e) {
    fatal('WPF NT: Main failed.\n' + (e && e.stack ? e.stack : e));
    throw e;
  }

  return runtime;
}

// ---------------------------------------------------------------------------------------------------------------------
// Web views: iframes in the window's element (WpfNt.Platform.Web.PageFrameWebEngine)
// ---------------------------------------------------------------------------------------------------------------------

const webViews = new Map();

function sameOrigin(frame) {
  try {
    return !!frame.contentWindow.document;
  } catch {
    return false;
  }
}

/** An event of a view: 1 loaded (url, title, ok), 2 a bridge message, 3 the title, 5 a script's result (ok, request). */
function pushView(id, kind, text, extra = '', ok = 1, request = 0) {
  state.texts.push(String(text));
  state.texts.push(String(extra));
  push(EV.WEBVIEW, id, kind, state.texts.length - 2, state.texts.length - 1, ok, request);
}

// A document of the application's origin gets the chrome.webview bridge and the user scripts when it loads.
function bridgeView(view) {
  const frame = view.frame;
  if (!sameOrigin(frame)) {
    return;
  }

  const win = frame.contentWindow;
  win.__wpfntPost = (message) => pushView(view.id, 2, message);
  for (const script of view.scripts) {
    try {
      win.eval(script);
    } catch (e) {
      console.warn('WPF NT web view script', e);
    }
  }

  // The bridge's DOMContentLoaded has passed: report it.
  pushView(view.id, 2, JSON.stringify({ k: 'dom' }));
  const title = win.document.querySelector('title') ?? win.document.head;
  if (title) {
    new MutationObserver(() => pushView(view.id, 3, win.document.title)).observe(title, { childList: true, subtree: true, characterData: true });
  }
}

export function webviewCreate(windowId, id) {
  const w = state.windows.get(windowId);
  const frame = document.createElement('iframe');
  Object.assign(frame.style, { position: 'absolute', border: '0', left: '0px', top: '0px', width: '0px', height: '0px', background: 'white', display: 'none' });
  frame.setAttribute('allow', 'fullscreen; clipboard-read; clipboard-write; autoplay');
  const view = { id, frame, scripts: [] };
  frame.addEventListener('load', () => {
    // The empty document of a new iframe is no navigation of the view.
    if (!frame.hasAttribute('src') && !frame.hasAttribute('srcdoc')) {
      return;
    }

    bridgeView(view);
    let url = '';
    let title = '';
    if (sameOrigin(frame)) {
      url = frame.contentWindow.location.href;
      title = frame.contentWindow.document.title;
    }

    pushView(id, 1, url, title, 1);
  });
  webViews.set(id, view);
  (w ? w.element : state.desktop).appendChild(frame);
}

export function webviewDestroy(id) {
  webViews.get(id)?.frame.remove();
  webViews.delete(id);
}

/** Position and size in the window (CSS pixels). */
export function webviewBounds(id, x, y, width, height) {
  const v = webViews.get(id);
  if (v) {
    Object.assign(v.frame.style, { left: `${x}px`, top: `${y}px`, width: `${width}px`, height: `${height}px` });
  }
}

export function webviewVisible(id, visible) {
  const v = webViews.get(id);
  if (v) {
    v.frame.style.display = visible ? 'block' : 'none';
  }
}

export function webviewFocus(id) {
  webViews.get(id)?.frame.focus();
}

export function webviewNavigate(id, url) {
  const v = webViews.get(id);
  if (v) {
    v.frame.removeAttribute('srcdoc');
    v.frame.src = url;
  }
}

export function webviewHtml(id, html) {
  const v = webViews.get(id);
  if (v) {
    v.frame.srcdoc = html;
  }
}

export function webviewStop(id) {
  const v = webViews.get(id);
  if (v && sameOrigin(v.frame)) {
    v.frame.contentWindow.stop();
  }
}

/** Runs a script (one that returns its JSON result) in a document of the application's origin; answers with event 5. */
export function webviewEval(id, request, script) {
  const v = webViews.get(id);
  try {
    if (!v || !sameOrigin(v.frame)) {
      throw new Error('the page is of another origin');
    }

    pushView(id, 5, String(v.frame.contentWindow.eval(script)), '', 1, request);
  } catch (e) {
    pushView(id, 5, String(e && e.message ? e.message : e), '', 0, request);
  }
}

export function webviewScripts(id, scripts) {
  const v = webViews.get(id);
  if (v) {
    v.scripts = scripts;
  }
}

/** Sends a message (JSON) to the page: chrome.webview's message event, or window.postMessage for another origin. */
export function webviewPost(id, json) {
  const v = webViews.get(id);
  if (!v) {
    return;
  }

  const webview = sameOrigin(v.frame) ? v.frame.contentWindow.chrome?.webview : null;
  if (webview && webview.__dispatch) {
    webview.__dispatch(json);
  } else {
    v.frame.contentWindow.postMessage(JSON.parse(json), '*');
  }
}
