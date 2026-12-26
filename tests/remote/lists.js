// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// Local scrolling in the page (docs/REMOTE.md, "Local scrolling"; WinForms-NT's tests/remote/scroll.js): each kind of thing that scrolls, behind a slow link (a
// proxy in this script that delays everything by 100 ms each way), under the wheel and under a finger. For each region
// (the probe's controls, in the order of the arguments):
//
// - a wheel notch moves it before the server answers, by what the server then scrolls (its position when it settles is the
//   one predicted);
// - a finger dragged and lifted while it moves pans it at once and flings it, never backwards, and the server ends where
//   the page did;
// - the strip that came in has the region's color at first, and shimmers (it changes from frame to frame) once its rows are
//   later than 150 ms.
//
//   node lists.js <url of the probe> <results dir> <the page's scrolling object> <region...>
//
// A region: its name, with :x when it also scrolls sideways (the sideways wheel is tried too), only sideways (:turns,
// where the vertical wheel does it; :finger, where only a finger does: what is inside takes the wheel; :pages, sideways by pages it
// settles on: a carousel), or a text box to try with the focus, under the browser's own text field, which scrolls
// itself (:field).

const { chromium } = require('playwright');
const net = require('net');

const [url, results, scrollingName, ...names] = process.argv.slice(2);
const DELAY = 100;
let failures = 0;
let passed = 0;

function check(condition, text) {
  console.log(`${condition ? 'ok' : 'FAILED'}: ${text}`);
  if (condition) {
    passed++;
  } else {
    failures++;
  }

  return condition;
}

async function until(condition, timeout = 8000) {
  const end = Date.now() + timeout;
  while (Date.now() < end) {
    if (await condition()) {
      return true;
    }

    await new Promise((r) => setTimeout(r, 50));
  }

  return !!(await condition());
}

/** A TCP proxy that delays every chunk by DELAY ms in each direction (order kept). */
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

/** The regions of the page's window, in the server's order. */
const regions = (page) => page.evaluate((name) => {
  const map = [...(globalThis[name]?.regions.values() ?? [])][0];
  return map ? [...map.values()].map(({ pending, ...r }) => ({ ...r, pending: pending.length })) : [];
}, scrollingName);

/** Records each animation frame where region i is shown, sent and headed, until stopped. */
const record = (page, i) => page.evaluate(([name, i]) => {
  const rec = { frames: [], stop: false };
  const frame = () => {
    const r = [...[...globalThis[name].regions.values()][0].values()][i];
    rec.frames.push([r.showX, r.showY, r.posX, r.posY, r.aheadX, r.aheadY, r.drawn]);
    if (!rec.stop) requestAnimationFrame(frame);
  };
  window.__rec = rec;
  requestAnimationFrame(frame);
}, [scrollingName, i]);

const recorded = (page) => page.evaluate(() => { window.__rec.stop = true; return window.__rec.frames; });

/** Waits until the server has answered everything and region i rests where it says, for 300 ms. */
const settled = (page, i) => {
  let position = '';
  let since = 0;
  return until(async () => {
    const r = (await regions(page))[i];
    const rests = r && r.pending === 0 && r.showX === r.targetX && r.showY === r.targetY && !(await page.evaluate((name) => globalThis[name].flinging, scrollingName));
    const now = rests ? `${r.posX},${r.posY}` : '';
    if (now !== position) {
      position = now;
      since = Date.now();
    }

    return rests && Date.now() - since >= 300;
  }, 9000);
};

/** The frames that went against a direction by more than a pixel (rows heights not known yet are corrected by less). */
const backwards = (frames, axis, sign) => frames.filter((f, i) => i > 0 && sign * (f[axis] - frames[i - 1][axis]) < -1).length;

(async () => {
  const proxy = await slowLink(new URL(url));
  const slow = new URL(url);
  slow.port = String(proxy.address().port);
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1080, height: 680 }, hasTouch: true, deviceScaleFactor: Number(process.env.SCROLL_SCALE || 1) });
    const page = await context.newPage();
    page.on('pageerror', (e) => check(false, `no error in the page: ${e.message}`));
    await page.goto(slow.href);
    check(await until(async () => (await regions(page)).length >= names.length, 40000), `the frames carry the regions (${(await regions(page)).length} of ${names.length})`);
    await page.waitForTimeout(1000);
    const cdp = await context.newCDPSession(page);
    const scale = await page.evaluate(() => devicePixelRatio);
    for (let i = 0; i < names.length; i++) {
      const [name, how] = names[i].split(':');
      const r = (await regions(page))[i];
      if (process.env.SCROLL_TRACE) {
        console.log(`  ${name}: ${JSON.stringify(r)}`);
      }

      // Below the headers and right of the frozen columns: the largest part.
      const part = r.parts.reduce((a, b) => (b.w * b.h > a.w * a.h ? b : a));
      const x = (part.x + (part.w * 0.7)) / scale;
      const y = (part.y + (part.h * 0.6)) / scale;
      if (how === 'field') {
        await page.touchscreen.tap(x, y);
        await page.waitForTimeout(1200);
        const field = () => page.evaluate(() => [document.activeElement.tagName, document.activeElement.scrollTop]);
        await record(page, i);
        await page.mouse.move(x, y);
        await page.mouse.wheel(0, 100);
        await until(async () => (await field())[1] > 0, 1000);
        await page.waitForTimeout(40);
        const first = (await recorded(page)).find((f) => f[5] !== f[3]);
        await record(page, i);
        const ok = await settled(page, i);
        const frames = await recorded(page);
        await page.waitForTimeout(1200);
        const [tag, top] = await field();
        const [end] = frames.slice(-1);
        const row = r.flags & 16 ? r.line : 1;
        check(tag === 'TEXTAREA' && !!first, `${name}: the browser's text field is over it, and the box moves with it before the server answers`);
        check(ok && Math.abs(end[3] * row - top * scale) <= Math.max(row, 2), `${name}: the server ends where the field does (${end[3] * row}, ${top * scale})`);
        check(backwards(frames, 1, 1) === 0, `${name}: it never goes backwards`);
        continue;
      }

      for (const [label, dx, dy, axis] of [...(how === 'finger' || how === 'pages' ? [] : [['wheel', 0, 100, how === 'turns' ? 0 : 1]]), ...(how === 'x' ? [['sideways wheel', 60, 0, 0]] : [])]) {
        const position = 2 + axis, target = 4 + axis;
        await page.mouse.move(x, y);
        await page.waitForTimeout(100);
        await record(page, i);
        await page.mouse.wheel(dx, dy);
        await page.mouse.wheel(dx, dy);
        await page.waitForTimeout(60);
        const [early] = (await recorded(page)).slice(-1);
        await record(page, i);
        const ok = await settled(page, i);
        const frames = await recorded(page);
        const [end] = frames.slice(-1);
        check(early[target] > early[position], `${name}: the ${label} moves it before the server answers (${early[position]} to ${early[target]})`);
        check(ok && Math.abs(end[position] - early[target]) <= 2, `${name}: the server scrolled as the page predicted (${early[target]}, ${end[position]})`);
        check(backwards(frames, axis, 1) === 0, `${name}: the ${label} never goes backwards`);
      }

      // A finger: 120 CSS pixels in 110 ms, lifted while it moves.
      const across = ['turns', 'finger', 'pages'].includes(how);
      const point = (d) => (across ? { x: x - d, y, id: 1 } : { x, y: y - d, id: 1 });
      const touch = (type, d) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [point(d)] });
      const axis = across ? 0 : 1;
      await record(page, i);
      await touch('touchStart', 0);
      for (let step = 1; step <= 7; step++) {
        await page.waitForTimeout(12);
        await touch('touchMove', step * 17);
      }

      // The strip that came in: one color while its rows are not late, then two frames that differ.
      const looking = page.evaluate(async ([name, i, across]) => {
        const region = () => [...[...globalThis[name].regions.values()][0].values()][i];
        const pixels = () => {
          const r = region();
          const part = r.parts.reduce((a, b) => (b.w * b.h > a.w * a.h ? b : a));
          const canvas = [...document.querySelectorAll('canvas')].sort((a, b) => b.width * b.height - a.width * a.height)[0];
          const data = (across
            ? canvas.getContext('2d').getImageData(part.x + part.w - 16, part.y + 20, 2, part.h - 40)
            : canvas.getContext('2d').getImageData(part.x + 20, part.y + part.h - 16, part.w - 40, 2)).data;
          return new Uint32Array(data.buffer);
        };
        const frame = () => new Promise((r) => requestAnimationFrame(r));
        const ahead = () => { const r = region(); return across ? r.showX - r.imageX : r.showY - r.imageY; };
        const start = performance.now();
        while (ahead() < 17 && performance.now() < start + 3000) await frame();   // the strip is above the scroll indicator at the edge
        const early = region().lateSince === 0 ? new Set(pixels()).size : 0;
        const end = performance.now() + 1000;
        while (!region().lateSince && performance.now() < end) await frame();
        await new Promise((r) => setTimeout(r, 40));
        const r = region();
        const first = pixels().join();
        await frame();
        await frame();
        return { early, shift: ahead(), moves: r.lateSince > 0 && pixels().join() !== first };
      }, [scrollingName, i, across]);
      await touch('touchEnd');
      const strip = await looking;
      if (results !== '-') {
        await page.screenshot({ path: `${results}/scroll-${name}.png` });
      }

      const ok = await settled(page, i);
      const frames = await recorded(page);
      const [end] = frames.slice(-1);
      const ahead = frames.reduce((a, f) => Math.max(a, f[4 + axis]), 0);
      check(strip.shift > 20 * scale && strip.moves, `${name}: the finger moves it before the server answers (${Math.round(strip.shift)} device pixels ahead), and the strip shimmers when it is late`);
      check(strip.early <= 1, `${name}: the strip has one color before (${strip.early})`);
      check(ok && Math.abs(end[2 + axis] - ahead) <= 1, `${name}: the fling ends where the page took it (${ahead}, ${end[2 + axis]})`);
      check(end[axis] - frames[0][axis] > 130 * scale, `${name}: the fling goes on after the lift (${Math.round(end[axis] - frames[0][axis])} device pixels)`);
      check(backwards(frames, axis, 1) === 0, `${name}: the finger and the fling never go backwards (${backwards(frames, axis, 1)})`);
    }

    await context.close();
  } finally {
    await browser.close();
    proxy.close();
  }

  console.log(`scroll: ${passed} passed, ${failures} failed`);
  process.exit(failures === 0 ? 0 : 1);
})();
