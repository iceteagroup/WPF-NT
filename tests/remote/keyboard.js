// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The soft keyboard on a tap behind a far link (docs/REMOTE.md, "Input"), run by tests/remote/run.sh with
// samples/NorthwindDashboard in iPhone 13 emulation, behind a proxy in this script that delays everything by 150 ms each
// way (a round trip of 300 ms). iPhone Safari opens the keyboard only for a focus made while the page handles the tap;
// Chromium is lenient about that, so what is checked is what the page does (every focus of its hidden textarea):
//
// - as the first action after the load, a tap on the search button: in its touchend the textarea is blurred and focused
//   with inputmode "none" (the tap's focus, iPhone Safari), and when the palette's box takes the focus (by code, a round trip
//   later) the focused textarea's inputmode becomes "text", with no blur and no focus (Safari opens the keyboard so);
// - the palette, resized while one types and the visible part of the page changes, never shows blank (its canvas keeps
//   its pixels until the new frame); closing it blurs the textarea (the keyboard closes: on iPhone inputmode "none" does
//   not); the main window shows the application's pixels afterwards (the page's copy of a resized window starts blank);
// - a quick tap (60 ms) on the orders' search box focuses the textarea for the keyboard (inputmode "text") in the
//   pointerup handler and again in the touchend handler of the same tap, before any answer of the server to the touch
//   could have come (the page's text areas, setTextAreas), and no close follows (an earlier setKeyboard of the server does not close it: the touch ups);
// - the box has WPF's keyboard focus, and a hardware keyboard types in it;
// - a tap on a navigation button (outside text) closes the keyboard.
//
//   node keyboard.js <url> <results dir> <MCP name> <wpf-nt command...>

const { chromium, devices } = require('playwright');
const net = require('net');
const { check, finish, until, mcpOf, shows, differingPixels } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);
const DELAY = 150;

/** A TCP proxy that delays every chunk by DELAY ms in each direction (order kept); resolves to its server. */
function slowLink(target) {
  return new Promise((resolve) => {
    const server = net.createServer((client) => {
      const upstream = net.connect(target.port, target.hostname);
      const pipe = (from, to) => {
        from.on('data', (chunk) => setTimeout(() => { if (!to.destroyed) to.write(chunk); }, DELAY));
        from.on('end', () => setTimeout(() => to.end(), DELAY));
        from.on('error', () => to.destroy());
      };
      pipe(client, upstream);
      pipe(upstream, client);
    });
    server.listen(0, '127.0.0.1', () => resolve(server));
  });
}

/** A finger down at (x, y) and lifted after ms; returns the page's time of the touch start. */
async function tap(page, cdp, { x, y }, ms) {
  await page.evaluate(() => { window.__focusLog.length = 0; window.__inputLog.length = 0; window.__touchStart = null; });
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y, id: 1 }] });
  await new Promise((r) => setTimeout(r, ms));
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
}

/** The focuses of the hidden textarea since the last tap: { ms after the touch start, inputmode, the event handled }. */
const focuses = (page) => page.evaluate(() => window.__focusLog.map((f) => ({ ...f, ms: Math.round(f.at - window.__touchStart) })));

/** What happened to the hidden textarea since the last tap: focus, blur and inputmode changes, { kind, mode, event, ms, by }. */
const inputLog = (page) => page.evaluate(() => window.__inputLog.map((f) => ({ ...f, ms: Math.round(f.at - window.__touchStart) })));
const brief = (log) => log.map((f) => `${f.kind}${f.kind === 'mode' ? `=${f.mode}` : `(${f.mode})`}@${f.event}+${f.ms}ms[${f.by}]`).join(' ');

(async () => {
  const proxy = await slowLink(new URL(url));
  const slowUrl = new URL(url);
  slowUrl.port = String(proxy.address().port);
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ ...devices['iPhone 13'] });
    const page = await context.newPage();
    page.on('pageerror', (e) => check(false, `page error: ${e.message}`));
    await page.addInitScript(() => {
      window.__focusLog = [];
      window.__touchStart = null;
      document.addEventListener('touchstart', () => { window.__touchStart ??= performance.now(); }, { capture: true, passive: true });
      // Every focus, blur and inputmode change of the textarea, with the event being handled and who did it (the stack).
      window.__inputLog = [];
      const record = (input, kind, mode) => {
        const by = (new Error().stack ?? '').split('\n').slice(3, 6).map((l) => l.trim().replace(/^at /, '').replace(/ \(.*$/, '')).join('<');
        window.__inputLog.push({ at: performance.now(), kind, mode, event: window.event?.type ?? null, by });
      };
      const setAttribute = Element.prototype.setAttribute;
      Element.prototype.setAttribute = function (name, value) {
        if (this.id === 'wpf-nt-input' && name === 'inputmode' && this.getAttribute('inputmode') !== String(value)) {
          record(this, 'mode', String(value));
        }

        return setAttribute.call(this, name, value);
      };
      for (const kind of ['focus', 'blur']) {
        const original = HTMLElement.prototype[kind];
        HTMLElement.prototype[kind] = function (...a) {
          if (this.id === 'wpf-nt-input' && (kind === 'focus' ? document.activeElement !== this : document.activeElement === this)) {
            record(this, kind, this.getAttribute('inputmode'));
          }

          return original.apply(this, a);
        };
      }

      // The window canvases at their first animation frame after a size change: how much of them shows something.
      window.__resized = [];
      const sizes = new Map();
      const watch = () => {
        for (const canvas of document.querySelectorAll('[data-wpfnt-window] canvas')) {
          const size = `${canvas.width}x${canvas.height}`;
          const was = sizes.get(canvas);
          sizes.set(canvas, size);
          if (was && was !== size && canvas.width > 0 && canvas.height > 0) {
            const d = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
            let shown = 0;
            let n = 0;
            for (let i = 3; i < d.length; i += 4 * 61) {
              n++;
              shown += d[i] ? 1 : 0;
            }

            window.__resized.push({ id: canvas.parentElement?.dataset?.wpfntWindow ?? '?', was, size, shown: shown / n });
          }
        }

        requestAnimationFrame(watch);
      };
      requestAnimationFrame(watch);
      const focus = HTMLElement.prototype.focus;
      HTMLElement.prototype.focus = function (...a) {
        if (this.id === 'wpf-nt-input' && window.__touchStart !== null) {
          window.__focusLog.push({ at: performance.now(), mode: this.getAttribute('inputmode'), event: window.event?.type ?? null });
        }

        return focus.apply(this, a);
      };
    });
    await page.goto(slowUrl.href);
    check(await until(() => shows(page), 30000), `iPhone 13: Northwind is the page (${DELAY} ms each way)`);
    check(await until(async () => mcp.text('titleLabel') === 'Overview', 20000), 'the overview is shown');
    const cdp = await context.newCDPSession(page);

    // The first action after the load: a tap on the search button, which opens the palette and focuses its box by code.
    const search = mcp.centre('searchButton');
    check(!!search, 'the search button is found');
    await tap(page, cdp, search, 60);
    const typed = await until(() => page.evaluate(() => window.__inputLog.some((f) => f.kind === 'mode' && f.mode === 'text')), 10000);
    await page.waitForTimeout(3 * 2 * DELAY);
    const first = await inputLog(page);
    console.log(`  the textarea after a first tap on the search button: ${brief(first)}`);
    const tapFocus = first.findIndex((f) => f.kind === 'focus' && f.event === 'touchend');
    check(tapFocus > 0 && first[tapFocus - 1].kind === 'blur' && first[tapFocus - 1].event === 'touchend' && first[tapFocus].mode === 'none',
      'its touchend blurs and focuses the textarea, with inputmode "none" (the tap\'s focus, no keyboard)');
    const opening = first.findIndex((f) => f.kind === 'mode' && f.mode === 'text');
    check(typed && opening > tapFocus && !['pointerup', 'touchend'].includes(first[opening].event),
      `the palette's box taking the focus changes the focused textarea's inputmode to "text" (${first[opening]?.event}, ${first[opening]?.ms} ms)`);
    check(opening >= 0 && !first.slice(opening).some((f) => f.kind !== 'mode'), 'with no blur and no focus after it');
    check(opening >= 0 && !first.slice(opening + 1).some((f) => f.kind === 'mode'), 'and no close follows');
    check(await page.evaluate(() => globalThis.__wpfntRemote.keyboard && document.activeElement?.id === 'wpf-nt-input'), 'the keyboard is asked for, the textarea has the focus');
    const windows = await page.evaluate(() => globalThis.__wpfntRemote.windows.size);
    check(windows >= 2, `the palette is open (${windows} windows)`);

    // Typing in the palette while the visible part of the page changes (as the keyboard's suggestions do): the palette
    // resizes (results, its area), and shows its pixels at every size until its new frame comes.
    await page.evaluate(() => { window.__resized.length = 0; });
    const viewport = page.viewportSize();
    for (const [i, height] of [520, 470, 430, 400, 450, 380].entries()) {
      await page.setViewportSize({ width: viewport.width, height });
      await page.waitForTimeout(120);
      await page.keyboard.type('chai'[i % 4]);
      await page.waitForTimeout(250);
    }

    await page.waitForTimeout(3 * 2 * DELAY + 1000);
    const resized = await page.evaluate(() => window.__resized);
    console.log(`  windows resized: ${JSON.stringify(resized.map((r) => ({ ...r, shown: Math.round(r.shown * 100) / 100 })))}`);
    check(resized.length >= 2, `windows were resized while typing (${resized.length})`);
    check(resized.length > 0 && resized.every((r) => r.shown > 0.2), 'none showed blank at its new size before its frame came');
    await page.screenshot({ path: `${results}/keyboard-palette.png` });

    // Leaving the box (the palette closes): a blur closes the keyboard.
    await page.evaluate(() => { window.__inputLog.length = 0; window.__touchStart = performance.now(); });
    await page.keyboard.press('Escape');
    check(await until(() => page.evaluate(() => !globalThis.__wpfntRemote.keyboard), 5000), 'closing the palette closes the keyboard');
    const closing = await inputLog(page);
    console.log(`  the textarea when the palette closes: ${brief(closing)}`);
    check(closing.some((f) => f.kind === 'blur'), 'by a blur (inputmode "none" does not close it on iPhone)');
    await page.setViewportSize(viewport);
    await page.waitForTimeout(500);
    mcp('wait', 'idle');
    await page.waitForTimeout(3 * 2 * DELAY + 1000);
    const shot = mcp('screenshot', '-o', `${results}/keyboard-surface.png`);
    const differing = shot ? await differingPixels(page, `${results}/keyboard-surface.png`) : -1;
    const area = await page.evaluate(() => Math.max(...[...document.querySelectorAll('[data-wpfnt-window] canvas')].map((c) => c.width * c.height)));
    check(differing >= 0 && differing < area * 0.02, `the main window shows the application's pixels after the resizes (${differing} of ${area} differ)`);

    // The orders, with their search box (the navigation is behind the menu button on a phone).
    await tap(page, cdp, mcp.centre('menuButton'), 60);
    check(await until(async () => mcp('find', 'ordersButton')?.matches?.[0]?.visible === true, 10000), 'the menu shows the navigation');
    await page.waitForTimeout(500);
    await tap(page, cdp, mcp.centre('ordersButton'), 60);
    check(await until(async () => mcp.text('titleLabel') === 'Orders', 10000), 'a tap opens the orders');
    mcp('wait', 'idle');
    await page.waitForTimeout(1500);
    const box = mcp.centre('searchBox');
    check(!!box, 'the search box is found');
    check(await page.evaluate(() => [...globalThis.__wpfntRemote.windows.values()].some((w) => (w.textAreas?.length ?? 0) >= 4)), 'the page knows where text is taken (setTextAreas)');

    // A quick tap on the search box: the page opens the keyboard on the lift, without the server's answer.
    await tap(page, cdp, box, 60);
    await page.waitForTimeout(3 * 2 * DELAY + 1500);
    const log = await focuses(page);
    console.log(`  focuses after the tap: ${JSON.stringify(log)}`);
    const opened = log.filter((f) => f.mode !== 'none');
    // Once in pointerup, and again in the same tap's touchend (iPhone Safari honors touchend, not pointerup in every version).
    check(opened.length >= 1 && opened.length <= 2 && opened.every((f) => f.mode === 'text') && (opened.length === 1 || opened[1].event === 'touchend'),
      'the tap focuses the input for the keyboard (inputmode text), in its pointerup and again in its touchend');
    check(opened.length > 0 && ['pointerup', 'touchend'].includes(opened[0].event), `in the lift's handler (${opened[0]?.event})`);
    check(opened.length > 0 && opened[0].ms < 2 * DELAY, `before the server's answer could come (${opened[0]?.ms} ms after the touch start, a round trip is ${2 * DELAY})`);
    check(!log.some((f) => f.mode === 'none' && f.at > (opened[0]?.at ?? 0)), 'and no close follows');
    check((await page.evaluate(() => globalThis.__wpfntRemote.keyboard)), 'the keyboard stays asked for');
    check(mcp('get', 'searchBox', 'IsKeyboardFocused')?.values?.IsKeyboardFocused?.value === true, 'the search box has the keyboard focus');

    // A hardware keyboard types in it.
    await page.keyboard.type('Ernst');
    check(await until(async () => mcp.text('searchBox') === 'Ernst', 10000), `typing types in the search box (${JSON.stringify(mcp.text('searchBox'))})`);
    await page.screenshot({ path: `${results}/keyboard-typed.png` });

    // A tap on the filter button (the focus leaves the box: the server closes the keyboard), then at once a tap on the
    // box again, before that close arrives: the close was decided before the server saw the second tap, and does not
    // close the keyboard (it did, and a reopening followed, outside the tap).
    const filter = mcp.centre('advancedButton');
    check(!!filter, 'the filter button is found');
    await tap(page, cdp, filter, 60);
    await new Promise((r) => setTimeout(r, 60));
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: box.x, y: box.y, id: 1 }] });
    await new Promise((r) => setTimeout(r, 60));
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    await page.waitForTimeout(3 * 2 * DELAY + 1500);
    const again = await focuses(page);
    console.log(`  focuses after a tap on the filter button and one on the box (ms after the first): ${JSON.stringify(again)}`);
    check(!again.some((f) => f.mode === 'none'), 'the close decided before the second tap does not close the keyboard');
    check(again.every((f) => ['pointerup', 'touchend'].includes(f.event)), 'no focus outside a tap (no reopening)');
    check((await page.evaluate(() => globalThis.__wpfntRemote.keyboard)), 'the keyboard stays asked for');
    check(await until(async () => mcp('get', 'searchBox', 'IsKeyboardFocused')?.values?.IsKeyboardFocused?.value === true, 5000), 'the search box has the keyboard focus again');

    // A tap outside text (a navigation button) closes the keyboard.
    await tap(page, cdp, mcp.centre('menuButton'), 60);
    await until(async () => mcp('find', 'customersButton')?.matches?.[0]?.visible === true, 10000);
    await page.waitForTimeout(500);
    await tap(page, cdp, mcp.centre('customersButton'), 60);
    check(await until(async () => mcp.text('titleLabel') === 'Customers', 10000), 'a tap on a navigation button opens the customers');
    check(await until(() => page.evaluate(() => !globalThis.__wpfntRemote.keyboard && document.getElementById('wpf-nt-input').getAttribute('inputmode') === 'none'), 5000), 'and closes the keyboard');
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
    proxy.close();
  }

  finish('keyboard');
})();
