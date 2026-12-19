// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Measures a published WPF NT browser sample in headless Chromium (docs/WASM.md, "Sizes and timings"): the download,
// the startup marks of wpf-nt.js (where the time to the first frame goes), and the time from an input to its frame.
//
//   node eng/WPF-NT/wasm/bench.js hello|northwind <published wwwroot> [--runs 3] [--nojspi] [--scale 2] [--json file]
//
// hello (samples/HelloWasm): startup, pointer moves over the buttons (hover frames), a click.
// northwind (samples/NorthwindDashboard.Browser): startup, every view shown the first time, a view shown again, wheel
// notches and pointer moves on the Orders grid.
//
// Times are medians over the runs; every run is a fresh browser (nothing cached, the precompressed files served from
// localhost, so there is no network time: the download column is what a network adds).
'use strict';

const fs = require('fs');
const page = require('./page.js');

const median = (values) => {
  const sorted = values.filter((v) => Number.isFinite(v)).sort((a, b) => a - b);
  return sorted.length === 0 ? NaN : sorted[Math.floor((sorted.length - 1) / 2)];
};
const round = (value, digits = 0) => Number.isFinite(value) ? Number(value.toFixed(digits)) : null;

async function presents(session) {
  return (await page.state(session)).stats.presents;
}

// Waits until nothing was presented for `quiet` milliseconds; returns the time from `since` to the last present.
async function settle(session, since, quiet = 300, timeout = 60000) {
  const start = Date.now();
  let last = await presents(session);
  let lastChange = Date.now();
  let changed = false;
  while (Date.now() - start < timeout) {
    await session.page.waitForTimeout(20);
    const now = await presents(session);
    if (now !== last) {
      last = now;
      lastChange = Date.now();
      changed = true;
    } else if (Date.now() - lastChange >= quiet && (changed || Date.now() - start > 2500)) {
      return lastChange - since;
    }
  }

  throw new Error('the page never settled');
}

// The time from each input to the frame that followed it (wpf-nt.js records it): the inputs are spaced so that each
// gets its own frame.
async function latencies(session, count, input, spacing = 120) {
  await session.page.evaluate(() => { globalThis.__wpfnt.stats.latencies.length = 0; globalThis.__wpfnt.inputTime = 0; });
  for (let i = 0; i < count; i++) {
    await input(i);
    await session.page.waitForTimeout(spacing);
  }

  await session.page.waitForTimeout(300);
  return session.page.evaluate(() => globalThis.__wpfnt.stats.latencies.slice());
}

async function startup(session, readyLog, animated) {
  await page.log(session, readyLog, 0, 180000);
  // A page with a running animation never settles: a fixed pause there.
  await (animated ? session.page.waitForTimeout(1500) : settle(session, Date.now()));
  return session.page.evaluate(() => {
    const s = globalThis.__wpfnt;
    const resources = performance.getEntriesByType('resource');
    const framework = resources.filter((r) => r.name.includes('/_framework/'));
    return {
      marks: s.marks,
      downloadEnd: Math.max(0, ...framework.map((r) => r.responseEnd)),
      fontsEnd: Math.max(0, ...resources.filter((r) => /\.(ttf|otf|woff2?)(\?|$)/.test(r.name)).map((r) => r.responseEnd)),
      waitKind: s.waitKind, inLoop: s.inLoop, eventDriven: s.eventDriven,
    };
  });
}

// The download: everything, and what the first frame waits for (without the assemblies loaded after startup).
async function download(session) {
  const lazy = await session.page.evaluate(() => globalThis.__wpfnt.runtime ? (globalThis.__wpfnt.runtime.getConfig().resources?.lazyAssembly || []).map((a) => (a.name || a.virtualPath)) : []);
  const isLazy = (file) => lazy.some((name) => file.path.endsWith('/' + name));
  const files = session.server.stats.files;
  const sum = (list, key) => list.reduce((n, f) => n + f[key], 0) / 1048576;
  const startup = files.filter((f) => !isLazy(f));
  const native = files.filter((f) => /dotnet\.native\..*wasm$/.test(f.path));
  return {
    files: files.length, brotli: round(sum(files, 'bytes'), 2), raw: round(sum(files, 'raw'), 2),
    startupFiles: startup.length, startupBrotli: round(sum(startup, 'bytes'), 2), startupRaw: round(sum(startup, 'raw'), 2),
    nativeBrotli: round(sum(native, 'bytes'), 2), nativeRaw: round(sum(native, 'raw'), 2),
    largest: files.slice().sort((a, b) => b.bytes - a.bytes).slice(0, 8).map((f) => `${f.path.replace('/_framework/', '')} ${(f.bytes / 1048576).toFixed(2)}`),
  };
}

async function hello(root, options) {
  const session = await page.open(root, { query: 'test', noJspi: options.noJspi, name: 'hello', deviceScaleFactor: options.scale });
  try {
    const main = 'Hello, WPF NT in WebAssembly';
    const result = { startup: await startup(session, 'loaded ' + main, true), download: await download(session) };
    const a = await page.center(session, main, 'Click');
    const b = await page.center(session, main, 'DialogAsync');
    // Hover: the pointer alternates between two buttons (each move repaints both).
    result.hover = await latencies(session, 20, (i) => session.page.mouse.move(i % 2 ? a.x : b.x, i % 2 ? a.y : b.y));
    result.click = await latencies(session, 10, () => session.page.mouse.click(a.x, a.y), 200);
    const from = session.logs.length;
    const before = Date.now();
    await page.click(session, main, 'DialogAsync', { wait: 0 });
    await page.log(session, 'loaded New order', from);
    result.dialog = Date.now() - before;
    return result;
  } finally {
    await page.close(session);
  }
}

async function northwind(root, options) {
  const session = await page.open(root, { query: 'test', noJspi: options.noJspi, name: 'northwind', viewport: { width: 1440, height: 900 }, deviceScaleFactor: options.scale });
  try {
    const result = { startup: await startup(session, 'rendered after'), download: await download(session), views: {} };
    for (const view of ['sales', 'orders', 'fulfillment', 'products', 'customers', 'team']) {
      const before = Date.now();
      await page.click(session, 'Northwind', view + 'Button', { wait: 0 });
      result.views[view] = await settle(session, before);
    }

    const again = [];
    for (const view of ['sales', 'orders', 'sales', 'orders']) {
      const before = Date.now();
      await page.click(session, 'Northwind', view + 'Button', { wait: 0 });
      again.push(await settle(session, before));
    }

    result.again = median(again);
    // The Orders grid: wheel notches (a scroll step each) and pointer moves from row to row (hover).
    await session.page.mouse.move(760, 500);
    await session.page.waitForTimeout(300);
    result.scroll = await latencies(session, 20, () => session.page.mouse.wheel(0, 100));
    result.hover = await latencies(session, 20, (i) => session.page.mouse.move(700 + (i % 3) * 40, 380 + (i % 8) * 36));
    return result;
  } finally {
    await page.close(session);
  }
}

(async () => {
  const args = process.argv.slice(2);
  const value = (name, fallback) => args.includes(name) ? args[args.indexOf(name) + 1] : fallback;
  const [kind, root] = args;
  if (!root || (kind !== 'hello' && kind !== 'northwind')) {
    console.error('usage: node bench.js hello|northwind <published wwwroot> [--runs 3] [--nojspi] [--scale 2] [--json file]');
    process.exit(2);
  }

  const options = { noJspi: args.includes('--nojspi'), scale: Number(value('--scale', 1)) };
  const runs = [];
  const count = Number(value('--runs', 3));
  for (let i = 0; i < count; i++) {
    runs.push(await (kind === 'hello' ? hello : northwind)(root, options));
  }

  const marks = {};
  for (const name of Object.keys(runs[0].startup.marks)) {
    marks[name] = round(median(runs.map((r) => r.startup.marks[name])));
  }

  const summary = {
    kind, root, runs: count, jspi: !options.noJspi, scale: options.scale, waitKind: runs[0].startup.waitKind,
    download: runs[0].download,
    downloadEnd: round(median(runs.map((r) => r.startup.downloadEnd))),
    fontsEnd: round(median(runs.map((r) => r.startup.fontsEnd))),
    marks,
    hoverFrame: round(median(runs.flatMap((r) => r.hover)), 1),
    hoverFrameMax: round(Math.max(...runs.flatMap((r) => r.hover)), 1),
  };
  if (kind === 'hello') {
    summary.clickFrame = round(median(runs.flatMap((r) => r.click)), 1);
    summary.dialog = round(median(runs.map((r) => r.dialog)));
  } else {
    summary.firstViews = {};
    for (const view of Object.keys(runs[0].views)) {
      summary.firstViews[view] = round(median(runs.map((r) => r.views[view])));
    }

    summary.viewAgain = round(median(runs.map((r) => r.again)));
    summary.scrollFrame = round(median(runs.flatMap((r) => r.scroll)), 1);
    summary.scrollFrameMax = round(Math.max(...runs.flatMap((r) => r.scroll)), 1);
  }

  console.log(JSON.stringify(summary, null, 2));
  if (value('--json')) {
    fs.writeFileSync(value('--json'), JSON.stringify({ summary, runs }, null, 2));
  }
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
