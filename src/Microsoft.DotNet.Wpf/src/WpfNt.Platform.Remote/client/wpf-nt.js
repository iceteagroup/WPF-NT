// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The page of the remote backend (WpfNt.Platform.Remote, docs/REMOTE.md): the application runs on a server, this script
// shows it. Started from the browser backend's wpf-nt.js (WpfNt.Platform.Browser/wwwroot), without its WebAssembly
// parts, and kept separate from it.
//
// - Windows: every platform window is an element absolutely positioned in a desktop <div> that fills the page, with a
//   <canvas> (and a title bar for decorated floating windows); the browser composes them.
// - Pixels: the server's frames are drawn into the canvases by wpf-nt-remote.js (surface()).
// - Input: DOM events are queued here as numbers (eight per event) and sent to the server by wpf-nt-remote.js
//   (setListener, takeEvents, takeTexts). RESIZE, COLORSCHEME and TOUCHUI carry the page's screen (screenInfo()).
//   Touch, wheel and fling events carry a sequence number in their last slot: the server says which it applied with
//   each frame, for the page's local scrolling (wpf-nt-remote.js, setWheelListener, setTouchListener, pushFling).
// - Calls: the server calls the exported functions below (createWindow, setBounds, setCursor, setTextInput...).

const EV = {
  POINTER: 1, WHEEL: 2, LEAVE: 3, KEY: 4, TEXT: 5, COMPOSITION: 6, RESIZE: 7, CLIPBOARD: 8, PAGEFOCUS: 9, VISIBILITY: 10,
  WINDOWMOVE: 11, WINDOWCLOSE: 12, COLORSCHEME: 13, TOUCH: 14, TOUCHUI: 15, FILESPICKED: 16, DRAG: 17, DROP: 18,
  CLIPBOARDREAD: 19, FLING: 20, WEBVIEW: 21, TEXTEDIT: 22, TEXTSELECT: 23, TEXTSCROLL: 24,
  SEQ: 25,
};
// A finger that moves less than this (CSS pixels) between down and up is a tap (the soft keyboard rule below).
const TAP_SLOP = 10;
// A tap that opens the keyboard on the page's own text areas (setTextAreas): moved less than this (CSS pixels), lifted
// within this (ms).
const TAP_AREA_SLOP = 8;
const TAP_AREA_MS = 450;
const SLOT = 8;
const TITLE_BAR = 30;
const LOG = 'WPF NT';

const state = {
  events: [],
  texts: [],
  files: [],           // files read for the server (dropped, picked): { name, data }
  windows: new Map(),
  desktop: null,
  input: null,
  composing: false,
  heldPaste: null,
  listener: null,      // called after each queued event (wpf-nt-remote.js sends them)
  status: null,        // shows a text in the page's status line (wpf-nt-remote.js)
  ended: false,
  touch: null,         // the primary finger while it is down: { id, x, y, moved }
  touchTarget: null,   // the server's answer for the finger down now: { id, editable, mode, hint }
  editing: null,       // the focused element takes text (setKeyboard): { mode, hint, capitalize }
  keyboard: false,     // the soft keyboard was asked for (the input was focused for it inside a gesture)
  touchUps: 0,         // the touch ups sent (pointerup, pointercancel): the server counts those it applied (setKeyboard)
  keyboardTap: 0,      // touchUps when the keyboard was asked for: an earlier decision of the server does not close it
  keyboardAskedAt: 0,  // when a pointerup focused the input for the keyboard (its touchend focuses it again)
  tapFocused: false,   // the input got its focus in a tap (iPhone: a keyboard asked for by code opens by its inputmode)
  keyboardLog: [],     // when the input was focused for the soft keyboard: { at, event, mode, active } (tests)
  lastPointerType: '',
  dropEffect: 'copy',  // the server's answer to the last drag event (setDropEffect)
  dragging: false,     // files or text from outside are being dragged over the page
  uploadLimit: 40 * 1024 * 1024, // the most the page uploads at once (setUploadLimit)
  // The last sequence number given to a touch, wheel or fling event. It starts from the clock, so a reloaded page
  // counts on from the old one: the server's session remembers the highest number it applied.
  seq: Date.now() >>> 0,
  keyListener: null,   // the page's local scrolling under the keys
  barListener: null,   // and under a dragged scroll bar thumb
  wheelListener: null, // the page's local scrolling under the wheel (wpf-nt-remote.js)
  touchListener: null, // and under a finger
  audio: null,         // the AudioContext of the system sounds (playSystemSound), made at the first sound
  sounds: [],          // the system sounds played: { at, sound } (tests)
};

globalThis.__wpfntRemote = state;

function trace(...args) {
  if (state.trace) {
    console.log('WPFNT-TRACE', ...args);
  }
}

function wake() {
  if (state.listener) {
    state.listener();
  }
}

/** Called after each queued event, so that the events are sent to the server (wpf-nt-remote.js). */
export function setListener(listener) {
  state.listener = listener;
}

/** The canvas and its 2D context of a window (the server's frames are drawn there). */
export function surface(id) {
  const win = state.windows.get(id);
  return win ? { canvas: win.canvas, context: win.context } : null;
}

/**
 * The window at a point of the page (CSS pixels): its id, the point in device pixels of its canvas and the device
 * pixels per CSS pixel of the canvas; null outside the windows.
 */
export function windowPoint(x, y) {
  for (const element of document.elementsFromPoint(x, y)) {
    if (element.tagName !== 'CANVAS' || !element.parentElement?.dataset.wpfntWindow) {
      continue;
    }

    const id = Number(element.parentElement.dataset.wpfntWindow);
    const r = element.getBoundingClientRect();
    const scale = r.width > 0 ? element.width / r.width : 1;
    return { id, x: (x - r.left) * scale, y: (y - r.top) * scale, scale };
  }

  return null;
}

/** The page's local scrolling under a key (keys, seq) and a dragged scroll bar thumb (kind, window, x, y, seq). */
export function setScrollBarListeners(key, bar) {
  state.keyListener = key;
  state.barListener = bar;
}

/**
 * Called for each wheel event (CSS pixels of the page; notches up positive, as sent; the sequence number of the event;
 * its time): the page's local scrolling (wpf-nt-remote.js, docs/REMOTE.md "Local scrolling").
 */
export function setWheelListener(listener) {
  state.wheelListener = listener;
}

/**
 * Called for each finger event: kind ('down', 'move', 'up', 'cancel'), the pointer, CSS pixels of the page, the event's
 * time, its sequence number, whether it is the primary finger.
 */
export function setTouchListener(listener) {
  state.touchListener = listener;
}

/**
 * The remote backend's local scrolling of a text box under the browser's own text field (setTextMirror): called when the
 * field was scrolled, with the window, a point of the box in its surface and how far the text is scrolled down (device
 * pixels), and the event's sequence number.
 */
export function setTextScrollListener(listener) {
  state.textScrollListener = listener;
}

/**
 * A step of the page's fling after the finger with this pointer id was lifted: (dx, dy) CSS pixels in the finger's
 * direction, which the server applies to what the finger panned. Returns the step's sequence number.
 */
export function pushFling(pointer, dx, dy) {
  const seq = ++state.seq;
  push(EV.FLING, pointer, dx, dy, 0, 0, 0, seq);
  return seq;
}

function touchListener(kind, e, seq) {
  if (state.touchListener) {
    try {
      state.touchListener(kind, e.pointerId, e.clientX, e.clientY, e.timeStamp, seq, e.isPrimary);
    } catch (error) {
      console.error(LOG, error);
    }
  }
}

/** What the browser says about itself and the page (Browser.Info): {ua, url, ref, os, langs, tz, mobile, caps}. */
export function browserInfo() {
  const data = navigator.userAgentData;
  let tz = '';
  try {
    tz = Intl.DateTimeFormat().resolvedOptions().timeZone ?? '';
  } catch {
    // no Intl time zone
  }

  return {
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
  };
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
    console.warn(LOG, 'localStorage is full or blocked', error);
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

  return keys;
}

/** The application's entries, for the hello (at most `limit` characters of keys and values). */
export function storageSnapshot(limit) {
  const entries = {};
  let size = 0;
  for (const key of storageKeys()) {
    const value = storageGet(key);
    size += key.length + (value?.length ?? 0);
    if (size > limit) {
      break;
    }

    entries[key] = value;
  }

  return entries;
}

/**
 * Browser.EvalAsync: runs a script in the page's global scope (an indirect eval) and resolves with the value of its last
 * statement (awaited when it is a promise) as JSON, or null for undefined.
 */
export async function evalScript(script) {
  const value = await (0, eval)(script);
  if (value === undefined) {
    return null;
  }

  const json = JSON.stringify(value);
  if (json === undefined) {
    throw new Error(`The value of the script cannot be sent (${typeof value}).`);
  }

  return json;
}

/** The ids of the windows the page has. */
export function windowIds() {
  return [...state.windows.keys()];
}

export function now() {
  return performance.now();
}

// ---------------------------------------------------------------------------------------------------------------------
// Events
// ---------------------------------------------------------------------------------------------------------------------

function push(type, a = 0, b = 0, c = 0, d = 0, e = 0, f = 0, g = 0) {
  if (state.ended) {
    return;
  }

  state.events.push(type, a, b, c, d, e, f, g);
  wake();
}

// The page's screen goes with the events that change it: the server answers screenInfo from them.
function pushScreen(type) {
  const [width, height, ratio, dark, reduced, touch] = screenInfo();
  push(type, width, height, ratio, dark, reduced, touch);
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
export function init() {
  state.trace = new URLSearchParams(location.search).has('trace');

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
  const ownsTouch = () => !state.ended && desktop.isConnected;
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
  hookMirror(input);
  input.addEventListener('blur', () => {
    // A focus given back by code is not the tap's: the next tap gives it again (touchend).
    state.tapFocused = false;
    setTimeout(() => {
      if (document.hasFocus() && (document.activeElement === document.body || !document.activeElement)) {
        focusInput();
      }
    }, 0);
  });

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
        // The window under the finger: where its text areas are (setTextAreas) decides on the lift.
        const element = e.target instanceof Element ? e.target.closest('[data-wpfnt-window]') : null;
        const win = element ? state.windows.get(Number(element.dataset.wpfntWindow)) : null;
        state.touch = { id: e.pointerId, x: e.clientX, y: e.clientY, time: e.timeStamp, moved: false, window: win };
        state.touchTarget = null;
      }

      suspendMirror();
      try { desktop.setPointerCapture(e.pointerId); } catch { /* the pointer is gone */ }
      const seq = ++state.seq;
      push(EV.TOUCH, 1, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0, seq);
      touchListener('down', e, seq);
      e.preventDefault();
      return;
    }

    focusInput();
    if (e.pointerType === 'mouse' || e.isPrimary) {
      try { desktop.setPointerCapture(e.pointerId); } catch { /* the pointer is gone */ }
      push(EV.POINTER, 1, e.clientX, e.clientY, e.button, modifiers(e), e.timeStamp | 0, pointerType(e));
      if (e.button === 0) {
        state.barListener?.('down', e.clientX, e.clientY, 0);
      }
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

      // Coalesced per finger: only its last position before the loop reads the queue matters (and its sequence number:
      // the server applies the moves it replaces with it).
      const seq = ++state.seq;
      const n = state.events.length;
      if (n >= SLOT && state.events[n - SLOT] === EV.TOUCH && state.events[n - SLOT + 1] === 0 && state.events[n - SLOT + 4] === e.pointerId) {
        state.events[n - SLOT + 2] = e.clientX;
        state.events[n - SLOT + 3] = e.clientY;
        state.events[n - SLOT + 6] = e.timeStamp | 0;
        state.events[n - SLOT + 7] = seq;
        wake();
      } else {
        push(EV.TOUCH, 0, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0, seq);
      }

      touchListener('move', e, seq);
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

      if (e.buttons & 1) {
        state.barListener?.('move', e.clientX, e.clientY, inputSeq());
      }
    }
  });
  const up = (kind) => (e) => {
    if (onMirror(e)) {
      return;
    }

    if (e.pointerType === 'touch') {
      const seq = ++state.seq;
      push(EV.TOUCH, kind, e.clientX, e.clientY, e.pointerId, e.isPrimary ? 1 : 0, e.timeStamp | 0, seq);
      state.touchUps++;
      touchListener(kind === 2 ? 'up' : 'cancel', e, seq);
      const touch = state.touch;
      if (touch && touch.id === e.pointerId) {
        const tap = kind === 2 && !touch.moved && Math.hypot(e.clientX - touch.x, e.clientY - touch.y) < TAP_AREA_SLOP
          && e.timeStamp - touch.time < TAP_AREA_MS;
        state.endedTouch = { id: e.pointerId, at: performance.now(), x: e.clientX, y: e.clientY, tap, window: touch.window };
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
      state.barListener?.('up');
    }
  };
  desktop.addEventListener('pointerup', up(2));
  desktop.addEventListener('pointercancel', up(3));
  // iOS Safari counts touchend (not pointerup in every version) as the gesture that may open the keyboard: a keyboard
  // pointerup asked for is asked for again there, in the same tap, and otherwise the same decision is made there.
  desktop.addEventListener('touchend', (e) => {
    const input = state.input;
    if (!input || onMirror(e)) {
      return;
    }

    if (state.keyboard && state.keyboardAskedAt && performance.now() - state.keyboardAskedAt < 600) {
      state.keyboardAskedAt = 0;
      input.blur();
      input.focus({ preventScroll: true });
      logKeyboard('touchend', input.getAttribute('inputmode'));
      state.tapFocused = true;
    } else {
      touchEnded('touchend');
    }

    if (appleTouch && !state.tapFocused) {
      // The input has the focus by code (the page's start, a close) until a tap gives it: only then does Safari open a
      // keyboard asked for later by an element focused by code (a search opened by a button), by the focused input's
      // inputmode (showKeyboard). Given in the first tap, and the first after the input lost its focus, with no keyboard
      // (inputmode as it is: "none" unless one is open).
      input.blur();
      input.focus({ preventScroll: true });
      state.tapFocused = true;
    }
  }, { passive: true });
  desktop.addEventListener('pointerleave', () => push(EV.LEAVE));
  desktop.addEventListener('wheel', (e) => {
    // A notch of a mouse wheel is 100 CSS pixels (deltaMode 0) or 3 lines; WPF takes notches, positive away from the user.
    const unit = e.deltaMode === 1 ? 3 : e.deltaMode === 2 ? 1 : 100;
    const seq = ++state.seq;
    if (state.wheelListener && !e.ctrlKey) {
      try {
        state.wheelListener(e.clientX, e.clientY, -e.deltaX / unit, -e.deltaY / unit, seq, e.timeStamp);
      } catch (error) {
        console.error(LOG, error);
      }
    }

    push(EV.WHEEL, 0, e.clientX, e.clientY, -e.deltaX / unit, -e.deltaY / unit, modifiers(e), seq);
    e.preventDefault();
  }, { passive: false });
  desktop.addEventListener('contextmenu', (e) => {
    // The browser's edit menu over a text box (setTextMirror); none elsewhere.
    if (!onMirror(e)) {
      e.preventDefault();
    }
  });
  desktop.addEventListener('dragstart', (e) => e.preventDefault());

  window.addEventListener('resize', () => pushScreen(EV.RESIZE));
  watchVisualViewport();
  watchTouchUi();
  window.addEventListener('focus', () => {
    focusInput();
    push(EV.PAGEFOCUS, 1);
  });
  window.addEventListener('blur', () => push(EV.PAGEFOCUS, 0));
  document.addEventListener('visibilitychange', () => push(EV.VISIBILITY, document.visibilityState === 'visible' ? 1 : 0));
  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => pushScreen(EV.COLORSCHEME));
  window.matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change', () => pushScreen(EV.COLORSCHEME));
  hookDrops();
  watchScale();
  focusInput();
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
        pushScreen(EV.RESIZE);
      }
    }
  };
  check();
  setInterval(check, 500); // an emulated ratio raises no event
}

function focusInput() {
  const input = state.input;
  if (input && document.activeElement !== input) {
    input.focus({ preventScroll: true });
  }
}

/**
 * [width, height, devicePixelRatio, prefers dark, prefers reduced motion, touch-first device] of the page. The height
 * is the visible part of the page (the visual viewport, which the soft keyboard shrinks) when it is not zoomed.
 */
export function screenInfo() {
  return [
    window.innerWidth, visibleArea().height, window.devicePixelRatio || 1,
    window.matchMedia('(prefers-color-scheme: dark)').matches ? 1 : 0,
    window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 1 : 0,
    touchUiDetected() ? 1 : 0,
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

    pushScreen(EV.RESIZE);
  };
  vv.addEventListener('resize', apply);
  vv.addEventListener('scroll', apply);
}

/**
 * Whether the device is touch-first (a phone or a tablet): its primary pointer is coarse and cannot hover, or the
 * browser says it is mobile. A laptop with a touch screen (a fine primary pointer) is not. The backend then uses the
 * mobile scroll bars (thin, over the content, shown while scrolling); Remote.TouchUserInterface overrides it.
 */
function touchUiDetected() {
  const coarse = window.matchMedia('(pointer: coarse)').matches;
  const noHover = window.matchMedia('(hover: none)').matches;
  return (coarse && noHover) || navigator.userAgentData?.mobile === true;
}

/** Whether the page was detected as touch-first (Remote.TouchUserInterface). */
export function touchUi() {
  return touchUiDetected();
}

// A tablet that gets a mouse (or loses it) changes its primary pointer: the backend follows.
function watchTouchUi() {
  for (const query of ['(pointer: coarse)', '(hover: none)']) {
    window.matchMedia(query).addEventListener('change', () => pushScreen(EV.TOUCHUI));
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
    // A resized canvas is cleared: what it showed stays (at its top left) until the window's frame at the new size comes,
    // a round trip later (a popup that follows the visible part of the page, which the soft keyboard's suggestions change
    // as one types, went blank at every change). Only the canvas: the page's copy of the window starts blank
    // (wpf-nt-remote.js, setBounds).
    let old = null;
    if (win.canvas.width > 0 && win.canvas.height > 0) {
      old = document.createElement('canvas');
      old.width = win.canvas.width;
      old.height = win.canvas.height;
      old.getContext('2d').drawImage(win.canvas, 0, 0);
    }

    win.canvas.width = surfaceWidth;
    win.canvas.height = surfaceHeight;
    if (old) {
      win.context.drawImage(old, 0, 0);
      old.width = 0;
      old.height = 0;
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
  state.events = [];
  try { window.close(); } catch { /* not allowed */ }
  setTimeout(() => {
    if (window.closed) {
      return;
    }

    if (exitUrl) {
      location.replace(exitUrl);
      return;
    }

    if (state.desktop) {
      state.desktop.remove();
    }

    console.log('WPFNT-ENDED');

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

export function setCursor(css) {
  if (state.desktop.style.cursor !== css) {
    state.desktop.style.cursor = css;
  }
}

export function setCapture() {
  // The desktop element takes the pointer capture on every press: the windows' capture is WPF's own routing.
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
  if (vk >= 33 && vk <= 40 && state.keyListener) {
    state.keyListener(vk | (e.shiftKey ? 0x10000 : 0) | (e.ctrlKey || e.metaKey ? 0x20000 : 0) | (e.altKey ? 0x40000 : 0), inputSeq());
  }

  const printable = e.key && e.key.length === 1 && (!ctrl || altGr) && !(e.altKey && !altGr);
  if (!printable) {
    // Keys that would make the browser act (Tab, arrows, F keys, Ctrl+letter, Alt): WPF's alone.
    e.preventDefault();
  }
}

/** Numbers the input sent just before: the server says with its frames that it applied it (local scrolling). */
function inputSeq() {
  const seq = ++state.seq;
  push(EV.SEQ, 0, 0, 0, 0, 0, 0, seq);
  return seq;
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
// is decided by the page itself when the finger lifts: each window tells it where its elements that take text are
// (setTextAreas), so a quick tap on a far link (lifted before the server's answer to its down event comes) opens the
// keyboard in the pointerup/touchend handler, synchronously. The server's answer (setTouchTarget, given while the
// finger is down) still decides when it came in time. Focus changes made otherwise (by code, by the keyboard) after a
// touch ask for it too (Chrome honors that while the user's activation lasts, Safari ignores it) and close it when no
// text is taken. The server's keyboard calls carry the touch ups it applied: a close it decided before it saw the tap
// that opened the keyboard is ignored (it would close it, and the reopening, outside the tap, is refused).
// At rest inputmode is "none": the focused textarea shows no keyboard.

/** The server's answer for the finger now down (pointer id): whether what is under it takes text, and the keyboard kind. */
export function setTouchTarget(id, editable, mode, hint) {
  state.touchTarget = { id, editable, mode, hint };
}

function touchEnded(event) {
  const ended = state.endedTouch;
  if (!ended || performance.now() - ended.at > 1000) {
    return;
  }

  // The server's answer, when it came in time.
  const target = state.touchTarget;
  if (target && target.id === ended.id) {
    if (target.editable) {
      showKeyboard(target.mode, target.hint, event);
    }

    return;
  }

  // Otherwise the page's text areas: a tap lifted on one opens the keyboard now, inside the gesture.
  const area = ended.tap ? textAreaAt(ended.window, ended.x, ended.y) : null;
  if (!area) {
    return;
  }

  showKeyboard(area.mode, area.hint, event === 'touchend' ? 'touchend' : 'tap-local');

  // Nothing took the focus (something over the box, a box that refuses it): the keyboard closes again.
  const tap = state.keyboardTap;
  setTimeout(() => {
    if (state.keyboard && state.keyboardTap === tap && !state.editing) {
      hideKeyboard();
    }
  }, 1000);
}

/**
 * Where a tap opens the keyboard in window `id`: rects are x, y, width, height (CSS pixels of its canvas) each, modes
 * the inputmode and enterkeyhint of each (RemoteTextInput.UpdateTextAreas).
 */
export function setTextAreas(id, rects, modes) {
  const w = state.windows.get(id);
  if (w) {
    w.textAreas = rects ?? [];
    w.textModes = modes ?? [];
  }
}

/** The text area of window w at a point of the page (CSS pixels), { mode, hint }, or null. */
function textAreaAt(w, clientX, clientY) {
  const areas = w?.textAreas;
  if (!areas?.length || !state.windows.has(w.id)) {
    return null;
  }

  const r = w.canvas.getBoundingClientRect();
  const x = clientX - r.left;
  const y = clientY - r.top;
  for (let i = 0, j = 0; i + 3 < areas.length; i += 4, j += 2) {
    if (x >= areas[i] && y >= areas[i + 1] && x < areas[i] + areas[i + 2] && y < areas[i + 1] + areas[i + 3]) {
      return { mode: w.textModes?.[j] || 'text', hint: w.textModes?.[j + 1] || 'enter' };
    }
  }

  return null;
}

// iPhone and iPad (iPadOS says it is a Mac, with touch).
const appleTouch = /iP(hone|ad|od)/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);

function logKeyboard(event, mode) {
  const log = state.keyboardLog;
  log.push({
    at: performance.now(), event, mode, focused: document.activeElement === state.input,
    active: navigator.userActivation ? navigator.userActivation.isActive : null,
  });
  if (log.length > 32) {
    log.shift();
  }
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

  // The tap it is asked for (also when it is open already): the server's earlier decisions do not close it (setKeyboard).
  state.keyboardTap = state.touchUps;
  const same = state.keyboard && document.activeElement === input && input.getAttribute('inputmode') === (mode || 'text');
  applyKeyboardAttributes(input, mode, hint);
  if (same) {
    return;
  }

  const gesture = event === 'pointerup' || event === 'touchend' || event === 'tap-local';
  if (!gesture && appleTouch && document.activeElement === input) {
    // Outside a tap (an element focused by code: a search opened by a button) Safari ignores a new focus, but opens the
    // keyboard when the inputmode of the focused input changes from "none" (the input has its focus from a tap:
    // touchend). No blur, no focus.
    state.keyboard = true;
    logKeyboard(event, mode || 'text');
    return;
  }

  if (document.activeElement === input) {
    input.blur();
  }

  input.focus({ preventScroll: true });
  state.keyboard = true;
  state.keyboardAskedAt = event === 'pointerup' || event === 'tap-local' ? performance.now() : 0;
  if (event === 'touchend') {
    state.tapFocused = true;
  }

  logKeyboard(event, mode || 'text');
}

function hideKeyboard() {
  const input = state.input;
  if (!input) {
    return;
  }

  input.setAttribute('inputmode', 'none');
  if (state.keyboard) {
    // A blur closes the keyboard (on iPhone too: inputmode "none" does not close it there); the focus comes back at once
    // for a hardware keyboard (inputmode none: no keyboard), and the next tap gives it as the tap's (touchend).
    state.keyboard = false;
    state.keyboardAskedAt = 0;
    input.blur();
    focusInput();
  }
}

/**
 * The keyboard focus moved (.NET): editing when the focused element takes text (mode: the inputmode, hint: the
 * enterkeyhint, capitalize: autocapitalize). A focus moved by a tap is handled by the tap (touchEnded); one moved
 * otherwise after a touch asks for the keyboard (Chrome honors it while the user's activation lasts). touchUps: the
 * touch ups the server had applied when it decided.
 */
export function setKeyboard(editing, mode, hint, capitalize, touchUps = Infinity) {
  state.editing = editing ? { mode, hint, capitalize } : null;
  const input = state.input;
  if (!input) {
    return;
  }

  if (!editing && state.keyboard && touchUps < state.keyboardTap) {
    // Decided before the server saw the tap that opened the keyboard (the focus leaving what had it): the tap decides.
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

  showKeyboard(mode, hint, 'focus-after-gesture');
}

// ---------------------------------------------------------------------------------------------------------------------
// Text selection on a phone or tablet (NativeUI.TextSelection): while a text box has the focus, the hidden textarea
// lies over it with the same text, selection, font and scroll position, its text and selection invisible. The browser's
// own long press, selection handles and edit menu (Cut, Copy, Paste, Select all) work on it; its edits (TEXTEDIT),
// selection (TEXTSELECT) and scroll (TEXTSCROLL) go to WPF, which draws the box and sends its state back
// (setTextMirror). The page keeps its own text while edits it sent are on their way: the state applies once WPF
// has seen them all (ack).
// ---------------------------------------------------------------------------------------------------------------------

// How long the textarea rests after the user scrolled it before the box's own position applies to it: longer than a round
// trip.
const MIRROR_REST_MS = 1000;

/** The style the textarea has away from a text box (restored when the mirror ends). */
let inputStyle = '';

/** Whether an event is on the textarea while it lies over a text box (the browser handles it there, not WPF). */
function onMirror(e) {
  return !!state.mirror && e.target === state.input;
}

/**
 * A finger went down beside the text box: it may take the focus from it, which the page learns a round trip later. Until
 * then a tap on the box is WPF's again (it gives the focus back), not the textarea's, which would keep it to itself.
 */
function suspendMirror() {
  if (!state.mirror) {
    return;
  }

  state.input.style.pointerEvents = 'none';
  clearTimeout(state.mirrorSuspended);
  state.mirrorSuspended = setTimeout(() => {
    if (state.mirror) {
      state.input.style.pointerEvents = '';
    }
  }, MIRROR_REST_MS);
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

  state.mirror = { id, x, y, width, height, scroll: [scrollX, scrollY] };
  Object.assign(input.style, {
    width: `${Math.max(1, width)}px`, height: `${Math.max(1, height)}px`, opacity: '1', color: 'transparent',
    webkitTextFillColor: 'transparent', caretColor: 'transparent', background: 'transparent', textShadow: 'none',
    font: `${size}px "${font}"`, lineHeight: `${lineHeight}px`, letterSpacing: 'normal', textAlign: 'start',
    whiteSpace: multiline ? (wrap ? 'pre-wrap' : 'pre') : 'pre', overflowWrap: multiline && wrap ? 'break-word' : 'normal',
    overflow: multiline ? 'auto' : 'hidden', scrollbarWidth: 'none', userSelect: 'text', webkitUserSelect: 'text',
    webkitTouchCallout: 'default', touchAction: 'pan-x pan-y', direction: rtl ? 'rtl' : 'ltr', outline: 'none',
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
  applyMirrorScroll();
}

/**
 * Scrolls the textarea to where the box is. While the user scrolls the textarea, the box follows it a round trip later:
 * its position waits until the textarea has rested.
 */
function applyMirrorScroll() {
  const input = state.input;
  clearTimeout(state.mirrorScrollTimer);
  if (!state.mirror) {
    return;
  }

  const rest = MIRROR_REST_MS - (performance.now() - (state.mirrorScrolled ?? -MIRROR_REST_MS));
  if (rest > 0) {
    state.mirrorScrollTimer = setTimeout(applyMirrorScroll, rest);
    return;
  }

  const [x, y] = state.mirror.scroll;
  if (input.scrollLeft !== x || input.scrollTop !== y) {
    input.scrollLeft = x;
    input.scrollTop = y;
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
  state.mirrorScrolled = performance.now();
  const seq = ++state.seq;
  push(EV.TEXTSCROLL, input.scrollLeft, input.scrollTop, 0, 0, 0, 0, seq);
  const m = state.mirror;
  const canvas = state.windows.get(m.id)?.canvas;
  if (state.textScrollListener && canvas && (!last || last[1] !== input.scrollTop)) {
    const scale = canvas.width / (canvas.clientWidth || canvas.width);
    state.textScrollListener(m.id, (m.x + m.width / 2) * scale, (m.y + m.height / 2) * scale, input.scrollTop * scale, seq);
  }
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
 * Reads the system clipboard for a paste without the paste key (Edit > Paste, a context menu): the browser asks the user
 * for the permission once (and needs the page to have the focus). The answer is CLIPBOARDREAD: the server's request,
 * the text, and whether it could be read (0: no permission, no focus, no Clipboard API; the server keeps what it has).
 */
export function clipboardRefresh(request) {
  const answer = (text, ok) => {
    state.texts.push(text);
    push(EV.CLIPBOARDREAD, request, state.texts.length - 1, ok ? 1 : 0);
  };
  try {
    if (!navigator.clipboard || !navigator.clipboard.readText || !document.hasFocus()) {
      answer('', false);
      return;
    }

    navigator.clipboard.readText().then((text) => answer(text ?? '', true), () => answer('', false));
  } catch {
    answer('', false);
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Files and text dragged onto the page from the user's computer (HTML5 drag and drop, File API): RemotePlatform gives
// the drag to the window under the pointer (WPF's DragEnter, DragOver, DragLeave) and answers with the effect the
// element chose, the drop cursor (setDropEffect). While dragging, a page cannot read what is dragged (only that it is
// files or text). At the drop the files are read and sent like picked ones (fileName, fileData), then DROP tells where
// and which (and the dropped text).
// ---------------------------------------------------------------------------------------------------------------------

// What is dragged: 1 files, 2 text (0: nothing the application takes).
function dragKinds(e) {
  const types = e.dataTransfer ? Array.from(e.dataTransfer.types) : [];
  return (types.includes('Files') ? 1 : 0) | (types.includes('text/plain') ? 2 : 0);
}

// The effects the source allows, as WPF's DragDropEffects (1 copy, 2 move, 4 link).
const ALLOWED = { none: 0, copy: 1, move: 2, link: 4, copyMove: 3, copyLink: 5, linkMove: 6, all: 7, uninitialized: 7 };

function dragAllowed(e) {
  const allowed = e.dataTransfer ? ALLOWED[e.dataTransfer.effectAllowed] : undefined;
  return allowed === undefined ? 7 : allowed;
}

function hookDrops() {
  // Over the page (and anywhere else in it): a drop never navigates the browser to the dropped file.
  document.addEventListener('dragover', (e) => {
    const kinds = dragKinds(e);
    if (!kinds || state.ended) {
      return;
    }

    e.preventDefault();
    if (!state.dragging) {
      // A new drag: copy until the server answers otherwise.
      state.dragging = true;
      state.dropEffect = 'copy';
    }

    e.dataTransfer.dropEffect = state.dropEffect;
    const n = state.events.length;
    if (n >= SLOT && state.events[n - SLOT] === EV.DRAG && state.events[n - SLOT + 1] === 0) {
      // Moves wait together: only the last one is sent.
      state.events[n - SLOT + 2] = e.clientX;
      state.events[n - SLOT + 3] = e.clientY;
      state.events[n - SLOT + 4] = modifiers(e);
      wake();
    } else {
      push(EV.DRAG, 0, e.clientX, e.clientY, modifiers(e), kinds, dragAllowed(e));
    }
  });
  document.addEventListener('dragleave', (e) => {
    // Only when the drag leaves the page (not when it moves from one element to another).
    if (state.dragging && (e.relatedTarget === null || e.clientX <= 0 || e.clientY <= 0 || e.clientX >= window.innerWidth || e.clientY >= window.innerHeight)) {
      state.dragging = false;
      push(EV.DRAG, 2);
    }
  });
  document.addEventListener('drop', onDrop);
}

async function onDrop(e) {
  e.preventDefault();
  state.dragging = false;
  const transfer = e.dataTransfer;
  if (!transfer || state.dropEffect === 'none') {
    // Nothing takes it: nothing is read or sent.
    push(EV.DRAG, 2);
    return;
  }

  const x = e.clientX;
  const y = e.clientY;
  const keys = modifiers(e);
  const list = Array.from(transfer.files || []);
  const text = list.length === 0 ? transfer.getData('text/plain') : '';
  if (tooLarge(list)) {
    push(EV.DRAG, 2);
    return;
  }

  const first = state.files.length;
  await readFiles(list);
  let textIndex = -1;
  if (text) {
    state.texts.push(text);
    textIndex = state.texts.length - 1;
  }

  push(EV.DROP, x, y, first, state.files.length - first, textIndex, keys);
}

/** The server's answer to the last drag event: copy, move, link or none. */
export function setDropEffect(effect) {
  state.dropEffect = effect || 'none';
}

// ---------------------------------------------------------------------------------------------------------------------
// Uploads: the limit, reading the files, the status line
// ---------------------------------------------------------------------------------------------------------------------

// Files larger together than this show their progress in the status line while they are read.
const PROGRESS_BYTES = 1 << 20;

/** The most the page uploads at once, files picked or dropped together (bytes; the server's limit). */
export function setUploadLimit(bytes) {
  state.uploadLimit = bytes > 0 ? bytes : Infinity;
}

/** Sets the function that shows a text in the page's status line (null hides it; notice: for a few seconds). */
export function setStatusListener(listener) {
  state.status = listener;
}

function status(text, notice = false) {
  if (state.status) {
    state.status(text, notice);
  }
}

export function megabytes(bytes) {
  return `${Math.round(bytes / 104857.6) / 10} MB`;
}

// Files larger together than the limit are not read: the page says so (the dialog is cancelled, nothing is dropped).
function tooLarge(files) {
  const total = files.reduce((sum, file) => sum + file.size, 0);
  if (total <= state.uploadLimit) {
    return false;
  }

  status(`The files are too large to upload: ${megabytes(total)} (at most ${megabytes(state.uploadLimit)}).`, true);
  return true;
}

// Reads files for the server (state.files: fileName, fileData), showing the progress of large ones.
async function readFiles(files) {
  const total = files.reduce((sum, file) => sum + file.size, 0);
  let done = 0;
  const progress = (bytes) => {
    done += bytes;
    if (total > PROGRESS_BYTES) {
      status(`Reading ${files.length === 1 ? files[0].name : `${files.length} files`}… ${Math.min(100, Math.floor((done * 100) / total))}%`);
    }
  };
  progress(0);
  for (const file of files) {
    try {
      state.files.push({ name: file.name, data: new Uint8Array(await file.arrayBuffer()) });
      progress(file.size);
    } catch (error) {
      console.error(`${LOG}: ${file.name} could not be read`, error);
    }
  }

  if (total > PROGRESS_BYTES) {
    status(null);
  }
}

/** How many files are queued (dropped, picked) and not forgotten yet. */
export function fileCount() {
  return state.files.length;
}

/** The name of a file read for the server. */
export function fileName(index) {
  return state.files[index]?.name ?? '';
}

/** The bytes of a file read for the server (forgotten once taken). */
export function fileData(index) {
  const f = state.files[index];
  const data = f ? f.data : new Uint8Array(0);
  if (f) {
    f.data = null;
  }

  return data;
}

/** The server has the files: they are forgotten once all were sent. */
export function filesDone() {
  if (state.files.every((f) => f.data === null)) {
    state.files = [];
  }
}

/**
 * The browser's file chooser (OpenFileDialog). Queues FILESPICKED with the files (read into memory) or a count of -1
 * when the chooser was cancelled. Needs the user activation of the click that opened the dialog (a few seconds).
 */
export function pickFiles(request, accept, multiple) {
  const input = document.createElement('input');
  input.type = 'file';
  input.multiple = !!multiple;
  if (accept) {
    input.accept = accept;
  }

  input.style.display = 'none';
  document.body.appendChild(input);
  let answered = false;
  const answer = async (files) => {
    if (answered) {
      return;
    }

    answered = true;
    input.remove();
    if (!files || tooLarge(files)) {
      push(EV.FILESPICKED, request, 0, -1);
      return;
    }

    const first = state.files.length;
    await readFiles(files);
    push(EV.FILESPICKED, request, first, state.files.length - first);
    focusInput();
  };
  input.addEventListener('change', () => answer(input.files && input.files.length ? Array.from(input.files) : null));
  input.addEventListener('cancel', () => answer(null));
  input.click();
}

/** Saves bytes as a download (SaveFileDialog). */
export function download(name, data, type) {
  const url = URL.createObjectURL(new Blob([data.slice()], { type: type || 'application/octet-stream' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30000);
}

export function openUri(uri) {
  window.open(uri, '_blank', 'noopener');
}

// The system sounds (Win32's MessageBeep types: 0 beep, 0x10 hand, 0x20 question, 0x30 exclamation, 0x40 asterisk),
// as short tones, the same as the browser backend's (WpfNt.Platform.Browser wpf-nt.js): the page has no access to the
// system's sound scheme. Browsers start an AudioContext only after a user gesture; a beep usually answers a key press,
// and before any gesture it is silent. Returns whether it played.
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
