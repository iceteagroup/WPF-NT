// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The display client of the remote backend (WpfNt.Platform.Remote, docs/REMOTE.md): the application runs on the
// server; this page shows it, with wpf-nt.js (the windows, the input), over a WebSocket.
//
// - Calls: the server sends {"c": function, "a": arguments}, a call of wpf-nt.js (createWindow, setBounds,
//   setCursor, setTextInput...).
// - Pixels: binary frames of 64x64 tiles (a color, the tile XOR-ed with what the window shows, or the tile) and of
//   rows that moved (a scroll: a copy of rows the window shows), deflated; applied to a copy of each window's pixels,
//   then to its canvas. Every frame is acknowledged: the server sends the next ones only then, so a slow link gets
//   fewer frames instead of a queue.
// - Input: the events wpf-nt.js queues (the numbers RemotePlatform reads) are sent as they come.
// - Local scrolling: the wheel and a finger move a scroll viewer's pixels here at once, the frames carry the scroll
//   regions and the input the server applied, and the page runs the fling after a lift (docs/REMOTE.md).
// - The connection: the session survives a lost connection; this page connects again and gets everything back.
// - The key: every message to the server is signed with this tab's key (remote-key.js), which the session is bound
//   to; a page without it cannot use the session.

import * as wf from './wpf-nt.js';
import { ClientKey, policy } from './remote-key.js';

const OP_SOLID = 1;
const OP_XOR = 2;
const OP_COPY = 3;
const OP_RAW = 4;
// With OP_RAW and OP_XOR: the pixels are a palette (a count less one, then that many RGBA colors) and an index per pixel.
const OP_INDEXED = 0x80;
// The scroll regions of the window as of the frame's pixels (RemoteFrames.OpRegions): local scrolling.
const OP_REGIONS = 5;
// A local scroll the server's frames never acknowledged (it did not repaint) is forgotten after four times the time the
// server takes to acknowledge one (measured), within these bounds.
const STALE_MIN_MS = 500;
const STALE_MAX_MS = 4000;
// Uploads larger than this show their progress in the status line.
const PROGRESS_BYTES = 1 << 20;
// The broker's routing id of this tab's session (not a credential: the key is), and the id of this tab's key.
const SESSION_KEY = 'wpf-nt-session';
const KEY_ID = 'wpf-nt-key';
const CLOSE_REFUSED = 4401;
const CLOSE_REPLACED = 4403;
const CLOSE_ENDED = 4404;

const params = new URLSearchParams(location.search);
const token = params.get('token');
const images = new Map();   // window id -> { width, height, data: Uint8ClampedArray, image: ImageData }
const clientKey = new ClientKey(KEY_ID);
let socket = null;
let ended = false;
let opened = false;
let leaving = false;
let retries = 0;
let brokered = false;   // served by wpf-nt serve (it sent __session)
let keyAccepted = false;   // the server took this key (it sent the page's state)
let leaveText = null;   // the leave, signed ahead of time for this connection
let sentFiles = 0;
let flushScheduled = false;
let frames = Promise.resolve();
let statusBox = null;
let statusKind = '';   // what the status line shows: connection, upload, notice
let noticeTimer = 0;

// The calls the server may make (the functions of wpf-nt.js that the browser backend calls without a result),
// some adapted: bytes arrive as base64, and a few need the remote client's own state.
const calls = {
  // Browser.EvalAsync: the script's value as JSON, or why it failed, in a signed "eval" message.
  evalScript: (id, script) => {
    wf.evalScript(script).then(
      (value) => send(socket, { t: 'eval', id, ok: true, v: value }),
      (error) => send(socket, { t: 'eval', id, ok: false, e: String(error?.message ?? error) }));
  },
  storageSet: wf.storageSet,
  createWindow: wf.createWindow,
  destroyWindow: (id) => {
    images.delete(id);
    regions.delete(id);
    wf.destroyWindow(id);
  },
  setBounds: (id, x, y, width, height, surfaceWidth, surfaceHeight) => {
    wf.setBounds(id, x, y, width, height, surfaceWidth, surfaceHeight);
    // A new size clears the page's copy of the window; the server clears its copy of it too and sends the window again,
    // in frames that come after this call. Cleared in the order of the messages, after the frames that came before
    // (they wait for their inflate): one of them applied to the new copy would be differences from another picture.
    frames = frames.then(() => {
      const image = images.get(id);
      if (wf.surface(id) && (!image || image.width !== surfaceWidth || image.height !== surfaceHeight)) {
        const data = new Uint8ClampedArray(surfaceWidth * surfaceHeight * 4);
        images.set(id, { width: surfaceWidth, height: surfaceHeight, data, image: new ImageData(data, surfaceWidth, surfaceHeight) });
      }
    }).catch((error) => console.error('WPF NT: setBounds failed', error));
  },
  setDecorated: wf.setDecorated,
  setVisible: wf.setVisible,
  setOpacity: wf.setOpacity,
  setZOrder: wf.setZOrder,
  setTitle: wf.setTitle,
  setPageIcon: (data, width, height) => wf.setPageIcon(fromBase64(data), width, height),
  setCursor: wf.setCursor,
  setCapture: wf.setCapture,
  setTextInput: wf.setTextInput,
  resetTextInput: wf.resetTextInput,
  setTouchTarget: wf.setTouchTarget,
  setTextAreas: wf.setTextAreas,
  setKeyboard: wf.setKeyboard,
  setTextMirror: wf.setTextMirror,
  clipboardWriteText: wf.clipboardWriteText,
  clipboardRefresh: wf.clipboardRefresh,
  setDropEffect: wf.setDropEffect,
  openUri: (uri) => {
    // Only web pages, mail, phone numbers, text messages and places: the server never opens anything else in this browser.
    if (/^(https?:|mailto:|tel:|sms:|geo:)/i.test(uri)) {
      wf.openUri(uri);
    }
  },
  playSystemSound: wf.playSystemSound,
  // Web views (WebView): iframes in the window's element.
  webviewCreate: wf.webviewCreate,
  webviewDestroy: wf.webviewDestroy,
  webviewBounds: wf.webviewBounds,
  webviewVisible: wf.webviewVisible,
  webviewFocus: wf.webviewFocus,
  webviewNavigate: wf.webviewNavigate,
  webviewHtml: wf.webviewHtml,
  webviewStop: wf.webviewStop,
  webviewEval: wf.webviewEval,
  webviewScripts: wf.webviewScripts,
  webviewPost: wf.webviewPost,
  pickFiles: (request, accept, multiple) => {
    if (navigator.userActivation && !navigator.userActivation.isActive) {
      // The click that opened the dialog reached the server too late for the browser to count it: ask for one more.
      askForClick('Choose a file to upload', () => wf.pickFiles(request, accept, multiple), () => wf.pickFiles(request, accept, multiple));
      return;
    }

    wf.pickFiles(request, accept, multiple);
  },
  setUploadLimit: wf.setUploadLimit,
  notice: (text) => pageStatus(text, true),
  download: (name, data, type) => wf.download(name, fromBase64(data), type),
  filesDone: () => {
    wf.filesDone();
    if (wf.fileCount() === 0) {
      sentFiles = 0;
    }
  },
  endApplication: (text, exitUrl) => {
    ended = true;
    sessionStorage.removeItem(SESSION_KEY);
    clientKey.forget();
    hideStatus();
    wf.endApplication(text || 'The application has ended. You can close this tab.', exitUrl);
    socket?.close();
  },
  // The broker (wpf-nt serve): the key that resumes this session after a lost connection or a reload.
  __session: (key) => {
    brokered = true;
    sessionStorage.setItem(SESSION_KEY, key);
  },
};

function fromBase64(text) {
  const binary = atob(text || '');
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i);
  }

  return bytes;
}

function toBase64(bytes) {
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
  }

  return btoa(binary);
}

// ---------------------------------------------------------------------------------------------------------------------
// The connection
// ---------------------------------------------------------------------------------------------------------------------

function address() {
  const query = new URLSearchParams();
  if (token) {
    query.set('token', token);
  }

  const session = sessionStorage.getItem(SESSION_KEY);
  if (session) {
    query.set('session', session);
  }

  const text = query.toString();
  return `${location.protocol === 'https:' ? 'wss:' : 'ws:'}//${location.host}${location.pathname.replace(/[^/]*$/, '')}ws${text ? `?${text}` : ''}`;
}

// The browser's languages, time zone and hour cycle: the application's culture and time zone when it starts.
function locale() {
  const result = { languages: Array.from(navigator.languages || [navigator.language]).filter(Boolean) };
  try {
    result.timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    result.hourCycle = new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).resolvedOptions().hourCycle;
  } catch {
    // No Intl: the languages only.
  }

  return result;
}

// Opens this tab's key, or makes one (a new key: a new session), then connects. Without Web Crypto (not HTTPS) the
// page connects only when its server does not require keys.
async function start() {
  let created = false;
  try {
    created = await clientKey.open();
  } catch (error) {
    console.error('WPF NT: no key', error);
  }

  if (!clientKey.active && policy() === 'required') {
    endPage('This application needs a secure connection (HTTPS).');
    return;
  }

  if (created) {
    sessionStorage.removeItem(SESSION_KEY);
  }

  connect();
}

function connect() {
  showStatus(opened ? 'Reconnecting…' : 'Connecting…');
  const ws = new WebSocket(address());
  ws.binaryType = 'arraybuffer';
  socket = ws;
  ws.onopen = () => {
    retries = 0;
    opened = true;
    hideStatus();
    // The server sends its whole state again: the windows of the previous connection go (some may be gone since), or
    // they would be there twice.
    for (const id of wf.windowIds()) {
      calls.destroyWindow(id);
    }

    // The page's browser (Browser.Info) and the application's localStorage (Browser.Storage: the server keeps a copy;
    // at most 48 KB, so that the hello stays within serve's 64 KB).
    const hello = { t: 'hello', v: 1, screen: wf.screenInfo(), locale: locale(), browser: wf.browserInfo(), storage: wf.storageSnapshot(48 * 1024) };
    if (clientKey.active) {
      hello.key = clientKey.jwk;
      hello.sid = clientKey.sid;
    }

    send(ws, hello);
    // The page that unloads cannot wait for a signature: its leave is signed now.
    leaveText = null;
    const leave = JSON.stringify({ t: 'leave' });
    if (clientKey.active) {
      clientKey.presign(leave).then((text) => {
        if (socket === ws) {
          leaveText = text;
        }
      }, (error) => console.error('WPF NT: the leave could not be signed', error));
    } else {
      leaveText = leave;
    }

    flush();
  };
  ws.onmessage = (e) => {
    if (typeof e.data === 'string') {
      const message = JSON.parse(e.data);
      if (message.c !== '__session') {
        keyAccepted = true;
      }

      run(message);
    } else {
      const data = e.data;
      frames = frames.then(() => applyFrame(data, ws)).catch((error) => console.error('WPF NT: a frame failed', error));
    }
  };
  ws.onclose = (e) => {
    if (socket !== ws || ended || leaving) {
      return;
    }

    socket = null;
    if (e.code === CLOSE_REFUSED) {
      // The application refused this page's key (another browser has the session, or the key is not the session's):
      // under wpf-nt serve this tab starts a session of its own; an application that serves itself has only the one.
      const again = brokered && keyAccepted;
      sessionStorage.removeItem(SESSION_KEY);
      keyAccepted = false;
      clientKey.forget().then(() => {
        if (again) {
          start();
        } else {
          endPage(e.reason || 'This application is open in another browser.');
        }
      });
      return;
    }

    if (e.code === CLOSE_REPLACED || e.code === CLOSE_ENDED) {
      // Another window took the session over (it has the key: a duplicated tab), or the session is unknown or ended.
      sessionStorage.removeItem(SESSION_KEY);
      if (e.code === CLOSE_ENDED) {
        clientKey.forget();
      } else {
        sessionStorage.removeItem(KEY_ID);
      }

      endPage(e.reason || 'The session has ended.');
      return;
    }

    const delay = Math.min(10000, 500 * 2 ** retries++);
    showStatus(e.reason ? `${e.reason} Reconnecting…` : 'The connection was lost. Reconnecting…');
    setTimeout(connect, delay);
  };
}

// The end: the page says why, and does not connect again.
function endPage(text) {
  ended = true;
  hideStatus();
  wf.endApplication(text, '');
}

/**
 * Sends a message (signed, when the page has a key) on a socket, if it is still this page's open socket by then.
 * Resolves when it is handed to the socket. The messages go out in the order of the calls.
 */
function send(ws, message) {
  const json = JSON.stringify(message);
  const deliver = (text) => {
    if (socket === ws && ws.readyState === WebSocket.OPEN && !leaving) {
      ws.send(text);
      return true;
    }

    return false;
  };
  if (!clientKey.active) {
    return Promise.resolve(deliver(json));
  }

  return clientKey.sign(json).then(deliver, (error) => {
    console.error('WPF NT: a message could not be signed', error);
    return false;
  });
}

function run(message) {
  const fn = calls[message.c];
  if (!fn) {
    console.warn(`WPF NT: unknown call ${message.c}`);
    return;
  }

  try {
    fn(...(message.a ?? []));
  } catch (error) {
    console.error(`WPF NT: ${message.c} failed`, error);
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Frames
// ---------------------------------------------------------------------------------------------------------------------

async function inflate(bytes) {
  const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream('deflate-raw'));
  return new Uint8Array(await new Response(stream).arrayBuffer());
}

/** Applies a frame that came on connection ws (acknowledged there: a frame of a connection that is gone is not). */
async function applyFrame(buffer, ws) {
  if (ws !== socket) {
    // The server sends everything again to the connection that replaced it.
    return;
  }

  const view = new DataView(buffer);
  const sequence = view.getUint32(0, true);
  const id = view.getUint32(4, true);
  const width = view.getUint16(8, true);
  const height = view.getUint16(10, true);
  const ops = await inflate(new Uint8Array(buffer, 12));
  const image = images.get(id);
  const target = wf.surface(id);

  // A frame for a size the window no longer has (it was resized meanwhile) is dropped: the server sends it again.
  if (image && target && image.width === width && image.height === height) {
    const data = image.data;
    const ov = new DataView(ops.buffer, ops.byteOffset, ops.byteLength);
    let p = 0;
    while (p < ops.length) {
      const op = ops[p];
      if (op === OP_REGIONS) {
        p = readRegions(id, ops, ov, p);
        continue;
      }

      const x = ov.getUint16(p + 1, true);
      const y = ov.getUint16(p + 3, true);
      const w = ov.getUint16(p + 5, true);
      const h = ov.getUint16(p + 7, true);
      p += 9;
      if (op === OP_COPY) {
        // Rows that moved (a scroll): copied within the picture the client has, as the server did to its copy of it.
        const from = ov.getUint16(p, true);
        p += 2;
        const stride = width * 4;
        for (let i = 0; i < h; i++) {
          const row = from > y ? i : h - 1 - i;
          const source = (from + row) * stride + x * 4;
          data.copyWithin((y + row) * stride + x * 4, source, source + w * 4);
        }
      } else if (op === OP_SOLID) {
        const r = ops[p];
        const g = ops[p + 1];
        const b = ops[p + 2];
        const a = ops[p + 3];
        for (let row = 0; row < h; row++) {
          let o = ((y + row) * width + x) * 4;
          for (let i = 0; i < w; i++, o += 4) {
            data[o] = r;
            data[o + 1] = g;
            data[o + 2] = b;
            data[o + 3] = a;
          }
        }

        p += 4;
      } else if ((op & 0x7f) === OP_RAW || (op & 0x7f) === OP_XOR) {
        // The tile's RGBA pixels: as they come, or expanded from the palette (OP_INDEXED).
        let pixels = ops;
        let q = p;
        if (op & OP_INDEXED) {
          const count = ops[p] + 1;
          const palette = new Uint32Array(ops.slice(p + 1, p + 1 + count * 4).buffer);
          const indices = ops.subarray(p + 1 + count * 4, p + 1 + count * 4 + w * h);
          const expanded = new Uint32Array(w * h);
          for (let i = 0; i < expanded.length; i++) {
            expanded[i] = palette[indices[i]];
          }

          pixels = new Uint8Array(expanded.buffer);
          q = 0;
          p += 1 + count * 4 + w * h;
        } else {
          p += w * h * 4;
        }

        for (let row = 0; row < h; row++) {
          let o = ((y + row) * width + x) * 4;
          if ((op & 0x7f) === OP_RAW) {
            data.set(pixels.subarray(q, q + w * 4), o);
            q += w * 4;
          } else {
            const end = o + w * 4;
            for (; o < end; o++, q++) {
              data[o] ^= pixels[q];
            }
          }
        }
      } else {
        break;
      }

      target.context.putImageData(image.image, 0, 0, x, y, w, h);
    }

    // The regions scrolled ahead of the server are drawn as the page shows them, over what the frame put there.
    drawRegions(id);
  }

  if (ws === socket && ws.readyState === WebSocket.OPEN) {
    send(ws, { t: 'ack', s: sequence });
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Local scrolling (docs/REMOTE.md, "Local scrolling")
// ---------------------------------------------------------------------------------------------------------------------
//
// The wheel or a finger over a scroll viewer moves its pixels here at once, before the server answers; the server's
// frames then bring the rows that came in. The window's own pixels (images) stay what the server sent, so its frames
// apply as before: the region is only drawn shifted on the canvas, by the distance between the position shown and the
// one in the frame.
//
// Reconciliation, as in networked games: each local scroll is kept with the sequence number of the input event it
// predicts (touch, wheel and fling events carry one); a frame says which input the server has applied as of its pixels
// (RemotePlatform.AppliedInput), and the target is the frame's position plus the local scrolls it does not show yet.
// So the target is never more than the input in flight away from the server, whatever the server did with it (scrolled
// another element, nothing, more than predicted): a wrong guess lasts one round trip.

const regions = new Map();   // window id -> Map(region id -> region), in the server's order (outer before inner)
let regionAnimation = 0;
let ackMs = 300;   // the time from an input event to the frame that applied it (a moving average)
let lastWheel = null;   // the region the last wheel event scrolled, and when: the wheel transaction

const staleMs = () => Math.min(STALE_MAX_MS, Math.max(STALE_MIN_MS, 4 * ackMs));

/** Reads an OP_REGIONS operation of a frame for window id at p: the window's regions now. Returns the next operation. */
function readRegions(id, ops, ov, p) {
  const count = ov.getUint16(p + 1, true);
  const applied = ov.getUint32(p + 3, true);
  let q = p + 7;
  const previous = regions.get(id) ?? new Map();
  const next = new Map();
  const now = performance.now();
  for (let i = 0; i < count; i++) {
    const r = {
      id: ov.getUint32(q, true),
      x: ov.getUint16(q + 4, true), y: ov.getUint16(q + 6, true), w: ov.getUint16(q + 8, true), h: ov.getUint16(q + 10, true),
      posX: ov.getInt32(q + 12, true), posY: ov.getInt32(q + 16, true),
      maxX: ov.getInt32(q + 20, true), maxY: ov.getInt32(q + 24, true),
      flags: ops[q + 28], wheel: ov.getFloat32(q + 29, true), deceleration: ov.getFloat32(q + 33, true), opaque: [],
    };
    const n = ov.getUint16(q + 37, true);
    q += 39;
    for (let k = 0; k < n; k++, q += 8) {
      r.opaque.push([ov.getUint16(q, true), ov.getUint16(q + 2, true), ov.getUint16(q + 4, true), ov.getUint16(q + 6, true)]);
    }

    const old = previous.get(r.id);
    r.pending = [];
    for (const step of old?.pending ?? []) {
      if (step.seq > applied) {
        r.pending.push(step);
      } else if (!step.measured) {
        ackMs = ackMs * 0.8 + (now - step.time) * 0.2;
      }
    }

    r.showX = old ? old.showX : r.posX;
    r.showY = old ? old.showY : r.posY;
    r.drawn = old ? old.drawn : false;
    reconcile(r);
    next.set(r.id, r);
  }

  regions.set(id, next);
  animateRegions();
  return q;
}

/** The target: the server's position plus the local scrolls it does not show yet, within the region. */
function reconcile(r) {
  let x = r.posX;
  let y = r.posY;
  for (const step of r.pending) {
    x += step.x;
    y += step.y;
  }

  r.targetX = Math.min(Math.max(x, 0), r.maxX);
  r.targetY = Math.min(Math.max(y, 0), r.maxY);
}

const inside = (x, y, rx, ry, rw, rh) => x >= rx && y >= ry && x < rx + rw && y < ry + rh;

/** The regions of window id at a point of its surface (device pixels), innermost first, and whether a point is opaque in r. */
function regionsAt(id, x, y) {
  const map = regions.get(id);
  return map ? [...map.values()].filter((r) => inside(x, y, r.x, r.y, r.w, r.h)).reverse() : [];
}

const opaqueAt = (r, x, y) => r.opaque.some(([ox, oy, ow, oh]) => inside(x, y, ox, oy, ow, oh));

/** Moves region r's target by delta device pixels on an axis ('X', 'Y') as input event seq; false at its end. */
function move(r, axis, delta, seq, direct) {
  const current = r['target' + axis];
  const target = Math.min(Math.max(current + delta, 0), r['max' + axis]);
  if (target === current) {
    return false;
  }

  r.pending.push({ seq, time: performance.now(), x: axis === 'X' ? target - current : 0, y: axis === 'Y' ? target - current : 0 });
  reconcile(r);
  if (direct) {
    r['show' + axis] = r['target' + axis];
  }

  return true;
}

/**
 * A wheel event at (x, y) CSS pixels of the page, notches as sent (positive: up), as input event seq: the region the
 * server will scroll moves its target by WPF's wheel step (one per event, whatever its size, vertically), smoothly.
 * The region: the one the last wheel events scrolled while the wheel keeps turning (WPF NT's wheel transaction), else
 * the innermost one at the point that can still scroll that way (scroll chaining); nothing where an element takes the
 * wheel itself (a list, a text box...).
 */
function onWheel(x, y, notches, seq, time) {
  const units = Math.round(notches * 120);
  const at = wf.windowPoint(x, y);
  if (units === 0 || !at) {
    return;
  }

  const down = units < 0;
  const candidates = regionsAt(at.id, at.x, at.y);
  const canWheel = (r) => r.wheel > 0 && (down ? r.targetY < r.maxY : r.targetY > 0);
  let region = null;
  if (lastWheel && lastWheel.window === at.id && time - lastWheel.time < WHEEL_TRANSACTION_MS) {
    region = candidates.find((r) => r.id === lastWheel.region && canWheel(r)) ?? null;
  }

  for (let i = 0; !region && i < candidates.length; i++) {
    const r = candidates[i];
    if (opaqueAt(r, at.x, at.y)) {
      return;   // the server alone knows
    }

    if (canWheel(r)) {
      region = r;
    } else if (r.wheel > 0 && !(r.flags & CHAINS_Y)) {
      return;   // at its end, and the wheel does not go beyond it
    }
  }

  if (region && move(region, 'Y', down ? region.wheel : -region.wheel, seq, false)) {
    lastWheel = { window: at.id, region: region.id, time };
    animateRegions();
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Under a finger: the server's rules (RemoteTouchInput.cs, TouchPress, ScrollChain), so the page pans as the server will;
// after the lift the page runs the fling (TouchFling) and the server applies its steps.
// ---------------------------------------------------------------------------------------------------------------------

const TOUCH_SLOP = 8;         // CSS pixels (the sum of both axes) a finger moves before a press becomes a pan
const LONG_PRESS_MS = 450;    // a finger held still this long, then moved, is a mouse drag (no pan)
const VELOCITY_WINDOW = 100;  // TouchPress: the release velocity is measured over about this many ms of moves
const MAX_REST_MS = 100;      // a finger that rested longer before the lift does not fling
const MIN_FLING_SPEED = 0.3;  // CSS pixels per ms (both axes added)
const DEFAULT_DECELERATION = 0.001;   // WPF's PanningDeceleration (logical units per square ms)
const WHEEL_TRANSACTION_MS = 400;
const AXIS_X = 1, AXIS_Y = 2, CHAINS_X = 4, CHAINS_Y = 8;

const fingers = new Set();   // the pointers down now
let gesture = null;   // the primary finger's gesture
let fling = null;     // the fling after it

function onTouch(kind, pointer, x, y, time, seq, primary) {
  if (kind === 'down') {
    fingers.add(pointer);
    if (fingers.size > 1) {
      // Several fingers: the server pans with one finger only.
      if (gesture) {
        gesture.mode = 'none';
      }

      return;
    }

    // The server ends its fling when a finger goes down: so does the page (the steps it predicted and the server did not
    // apply are dropped when the frames say what it applied).
    fling = null;
    const at = wf.windowPoint(x, y);
    gesture = at && primary ? {
      pointer, window: at.id, sx: at.x, sy: at.y, scale: at.scale, x0: x, y0: y, down: time, mode: 'pending',
      railX: false, railY: false, lastX: x, lastY: y, exactX: 0, exactY: 0, sentX: 0, sentY: 0,
      latchX: undefined, latchY: undefined, taken: true, samples: [[time, x, y]], lastMove: time,
    } : null;
    return;
  }

  if (kind === 'up' || kind === 'cancel') {
    fingers.delete(pointer);
  }

  const g = gesture;
  if (!g || g.pointer !== pointer) {
    return;
  }

  if (kind === 'move') {
    addSample(g, time, x, y);
    if (g.mode === 'pending' && Math.abs(x - g.x0) + Math.abs(y - g.y0) > TOUCH_SLOP) {
      if (time - g.down >= LONG_PRESS_MS) {
        g.mode = 'none';   // held still, then moved: a drag with the button down
      } else {
        // The pan starts from where the finger is now (the slop is not scrolled); a clear first direction locks it to
        // that axis (ScrollChain.SetRails).
        g.mode = 'pan';
        const dx = x - g.x0;
        const dy = y - g.y0;
        g.railY = Math.abs(dy) >= 2 * Math.abs(dx) && dy !== 0;
        g.railX = !g.railY && Math.abs(dx) >= 2 * Math.abs(dy) && dx !== 0;
        g.lastX = x;
        g.lastY = y;
        return;
      }
    }

    if (g.mode === 'pan' && fingers.size <= 1) {
      g.taken = pan(g, x - g.lastX, y - g.lastY, seq);
    }

    g.lastX = x;
    g.lastY = y;
    return;
  }

  gesture = null;
  if (g.mode === 'pan' && kind === 'up' && g.taken !== false && fingers.size === 0) {
    // The page runs the fling (TouchFling, from the velocity of TouchPress) and sends each animation frame's step to the
    // server (FLING events), which applies it to what the finger panned: one curve, so the frames that come back show
    // what the page predicted. Content pulled past its end springs back on the server (the last move was not taken: no
    // fling). Where the server alone knows (no region, a list or a grid that scrolls itself) the page still runs it,
    // predicting nothing: the server's frames show it.
    const v = releaseVelocity(g, time, x, y);
    if (v) {
      const latched = g.latchY ?? g.latchX;
      const region = latched && latched !== 'unknown' ? regions.get(g.window)?.get(latched) : null;
      fling = { g, curve: touchFling(v[0], v[1], region?.deceleration || DEFAULT_DECELERATION), start: time, last: 0 };
      requestAnimationFrame(stepFling);
    }
  }
}

function addSample(g, time, x, y) {
  g.samples.push([time, x, y]);
  g.lastMove = time;
  while (g.samples.length > 2 && time - g.samples[0][0] > VELOCITY_WINDOW) {
    g.samples.shift();
  }
}

/** TouchPress.TryGetFlingVelocity: CSS pixels per ms over the last moves, or null (no fling). */
function releaseVelocity(g, time, x, y) {
  if (g.samples.length < 2 || time - g.lastMove > MAX_REST_MS) {
    return null;
  }

  const [t0, x0, y0] = g.samples[0];
  const ms = Math.max(1, time - t0);
  const vx = (x - x0) / ms;
  const vy = (y - y0) / ms;
  return Math.abs(vx) + Math.abs(vy) < MIN_FLING_SPEED ? null : [vx, vy];
}

/** TouchFling: the release velocity slows down at a constant deceleration along its direction (WPF's inertia). */
function touchFling(vx, vy, deceleration) {
  const speed = Math.hypot(vx, vy);
  const duration = speed / deceleration;
  return {
    duration,
    distance: (t) => {
      t = Math.min(Math.max(t, 0), duration);
      return speed * t - 0.5 * deceleration * t * t;
    },
    dirX: vx / speed,
    dirY: vy / speed,
  };
}

/** A frame of the fling: what the curve moved since the last frame, sent to the server and predicted. */
function stepFling(now) {
  const f = fling;
  if (!f) {
    return;
  }

  const elapsed = now - f.start;
  const distance = f.curve.distance(elapsed);
  const step = distance - f.last;
  f.last = distance;
  if (step !== 0) {
    // The server applies this very step (it runs no fling of its own), so its frames show what the page predicted.
    const dx = step * f.curve.dirX;
    const dy = step * f.curve.dirY;
    const seq = wf.pushFling(f.g.pointer, dx, dy);
    if (pan(f.g, dx, dy, seq) === false) {
      fling = null;   // the end: the server bounces the content (TouchOverscroll)
      return;
    }
  }

  if (elapsed < f.curve.duration) {
    requestAnimationFrame(stepFling);
  } else {
    fling = null;
  }
}

/**
 * The finger (or the fling) moved by (dx, dy) CSS pixels, as input event seq: the content follows by whole device
 * pixels, the rest kept (ScrollChain moves pixel offsets by whole device pixels). Returns true when a region took it,
 * false when every region there is at its end that way (the server pulls or bounces the content), null when the server
 * alone knows.
 */
function pan(g, dx, dy, seq) {
  let taken = false;
  let unknown = false;
  let atEnd = false;
  for (const [axis, delta] of [['X', dx], ['Y', dy]]) {
    if (delta === 0 || (axis === 'X' ? g.railY : g.railX)) {
      continue;
    }

    // The content moves against the finger's direction of travel in offsets: a finger moving up scrolls down.
    g['exact' + axis] -= delta * g.scale;
    const pixels = Math.round(g['exact' + axis]) - g['sent' + axis];
    if (pixels === 0) {
      taken = true;
      continue;
    }

    const result = panAxis(g, axis, pixels, seq);
    if (result === null) {
      unknown = true;
    } else if (result) {
      taken = true;
    } else {
      atEnd = true;
    }

    g['sent' + axis] += pixels;
  }

  if (taken) {
    drawRegions(g.window);
  }

  return taken ? true : unknown || !atEnd ? null : false;
}

/**
 * One axis of a pan (ScrollChain, latched as in browsers): the gesture stays with the region it latched to on that
 * axis, to its end; until then, the innermost region at the point where the finger went down that can scroll that way
 * takes it. Nothing is predicted where an element there scrolls itself (unknown: null).
 */
function panAxis(g, axis, pixels, seq) {
  const latchKey = 'latch' + axis;
  const flag = axis === 'X' ? AXIS_X : AXIS_Y;
  const chains = axis === 'X' ? CHAINS_X : CHAINS_Y;
  const map = regions.get(g.window);
  if (g[latchKey] === 'unknown') {
    return null;
  }

  if (g[latchKey] !== undefined) {
    const r = map?.get(g[latchKey]);
    return r ? move(r, axis, pixels, seq, true) : null;
  }

  for (const r of regionsAt(g.window, g.sx, g.sy)) {
    if (opaqueAt(r, g.sx, g.sy)) {
      g[latchKey] = 'unknown';
      return null;
    }

    if (!(r.flags & flag)) {
      continue;
    }

    if (move(r, axis, pixels, seq, true)) {
      g[latchKey] = r.id;
      return true;
    }

    if (!(r.flags & chains)) {
      return false;   // at its end, and the pan does not go beyond it
    }
  }

  return map && map.size > 0 && regionsAt(g.window, g.sx, g.sy).length > 0 ? false : null;
}

/**
 * Moves the positions shown towards the targets, one step per animation frame, while one is not there; forgets the
 * local scrolls no frame acknowledged in time (the server did not repaint: nothing scrolled).
 */
function animateRegions() {
  if (regionAnimation) {
    return;
  }

  regionAnimation = requestAnimationFrame(function step() {
    regionAnimation = 0;
    const now = performance.now();
    let moving = false;
    for (const [id, map] of regions) {
      let changed = false;
      for (const r of map.values()) {
        if (r.pending.length && now - r.pending[0].time > staleMs()) {
          r.pending = r.pending.filter((s) => now - s.time <= staleMs());
          reconcile(r);
        }

        for (const axis of ['X', 'Y']) {
          const target = r['target' + axis];
          const show = r['show' + axis];
          if (show !== target) {
            // Most of the way each frame: a wheel step is shown in about 100 ms, as a browser scrolls.
            const next = show + (target - show) * 0.35;
            r['show' + axis] = Math.abs(target - next) < 0.5 ? target : next;
            changed = true;
          }
        }

        moving ||= r.pending.length > 0 || r.showX !== r.targetX || r.showY !== r.targetY;
      }

      if (changed) {
        drawRegions(id);
      }
    }

    if (moving) {
      animateRegions();
    }
  });
}

/**
 * Draws window id's regions as shown: the server's pixels moved by the distance between shown and sent positions (at
 * most the region), the part the server has not sent yet filled with the color of the edge the content left. The
 * distance is never more than the input in flight (reconcile), so the gap is what one round trip uncovers.
 */
function drawRegions(id) {
  const map = regions.get(id);
  const image = images.get(id);
  const target = wf.surface(id);
  if (!map || !image || !target || image.width !== target.canvas.width || image.height !== target.canvas.height) {
    return;
  }

  const context = target.context;
  for (const r of map.values()) {
    if (r.x + r.w > image.width || r.y + r.h > image.height) {
      continue;
    }

    const ox = Math.max(-r.w, Math.min(r.w, Math.round(r.showX - r.posX)));
    const oy = Math.max(-r.h, Math.min(r.h, Math.round(r.showY - r.posY)));
    if (ox === 0 && oy === 0) {
      if (r.drawn) {
        // Back to what the server sent.
        context.putImageData(image.image, 0, 0, r.x, r.y, r.w, r.h);
        r.drawn = false;
      }

      continue;
    }

    // Where the content left: the color along the edge it left from.
    context.fillStyle = edgeColor(image, r, ox, oy);
    if (oy > 0) {
      context.fillRect(r.x, r.y + r.h - oy, r.w, oy);
    } else if (oy < 0) {
      context.fillRect(r.x, r.y, r.w, -oy);
    }

    if (ox > 0) {
      context.fillRect(r.x + r.w - ox, r.y, ox, r.h);
    } else if (ox < 0) {
      context.fillRect(r.x, r.y, -ox, r.h);
    }

    const w = r.w - Math.abs(ox);
    const h = r.h - Math.abs(oy);
    if (w > 0 && h > 0) {
      context.putImageData(image.image, -ox, -oy, r.x + Math.max(0, ox), r.y + Math.max(0, oy), w, h);
    }

    r.drawn = true;
  }
}

/** The most common color along the edge of region r that moved content leaves (the bottom when it moves up). */
function edgeColor(image, r, ox, oy) {
  const counts = new Map();
  const data = image.data;
  for (let i = 0; i < 16; i++) {
    const x = oy !== 0 ? r.x + Math.floor((i + 0.5) * r.w / 16) : (ox > 0 ? r.x + r.w - 1 : r.x);
    const y = oy !== 0 ? (oy > 0 ? r.y + r.h - 1 : r.y) : r.y + Math.floor((i + 0.5) * r.h / 16);
    const o = (y * image.width + x) * 4;
    const key = (data[o] << 16) | (data[o + 1] << 8) | data[o + 2];
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }

  const best = [...counts.entries()].sort((a, b) => b[1] - a[1])[0][0];
  return `rgb(${best >> 16},${(best >> 8) & 255},${best & 255})`;
}

wf.setWheelListener(onWheel);
wf.setTouchListener(onTouch);

// What the tests read (tests/remote/scroll.js): the regions and the gesture's state.
globalThis.__wpfntScroll = { regions, get ackMs() { return ackMs; }, get flinging() { return fling !== null; } };


// ---------------------------------------------------------------------------------------------------------------------
// Input
// ---------------------------------------------------------------------------------------------------------------------

function scheduleFlush() {
  if (!flushScheduled) {
    flushScheduled = true;
    setTimeout(flush, 0);
  }
}

function flush() {
  flushScheduled = false;
  const events = wf.takeEvents();
  const texts = wf.takeTexts();
  if (!socket || socket.readyState !== WebSocket.OPEN || ended) {
    return;
  }

  const message = { t: 'input', e: events, x: texts };
  let bytes = 0;
  const count = wf.fileCount();
  if (count > sentFiles) {
    message.f = [];
    for (let i = sentFiles; i < count; i++) {
      const data = wf.fileData(i) ?? new Uint8Array(0);
      bytes += data.length;
      message.f.push({ i, n: wf.fileName(i), d: toBase64(data) });
    }

    sentFiles = count;
  }

  if (events.length > 0 || message.f) {
    const ws = socket;
    send(ws, message).then((sent) => {
      if (sent && bytes > PROGRESS_BYTES) {
        watchUpload(ws, bytes, ws.bufferedAmount);
      }
    });
  }
}

// Large files: the status line shows how much is sent, until the socket has sent it all.
function watchUpload(ws, bytes, total) {
  const step = () => {
    if (socket !== ws || ws.readyState !== WebSocket.OPEN || ws.bufferedAmount === 0 || total <= 0) {
      hideStatus('upload');
      return;
    }

    showStatus(`Uploading ${wf.megabytes(bytes)}… ${Math.floor(100 - (ws.bufferedAmount * 100) / total)}%`, 'upload');
    setTimeout(step, 200);
  };
  step();
}

// ---------------------------------------------------------------------------------------------------------------------
// The status line and the click a file chooser needs
// ---------------------------------------------------------------------------------------------------------------------

function showStatus(text, kind = 'connection') {
  if (!statusBox) {
    statusBox = document.createElement('div');
    statusBox.id = 'wpf-nt-status';
    statusBox.setAttribute('role', 'status');
    statusBox.style.cssText = 'position:fixed;left:50%;top:12px;transform:translateX(-50%);z-index:2147483647;padding:6px 14px;'
      + 'border-radius:6px;background:rgba(32,32,32,.88);color:#fff;font:13px/1.4 system-ui,-apple-system,"Segoe UI",sans-serif;pointer-events:none';
    document.body.appendChild(statusBox);
  }

  statusBox.textContent = text;
  statusBox.style.display = 'block';
  statusKind = kind;
}

// Hides the status line (only if it shows that kind of text, when one is given).
function hideStatus(kind) {
  if (statusBox && (!kind || kind === statusKind)) {
    statusBox.style.display = 'none';
    statusKind = '';
  }
}

// The page script's status: files being read (null: done), or a notice (a refused upload) for a few seconds.
function pageStatus(text, notice = false) {
  if (text === null || text === undefined) {
    hideStatus('upload');
  } else if (notice) {
    showStatus(text, 'notice');
    clearTimeout(noticeTimer);
    noticeTimer = setTimeout(() => hideStatus('notice'), 6000);
  } else if (statusKind !== 'connection') {
    showStatus(text, 'upload');
  }
}

function askForClick(text, onClick, onCancel) {
  const box = document.createElement('div');
  box.style.cssText = 'position:fixed;inset:0;z-index:2147483647;display:flex;align-items:center;justify-content:center;background:rgba(0,0,0,.25)';
  const panel = document.createElement('div');
  panel.style.cssText = 'display:flex;gap:8px;padding:16px;border-radius:8px;background:Canvas;color:CanvasText;'
    + 'box-shadow:0 8px 32px rgba(0,0,0,.3);font:14px system-ui,-apple-system,"Segoe UI",sans-serif';
  const choose = document.createElement('button');
  choose.textContent = text;
  const cancel = document.createElement('button');
  cancel.textContent = 'Cancel';
  panel.append(choose, cancel);
  box.append(panel);
  document.body.append(box);
  choose.focus();
  choose.onclick = () => {
    box.remove();
    onClick();
  };
  cancel.onclick = () => {
    box.remove();
    // The chooser's own cancel: the dialog gets "no file".
    onCancel();
    queueMicrotask(() => document.querySelector('input[type=file]')?.dispatchEvent(new Event('cancel')));
  };
}


// ---------------------------------------------------------------------------------------------------------------------
// Leaving the page
// ---------------------------------------------------------------------------------------------------------------------

// While the application runs, the browser asks before the page goes (closing the tab, reloading, navigating away).
// Browsers do not tell a closed tab from a reload: when the page does go, the server is told, and the application ends
// unless this session comes back at once, as a reload does (the session's key is in sessionStorage).
window.addEventListener('beforeunload', (e) => {
  if (!ended && opened) {
    e.preventDefault();
    e.returnValue = '';
  }
});

window.addEventListener('pagehide', () => {
  if (!ended && socket && socket.readyState === WebSocket.OPEN && leaveText) {
    socket.send(leaveText);
  }

  leaving = true;
});

// A page restored from the back/forward cache: the session is still there unless it ended meanwhile.
window.addEventListener('pageshow', (e) => {
  if (e.persisted && leaving && !ended) {
    leaving = false;
    clientKey.renew().then(connect);
  }
});

wf.init();
wf.setListener(scheduleFlush);
wf.setStatusListener(pageStatus);
start();
