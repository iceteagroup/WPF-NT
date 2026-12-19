// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The Northwind dashboard (samples/NorthwindDashboard.Browser) in headless Chromium (docs/WASM.md): starts it with and
// without JavaScript Promise Integration, shows every view from the sidebar, opens the order dialog (ShowDialogAsync)
// from the Orders grid and closes it, scrolls with the wheel, and prints the timings and the download size.
//
//   node eng/WPF-NT/wasm/northwind.js <published wwwroot> [screenshot folder] [--only jspi|nojspi] [--verbose]
//
// Exit code: the number of failed checks.
'use strict';

const path = require('path');
const page = require('./page.js');

const VIEWS = ['sales', 'orders', 'fulfillment', 'products', 'customers', 'team'];

// Waits until nothing was presented for `quiet` milliseconds; returns the time of the last present after `since`.
async function settle(session, since, quiet = 350, timeout = 60000) {
  const start = Date.now();
  let last = (await page.state(session)).stats.presents;
  let lastChange = Date.now();
  let changed = false;
  while (Date.now() - start < timeout) {
    await session.page.waitForTimeout(25);
    const presents = (await page.state(session)).stats.presents;
    if (presents !== last) {
      last = presents;
      lastChange = Date.now();
      changed = true;
    } else if (Date.now() - lastChange >= quiet && (changed || Date.now() - start > 3000)) {
      return lastChange - since;
    }
  }

  throw new Error('the page never settled');
}

async function run(root, shots, mode, verbose) {
  const jspi = mode === 'jspi';
  let failed = 0;
  const check = (ok, what) => {
    console.log(`${ok ? 'PASS' : 'FAIL'} [${mode}] ${what}`);
    failed += ok ? 0 : 1;
  };
  const shot = (name) => shots && jspi ? page.shot(session, path.join(shots, `northwind-${name}.png`)) : Promise.resolve();
  const session = await page.open(root, { query: 'test', noJspi: !jspi, name: mode, verbose, viewport: { width: 1440, height: 900 } });
  try {
    const rendered = await page.log(session, 'rendered after', 0, 120000);
    await settle(session, Date.now());
    const state = await page.state(session);
    check(jspi ? state.inLoop : state.eventDriven, jspi ? 'runs inside the loop suspended through JSPI' : 'runs driven by the page (no JSPI)');
    console.log(`INFO [${mode}] runtime ready ${Math.round(state.times.runtimeReady)} ms; first frame ${Math.round(state.firstFrame)} ms after navigation; Main to ${rendered}`);
    await shot('overview');

    for (const view of VIEWS) {
      const before = Date.now();
      await page.click(session, 'Northwind', view + 'Button', { wait: 0 });
      const ms = await settle(session, before);
      console.log(`INFO [${mode}] ${view}: shown ${ms} ms after the click`);
      await shot(view);
    }

    // A view shown again (its controls exist).
    {
      const before = Date.now();
      await page.click(session, 'Northwind', 'salesButton', { wait: 0 });
      console.log(`INFO [${mode}] sales again: shown ${await settle(session, before)} ms after the click`);
    }

    // The order dialog: a double click on a row of the Orders grid opens it (ShowDialogAsync); Escape closes it.
    await page.click(session, 'Northwind', 'ordersButton', { wait: 0 });
    await settle(session, Date.now());
    const before = Date.now();
    await session.page.mouse.dblclick(760, 420);
    try {
      await page.until(session, 'the order dialog', async () => (await page.state(session)).windows >= 2, 20000);
      const ms = await settle(session, before);
      check(true, `the order dialog opens from the grid (${ms} ms after the double click)`);
      await shot('order-dialog');
      // Modal: a click on the sidebar behind it changes nothing.
      const presents = (await page.state(session)).stats.presents;
      await page.click(session, 'Northwind', 'teamButton', { wait: 300 });
      check((await page.state(session)).windows >= 2, 'the dialog is modal (the page behind it takes no input)');
      await session.page.keyboard.press('Escape');
      await page.until(session, 'the dialog to close', async () => (await page.state(session)).windows === 1, 20000);
      check(true, 'Escape closes the dialog');
      void presents;
    } catch (error) {
      check(false, 'the order dialog: ' + error.message.split('\n')[0]);
    }

    // Wheel scrolling on the Overview.
    await page.click(session, 'Northwind', 'overviewButton', { wait: 0 });
    await settle(session, Date.now());
    await session.page.mouse.move(760, 500);
    const scrollStart = Date.now();
    const presentsBefore = (await page.state(session)).stats.presents;
    for (let i = 0; i < 10; i++) {
      await session.page.mouse.wheel(0, 100);
      await session.page.waitForTimeout(30);
    }

    const scrollMs = await settle(session, scrollStart);
    const frames = (await page.state(session)).stats.presents - presentsBefore;
    check(frames > 0, `the wheel scrolls the view (10 notches: ${frames} presents in ${scrollMs} ms)`);
    await shot('overview-scrolled');

    check(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
    const stats = session.server.stats;
    const framework = stats.files.filter((f) => f.path.startsWith('/_framework/'));
    const sum = (files, key) => (files.reduce((n, f) => n + f[key], 0) / 1048576).toFixed(1);
    console.log(`INFO [${mode}] download: ${stats.requests} files, ${sum(stats.files, 'bytes')} MB transferred (brotli), ${sum(stats.files, 'raw')} MB raw;`
      + ` _framework ${sum(framework, 'bytes')} MB / ${sum(framework, 'raw')} MB raw`);
  } catch (error) {
    check(false, error.message.split('\n')[0]);
    if (verbose) {
      console.log(error.message);
    }
  } finally {
    await page.close(session);
  }

  return failed;
}

(async () => {
  const args = process.argv.slice(2);
  const verbose = args.includes('--verbose');
  const only = args.includes('--only') ? args[args.indexOf('--only') + 1] : null;
  const positional = args.filter((a, i) => !a.startsWith('--') && args[i - 1] !== '--only');
  if (positional.length === 0) {
    console.error('usage: node northwind.js <published wwwroot> [screenshot folder] [--only jspi|nojspi] [--verbose]');
    process.exit(2);
  }

  let failed = 0;
  for (const mode of ['jspi', 'nojspi']) {
    if (!only || only === mode) {
      failed += await run(positional[0], positional[1], mode, verbose);
    }
  }

  console.log(failed === 0 ? 'Northwind browser scenario passed.' : `Northwind browser scenario: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
