// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// Touch in a remote session (docs/TOUCH.md), run by tests/remote/run.sh with tests/remote/apps/TouchProbe, in iPhone
// emulation, with CDP touch events (Input.dispatchTouchEvent), what the application saw read through its MCP:
//
// - a tap on a button clicks it, and the mouse events carry the touch stylus device (MouseEventArgs.StylusDevice);
// - two fingers spread over an element that zooms with Ctrl+wheel: Ctrl+wheel notches to it, the page does not scroll;
// - the same when the first finger moved a little (a pan began) before the second landed: the pinch takes over, the
//   pan stops and does not fling;
// - two fingers on an element with IsManipulationEnabled: WPF's ManipulationDelta.Scale, no notches;
// - two fingers over rows that only scroll: nothing zooms, nothing scrolls;
// - the page cancels Safari's own pinch (gesturestart, a two-finger touchmove) while the application owns it.
//
//   node touch.js <url> <results dir> <MCP name> <wpf-nt command...>

const { chromium, devices } = require('playwright');
const { check, finish, until, mcpOf, shows } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);

const state = () => {
  const text = mcp.text('state') ?? '';
  const values = {};
  for (const part of text.split(' ')) {
    const [k, v] = part.split('=');
    values[k] = v;
  }
  return values;
};
const offset = () => mcp('get', 'page', 'VerticalOffset')?.values?.VerticalOffset?.value ?? null;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** Two fingers spread from `from` to `to` CSS pixels on each side of (x, y); the first moves up by `first` before. */
async function pinch(cdp, x, y, { from = 20, to = 90, first = 0, steps = 14 } = {}) {
  const touch = (type, touchPoints) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints });
  await touch('touchStart', [{ x: x - from, y, id: 1 }]);
  let y1 = y;
  for (let i = 1; i <= 3 && first > 0; i++) {
    await sleep(16);
    y1 = y - (first * i / 3);
    await touch('touchMove', [{ x: x - from, y: y1, id: 1 }]);
  }
  await sleep(16);
  await touch('touchStart', [{ x: x - from, y: y1, id: 1 }, { x: x + from, y: y1, id: 2 }]);
  for (let i = 1; i <= steps; i++) {
    await sleep(16);
    const d = from + ((to - from) * i / steps);
    await touch('touchMove', [{ x: x - d, y: y1, id: 1 }, { x: x + d, y: y1, id: 2 }]);
  }
  await sleep(16);
  await touch('touchEnd', [{ x: x + to, y: y1, id: 2 }]);
  await sleep(16);
  await touch('touchEnd', []);
}

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ ...devices['iPhone 13'] });
    const page = await context.newPage();
    page.on('console', (m) => { if (m.type() === 'error') console.log(`  (page: ${m.text()})`); });
    await page.goto(url);
    check(await until(() => shows(page), 30000), 'the touch probe is the page');
    await until(() => mcp.text('state') !== null, 15000);
    const cdp = await context.newCDPSession(page);
    const centre = (target) => mcp.centre(target);

    // A tap: a click, as touch.
    const button = centre('tapButton');
    check(!!button, `the button is on the page (${JSON.stringify(button)})`);
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: button.x, y: button.y, id: 1 }] });
    await sleep(60);
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    check(await until(() => state().clicks === '1'), `a tap clicks the button (${mcp.text('state')})`);
    check(state().source === 'touch', `its mouse events carry the touch stylus device (${state().source})`);
    check(Number(state().taps) >= 1, `a StylusSystemGesture Tap (${state().taps})`);

    // Two fingers over the element that zooms: Ctrl+wheel notches to it, the page stays.
    const zoomer = centre('zoomer');
    const before = offset();
    await pinch(cdp, zoomer.x, zoomer.y);
    check(await until(() => Number(state().zoom) >= 4), `a pinch zooms the zooming element (${mcp.text('state')})`);
    check(state().plain === '0', 'every notch has Ctrl down');
    await sleep(500);
    check(offset() === before, `the page does not scroll (${before} -> ${offset()})`);

    // The first finger moved a little (a pan began) before the second landed: the pinch takes over, no fling.
    const zoom = Number(state().zoom);
    const panStart = offset();
    await pinch(cdp, zoomer.x, zoomer.y + 30, { first: 20 });
    check(await until(() => Number(state().zoom) >= zoom + 4), `a pinch after the first finger moved zooms (${zoom} -> ${state().zoom})`);
    await sleep(300);
    const settled = offset();
    await sleep(700);
    check(settled !== null && settled - panStart <= 14 && offset() === settled, `the first finger's pan stopped, no fling (${panStart} -> ${settled} -> ${offset()})`);

    // Two fingers on the element with IsManipulationEnabled: WPF's manipulation scales it, no notches.
    const notches = Number(state().notches);
    const canvas = centre('canvas');
    await pinch(cdp, canvas.x, canvas.y);
    check(await until(() => Number(state().scale) > 1.8), `ManipulationDelta.Scale on the manipulated element (${state().scale})`);
    check(Number(state().notches) === notches, `no wheel notches there (${notches} -> ${state().notches})`);

    // Two fingers over rows that only scroll: nothing zooms, nothing scrolls.
    const rows = centre('row3');
    const offsetBefore = offset();
    const zoomBefore = state().zoom;
    await pinch(cdp, rows.x, rows.y);
    await sleep(800);
    check(offset() === offsetBefore && state().zoom === zoomBefore, `a pinch over rows scrolls nothing (${offsetBefore} -> ${offset()}, zoom ${zoomBefore} -> ${state().zoom})`);

    // Safari's own pinch is cancelled while the application owns the page.
    const cancelled = await page.evaluate(() => {
      const gesture = new Event('gesturestart', { cancelable: true });
      document.dispatchEvent(gesture);
      const desktop = document.getElementById('wpf-nt-desktop');
      const t = (id, x) => new Touch({ identifier: id, target: desktop, clientX: x, clientY: 100 });
      const two = new TouchEvent('touchmove', { cancelable: true, bubbles: true, touches: [t(1, 50), t(2, 150)] });
      desktop.dispatchEvent(two);
      const one = new TouchEvent('touchmove', { cancelable: true, bubbles: true, touches: [t(1, 50)] });
      desktop.dispatchEvent(one);
      return [gesture.defaultPrevented, two.defaultPrevented, one.defaultPrevented];
    });
    check(cancelled[0] && cancelled[1] && !cancelled[2], `gesturestart and a two-finger touchmove are cancelled, one finger is not (${cancelled})`);
    await page.screenshot({ path: `${results}/touch.png` });
  } catch (e) {
    check(false, `touch: ${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('touch');
})();
