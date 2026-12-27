// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Local scrolling (docs/REMOTE.md, "Local scrolling"). This file is the same in WinForms-NT, WPF NT and MAUI NT: change
// it in all three. What differs between them (when a press becomes a pan, the release velocity, the curve of a fling) is
// in the rules each one's remote client gives it.
//
// The wheel or a finger over something that scrolls (a panel, a page, a list, a grid) moves its pixels here at once,
// before the server answers; the server's frames then bring the rows that came in. The window's own pixels (images) stay
// what the server sent, so its frames apply as before: a region is only drawn shifted on the canvas, by the distance
// between the position shown and the one in the frame, and the strip the server has not sent yet has the
// region's color, then shimmers when it is late.
//
// Reconciliation, as in networked games: each local scroll is kept with the sequence number of the input event it
// predicts; a frame says which input the server has applied as of its pixels, and the target is the frame's position plus
// the local scrolls it does not show yet. So the target is never more than the input in flight away from the server,
// whatever the server did with it (scrolled another control, nothing, more than predicted): a wrong guess lasts one
// round trip.
//
// Lists that scroll by rows count their vertical position in rows, and so do the local scrolls: the region carries the
// height of a row, and the distances to the rows around the first one when their heights differ.

// RemoteFrames.RegionFlags.
const AXIS_X = 1, AXIS_Y = 2, CHAINS_X = 4, CHAINS_Y = 8;
const LINES = 16;             // the vertical position counts rows
const TURNS_WHEEL = 32;       // the vertical wheel scrolls it sideways
const FLOORS_LINES = 64;      // under a finger: the row at the exact position (else: whole rows, the rest kept)
const PAGES = 128;            // after a finger it settles on a multiple of line
// RemoteFrames.WheelRule: what a wheel event scrolls (else its share of a notch, by pixels).
const WHEEL_AT_LEAST_ONE = 1; // its share of a notch's rows, one at least
const WHEEL_KEEPS_REST = 2;   // whole rows, the rest kept for the next event
const WHEEL_WHOLE_NOTCHES = 3;

const NOTCH = 120;            // wheel units
const TOUCH_SLOP = 8;         // CSS pixels (the sum of both axes) a finger moves before a press becomes a pan
const WHEEL_TRANSACTION_MS = 400;
// A local scroll the server's frames never acknowledged (it did not repaint) is forgotten after four times the time the
// server takes to acknowledge one (measured), within these bounds. On a slow connection the first one can be forgotten
// too early: the frame that applies it later tells how slow the connection is.
const STALE_MIN_MS = 500, STALE_MAX_MS = 30000;
// The strip the server has not sent yet has the region's color, and shimmers when its rows are later than this: on a fast
// connection it lasts a few frames, where a shimmer would flicker.
const PAGE_SPEED = 0.3;       // CSS pixels per ms: a finger faster than this turns the page
const PAGE_MS = 250;
const LATE_MS = 150;
const SHIMMER_FADE_MS = 150;  // the shimmer comes in over this
// A frame that has applied a scroll may not show all of it yet (a list lays its rows out in a later frame): the page keeps
// what it predicted for this long before it goes to where the server is.
const HOLD_MS = 150;
const SHIMMER_MS = 1300;      // the time the light takes to cross a region

const inside = (x, y, rx, ry, rw, rh) => x >= rx && y >= ry && x < rx + rw && y < ry + rh;
const clamp = (v, min, max) => Math.min(Math.max(v, min), max);

/** The distance (device pixels) from the first row shown to the row n rows after it (before it: negative). */
function linesToPixels(r, n) {
  if (!(r.flags & LINES)) {
    return n;
  }

  const stops = n < 0 ? r.before : r.after;
  const count = Math.abs(n);
  const known = Math.min(count, stops.length);
  const distance = (known > 0 ? stops[known - 1] : 0) + (count - known) * r.line;
  return n < 0 ? -distance : distance;
}

/**
 * The local scrolling of a page. host: images (window id -> its pixels as the server sent them), surface(id) (its canvas
 * and context), pushFling(finger, dx, dy) (sends a step of the fling, returns its sequence number). rules:
 *   wheelTransaction   the region the wheel scrolled keeps it while the wheel keeps turning
 *   latches            a pan stays with the region that took its first movement (else each movement goes to the innermost
 *                      region that can still scroll that way)
 *   cssSteps           the content moves by whole CSS pixels (else by whole device pixels)
 *   scrollsWithinSlop  a pan's first movement counts from the finger's last place within the slop (else from where it
 *                      is when it passed the slop)
 *   velocityWindow     the time (ms) the samples of a finger are kept for its release velocity
 *   heldStill(g, time) whether a finger that passes the slop was held still long enough to drag instead of pan
 *   panAxes(dx, dy)    the axes a pan whose first movement is this long on each axis moves on (1 x, 2 y, 3 both)
 *   fling(g, time, x, y, deceleration)  the fling of a lift ({ duration, offset(ms) -> [dx, dy] CSS pixels }), or null
 */
export function createLocalScrolling(host, rules) {
  const regions = new Map();   // window id -> Map(region id -> region), in the server's order (outer before inner)
  const reducedMotion = globalThis.matchMedia?.('(prefers-reduced-motion: reduce)');
  const fingers = new Set();   // the pointers down now
  let regionAnimation = 0;
  let ackMs = 300;             // the time from an input event to the frame that applied it (a moving average)
  let lastWheel = null;        // the region the last wheel event scrolled, and when: the wheel transaction
  let gesture = null;          // the primary finger's gesture
  let fling = null;            // the fling after it

  const staleMs = () => clamp(4 * ackMs, STALE_MIN_MS, STALE_MAX_MS);
  let drag = null;             // the scroll bar thumb under the pointer

  // --- The regions ---------------------------------------------------------------------------------------------------

  /** Reads the regions operation of a frame for window id at p: the window's regions now. Returns the next operation. */
  function readRegions(id, ops, ov, p) {
    const count = ov.getUint16(p + 1, true);
    const applied = ov.getUint32(p + 3, true);
    let q = p + 7;
    const u16 = () => { q += 2; return ov.getUint16(q - 2, true); };
    const i32 = () => { q += 4; return ov.getInt32(q - 4, true); };
    const f32 = () => { q += 4; return ov.getFloat32(q - 4, true); };
    const u8 = () => ops[q++];
    const rects = (n, more) => Array.from({ length: n }, () => ({ x: u16(), y: u16(), w: u16(), h: u16(), ...(more ? { axes: u8() } : null) }));
    const previous = regions.get(id) ?? new Map();
    const next = new Map();
    const now = performance.now();
    for (let i = 0; i < count; i++) {
      const r = {
        id: i32() >>> 0, x: u16(), y: u16(), w: u16(), h: u16(),
        posX: i32(), posY: i32(), maxX: i32(), maxY: i32(),
        flags: u8(), wheelRule: u8(), wheelX: f32(), wheel: f32(), deceleration: f32(), line: f32(), fingerLine: f32(),
      };
      r.before = Array.from({ length: u16() }, i32);
      r.after = Array.from({ length: u16() }, i32);
      r.parts = rects(u16(), true);
      r.opaque = rects(u16(), false);
      r.fixed = rects(u16(), false);
      r.bars = Array.from({ length: u16() }, () => {
        const vertical = u8() !== 0;
        const [track, thumb] = rects(2, false);
        return { vertical, track, thumb };
      });
      r.keys = u16() ? { back: i32(), forward: i32(), line: i32(), page: i32(), ends: u8() } : null;
      if (r.parts.length === 0) {
        r.parts.push({ x: r.x, y: r.y, w: r.w, h: r.h, axes: AXIS_X | AXIS_Y });
      }

      let old = previous.get(r.id);
      if (old && ((old.flags ^ r.flags) & LINES || old.w !== r.w || old.h !== r.h)) {
        old = null;
      }

      // Where the frame's picture is, in device pixels: a list that scrolls by rows counts on from where it was.
      r.imageX = r.posX;
      r.imageY = old ? old.imageY + linesToPixels(old, r.posY - old.posY) : (r.flags & LINES ? r.posY * r.line : r.posY);
      r.pending = [];
      r.forgotten = [];
      let acknowledged = false;
      const scrolled = old && (old.posX !== r.posX || old.posY !== r.posY);
      for (const step of old?.forgotten ?? []) {
        if (step.seq > applied) {
          if (now - step.time <= STALE_MAX_MS) {
            r.forgotten.push(step);
          }
        } else if (scrolled) {
          // Forgotten too early: the server is this slow.
          ackMs = Math.max(ackMs, now - step.time);
        }
      }

      for (const step of old?.pending ?? []) {
        if (step.seq > applied) {
          r.pending.push(step);
        } else {
          acknowledged = true;
          ackMs = ackMs * 0.8 + (now - step.time) * 0.2;
        }
      }

      r.showX = old ? old.showX : r.imageX;
      r.showY = old ? old.showY : r.imageY;
      if (old && !acknowledged) {
        // The server scrolled by itself (a key, the application): what the page shows ahead of it stays as far ahead.
        r.showX += r.imageX - old.imageX;
        r.showY += r.imageY - old.imageY;
      }

      // The presses the frame does not show yet have moved the selection.
      for (const step of r.pending) {
        select(r, step.select);
      }

      r.barDrawn = old ? old.barDrawn : false;
      r.drawn = old ? old.drawn : false;
      r.color = old?.drawn ? old.color : null;
      r.lateSince = old?.drawn ? old.lateSince : 0;
      r.wheelRest = old ? old.wheelRest : 0;
      r.hold = { x: 0, y: 0, since: 0 };
      reconcile(r);
      if (old && (acknowledged || old.hold.since)) {
        const x = old.aheadX - r.aheadX;
        const y = old.aheadY - r.aheadY;
        const since = old.hold.since || now;
        if (Math.abs(x) > 0.01 || Math.abs(y) > 0.01) {   // more than rounding
          r.hold = now - since < HOLD_MS ? { x, y, since } : { x: 0, y: 0, since };
          reconcile(r);
        }
      }

      next.set(r.id, r);
    }

    regions.set(id, next);
    animate();
    return q;
  }

  /** The target: the server's position plus the local scrolls it does not show yet, within the region. */
  function reconcile(r) {
    let x = r.posX + r.hold.x;
    let y = r.posY + r.hold.y;
    for (const step of r.pending) {
      x += step.x;
      y += step.y;
    }

    r.aheadX = clamp(x, 0, r.maxX);
    r.aheadY = clamp(y, 0, r.maxY);
    r.targetX = r.imageX + Math.round(r.aheadX - r.posX);
    r.targetY = r.imageY + Math.round(linesToPixels(r, r.aheadY - r.posY));
  }

  /** The regions of window id at a point of its surface (device pixels), innermost first. */
  function regionsAt(id, x, y) {
    const map = regions.get(id);
    return map ? [...map.values()].filter((r) => inside(x, y, r.x, r.y, r.w, r.h)).reverse() : [];
  }

  const opaqueAt = (r, x, y) => r.opaque.some((o) => inside(x, y, o.x, o.y, o.w, o.h));

  /** Moves region r's target on an axis ('X', 'Y') by delta (device pixels, or rows) as input event seq; false at its end. */
  function move(r, axis, delta, seq, direct) {
    const current = r['ahead' + axis];
    const target = clamp(current + delta, 0, r['max' + axis]);
    if (target === current) {
      return false;
    }

    r.pending.push({ seq, time: performance.now(), x: axis === 'X' ? target - current : 0, y: axis === 'Y' ? target - current : 0 });
    reconcile(r);
    if (direct && !(axis === 'Y' && r.flags & LINES)) {
      // Under a finger: at once (a whole row eases to its place, as under the wheel).
      r['show' + axis] = r['target' + axis];
    }

    return true;
  }

  // --- The keys ------------------------------------------------------------------------------------------------------

  /** Moves the selection of region r's keys by rows (positive: forward) within the rows in view. */
  function select(r, rows) {
    if (rows && r.keys) {
      const view = r.keys.back + r.keys.forward;
      r.keys.back = clamp(r.keys.back + rows, 0, view);
      r.keys.forward = view - r.keys.back;
    }
  }

  /**
   * A key pressed (its virtual key code with the Shift 0x10000, Control 0x20000 and Alt 0x40000 bits), as input event
   * seq: the region with the keyboard scrolls when the selection leaves what is in view.
   */
  function onKey(keys, seq) {
    const code = keys & 0xffff;
    const control = (keys & 0x20000) !== 0;
    const forward = code === 40 || code === 34 || code === 35;   // Down, PageDown, End
    if (keys & 0x40000 || !(code >= 33 && code <= 36 || code === 38 || code === 40)) {
      return;
    }

    for (const [id, map] of regions) {
      for (const r of map.values()) {
        const k = r.keys;
        if (!k) {
          continue;
        }

        const free = forward ? k.forward : k.back;
        const way = forward ? 1 : -1;
        let to = r.aheadY;
        let rows = 0;
        if (code === 38 || code === 40) {
          if (control) {
            return;
          }

          rows = free > 0 ? way : 0;
          to += free > 0 ? 0 : way * k.line;
        } else if (code === 33 || code === 34) {
          if (control) {
            return;
          }

          rows = way * free;
          to += free > 0 ? 0 : way * k.page;
        } else if (k.ends === (control ? 2 : 1)) {
          to = forward ? r.maxY : 0;
          rows = way * free;
        } else {
          return;
        }

        const y = clamp(to, 0, r.maxY) - r.aheadY;
        if (y !== 0 || rows !== 0) {
          select(r, rows);
          r.pending.push({ seq, time: performance.now(), x: 0, y, select: rows, bar: true });
          reconcile(r);
          animate();
        }

        return;
      }
    }
  }

  // --- The scroll bars -----------------------------------------------------------------------------------------------

  /** Whether bar b is drawn over the content of region r (an overlay bar), not beside it. */
  const overContent = (r, b) => inside(b.track.x, b.track.y, r.x, r.y, r.w, r.h);

  /** Where the thumb of bar b starts along its track (surface pixels) with region r where the page shows it. */
  function thumbAt(r, b) {
    const [start, length, thumb, position, max] = b.vertical
      ? [b.track.y, b.track.h, b.thumb.h, r.aheadY, r.maxY]
      : [b.track.x, b.track.w, b.thumb.w, r.aheadX, r.maxX];
    return start + (max > 0 ? Math.round((length - thumb) * position / max) : 0);
  }

  /** The primary button went down at (x, y) of window id's surface: on a thumb, the page drags it too. */
  function onBarDown(id, x, y) {
    drag = null;
    for (const r of [...(regions.get(id)?.values() ?? [])].reverse()) {
      for (const b of r.bars) {
        const from = thumbAt(r, b);
        const [tx, ty] = b.vertical ? [b.thumb.x, from] : [from, b.thumb.y];
        if (inside(x, y, tx, ty, b.thumb.w, b.thumb.h)) {
          drag = { window: id, region: r.id, vertical: b.vertical, pointer: b.vertical ? y : x, from };
          return;
        }
      }
    }
  }

  /** The pointer moved, as input event seq: a dragged thumb scrolls its region. */
  function onBarMove(x, y, seq) {
    const r = drag && regions.get(drag.window)?.get(drag.region);
    const b = r?.bars.find((bar) => bar.vertical === drag.vertical);
    if (!b) {
      return;
    }

    const [axis, start, span, max] = b.vertical
      ? ['Y', b.track.y, b.track.h - b.thumb.h, r.maxY]
      : ['X', b.track.x, b.track.w - b.thumb.w, r.maxX];
    if (span <= 0) {
      return;
    }

    const at = clamp(drag.from + (b.vertical ? y : x) - drag.pointer, start, start + span);
    if (move(r, axis, Math.round((at - start) * max / span) - r['ahead' + axis], seq, true)) {
      r.pending[r.pending.length - 1].bar = true;
      drawRegions(drag.window);
      animate();
    }
  }

  function onBarUp() {
    drag = null;
  }

  /** Draws the thumbs where the page's drag or key has them, ahead of the server's picture. */
  function drawBars(context, image, r) {
    if (r.bars.length === 0) {
      return;
    }

    const ahead = r.hold.x !== 0 || r.hold.y !== 0 ? r.barDrawn : r.pending.some((s) => s.bar);
    let drawn = false;
    for (const b of r.bars) {
      const at = thumbAt(r, b);
      const now = b.vertical ? b.thumb.y : b.thumb.x;
      if (overContent(r, b)) {
        continue;
      }

      if (r.barDrawn || (ahead && at !== now)) {
        context.putImageData(image.image, 0, 0, b.track.x, b.track.y, b.track.w, b.track.h);
      }

      if (!ahead || at === now) {
        continue;
      }

      // The server's thumb goes under a line of its track beside it, then the thumb is drawn at its place.
      const t = b.thumb;
      context.imageSmoothingEnabled = false;   // that line alone, not the edge of the thumb next to it
      if (b.vertical) {
        const line = t.y > b.track.y ? t.y - 1 : t.y + t.h;
        context.drawImage(context.canvas, t.x, line, t.w, 1, t.x, t.y, t.w, t.h);
        context.putImageData(image.image, 0, at - t.y, t.x, t.y, t.w, t.h);
      } else {
        const line = t.x > b.track.x ? t.x - 1 : t.x + t.w;
        context.drawImage(context.canvas, line, t.y, 1, t.h, t.x, t.y, t.w, t.h);
        context.putImageData(image.image, at - t.x, 0, t.x, t.y, t.w, t.h);
      }

      drawn = true;
    }

    r.barDrawn = drawn;
  }

  /** Draws the thumbs of the bars over the content where the content shown has them. */
  function drawOverlayBars(context, image, r) {
    for (const b of r.bars) {
      if (overContent(r, b)) {
        const t = b.thumb;
        const at = thumbAt(r, b);
        context.putImageData(image.image, b.vertical ? 0 : at - t.x, b.vertical ? at - t.y : 0, t.x, t.y, t.w, t.h);
      }
    }
  }

  // --- The wheel -----------------------------------------------------------------------------------------------------

  /** The rows a wheel event of these units (positive: down) scrolls a list that scrolls by rows. */
  function wheelLines(r, units) {
    if (r.wheelRule === WHEEL_AT_LEAST_ONE) {
      return Math.sign(units) * Math.max(1, Math.trunc(Math.abs(units) * r.wheel / NOTCH));
    }

    if (Math.sign(units) !== Math.sign(r.wheelRest)) {
      r.wheelRest = 0;
    }

    r.wheelRest += units;
    const unit = r.wheelRule === WHEEL_WHOLE_NOTCHES ? NOTCH : NOTCH / r.wheel;
    const steps = Math.trunc(r.wheelRest / unit + Math.sign(units) * 1e-6);
    r.wheelRest -= steps * unit;
    return r.wheelRule === WHEEL_WHOLE_NOTCHES ? steps * r.wheel : steps;
  }

  /**
   * A wheel event at (x, y) of window id's surface (device pixels), wheel units dx, dy (120 a notch; positive: right and
   * down), as input event seq: the region the server will scroll moves its target, and what is shown follows smoothly.
   * The region: the innermost one at the point that can still scroll that way (scroll chaining); nothing where a control
   * takes the wheel itself.
   */
  function onWheel(id, x, y, dx, dy, seq, time) {
    let moved = false;
    for (const [vertical, units] of [[true, dy], [false, dx]]) {
      if (units !== 0) {
        moved = wheelAxis(id, x, y, vertical, units, seq, time, dx === 0) || moved;
      }
    }

    if (moved) {
      animate();
    }
  }

  function wheelAxis(id, x, y, vertical, units, seq, time, turns) {
    const candidates = regionsAt(id, x, y);
    // The axis of r this wheel scrolls, when it can still scroll that way.
    const axisOf = (r) => {
      const axis = vertical && !(turns && r.flags & TURNS_WHEEL) ? 'Y' : 'X';
      const step = axis === 'Y' ? r.wheel : r.wheelX;
      return step > 0 && (units > 0 ? r['ahead' + axis] < r['max' + axis] : r['ahead' + axis] > 0) ? axis : null;
    };
    let region = null;
    if (rules.wheelTransaction && vertical && lastWheel?.window === id && time - lastWheel.time < WHEEL_TRANSACTION_MS) {
      region = candidates.find((r) => r.id === lastWheel.region && axisOf(r)) ?? null;
    }

    for (let i = 0; !region && i < candidates.length; i++) {
      const r = candidates[i];
      if (opaqueAt(r, x, y)) {
        return false;   // the server alone knows
      }

      if (axisOf(r)) {
        region = r;
      } else if (rules.wheelTransaction && r.wheel > 0 && !(r.flags & CHAINS_Y)) {
        return false;   // at its end, and the wheel does not go beyond it
      }
    }

    if (!region) {
      return false;
    }

    const axis = axisOf(region);
    const step = axis === 'Y' ? region.wheel : region.wheelX;
    const delta = axis === 'Y' && region.flags & LINES ? wheelLines(region, units) : units * step / NOTCH;
    if (vertical) {
      lastWheel = { window: id, region: region.id, time };
    }

    return delta !== 0 && move(region, axis, delta, seq, false);
  }

  /**
   * The browser's own text field over a text box scrolled it to top (device pixels of its text), as input event seq: the
   * box at (x, y) of window id's surface goes there.
   */
  function onTextScroll(id, x, y, top, seq) {
    const [r] = regionsAt(id, x, y);
    if (r && !opaqueAt(r, x, y) && r.flags & AXIS_Y && move(r, 'Y', (r.flags & LINES ? Math.round(top / r.line) : Math.round(top)) - r.aheadY, seq, true)) {
      drawRegions(id);
      animate();
    }
  }

  // --- A finger ------------------------------------------------------------------------------------------------------
  // The server's rules, so the page pans as the server will; after the lift the page runs the fling and sends each
  // animation frame's step, which the server applies to what the finger panned: one curve, so the frames that come back
  // show what the page predicted, however late they come.

  /**
   * An event of a finger ('down', 'move', 'up', 'cancel'): CSS pixels, the event's time and sequence number. at: with
   * 'down', the window under it and the point in its surface ({ id, x, y, scale }), or null.
   */
  function onTouch(kind, finger, x, y, time, seq, primary, at) {
    if (kind === 'down') {
      fingers.add(finger);
      if (fingers.size > 1 && !primary) {
        // Several fingers: the server pans with one finger only.
        if (gesture) {
          gesture.mode = 'none';
        }

        return;
      }

      // The server ends its fling when a finger goes down: so does the page (the steps it predicted and the server did
      // not apply are dropped when the frames say what it applied).
      fling = null;
      fingers.clear();
      fingers.add(finger);
      gesture = at && primary ? {
        finger, window: at.id, sx: at.x, sy: at.y, scale: at.scale, x0: x, y0: y, down: time, lastStill: time, firstMove: 0,
        mode: 'pending', axes: 0, lastX: x, lastY: y, restX: 0, restY: 0, latchX: undefined, latchY: undefined,
        lineRegion: null, lineRest: 0, fingerLine: 0, exactY: 0, taken: true, samples: [[time, x, y]],
      } : null;
      return;
    }

    if (kind !== 'move') {
      fingers.delete(finger);
    }

    const g = gesture;
    if (!g || g.finger !== finger) {
      return;
    }

    if (kind === 'move') {
      g.samples.push([time, x, y]);
      while (g.samples.length > 2 && time - g.samples[0][0] > rules.velocityWindow) {
        g.samples.shift();
      }

      const moved = Math.abs(x - g.x0) + Math.abs(y - g.y0) > TOUCH_SLOP;
      g.firstMove ||= time;
      if (!moved) {
        g.lastStill = time;
      }

      let starts = false;
      if (g.mode === 'pending' && moved) {
        g.axes = rules.panAxes(Math.abs(x - g.x0), Math.abs(y - g.y0));
        starts = !rules.heldStill(g, time);
        g.mode = starts ? 'pan' : 'none';   // held still, then moved: a drag with the button down
      }

      if (g.mode === 'pan' && (!starts || rules.scrollsWithinSlop)) {
        g.taken = pan(g, x - g.lastX, y - g.lastY, seq);
      }

      g.lastX = x;
      g.lastY = y;
      return;
    }

    gesture = null;
    if (g.mode === 'pan' && kind === 'up' && g.taken !== false && fingers.size === 0) {
      // Content pulled past its end springs back on the server (the last move was not taken: no fling). Where the server
      // alone knows (no region, a control that scrolls itself) the page still runs the fling, predicting nothing: the
      // server's frames show it.
      const latched = g.latchY ?? g.latchX;
      const region = latched !== undefined && latched !== 'unknown' ? regions.get(g.window)?.get(latched) : null;
      const curve = region && region.flags & PAGES ? turnPage(g, region, time, x, y) : rules.fling(g, time, x, y, region?.deceleration ?? 0);
      if (curve) {
        fling = { g, curve, start: time, lastX: 0, lastY: 0 };
        requestAnimationFrame(stepFling);
      }
    }
  }

  /** The way to the page region r settles on after gesture g (a carousel): the next one when the finger was fast. */
  function turnPage(g, r, time, x, y) {
    const sideways = !!(r.flags & AXIS_X);
    const [t0, x0, y0] = g.samples[0];
    const speed = (sideways ? x0 - x : y0 - y) / Math.max(1, time - t0);
    const [ahead, max] = sideways ? [r.aheadX, r.maxX] : [r.aheadY, r.maxY];
    const page = ahead / r.line;
    const next = speed > PAGE_SPEED ? Math.ceil(page) : speed < -PAGE_SPEED ? Math.floor(page) : Math.round(page);
    // Against the finger's direction of travel, with the pixels the pan has not moved yet.
    const way = (ahead - clamp(Math.round(next * r.line), 0, max)) / g.scale + (sideways ? g.restX : g.restY);
    g.axes = sideways ? AXIS_X : AXIS_Y;
    return Math.abs(way) < 0.01 ? null : {
      duration: PAGE_MS,
      offset: (t) => {
        const part = way * (1 - (1 - t / PAGE_MS) ** 3);
        return sideways ? [part, 0] : [0, part];
      },
    };
  }

  /** A frame of the fling: what the curve moved since the last frame, sent to the server and predicted. */
  function stepFling(now) {
    const f = fling;
    if (!f) {
      return;
    }

    const elapsed = now - f.start;
    const [x, y] = f.curve.offset(clamp(elapsed, 0, f.curve.duration));
    const dx = x - f.lastX;
    const dy = y - f.lastY;
    f.lastX = x;
    f.lastY = y;
    if (dx !== 0 || dy !== 0) {
      const seq = host.pushFling(f.g.finger, dx, dy);
      if (rules.cssSteps) {
        f.g.restX = f.g.restY = 0;   // the steps are whole
      }

      if (pan(f.g, dx, dy, seq) === false) {
        fling = null;   // the end: the server bounces the content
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
   * The finger (or the fling) moved by (dx, dy) CSS pixels, as input event seq: the content follows by whole pixels, the
   * rest kept. Returns true when a region took it, false when every region there is at its end that way (the server pulls
   * or bounces the content), null when the server alone knows.
   */
  function pan(g, dx, dy, seq) {
    let taken = false;
    let unknown = false;
    let atEnd = false;
    for (const [axis, delta] of [['X', dx], ['Y', dy]]) {
      if (delta === 0 || !(g.axes & (axis === 'X' ? AXIS_X : AXIS_Y))) {
        continue;
      }

      // The content moves against the finger's direction of travel in offsets: a finger moving up scrolls down.
      const unit = rules.cssSteps ? 1 : 1 / g.scale;
      g['rest' + axis] -= delta;
      const steps = rules.cssSteps ? Math.trunc(g['rest' + axis]) : Math.round(g['rest' + axis] / unit);
      let rows = false;   // at the finger's exact position (panRegion): every movement counts
      if (axis === 'Y') {
        g.exactY -= delta * g.scale;
        rows = !!(regions.get(g.window)?.get(g.latchY)?.flags & FLOORS_LINES);
      }

      if (steps === 0 && !rows) {
        taken = true;
        continue;
      }

      g['rest' + axis] -= steps * unit;
      const result = panAxis(g, axis, steps * unit * g.scale, seq);
      if (axis === 'Y') {
        g.exactY = 0;
      }

      unknown ||= result === null;
      taken ||= result === true;
      atEnd ||= result === false;
    }

    if (taken) {
      drawRegions(g.window);
      animate();
    }

    return taken ? true : unknown || !atEnd ? null : false;
  }

  /** One axis of a pan, in device pixels: the region that takes it (see rules.latches). */
  function panAxis(g, axis, pixels, seq) {
    const latch = 'latch' + axis;
    const flag = axis === 'X' ? AXIS_X : AXIS_Y;
    const chains = axis === 'X' ? CHAINS_X : CHAINS_Y;
    const map = regions.get(g.window);
    if (rules.latches && g[latch] === 'unknown') {
      return null;
    }

    if (rules.latches && g[latch] !== undefined) {
      const r = map?.get(g[latch]);
      return r ? panRegion(g, r, axis, pixels, seq) : null;
    }

    const candidates = regionsAt(g.window, g.sx, g.sy);
    for (const r of candidates) {
      if (opaqueAt(r, g.sx, g.sy)) {
        g[latch] = 'unknown';
        return null;
      }

      if (!(r.flags & flag)) {
        continue;
      }

      if (panRegion(g, r, axis, pixels, seq)) {
        g[latch] = r.id;
        return true;
      }

      if (!(r.flags & chains)) {
        return false;   // at its end, and the pan does not go beyond it
      }
    }

    return candidates.length > 0 ? false : null;
  }

  /** Pans region r: by pixels, or by the rows the finger covered. False at its end. */
  function panRegion(g, r, axis, pixels, seq) {
    if (axis === 'X' || !(r.flags & LINES)) {
      return move(r, axis, pixels, seq, true);
    }

    if (r.flags & FLOORS_LINES) {
      pixels = g.exactY;
    }

    if (pixels > 0 ? r.aheadY >= r.maxY : r.aheadY <= 0 && !(r.flags & FLOORS_LINES && g.lineRest > 0)) {
      return false;
    }

    if (g.lineRegion !== r.id || (!(r.flags & FLOORS_LINES) && Math.sign(g.lineRest) === -Math.sign(pixels))) {
      if (g.lineRegion !== r.id) {
        g.fingerLine = r.fingerLine;   // for the whole gesture, as on the server
      }

      g.lineRegion = r.id;
      g.lineRest = 0;
    }

    g.lineRest += pixels;
    // The height of the first row (as this scroll finds it).
    const first = r.aheadY - r.posY;
    const height = g.fingerLine || linesToPixels(r, first + 1) - linesToPixels(r, first);
    const lines = r.flags & FLOORS_LINES ? Math.floor(g.lineRest / height + 1e-6) : Math.trunc(g.lineRest / height + Math.sign(g.lineRest) * 1e-6);
    g.lineRest -= lines * height;
    if (lines !== 0) {
      move(r, axis, lines, seq, true);
    }

    return true;
  }

  // --- Drawing -------------------------------------------------------------------------------------------------------

  /**
   * Moves the positions shown towards the targets, one step per animation frame, while one is not there; forgets the
   * local scrolls no frame acknowledged in time (the server did not repaint: nothing scrolled); moves the shimmer.
   */
  function animate() {
    if (regionAnimation) {
      return;
    }

    regionAnimation = requestAnimationFrame(function step() {
      regionAnimation = 0;
      const now = performance.now();
      let moving = false;
      for (const [id, map] of regions) {
        let changed = false;
        let shimmers = false;
        for (const r of map.values()) {
          if (r.pending.length && now - r.pending[0].time > staleMs()) {
            const limit = staleMs();
            r.forgotten.push(...r.pending.filter((s) => now - s.time > limit));
            r.forgotten.splice(0, r.forgotten.length - 64);
            r.pending = r.pending.filter((s) => now - s.time <= limit);
            reconcile(r);
          }

          if ((r.hold.x !== 0 || r.hold.y !== 0) && now - r.hold.since > HOLD_MS) {
            r.hold.x = r.hold.y = 0;
            reconcile(r);
          }

          for (const axis of ['X', 'Y']) {
            const target = r['target' + axis];
            const show = r['show' + axis];
            if (show !== target) {
              // Most of the way each frame: a notch is shown in about 100 ms, as a browser scrolls.
              const next = show + (target - show) * 0.35;
              r['show' + axis] = Math.abs(target - next) < 0.5 ? target : next;
              changed = true;
            }
          }

          shimmers ||= r.drawn || r.barDrawn;
          moving ||= r.drawn || r.barDrawn || r.pending.length > 0 || r.hold.x !== 0 || r.hold.y !== 0 || r.showX !== r.targetX || r.showY !== r.targetY;
        }

        if (changed || shimmers) {
          drawRegions(id, !changed);
        }
      }

      if (moving) {
        animate();
      }
    });
  }

  /**
   * Draws window id's regions as shown: the server's pixels moved by the distance between the position shown and the
   * frame's (at most the region), and the strip the server has not sent yet (only that with
   * shimmerOnly). The distance is never more than the input in flight (reconcile), so the strip is what one round trip
   * uncovers.
   */
  function drawRegions(id, shimmerOnly = false) {
    const map = regions.get(id);
    const image = host.images.get(id);
    const target = host.surface(id);
    if (!map || !image || !target || image.width !== target.canvas.width || image.height !== target.canvas.height) {
      return;
    }

    const context = target.context;
    for (const r of map.values()) {
      if (r.x + r.w > image.width || r.y + r.h > image.height) {
        continue;
      }

      drawBars(context, image, r);
      const shiftX = Math.round(r.showX - r.imageX);
      const shiftY = Math.round(r.showY - r.imageY);
      if (shiftX === 0 && shiftY === 0) {
        if (r.drawn) {
          // Back to what the server sent.
          context.putImageData(image.image, 0, 0, r.x, r.y, r.w, r.h);
          r.drawn = false;
          r.color = null;
          r.lateSince = 0;
        }

        continue;
      }

      r.color ??= commonColor(image, r);
      const now = performance.now();
      if (!r.lateSince && r.pending.length > 0 && now - r.pending[0].time > LATE_MS) {
        r.lateSince = now;   // it shimmers until the strip is gone
      }

      for (const part of r.parts) {
        const ox = part.axes & AXIS_X ? clamp(shiftX, -part.w, part.w) : 0;
        const oy = part.axes & AXIS_Y ? clamp(shiftY, -part.h, part.h) : 0;
        const w = part.w - Math.abs(ox);
        const h = part.h - Math.abs(oy);
        if (!shimmerOnly && w > 0 && h > 0) {
          context.putImageData(image.image, -ox, -oy, part.x + Math.max(0, ox), part.y + Math.max(0, oy), w, h);
        }

        if (oy !== 0) {
          shimmer(context, r, part.x, oy > 0 ? part.y + h : part.y, part.w, Math.abs(oy));
        }

        if (ox !== 0 && h > 0) {
          shimmer(context, r, ox > 0 ? part.x + w : part.x, part.y + Math.max(0, -oy), Math.abs(ox), h);
        }
      }

      for (const f of r.fixed) {
        // The thumb of a bar the page knows goes where the content shown has it (drawOverlayBars), not back here.
        const moves = r.bars.some((b) => overContent(r, b) && inside(b.thumb.x + b.thumb.w / 2, b.thumb.y + b.thumb.h / 2, f.x, f.y, f.w, f.h));
        keepInPlace(context, image, r, f, shiftX, shiftY, !moves);
      }

      drawOverlayBars(context, image, r);

      r.drawn = true;
    }
  }

  /**
   * A scroll indicator f stays where it is: its copy among the moved pixels is covered with the pixels beside it (one
   * that lies along the rows, whose text they would smear: with the region's color), and it is drawn again in its color.
   */
  function keepInPlace(context, image, r, f, shiftX, shiftY, back = true) {
    const color = commonColor(image, f, r.color);
    if (!color) {
      return;   // faded out
    }

    const upright = f.h > f.w;
    const thickness = Math.min(f.w, f.h);
    const margin = Math.ceil(thickness / 4);
    const left = Math.max(r.x, f.x - shiftX - margin);
    const top = Math.max(r.y, f.y - shiftY - margin);
    const w = Math.min(r.x + r.w, f.x - shiftX + f.w + margin) - left;
    const h = Math.min(r.y + r.h, f.y - shiftY + f.h + margin) - top;
    if (w > 0 && h > 0) {
      context.imageSmoothingEnabled = false;
      if (upright) {
        context.drawImage(context.canvas, left > r.x ? left - 1 : left + w, top, 1, h, left, top, w, h);
      } else {
        context.fillStyle = `rgb(${r.color.join(',')})`;
        context.fillRect(left, top, w, h);
      }
    }

    if (!back) {
      return;
    }

    context.fillStyle = `rgb(${color.join(',')})`;
    context.beginPath();
    context.roundRect(f.x, f.y, f.w, f.h, thickness / 2);
    context.fill();
  }

  /**
   * A strip of region r that waits for the server: the region's color, and once it is late a tint of it and a light that
   * crosses the region.
   */
  function shimmer(context, r, x, y, w, h) {
    const [red, green, blue] = r.color;
    const dark = red * 0.299 + green * 0.587 + blue * 0.114 < 128;
    const mix = (amount) => `rgb(${[red, green, blue].map((c) => Math.round(c + ((dark ? 255 : 0) - c) * amount)).join(',')})`;
    const strength = r.lateSince ? clamp((performance.now() - r.lateSince) / SHIMMER_FADE_MS, 0, 1) : 0;
    const base = mix((dark ? 0.08 : 0.07) * strength);
    context.fillStyle = base;
    if (strength > 0 && !reducedMotion?.matches) {
      // The light is in the region's coordinates, slanted, so every strip and every frame shows the same one.
      const band = Math.max(r.w * 0.4, 80);
      const at = r.x - band / 2 + ((performance.now() % SHIMMER_MS) / SHIMMER_MS) * (r.w + band + r.h / 4);
      const gradient = context.createLinearGradient(at - band / 2, r.y, at + band / 2, r.y + band * 0.25);
      gradient.addColorStop(0, base);
      gradient.addColorStop(0.5, mix((dark ? 0.18 : 0.015) * strength));
      gradient.addColorStop(1, base);
      context.fillStyle = gradient;
    }

    context.fillRect(x, y, w, h);
  }

  /**
   * The most common color of a rectangle in the server's picture (of a region: its background); with except, the most
   * common one that is not that color, or null when it is less than a quarter of the rectangle.
   */
  function commonColor(image, r, except = null) {
    const counts = new Map();
    const data = image.data;
    for (let i = 0; i < 16; i++) {
      for (let j = 0; j < 16; j++) {
        const x = r.x + Math.floor((i + 0.5) * r.w / 16);
        const y = r.y + Math.floor((j + 0.5) * r.h / 16);
        const o = (y * image.width + x) * 4;
        const key = (data[o] << 16) | (data[o + 1] << 8) | data[o + 2];
        counts.set(key, (counts.get(key) ?? 0) + 1);
      }
    }

    if (except) {
      counts.delete((except[0] << 16) | (except[1] << 8) | except[2]);
    }

    const [best, count] = [...counts.entries()].sort((a, b) => b[1] - a[1])[0] ?? [0, 0];
    return except && count < 64 ? null : [best >> 16, (best >> 8) & 255, best & 255];
  }

  return {
    regions, readRegions, drawRegions, onWheel, onTextScroll, onTouch, onKey, onBarDown, onBarMove, onBarUp,
    forget: (id) => regions.delete(id),
    get ackMs() { return ackMs; },
    /** The time a round trip to the server took (connecting): local scrolls wait at least as long for their frames. */
    set roundTripMs(ms) { ackMs = clamp(ms, ackMs, STALE_MAX_MS); },
    get flinging() { return fling !== null; },
  };
}
