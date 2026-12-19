// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Touch and the soft keyboard on phones (docs/WASM.md, "Touch and the soft keyboard"): samples/HelloWasm and, when its
// wwwroot is given, the Northwind dashboard, in Playwright's emulated phones (Pixel 7 with JavaScript Promise
// Integration, iPhone 14 without it, as Safari has none; both in Chromium: WebKit is used for the iPhone when Playwright
// has it), driven with real touch sequences through the DevTools protocol (Input.dispatchTouchEvent: touchStart,
// touchMoves, touchEnd, which Chromium turns into pointer and touch events as from a touch screen):
// - a finger drag pans the page's scroll viewer, the list and the Orders grid by the distance moved; a fast release
//   flings; a tap still clicks a button and selects a list item; a long press on a text box opens its context menu;
// - tapping a text box focuses the page's hidden input for the soft keyboard *inside* the touch's pointerup/touchend
//   handler (the condition mobile browsers apply before they open the keyboard; headless Chromium shows none), with
//   the inputmode of the box (numeric for InputScope="Number"); a tap on a button closes it (inputmode none);
// - a smaller visible area (the keyboard opening, emulated by a shorter viewport) keeps the focused field visible;
// - the mobile scroll bars: hidden at rest, shown while a finger pans, faded after; a desktop context keeps the
//   theme's scroll bars and a mouse drag does not pan;
// - scroll chaining (ScrollChaining, TouchScrollTarget): a pan in the list scrolls the list (to its end, latched: the
//   page does not move in that pan), the next pan at the list's end scrolls the page; a vertical pan on a horizontal
//   list scrolls the page, a horizontal one the list; a pan in a multi-line text box scrolls its text; in the desktop
//   context the wheel scrolls the list to its end and then the page, and a touchpad's small deltas scroll by their
//   share of a notch; with --northwind, a pan on the Customers grid at its top scrolls the page, one the other way
//   scrolls the grid.
//
//   node eng/WPF-NT/wasm/touch.js <HelloWasm wwwroot> [screenshot folder] [--northwind <Northwind wwwroot>]
//                                 [--only hello|desktop|northwind] [--verbose]   (WPFNT_TOUCH_TRACE=1: the pages' ?trace)
//
// Exit code: the number of failed checks.
'use strict';

const fs = require('fs');
const path = require('path');
const { serve } = require('./serve.js');

const MAIN = 'Hello, WPF NT in WebAssembly';
let failed = 0;

function check(ok, what) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  failed += ok ? 0 : 1;
}

// Records, in the page, when the hidden input gets the focus and inside which event handler: a capture listener on
// the window marks the start of pointer and touch events, a bubble listener their end (after the backend's handlers).
function probe() {
  const p = { inGesture: null, focusins: [], ends: [] };
  window.__touchProbe = p;
  for (const type of ['pointerdown', 'pointerup', 'touchstart', 'touchend']) {
    window.addEventListener(type, (e) => { p.inGesture = `${type}${e.pointerType ? ':' + e.pointerType : ''}`; }, true);
    window.addEventListener(type, () => {
      const input = document.getElementById('wpf-nt-input');
      p.ends.push({ type, at: performance.now(), active: document.activeElement ? document.activeElement.id : '', inputmode: input ? input.getAttribute('inputmode') : '' });
      p.inGesture = null;
    }, false);
  }

  document.addEventListener('focusin', (e) => {
    p.focusins.push({ id: e.target.id || e.target.tagName, at: performance.now(), during: p.inGesture, inputmode: e.target.getAttribute ? e.target.getAttribute('inputmode') : '' });
  }, true);
}

async function open(root, options) {
  const playwright = require('playwright');
  let browserType = playwright.chromium;
  let engine = 'chromium';
  if (options.webkit && fs.existsSync(playwright.webkit.executablePath())) {
    browserType = playwright.webkit;
    engine = 'webkit';
  }

  const server = await serve(root);
  const browser = await browserType.launch();
  const device = options.device ? { ...playwright.devices[options.device] } : { viewport: { width: 1000, height: 700 } };
  delete device.defaultBrowserType;
  const context = await browser.newContext(device);
  const page = await context.newPage();
  if (options.noJspi) {
    await page.addInitScript(() => {
      delete WebAssembly.Suspending;
      delete WebAssembly.promising;
    });
  }

  await page.addInitScript(probe);
  const session = {
    server, browser, context, page, engine, name: options.name, logs: [], lines: [], layouts: new Map(), errors: [],
    cdp: engine === 'chromium' ? await context.newCDPSession(page) : null,
  };
  page.on('console', (message) => {
    const text = message.text();
    session.lines.push(text);
    if (text.startsWith('WPFNT-LOG ')) {
      session.logs.push(text.substring(10));
    } else if (text.startsWith('WPFNT-LAYOUT ')) {
      const bar = text.indexOf('|');
      const elements = new Map();
      for (const part of text.substring(bar + 1).split(';')) {
        const equals = part.indexOf('=');
        if (equals > 0) {
          const [x, y, w, h] = part.substring(equals + 1).split(',').map(Number);
          elements.set(part.substring(0, equals), { x, y, w, h, cx: x + w / 2, cy: y + h / 2 });
        }
      }

      session.layouts.set(text.substring(13, bar), elements);
    } else if (message.type() === 'error') {
      session.errors.push(text);
    }

    if (options.verbose) {
      console.log(`  [${session.name}] ${text}`);
    }
  });
  page.on('pageerror', (error) => session.errors.push('pageerror: ' + error.message));
  const trace = process.env.WPFNT_TOUCH_TRACE ? '&trace' : '';
  await page.goto(`http://127.0.0.1:${server.address().port}/?test${trace}${options.query ? '&' + options.query : ''}`);
  return session;
}

async function close(session) {
  await session.browser.close();
  await new Promise((resolve) => session.server.close(resolve));
}

async function until(session, what, predicate, timeout = 30000) {
  const start = Date.now();
  while (Date.now() - start < timeout) {
    const value = await predicate();
    if (value) {
      return value;
    }

    await session.page.waitForTimeout(50);
  }

  throw new Error(`[${session.name}] timed out waiting for ${what}; last lines: ${session.lines.slice(-4).map((l) => l.slice(0, 200)).join(' | ')}`);
}

// The last horizontal offset a scroll viewer reported (TestHook's 6th field; items for item-based scrolling).
function offsetX(session, owner) {
  for (let i = session.logs.length - 1; i >= 0; i--) {
    const parts = session.logs[i].split(' ');
    if (parts[0] === 'scroll' && parts[1] === owner && parts.length > 6) {
      return Number(parts[6]);
    }
  }

  return 0;
}

const wait = (session, ms) => session.page.waitForTimeout(ms);
const element = (session, win, name) => until(session, `${name} of ${win}`, () => session.layouts.get(win)?.get(name));
const log = (session, text, from = 0, timeout = 15000) => until(session, `"${text}"`, () => session.logs.slice(from).find((l) => l.includes(text)), timeout);

// The last vertical offset a scroll viewer reported (TestHook: "scroll <owner> <offset> <viewport> <height> <items>"),
// in pixels (item-based scrolling: items times the height of an item).
function offset(session, owner) {
  for (let i = session.logs.length - 1; i >= 0; i--) {
    const parts = session.logs[i].split(' ');
    if (parts[0] === 'scroll' && parts[1] === owner) {
      const [value, viewport, height] = parts.slice(2, 5).map(Number);
      return parts[5] === 'True' && viewport > 0 ? value * height / viewport : value;
    }
  }

  return 0;
}

// Touch sequences through the DevTools protocol (what a touch screen produces in Chromium); Playwright's touchscreen
// (taps only) elsewhere.
async function touch(session, type, x, y) {
  await session.cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y, id: 1, radiusX: 4, radiusY: 4, force: 1 }] });
}

async function drag(session, from, to, { steps = 12, stepMs = 16, holdBeforeMs = 0, holdAfterMs = 0, beforeEnd } = {}) {
  await touch(session, 'touchStart', from.x, from.y);
  if (holdBeforeMs) {
    await wait(session, holdBeforeMs);
  }

  for (let i = 1; i <= steps; i++) {
    if (stepMs) {
      await wait(session, stepMs);
    }

    await touch(session, 'touchMove', from.x + (to.x - from.x) * i / steps, from.y + (to.y - from.y) * i / steps);
  }

  if (holdAfterMs) {
    await wait(session, holdAfterMs);
  }

  if (beforeEnd) {
    await beforeEnd();
  }

  await touch(session, 'touchEnd');
}

// A fast swipe: the moves are sent without waiting for each to be handled (a busy page delays every DevTools round
// trip, and a finger whose last move is more than 100 ms before the lift does not fling), 16 ms apart in the page.
async function swipe(session, from, to, steps = 6) {
  await touch(session, 'touchStart', from.x, from.y);
  const sent = [];
  for (let i = 1; i <= steps; i++) {
    sent.push(touch(session, 'touchMove', from.x + (to.x - from.x) * i / steps, from.y + (to.y - from.y) * i / steps));
    await new Promise((resolve) => setTimeout(resolve, 16));
  }

  sent.push(touch(session, 'touchEnd'));
  await Promise.all(sent);
}

async function tap(session, point, holdMs = 60) {
  if (!session.cdp) {
    await session.page.touchscreen.tap(point.cx ?? point.x, point.cy ?? point.y);
    return;
  }

  await touch(session, 'touchStart', point.cx ?? point.x, point.cy ?? point.y);
  await wait(session, holdMs);
  await touch(session, 'touchEnd');
}

const keyboard = (session) => session.page.evaluate(() => {
  const s = globalThis.__wpfnt;
  return { keyboard: s.keyboard, inputMode: s.input.getAttribute('inputmode') || '', log: s.keyboardLog.slice(-1)[0] || null, windows: s.windows.size };
});

// Whether the hidden input got the focus for the keyboard inside the handler of the touch's pointerup or touchend,
// since `since` (performance.now() of the page).
async function focusedInGesture(session, since) {
  return session.page.evaluate((since) => {
    const p = window.__touchProbe;
    return p.focusins.filter((f) => f.at >= since && f.id === 'wpf-nt-input').map((f) => ({ during: f.during, inputmode: f.inputmode }));
  }, since);
}

const now = (session) => session.page.evaluate(() => performance.now());

// Pixels of a strip of the page that are darker than its background (a scroll bar drawn there).
// Counted in CSS pixels (a device pixel counts 1 / devicePixelRatio^2).
async function darkPixels(session, clip, threshold = 215) {
  const png = await session.page.screenshot({ clip, scale: 'css' });
  const { width, height, data } = decodePng(png);
  let dark = 0;
  for (let i = 0; i < width * height; i++) {
    const r = data[i * 4], g = data[i * 4 + 1], b = data[i * 4 + 2];
    if ((r + g + b) / 3 < threshold) {
      dark++;
    }
  }

  return dark;
}

// A minimal PNG decoder (8-bit RGB/RGBA, no interlace: what Chromium's screenshots are).
function decodePng(buffer) {
  const zlib = require('zlib');
  let pos = 8;
  let width = 0, height = 0, colorType = 6;
  const idat = [];
  while (pos < buffer.length) {
    const length = buffer.readUInt32BE(pos);
    const type = buffer.toString('ascii', pos + 4, pos + 8);
    const chunk = buffer.subarray(pos + 8, pos + 8 + length);
    if (type === 'IHDR') {
      width = chunk.readUInt32BE(0);
      height = chunk.readUInt32BE(4);
      colorType = chunk[9];
    } else if (type === 'IDAT') {
      idat.push(chunk);
    }

    pos += 12 + length;
  }

  const raw = zlib.inflateSync(Buffer.concat(idat));
  const channels = colorType === 6 ? 4 : 3;
  const stride = width * channels;
  const out = Buffer.alloc(width * height * 4);
  const previous = Buffer.alloc(stride);
  const line = Buffer.alloc(stride);
  for (let y = 0; y < height; y++) {
    const filter = raw[y * (stride + 1)];
    raw.copy(line, 0, y * (stride + 1) + 1, (y + 1) * (stride + 1));
    for (let x = 0; x < stride; x++) {
      const a = x >= channels ? line[x - channels] : 0;
      const b = previous[x];
      const c = x >= channels ? previous[x - channels] : 0;
      let value = line[x];
      if (filter === 1) {
        value += a;
      } else if (filter === 2) {
        value += b;
      } else if (filter === 3) {
        value += (a + b) >> 1;
      } else if (filter === 4) {
        const p = a + b - c;
        const pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
        value += pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
      }

      line[x] = value & 255;
    }

    line.copy(previous);
    for (let x = 0; x < width; x++) {
      out[(y * width + x) * 4] = line[x * channels];
      out[(y * width + x) * 4 + 1] = line[x * channels + 1];
      out[(y * width + x) * 4 + 2] = line[x * channels + 2];
      out[(y * width + x) * 4 + 3] = channels === 4 ? line[x * channels + 3] : 255;
    }
  }

  return { width, height, data: out };
}

// Pans the page with a finger (in its right margin) until a named element of the main window is well inside the view.
async function inView(session, name) {
  const viewport = session.page.viewportSize();
  for (let i = 0; i < 6; i++) {
    const e = await element(session, MAIN, name);
    const top = 50, bottom = viewport.height - 40;
    if (e.y >= top && e.y + e.h <= bottom) {
      return e;
    }

    const dy = Math.max(-200, Math.min(200, e.y + e.h / 2 - viewport.height / 2));
    const x = viewport.width - 20;
    const y = viewport.height / 2;
    await drag(session, { x, y: y + dy / 2 }, { x, y: y - dy / 2 - Math.sign(dy) * 10 }, { steps: 10, stepMs: 20, holdAfterMs: 150 });
    await wait(session, 500);
  }

  return element(session, MAIN, name);
}

async function shot(session, shots, name) {
  if (shots) {
    await wait(session, 250);
    fs.mkdirSync(shots, { recursive: true });
    await session.page.screenshot({ path: path.join(shots, name), scale: 'css' });
  }
}

async function hello(root, shots, device, options) {
  const tag = `${device}${options.noJspi ? ', no JSPI' : ''}`;
  const session = await open(root, { device, name: tag, ...options });
  const c = (ok, what) => check(ok, `[${tag}] ${what}`);
  try {
    if (!session.cdp) {
      c(true, `${session.engine}: no DevTools touch input, skipped`);
      return;
    }

    await until(session, 'the application', () => session.layouts.get(MAIN)?.get('Click') && session.logs.some((l) => l.startsWith('loaded ' + MAIN)), 120000);
    await wait(session, 800);
    const viewport = session.page.viewportSize();
    const touchUi = await session.page.evaluate(() => globalThis.__wpfnt && window.matchMedia('(pointer: coarse)').matches);
    console.log(`INFO [${tag}] ${session.engine}, viewport ${viewport.width}x${viewport.height}, pointer coarse ${touchUi}`);

    // The page's scroll bar strip (right edge, below the menu): nothing drawn at rest.
    const strip = { x: viewport.width - 9, y: 120, width: 8, height: viewport.height - 200 };
    const restDark = await darkPixels(session, strip);
    await shot(session, shots, `touch-${options.shotName}-rest.png`);

    // A tap clicks a button.
    let from = session.logs.length;
    await tap(session, (await element(session, MAIN, 'Click')));
    await log(session, 'status Clicked 1 time', from);
    c(true, 'a tap clicks a button');

    // A slow drag pans the page by the distance the finger moved past the slop (the first step); the scroll bar
    // shows while panning. A shorter page (a phone held sideways) so that the page has room to scroll.
    await session.page.setViewportSize({ width: viewport.width, height: 520 });
    await wait(session, 1000);
    from = session.logs.length;
    const start = { x: viewport.width - 30, y: 440 };
    let midDark = 0;
    const strip2 = { x: viewport.width - 9, y: 60, width: 8, height: 400 };
    await drag(session, start, { x: start.x, y: start.y - 150 }, {
      steps: 15, stepMs: 20, holdAfterMs: 150,
      beforeEnd: async () => { midDark = await darkPixels(session, strip2); await shot(session, shots, `touch-${options.shotName}-scrolling.png`); },
    });
    await wait(session, 300);
    const page1 = offset(session, 'PageScroll');
    c(page1 >= 125 && page1 <= 150, `a finger drag of 150 px pans the page (offset ${page1.toFixed(0)} px; the first 10 px step, past the slop, is not scrolled)`);
    c(restDark < 10 && midDark > 40, `mobile scroll bars: hidden at rest (${restDark} dark pixels in the bar's strip), shown while panning (${midDark})`);
    await wait(session, 1600);
    const afterDark = await darkPixels(session, strip2);
    c(afterDark < 20, `mobile scroll bars: faded out after the pan (${afterDark} dark pixels)`);
    c(offset(session, 'PageScroll') === page1, 'no fling after a finger that rested before it was lifted');
    await session.page.setViewportSize(viewport);
    await wait(session, 1000);

    // The list: a pan inside it scrolls the list (item-based scrolling, converted to pixels), not the page.
    const items = await element(session, MAIN, 'Items');
    const pageBefore = offset(session, 'PageScroll');
    await drag(session, { x: items.cx, y: items.y + items.h - 20 }, { x: items.cx, y: items.y + items.h - 120 }, { steps: 10, stepMs: 25, holdAfterMs: 150 });
    await wait(session, 300);
    const list1 = offset(session, 'Items');
    c(list1 >= 60 && list1 <= 110, `a drag of 100 px in the list pans the list (${list1.toFixed(0)} px) and not the page (${pageBefore.toFixed(0)} -> ${offset(session, 'PageScroll').toFixed(0)})`);

    // A fast swipe flings: the list keeps moving after the finger is lifted.
    await swipe(session, { x: items.cx, y: items.y + items.h - 15 }, { x: items.cx, y: items.y + 15 });
    const atRelease = offset(session, 'Items');
    await wait(session, 2000);
    const afterFling = offset(session, 'Items');
    c(afterFling > atRelease + 50, `a fast swipe flings the list (${atRelease.toFixed(0)} px at the release, ${afterFling.toFixed(0)} px after)`);
    await shot(session, shots, `touch-${options.shotName}-scrolled.png`);

    // A tap on a list item selects it (the press held back on a scrollable area is a click).
    from = session.logs.length;
    await tap(session, { x: items.x + 40, y: items.y + 40 });
    const selected = await log(session, 'status Selected Item', from);
    c(true, `a tap in the list selects an item (${selected})`);

    await chaining(session, c);

    // Tapping a text box: the hidden input is focused for the keyboard inside the touch's handler, with its inputmode.
    const quantity = await inView(session, 'Quantity');
    let t0 = await now(session);
    await tap(session, { x: quantity.cx, y: quantity.cy });
    await wait(session, 300);
    let focus = await focusedInGesture(session, t0);
    let state = await keyboard(session);
    c(focus.some((f) => /^(pointerup|touchend)/.test(f.during)) && state.keyboard && state.inputMode === 'numeric',
      `a tap on a text box with InputScope Number focuses the input for the keyboard inside the gesture (${JSON.stringify(focus)}; inputmode ${state.inputMode}; user activation ${state.log?.active})`);
    await session.page.keyboard.type('42');
    await shot(session, shots, `touch-${options.shotName}-field.png`);

    const name = await element(session, MAIN, 'NameBox');
    if (name.y > 40 && name.y < viewport.height - 40) {
      t0 = await now(session);
      await tap(session, { x: name.cx, y: name.cy });
      await wait(session, 300);
      state = await keyboard(session);
      c(state.keyboard && state.inputMode === 'text', `a tap on another text box keeps the keyboard, now for text (inputmode ${state.inputMode})`);
    }

    // The visible area gets smaller (the keyboard opens): the focused field stays visible.
    const again = await inView(session, 'Quantity');
    await tap(session, { x: again.cx, y: again.cy });
    await wait(session, 300);
    const small = Math.round(viewport.height * 0.5);
    await session.page.setViewportSize({ width: viewport.width, height: small });
    await wait(session, 1200);
    const moved = await element(session, MAIN, 'Quantity');
    c(moved.y >= 0 && moved.y + moved.h <= small, `a smaller visible area keeps the focused field in view (field at ${moved.y.toFixed(0)}-${(moved.y + moved.h).toFixed(0)}, visible height ${small})`);
    await shot(session, shots, `touch-${options.shotName}-keyboard.png`);
    await session.page.setViewportSize(viewport);
    await wait(session, 800);

    // A tap on a button closes the keyboard (the button takes the focus).
    await tap(session, await inView(session, 'Click'));
    await wait(session, 400);
    state = await keyboard(session);
    c(!state.keyboard && state.inputMode === 'none', `a tap on a button closes the keyboard (inputmode ${state.inputMode})`);

    // A long press on a text box opens its context menu (a popup window).
    const box = await until(session, 'a text box in view', async () => {
      const layout = session.layouts.get(MAIN);
      for (const n of ['NameBox', 'Quantity']) {
        const e = layout?.get(n);
        if (e && e.y > 40 && e.y + e.h < viewport.height - 40) {
          return e;
        }
      }

      return null;
    });
    const windowsBefore = (await keyboard(session)).windows;
    await tap(session, box, 900);
    await wait(session, 600);
    const windowsAfter = (await keyboard(session)).windows;
    c(windowsAfter > windowsBefore, `a long press on a text box opens its context menu (${windowsBefore} -> ${windowsAfter} windows)`);
    await session.page.keyboard.press('Escape');
    c(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } catch (error) {
    c(false, error.message.split('\n')[0]);
  } finally {
    await close(session);
  }
}

// Scroll chaining with a finger (HelloWasm): the list in the scrolling page, the horizontal list, the notes.
async function chaining(session, c) {
  const step = { steps: 10, stepMs: 20, holdAfterMs: 150 };

  // The list: pans finger-down until it is at its top. Each pan is latched to the list: the page does not move in it,
  // even in the pan that reaches the list's top.
  let items = await inView(session, 'Items');
  await wait(session, 400);
  const pageStart = offset(session, 'PageScroll');
  let pans = 0;
  while (offset(session, 'Items') > 0.5 && pans < 12) {
    await drag(session, { x: items.cx, y: items.y + 15 }, { x: items.cx, y: items.y + items.h + 120 }, step);
    await wait(session, 300);
    pans++;
  }

  const listTop = offset(session, 'Items');
  const pageLatched = offset(session, 'PageScroll');
  c(listTop <= 0.5 && Math.abs(pageLatched - pageStart) < 1,
    `pans in the list scroll it to its top (${pans} pans, list at ${listTop.toFixed(0)} px) and not the page (${pageStart.toFixed(0)} -> ${pageLatched.toFixed(0)} px): latched to the list`);
  if (pageLatched > 20) {
    await drag(session, { x: items.cx, y: items.y + 15 }, { x: items.cx, y: items.y + 75 }, step);
    await wait(session, 300);
    const pageChained = offset(session, 'PageScroll');
    c(pageChained < pageLatched - 20 && offset(session, 'Items') <= 0.5,
      `the next pan at the list's top scrolls the page (${pageLatched.toFixed(0)} -> ${pageChained.toFixed(0)} px), the list stays at its top`);
  } else {
    c(false, `the page is not scrolled down far enough to check the hand-over (${pageLatched.toFixed(0)} px)`);
  }

  // The horizontal list: a vertical pan scrolls the page, a horizontal one the list.
  const strip = await inView(session, 'Strip');
  await wait(session, 400);
  const pageBefore = offset(session, 'PageScroll');
  const stripBefore = offsetX(session, 'Strip');
  await drag(session, { x: strip.cx, y: strip.cy + 40 }, { x: strip.cx + 4, y: strip.cy - 60 }, step);
  await wait(session, 300);
  const pageAfter = offset(session, 'PageScroll');
  c(pageAfter > pageBefore + 60 && offsetX(session, 'Strip') === stripBefore,
    `a vertical pan on the horizontal list scrolls the page (${pageBefore.toFixed(0)} -> ${pageAfter.toFixed(0)} px), not the list`);
  const strip2 = await element(session, MAIN, 'Strip');
  await drag(session, { x: strip2.x + strip2.w - 30, y: strip2.cy }, { x: strip2.x + strip2.w - 200, y: strip2.cy + 3 }, step);
  await wait(session, 300);
  c(offsetX(session, 'Strip') > stripBefore && Math.abs(offset(session, 'PageScroll') - pageAfter) < 1,
    `a horizontal pan scrolls the horizontal list (${stripBefore} -> ${offsetX(session, 'Strip')} items), not the page`);

  // The notes (a multi-line text box): a pan scrolls its text, not the page; a tap still focuses it.
  const notes = await inView(session, 'Notes');
  await wait(session, 400);
  const pageNotes = offset(session, 'PageScroll');
  await drag(session, { x: notes.cx, y: notes.y + notes.h - 15 }, { x: notes.cx, y: notes.y + 15 }, step);
  await wait(session, 300);
  const notesOffset = offset(session, 'Notes');
  c(notesOffset > 40 && Math.abs(offset(session, 'PageScroll') - pageNotes) < 1,
    `a pan in a multi-line text box scrolls its text (${notesOffset.toFixed(0)} px), not the page`);

  // A double tap on a word in the notes selects it, also when the second tap is held a little longer (the taps are
  // counted from when the finger went down, not from the releases: TouchTaps). The press on a text box is held back
  // (it may still pan or become a long press) and sent when the finger is lifted.
  const word = { x: notes.x + 22, y: notes.cy };
  await tap(session, word);
  await wait(session, 500);
  const from = session.logs.length;
  await tap(session, word, 50);
  await wait(session, 60);
  await tap(session, word, 300);
  const selected = await until(session, 'a selection in the notes', () => session.logs.slice(from).find((l) => l.startsWith('selection Notes ')), 5000).catch(() => null);
  c(!!selected && /^selection Notes '\S+ ?'$/.test(selected), `a double tap on a word in a text box selects the word (${selected || 'no selection'})`);
}

// A desktop context (a mouse, no touch): the theme's scroll bars, and a mouse drag in the list selects, not pans.
async function desktop(root) {
  const session = await open(root, { name: 'desktop' });
  const c = (ok, what) => check(ok, `[desktop] ${what}`);
  try {
    await until(session, 'the application', () => session.layouts.get(MAIN)?.get('Items'), 120000);
    await wait(session, 800);
    const items = await element(session, MAIN, 'Items');
    const bar = await darkPixels(session, { x: items.x + items.w - 14, y: items.y + 4, width: 10, height: items.h - 8 }, 225);
    c(bar > 30, `the list has the theme's scroll bar at rest (${bar} dark pixels in its strip)`);
    const from = session.logs.length;
    await session.page.mouse.move(items.cx, items.y + items.h - 20);
    await session.page.mouse.down();
    await session.page.mouse.move(items.cx, items.y + 30, { steps: 10 });
    await session.page.mouse.up();
    await wait(session, 500);
    c(!session.logs.slice(from).some((l) => l.startsWith('scroll Items')), 'a mouse drag in the list selects and does not pan it (desktop behaviour)');

    // The wheel: the list first, to its end; then the page (scroll chaining; WPF marked the wheel handled at the end).
    // A page just taller than the list's bottom: the list is in view and the page can scroll (what is below it).
    await session.page.setViewportSize({ width: 1000, height: Math.round(Math.min(700, items.y + items.h + 60)) });
    await wait(session, 1000);
    const list = await until(session, 'the list in view', () => {
      const e = session.layouts.get(MAIN)?.get('Items');
      return e && e.y + e.h < session.page.viewportSize().height ? e : null;
    });
    await session.page.mouse.move(list.cx, list.cy);
    const pageStart = offset(session, 'PageScroll');
    let listEnd = -1;
    let previous = offset(session, 'Items');
    let pageMoved = false;
    let listMovedWithPage = false;
    for (let i = 0; i < 40 && !pageMoved; i++) {
      await session.page.mouse.wheel(0, 100);
      await wait(session, 150);
      const now = offset(session, 'Items');
      if (offset(session, 'PageScroll') !== pageStart) {
        pageMoved = true;
        listMovedWithPage = now !== previous;
        listEnd = now;
      }

      previous = now;
    }

    c(listEnd > 0 && pageMoved && !listMovedWithPage,
      `the wheel scrolls the list to its end (${listEnd.toFixed(0)} px), then the page (${pageStart.toFixed(0)} -> ${offset(session, 'PageScroll').toFixed(0)} px)`);

    // A touchpad: many deltas of a few pixels. 100 CSS pixels are a notch (48 px in WPF), so twenty deltas of 5 px
    // scroll the page by about one notch (WPF scrolled a whole notch for each of them), and slow deltas smaller than a
    // unit of WPF's delta add up instead of being lost or read as steps up.
    await session.page.mouse.move(10, 200);
    for (let i = 0; i < 3; i++) {
      await session.page.mouse.wheel(0, 100);
      await wait(session, 150);
    }

    await wait(session, 300);
    const padStart = offset(session, 'PageScroll');
    for (let i = 0; i < 20; i++) {
      await session.page.mouse.wheel(0, -5);
      await wait(session, 16);
    }

    await wait(session, 500);
    const padEnd = offset(session, 'PageScroll');
    c(padStart >= 60 && Math.abs(padStart - padEnd - 48) <= 3,
      `a touchpad's small deltas scroll by their share of a notch (20 x 5 px: ${padStart.toFixed(0)} -> ${padEnd.toFixed(0)} px, 48 expected)`);
    for (let i = 0; i < 40; i++) {
      await session.page.mouse.wheel(0, -0.3);
      await wait(session, 5);
    }

    await wait(session, 500);
    const slowEnd = offset(session, 'PageScroll');
    c(padEnd - slowEnd >= 3 && padEnd - slowEnd <= 9,
      `slow deltas of less than a unit add up (40 x 0.3 px: ${padEnd.toFixed(0)} -> ${slowEnd.toFixed(0)} px, about 6 expected)`);
    const keyboardMode = (await keyboard(session)).inputMode;
    c(keyboardMode === 'none' || keyboardMode === 'text', `no soft keyboard asked for with a mouse (inputmode ${keyboardMode})`);
  } catch (error) {
    c(false, error.message.split('\n')[0]);
  } finally {
    await close(session);
  }
}

// The Customers view: a DataGrid in a page that scrolls. A pan down on the grid at its top scrolls the page back, a
// pan up scrolls the grid (not the page).
async function customers(root, options) {
  const tag = 'Northwind Customers, Pixel 7';
  const session = await open(root, { device: 'Pixel 7', name: tag, query: 'view=Customers', ...options });
  const c = (ok, what) => check(ok, `[${tag}] ${what}`);
  try {
    await log(session, 'rendered after', 0, 120000);
    await wait(session, 1500);
    const viewport = session.page.viewportSize();
    let grid = await element(session, 'Northwind', 'customersGrid');

    // Bring the grid's top half into view by panning the page above it (on the cards before it, left edge).
    for (let i = 0; i < 8 && grid.y > viewport.height * 0.35; i++) {
      const x = 10;
      const y = Math.min(viewport.height - 60, Math.max(120, grid.y - 20));
      await drag(session, { x, y }, { x, y: y - Math.min(300, y - 80) }, { steps: 10, stepMs: 20, holdAfterMs: 150 });
      await wait(session, 500);
      grid = await element(session, 'Northwind', 'customersGrid');
    }

    const page0 = offset(session, 'scroller');
    const x = grid.cx;
    const y = Math.max(grid.y + 80, 140);
    await drag(session, { x, y }, { x, y: y + 120 }, { steps: 10, stepMs: 20, holdAfterMs: 150 });
    await wait(session, 400);
    const page1 = offset(session, 'scroller');
    c(page0 > 50 && page1 < page0 - 60 && offset(session, 'customersGrid') === 0,
      `a pan down on the grid at its top scrolls the page (${page0.toFixed(0)} -> ${page1.toFixed(0)} px), the grid stays`);
    grid = await element(session, 'Northwind', 'customersGrid');
    const y2 = Math.min(grid.y + grid.h - 30, viewport.height - 40);
    await drag(session, { x, y: y2 }, { x, y: y2 - 150 }, { steps: 10, stepMs: 20, holdAfterMs: 150 });
    await wait(session, 400);
    c(offset(session, 'customersGrid') > 60 && Math.abs(offset(session, 'scroller') - page1) < 1,
      `a pan up on the grid scrolls the grid (${offset(session, 'customersGrid').toFixed(0)} px), not the page`);
    c(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } catch (error) {
    c(false, error.message.split('\n')[0]);
  } finally {
    await close(session);
  }
}

async function northwind(root, shots, options) {
  const tag = 'Northwind, Pixel 7';
  const session = await open(root, { device: 'Pixel 7', name: tag, query: 'view=Orders', ...options });
  const c = (ok, what) => check(ok, `[${tag}] ${what}`);
  try {
    await log(session, 'rendered after', 0, 120000);
    const grid = await element(session, 'Northwind', 'ordersGrid');
    await wait(session, 1500);
    await shot(session, shots, 'touch-northwind-rest.png');
    const viewport = session.page.viewportSize();
    const y0 = Math.min(grid.y + grid.h - 40, viewport.height - 60);
    const x = Math.min(grid.cx, viewport.width / 2);
    await drag(session, { x, y: y0 }, { x, y: y0 - 250 }, { steps: 12, stepMs: 20, holdAfterMs: 150 });
    await wait(session, 400);
    const pan = offset(session, 'ordersGrid');
    c(pan >= 170 && pan <= 270, `a drag of 250 px pans the Orders grid (${pan.toFixed(0)} px)`);
    await swipe(session, { x, y: y0 }, { x, y: y0 - 200 });
    const atRelease = offset(session, 'ordersGrid');
    await wait(session, 2000);
    const afterFling = offset(session, 'ordersGrid');
    c(afterFling > atRelease + 50, `a fast swipe flings the grid (${atRelease.toFixed(0)} px at the release, ${afterFling.toFixed(0)} px after)`);
    await shot(session, shots, 'touch-northwind-scrolled.png');

    const search = session.layouts.get('Northwind')?.get('searchBox');
    if (search && search.y > 0 && search.y < viewport.height) {
      const t0 = await now(session);
      await tap(session, { x: search.cx, y: search.cy });
      await wait(session, 400);
      const focus = await focusedInGesture(session, t0);
      const state = await keyboard(session);
      c(focus.some((f) => /^(pointerup|touchend)/.test(f.during)) && state.keyboard && state.inputMode === 'text',
        `a tap on the search box focuses the input for the keyboard inside the gesture (${JSON.stringify(focus)}; inputmode ${state.inputMode})`);
      await session.page.keyboard.type('Ana');
      await wait(session, 800);
      await shot(session, shots, 'touch-northwind-field.png');
    } else {
      c(false, 'the search box is not in view');
    }

    c(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } catch (error) {
    c(false, error.message.split('\n')[0]);
  } finally {
    await close(session);
  }
}

(async () => {
  const args = process.argv.slice(2);
  const verbose = args.includes('--verbose');
  const nw = args.includes('--northwind') ? args[args.indexOf('--northwind') + 1] : null;
  const only = args.includes('--only') ? args[args.indexOf('--only') + 1] : null;
  const positional = args.filter((a, i) => !a.startsWith('--') && args[i - 1] !== '--northwind' && args[i - 1] !== '--only');
  if (positional.length === 0) {
    console.error('usage: node touch.js <HelloWasm wwwroot> [screenshot folder] [--northwind <Northwind wwwroot>] [--verbose]');
    process.exit(2);
  }

  const [root, shots] = positional;
  const webkit = fs.existsSync(require('playwright').webkit.executablePath());
  console.log(`INFO WebKit ${webkit ? 'is' : 'is not'} available to Playwright here: the iPhone context runs in ${webkit ? 'WebKit' : 'Chromium (with JSPI removed, as in Safari)'}.`);
  if (!only || only === 'hello') {
    await hello(root, shots, 'Pixel 7', { verbose, shotName: 'hello-pixel7' });
    await hello(root, shots, 'iPhone 14', { verbose, noJspi: true, webkit, shotName: 'hello-iphone14' });
  }

  if (!only || only === 'desktop') {
    await desktop(root);
  }

  if (nw && (!only || only === 'northwind')) {
    await northwind(nw, shots, { verbose });
    await customers(nw, { verbose });
  }

  console.log(failed === 0 ? 'Touch scenario passed.' : `Touch scenario: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
