// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// Local scrolling in the page (docs/REMOTE.md, "Local scrolling"), run by tests/remote/run.sh with
// tests/remote/apps/RemoteProbe (a page of rows with a list inside it) behind a slow link: a proxy in this script that
// delays everything by 100 ms each way. In iPhone and Pixel emulation, the content offset of the page's canvas is
// measured every animation frame (rows matched between frames):
//
// - a slow drag: the content follows the finger at once (within a move or two), never backwards, and ends where the
//   server put it (the region's position, the scroll viewer's offset read through the application's MCP);
// - a fling: the content keeps moving after the lift, as far as the finger's speed gives (the page runs the fling and the
//   server applies its steps: one curve), never backwards, and the page ends on the server's position;
// - a fling on the list inside the page (a region of its own, by whole items): it keeps moving after the lift, the page not;
// - a wheel notch (a desktop browser): the page moves by WPF's wheel step before the server's frame comes.
//
//   node scroll.js <url of the probe> <results dir> <MCP name> <wpf-nt command...>

const { chromium, devices } = require('playwright');
const net = require('net');
const { check, finish, until, mcpOf, shows } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);
const DELAY = 100;

/** A TCP proxy that delays every chunk by DELAY ms in each direction (order kept); resolves to its port. */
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

/** Records the content offset of the window's canvas in a strip (CSS pixels x0, x1, y0, y1) every animation frame. */
async function record(page, strip) {
  await page.evaluate((strip) => {
    const canvas = document.querySelector('[data-wpfnt-window] canvas');
    const r = canvas.getBoundingClientRect();
    const s = canvas.width / r.width;
    const x0 = Math.round((strip[0] - r.left) * s), x1 = Math.round((strip[1] - r.left) * s);
    const y0 = Math.round((strip[2] - r.top) * s), y1 = Math.min(canvas.height, Math.round((strip[3] - r.top) * s));
    const context = canvas.getContext('2d');
    const rec = { frames: [], touches: [], scale: s, stop: false };
    const hashes = () => {
      const data = context.getImageData(x0, y0, x1 - x0, y1 - y0).data;
      const width = x1 - x0;
      const out = [];
      // The strips the server has not sent yet: their shimmer moves by itself, and is no content.
      const strips = [...([...globalThis.__wpfntScroll.regions.values()][0]?.values() ?? [])].map((r) => {
        const shift = Math.round(r.showY - r.imageY);
        return shift > 0 ? [r.y + r.h - shift, r.y + r.h] : [r.y, r.y - shift];
      });
      for (let y = 0; y < y1 - y0; y++) {
        if (strips.some(([from, to]) => y0 + y >= from && y0 + y < to)) {
          out.push(null);
          continue;
        }

        let h = 2166136261, first = -1, flat = true;
        for (let x = 0; x < width; x += 2) {
          const o = (y * width + x) * 4;
          const v = (data[o] << 16) | (data[o + 1] << 8) | data[o + 2];
          if (first < 0) first = v; else if (v !== first) flat = false;
          h = Math.imul(h ^ v, 16777619);
        }
        out.push(flat ? null : h >>> 0);
      }
      return out;
    };
    const unique = (rows) => {
      const map = new Map();
      rows.forEach((v, i) => { if (v !== null) map.set(v, map.has(v) ? -1 : i); });
      return map;
    };
    // How far the content moved between two frames (positive: up), by the rows found in both (null: not found).
    const shift = (a, b) => {
      const before = unique(a);
      const votes = new Map();
      for (const [v, i] of unique(b)) {
        const j = before.get(v);
        if (i >= 0 && j !== undefined && j >= 0) votes.set(j - i, (votes.get(j - i) ?? 0) + 1);
      }
      let best = 0, count = 0;
      for (const [d, c] of votes) if (c > count || (c === count && Math.abs(d) < Math.abs(best))) { best = d; count = c; }
      return count >= 3 ? best : null;
    };
    let previous = null, total = 0;
    const frame = (t) => {
      const current = hashes();
      if (previous) {
        const d = shift(previous, current);
        total += d ?? 0;
        rec.frames.push([t, d, total]);
      }
      previous = current;
      if (!rec.stop) requestAnimationFrame(frame);
    };
    for (const type of ['pointerdown', 'pointermove', 'pointerup']) {
      document.addEventListener(type, (e) => rec.touches.push([e.timeStamp, type, e.clientX, e.clientY]), true);
    }
    window.__rec = rec;
    requestAnimationFrame(frame);
  }, strip);
}

const takeRecord = (page) => page.evaluate(() => { window.__rec.stop = true; return window.__rec; });

/** A finger: down at (x, y), moved by dy CSS pixels in steps of 16 ms over ms, lifted. Returns the times (page clock). */
async function drag(page, cdp, x, y, dy, ms) {
  const touch = (type, ty) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y: ty, id: 1 }] });
  const now = () => page.evaluate(() => performance.now());
  const down = await now();
  await touch('touchStart', y);
  const steps = Math.max(2, Math.round(ms / 16));
  for (let i = 1; i <= steps; i++) {
    await new Promise((r) => setTimeout(r, 16));
    await touch('touchMove', y + (dy * i / steps));
  }
  const up = await now();
  await touch('touchEnd');
  return { down, up };
}

/** What a gesture did, from the record: frames that went backwards, the lag behind the finger, the moves before and after the lift. */
function summary(rec, { down, up }, sign) {
  const frames = rec.frames.filter((f) => f[0] >= down);
  const start = frames.length ? frames[0][2] - (frames[0][1] ?? 0) : 0;
  const backward = frames.filter((f) => f[1] !== null && sign * f[1] < -1);
  const atLift = frames.filter((f) => f[0] <= up).slice(-1)[0]?.[2] ?? start;
  const after1s = frames.filter((f) => f[0] <= up + 1000).slice(-1)[0]?.[2] ?? atLift;
  const end = frames.length ? frames[frames.length - 1][2] : start;

  // The finger: the pan starts past the slop (8 CSS pixels) from where the finger is then.
  const moves = rec.touches.filter((e) => e[0] >= down && e[0] <= up + 30);
  const downY = moves.length ? moves[0][3] : 0;
  const panStart = moves.find((e) => e[1] === 'pointermove' && Math.abs(e[3] - downY) > 8);
  let lag = 0;
  for (const f of frames) {
    const last = moves.filter((e) => e[0] <= f[0]).slice(-1)[0];
    if (panStart && last && f[0] >= panStart[0] && f[0] <= up) {
      lag = Math.max(lag, sign * (panStart[3] - last[3]) * rec.scale - sign * (f[2] - start));
    }
  }

  // The fling the page's rules give: TouchPress's velocity over the last 100 ms, TouchFling at 0.001 per ms².
  const pointerMoves = moves.filter((e) => e[1] !== 'pointerup');
  const lift = moves.filter((e) => e[1] === 'pointerup').slice(-1)[0];
  let expected = 0;
  if (lift && pointerMoves.length >= 2) {
    const last = pointerMoves[pointerMoves.length - 1];
    // TouchPress keeps the samples (the press included) of the last 100 ms of moves, at least two.
    let first = 0;
    while (first < pointerMoves.length - 2 && last[0] - pointerMoves[first][0] > 100) {
      first++;
    }

    const v = Math.abs(lift[3] - pointerMoves[first][3]) / Math.max(1, lift[0] - pointerMoves[first][0]);
    expected = lift[0] - last[0] <= 100 && v >= 0.3 ? (v * v / 0.002) * rec.scale : 0;
  }

  const lastMove = moves.filter((e) => e[1] === 'pointermove').slice(-1)[0];
  const panned = panStart && lastMove ? Math.round(Math.abs(lastMove[3] - panStart[3]) * rec.scale) : 0;
  return { panned, backward: backward.length, lag: Math.round(lag), atLift: atLift - start, after1s: after1s - start, end: end - start, afterLift: end - atLift, expected: Math.round(expected) };
}

const region = (page) => page.evaluate(() => {
  const map = globalThis.__wpfntScroll?.regions.get([...globalThis.__wpfntScroll.regions.keys()][0]);
  const r = map && [...map.values()].sort((a, b) => b.w * b.h - a.w * a.h)[0];
  return r ? { posY: r.posY, targetY: r.targetY, showY: r.showY, maxY: r.maxY, wheel: r.wheel, pending: r.pending.length, opaque: r.opaque, x: r.x, y: r.y, w: r.w, h: r.h } : null;
});

/** The list inside the page: the region inside the page's, in CSS pixels [x, y, w, h]. */
const listOf = (page) => page.evaluate(() => {
  const all = [...([...globalThis.__wpfntScroll.regions.values()][0]?.values() ?? [])].sort((a, b) => b.w * b.h - a.w * a.h);
  return all.length > 1 ? [all[1].x, all[1].y, all[1].w, all[1].h].map((v) => v / devicePixelRatio) : null;
});

const settled = (page) => until(async () => {
  const r = await region(page);
  return r && r.pending === 0 && r.posY === r.targetY && Math.abs(r.showY - r.targetY) < 1 && !(await page.evaluate(() => globalThis.__wpfntScroll.flinging));
}, 8000);

async function serverOffset(scale) {
  const answer = mcp('get', 'page', 'VerticalOffset');
  const offset = Number(answer?.values?.VerticalOffset?.value);
  if (!Number.isFinite(offset)) {
    console.log(`  (MCP: ${JSON.stringify(answer)})`);
  }

  return Number.isFinite(offset) ? Math.round(offset * scale) : NaN;
}

(async () => {
  const proxy = await slowLink(new URL(url));
  const slowUrl = new URL(url);
  slowUrl.port = String(proxy.address().port);
  const browser = await chromium.launch();
  try {
    for (const device of ['iPhone 13', 'Pixel 7']) {
      const context = await browser.newContext({ ...devices[device] });
      const page = await context.newPage();
      await page.goto(slowUrl.href);
      check(await until(() => shows(page), 30000), `${device}: the probe is the page (${DELAY} ms each way)`);
      check(await until(async () => (await region(page))?.wheel > 0, 20000), `${device}: the frames carry the page's scroll region`);
      await page.waitForTimeout(1500);
      const [w, h] = await page.evaluate(() => [innerWidth, innerHeight]);
      const cdp = await context.newCDPSession(page);
      const scale = await page.evaluate(() => devicePixelRatio);

      // A fling: 250 CSS pixels in 100 ms, lifted while moving, on the rows above the list.
      await record(page, [w * 0.05, w * 0.95, h * 0.05, h * 0.95]);
      const quick = await drag(page, cdp, w * 0.8, h * 0.45, -250, 100);
      const flinging = await page.evaluate(() => globalThis.__wpfntScroll.flinging);
      await page.screenshot({ path: `${results}/scroll-${device.replace(' ', '')}-lift.png` });
      await page.waitForTimeout(1000);
      await page.screenshot({ path: `${results}/scroll-${device.replace(' ', '')}-1s.png` });
      check(await settled(page), `${device}: the fling settles on the server's position`);
      let s = summary(await takeRecord(page), quick, 1);
      console.log(`  fling: ${JSON.stringify(s)}`);
      check(flinging, `${device}: the page runs the fling after the lift`);
      check(s.backward === 0, `${device}: no frame of the fling goes backwards (${s.backward})`);
      check(s.expected > 0 && s.afterLift > 0.5 * s.expected, `${device}: the content moves on after the lift (${s.afterLift} device pixels)`);
      check(Math.abs(s.end - (s.panned + s.expected)) <= 0.15 * (s.panned + s.expected), `${device}: as far as the finger and its speed give (${s.end} of ${s.panned} panned + ${s.expected} flung device pixels)`);
      let r = await region(page);
      check(Math.abs((await serverOffset(scale)) - r.posY) <= 1, `${device}: the server applied the page's fling (its offset is the region's position)`);

      // A slow drag up: 150 CSS pixels in 1.5 s, on the rows above the list.
      const beforeSlow = (await region(page)).posY;
      await record(page, [w * 0.05, w * 0.95, h * 0.05, h * 0.95]);
      const slow = await drag(page, cdp, w * 0.8, h * 0.35, -150, 1500);
      check(await settled(page), `${device}: the slow drag settles on the server's position`);
      s = summary(await takeRecord(page), slow, 1);
      console.log(`  slow drag: ${JSON.stringify(s)}`);
      check(s.backward === 0, `${device}: no frame of the slow drag goes backwards (${s.backward})`);
      check(s.lag <= 12 * scale, `${device}: the content follows the finger at once (at most ${s.lag} device pixels behind; one round trip was ${Math.round(0.2 * 2 * DELAY * scale)})`);
      r = await region(page);
      check(Math.abs(s.end - (r.posY - beforeSlow)) <= 2 * scale, `${device}: the page moved as far as the server scrolled (${s.end}, ${r.posY - beforeSlow})`);
      check(Math.abs((await serverOffset(scale)) - r.posY) <= 1, `${device}: the region's position is the scroll viewer's offset`);

      // The list inside the page: a fling there keeps moving after the lift (the page runs
      // it, by whole items), and the page does not move.
      let list = null;
      for (let i = 0; i < 40; i++) {
        list = await listOf(page);
        if (list && list[1] < h * 0.3 && list[3] > 200) {
          break;
        }

        await drag(page, cdp, w * 0.9, h * 0.6, list && list[1] < h * 0.3 ? 60 : -60, 300);
        await settled(page);
      }

      check(!!list, `${device}: the list is on screen (${JSON.stringify(list)})`);
      if (list) {
        await page.waitForTimeout(500);
        const pagePosition = (await region(page)).posY;
        await record(page, [list[0] + 4, list[0] + list[2] - 4, list[1] + 4, list[1] + list[3] - 4]);
        const listFling = await drag(page, cdp, list[0] + (list[2] * 0.3), list[1] + (list[3] * 0.85), -200, 100);
        await page.waitForTimeout(1500);
        await until(async () => !(await page.evaluate(() => globalThis.__wpfntScroll.flinging)), 4000);
        await page.waitForTimeout(1000);
        s = summary(await takeRecord(page), listFling, 1);
        console.log(`  list fling: ${JSON.stringify(s)}`);
        check(s.backward === 0, `${device}: no frame of the list's fling goes backwards (${s.backward})`);
        check(s.after1s - s.atLift > 50 * scale, `${device}: the list keeps moving after the lift (${s.after1s - s.atLift} device pixels in the second after it)`);
        check(Math.abs((await region(page)).posY - pagePosition) <= 1, `${device}: the page around the list did not move`);
      }

      await context.close();
      await new Promise((r) => setTimeout(r, 3000));   // its session ends (serve's --leave 1): one Probe in the MCP
    }

    // The wheel in a desktop browser: the page moves by WPF's wheel step before the server's frame comes.
    const page = await browser.newPage({ viewport: { width: 1024, height: 700 } });
    await page.goto(slowUrl.href);
    check(await until(async () => (await region(page))?.wheel > 0, 30000), 'desktop: the page has its scroll region');
    await page.waitForTimeout(1500);
    const before = await region(page);
    await page.mouse.move(900, 350);
    await page.mouse.wheel(0, 100);
    await page.waitForTimeout(40);
    const early = await region(page);
    check(early.posY === before.posY && early.targetY === before.posY + before.wheel, `desktop: a wheel notch moves the page by WPF's step (${before.wheel} device pixels) before the server answers (${JSON.stringify([before.posY, early.posY, early.targetY])})`);
    check(await settled(page), 'desktop: the wheel settles');
    const after = await region(page);
    check(after.posY === before.posY + before.wheel, `desktop: the server scrolled as predicted (${after.posY})`);
    await page.close();
  } finally {
    await browser.close();
    proxy.close();
  }

  finish('scroll');
})();
