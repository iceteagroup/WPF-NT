// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Drives a WPF NT page in headless Chromium with Playwright, for the smoke tests (docs/WASM.md): serves the published
// wwwroot, opens the page (optionally with JavaScript Promise Integration removed, which is what the backend tests
// for), collects the console, and reads what the samples' TestHook prints with ?test: "WPFNT-LAYOUT" (where the named
// elements of each window are, in CSS pixels of the page) and "WPFNT-LOG" (what the application did).
'use strict';

const path = require('path');
const fs = require('fs');
const { serve } = require('./serve.js');

async function open(root, options = {}) {
  const { chromium } = require('playwright');
  const server = await serve(root);
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: options.viewport || { width: 1000, height: 700 }, deviceScaleFactor: options.deviceScaleFactor || 1 });
  const page = await context.newPage();
  if (options.noJspi) {
    // A browser without JavaScript Promise Integration: its two entry points do not exist.
    await page.addInitScript(() => {
      delete WebAssembly.Suspending;
      delete WebAssembly.promising;
    });
  }

  const session = {
    server, browser, page, lines: [], logs: [], errors: [], layouts: new Map(), started: Date.now(), name: options.name || 'page',
    url: `http://127.0.0.1:${server.address().port}/${options.query ? '?' + options.query : ''}`,
  };
  page.on('console', (message) => {
    const text = message.text();
    session.lines.push(text);
    if (text.startsWith('WPFNT-LOG ')) {
      session.logs.push(text.substring(10));
      if (text.startsWith('WPFNT-LOG closed ')) {
        session.layouts.delete(text.substring(17));
      }
    } else if (text.startsWith('WPFNT-LAYOUT ')) {
      const bar = text.indexOf('|');
      const elements = new Map();
      for (const part of text.substring(bar + 1).split(';')) {
        const equals = part.indexOf('=');
        if (equals > 0) {
          const [x, y, w, h] = part.substring(equals + 1).split(',').map(Number);
          elements.set(part.substring(0, equals), { x, y, w, h });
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
  await page.goto(session.url);
  return session;
}

async function close(session) {
  await session.browser.close();
  await new Promise((resolve) => session.server.close(resolve));
}

/** Waits until predicate() is truthy (polled); throws with the last console lines when it never is. */
async function until(session, what, predicate, timeout = 60000) {
  const start = Date.now();
  while (Date.now() - start < timeout) {
    const value = await predicate();
    if (value) {
      return value;
    }

    await session.page.waitForTimeout(50);
  }

  throw new Error(`[${session.name}] timed out waiting for ${what}\n  last console lines:\n    ${session.lines.slice(-15).join('\n    ')}`);
}

/** Waits for a WPFNT-LOG line that contains text and came after the lines seen so far (from index `from`). */
function log(session, text, from = 0, timeout = 30000) {
  return until(session, `log "${text}"`, () => session.logs.slice(from).find((line) => line.includes(text)), timeout);
}

/** The center of a named element of a window (CSS pixels of the page), once it is laid out. */
async function center(session, windowTitle, name, timeout = 30000) {
  const element = await until(session, `element ${name} of "${windowTitle}"`, () => session.layouts.get(windowTitle)?.get(name), timeout);
  return { x: element.x + element.w / 2, y: element.y + element.h / 2 };
}

async function click(session, windowTitle, name, options = {}) {
  const point = await center(session, windowTitle, name);
  await session.page.mouse.click(point.x + (options.dx || 0), point.y + (options.dy || 0), { button: options.button || 'left' });
  await session.page.waitForTimeout(options.wait ?? 150);
}

/** Lets the page render what the last input caused, then saves a screenshot. */
async function shot(session, file) {
  await session.page.waitForTimeout(250);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  await session.page.screenshot({ path: file });
  return file;
}

/** The backend's state: blocking mode, timings, statistics. */
function state(session) {
  return session.page.evaluate(() => {
    const s = globalThis.__wpfnt;
    return {
      jspi: typeof WebAssembly.Suspending === 'function' && typeof WebAssembly.promising === 'function',
      suspendingImport: s.suspendingImport, inLoop: s.inLoop, eventDriven: s.eventDriven, stats: s.stats,
      times: s.times, firstFrame: s.firstFrame, windows: s.windows.size, navigationStart: performance.timeOrigin,
    };
  });
}

module.exports = { open, close, until, log, center, click, shot, state };
