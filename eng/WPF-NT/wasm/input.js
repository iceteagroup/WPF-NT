// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Input and display variants of samples/HelloWasm in headless Chromium (docs/WASM.md, "Tests"):
// - high-DPI pages: devicePixelRatio 2 and 3 (the canvas has device pixels, the layout CSS pixels, clicks land);
// - touch: taps on a touch screen (pointer events of type touch) press buttons and focus the text box;
// - input methods: a composition made through the browser's input method interface (the DevTools protocol's
//   Input.imeSetComposition and Input.insertText, which is what Chromium's IME bridge calls) reaches the text box.
// It also says which other browsers Playwright has here (Firefox, WebKit) and runs the smoke scenario's start in them.
//
//   node eng/WPF-NT/wasm/input.js <published wwwroot> [screenshot folder]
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

async function open(browserType, root, contextOptions) {
  const server = await serve(root);
  const browser = await browserType.launch();
  const context = await browser.newContext({ viewport: { width: 1000, height: 700 }, ...contextOptions });
  const page = await context.newPage();
  const session = { server, browser, context, page, logs: [], lines: [], layout: new Map(), errors: [] };
  page.on('console', (message) => {
    const text = message.text();
    session.lines.push(text);
    if (text.startsWith('WPFNT-LOG ')) {
      session.logs.push(text.substring(10));
    } else if (text.startsWith('WPFNT-LAYOUT ' + MAIN + '|')) {
      for (const part of text.substring(text.indexOf('|') + 1).split(';')) {
        const equals = part.indexOf('=');
        const [x, y, w, h] = part.substring(equals + 1).split(',').map(Number);
        session.layout.set(part.substring(0, equals), { x: x + w / 2, y: y + h / 2, w, h });
      }
    } else if (message.type() === 'error') {
      session.errors.push(text);
    }
  });
  page.on('pageerror', (error) => session.errors.push('pageerror: ' + error.message));
  await page.goto(`http://127.0.0.1:${server.address().port}/?test`);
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

  throw new Error(`timed out waiting for ${what}; last lines: ${session.lines.slice(-4).map((l) => l.slice(0, 200)).join(' | ')}`);
}

const log = (session, text, from = 0) => until(session, `"${text}"`, () => session.logs.slice(from).find((l) => l.includes(text)));
const started = (session, timeout = 120000) => until(session, 'the application', () => session.layout.get('Click') && session.logs.some((l) => l.startsWith('loaded ' + MAIN)), timeout);

async function highDpi(chromium, root, shots, ratio) {
  const session = await open(chromium, root, { deviceScaleFactor: ratio });
  try {
    await started(session);
    await session.page.waitForTimeout(500);
    const info = await session.page.evaluate(() => {
      const canvas = document.querySelector('.wpfnt-window canvas');
      return { ratio: devicePixelRatio, width: canvas.width, height: canvas.height, css: canvas.getBoundingClientRect().width };
    });
    check(info.ratio === ratio && info.width === 1000 * ratio && info.height === 700 * ratio && info.css === 1000,
      `devicePixelRatio ${ratio}: the canvas has ${info.width}x${info.height} device pixels for 1000x700 CSS pixels`);
    const menu = session.layout.get('MainMenu');
    check(menu.w === 1000, `devicePixelRatio ${ratio}: the layout is in CSS pixels (the menu is ${menu.w} wide)`);
    const click = session.layout.get('Click');
    await session.page.mouse.click(click.x, click.y);
    await log(session, 'status Clicked 1 time');
    check(true, `devicePixelRatio ${ratio}: a click lands on the button`);
    if (shots) {
      fs.mkdirSync(shots, { recursive: true });
      await session.page.screenshot({ path: path.join(shots, `hello-dpr${ratio}.png`) });
    }
  } catch (error) {
    check(false, `devicePixelRatio ${ratio}: ${error.message.split('\n')[0]}`);
  } finally {
    await close(session);
  }
}

async function touch(chromium, root) {
  const session = await open(chromium, root, { hasTouch: true, isMobile: false });
  try {
    await started(session);
    const click = session.layout.get('Click');
    await session.page.touchscreen.tap(click.x, click.y);
    await session.page.touchscreen.tap(click.x, click.y);
    await log(session, 'status Clicked 2 times');
    check(true, 'touch: taps press a button');
    const box = session.layout.get('NameBox');
    await session.page.touchscreen.tap(box.x, box.y);
    await session.page.keyboard.type('Ada', { delay: 20 });
    await log(session, 'echo Hello, Ada');
    check(true, 'touch: a tap focuses the text box and typing goes there');
    const shout = session.layout.get('Shout');
    await session.page.touchscreen.tap(shout.x, shout.y);
    await log(session, 'echo HELLO, ADA!');
    check(true, 'touch: a tap checks a check box');
  } catch (error) {
    check(false, `touch: ${error.message.split('\n')[0]}`);
  } finally {
    await close(session);
  }
}

async function inputMethod(chromium, root) {
  const session = await open(chromium, root, {});
  try {
    await started(session);
    const box = session.layout.get('NameBox');
    await session.page.mouse.click(box.x, box.y);
    await session.page.waitForTimeout(200);
    const cdp = await session.context.newCDPSession(session.page);
    // A composition in progress (the preedit text changes), then its commit.
    await cdp.send('Input.imeSetComposition', { text: 'に', selectionStart: 1, selectionEnd: 1 });
    await cdp.send('Input.imeSetComposition', { text: 'にほ', selectionStart: 2, selectionEnd: 2 });
    await cdp.send('Input.imeSetComposition', { text: 'にほん', selectionStart: 3, selectionEnd: 3 });
    await session.page.waitForTimeout(300);
    const during = session.logs.filter((l) => l.startsWith('echo')).pop() || '';
    await cdp.send('Input.insertText', { text: '日本' });
    await log(session, 'echo Hello, 日本');
    check(true, `input method: a composition (にほん, shown while composing: "${during.substring(5)}") commits 日本 into the text box`);
    await session.page.keyboard.type('!', { delay: 20 });
    await log(session, 'echo Hello, 日本!');
    check(true, 'input method: plain typing continues after the composition');
    // A canceled composition leaves the text as it was.
    await cdp.send('Input.imeSetComposition', { text: 'x', selectionStart: 1, selectionEnd: 1 });
    await cdp.send('Input.imeSetComposition', { text: '', selectionStart: 0, selectionEnd: 0 });
    await session.page.keyboard.type('?', { delay: 20 });
    await log(session, 'echo Hello, 日本!?');
    check(true, 'input method: a canceled composition adds nothing');
  } catch (error) {
    check(false, `input method: ${error.message.split('\n')[0]}`);
  } finally {
    await close(session);
  }
}

// Firefox and WebKit, when Playwright has them here: the application starts (without JSPI) and takes a click.
async function otherBrowser(type, name, root) {
  let executable = '';
  try {
    executable = type.executablePath();
  } catch {
    executable = '';
  }

  if (!executable || !fs.existsSync(executable)) {
    console.log(`SKIP ${name}: Playwright has no ${name} here (${executable || 'no path'})`);
    return;
  }

  let session = null;
  try {
    session = await open(type, root, {});
    await started(session);
    const click = session.layout.get('Click');
    await session.page.mouse.click(click.x, click.y);
    await log(session, 'status Clicked 1 time');
    const jspi = await session.page.evaluate(() => typeof WebAssembly.Suspending === 'function');
    check(true, `${name}: the application starts and takes a click (JavaScript Promise Integration: ${jspi})`);
  } catch (error) {
    check(false, `${name}: ${error.message.split('\n')[0]}`);
  } finally {
    if (session) {
      await close(session);
    }
  }
}

(async () => {
  const positional = process.argv.slice(2).filter((a) => !a.startsWith('--'));
  if (positional.length === 0) {
    console.error('usage: node input.js <published wwwroot> [screenshot folder]');
    process.exit(2);
  }

  const { chromium, firefox, webkit } = require('playwright');
  const [root, shots] = positional;
  await highDpi(chromium, root, shots, 2);
  await highDpi(chromium, root, shots, 3);
  await touch(chromium, root);
  await inputMethod(chromium, root);
  await otherBrowser(firefox, 'Firefox', root);
  await otherBrowser(webkit, 'WebKit', root);
  console.log(failed === 0 ? 'Input and display test passed.' : `Input and display test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
