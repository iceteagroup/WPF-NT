// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The assemblies loaded after startup (docs/WASM.md) with samples/HelloWasm in headless Chromium, an interpreter
// build: they are downloaded in the background; an assembly needed before its download has finished (the background
// download is turned off for that) is waited for with JavaScript Promise Integration; without it the load fails and
// the console names BrowserApplication.LoadAssembliesAsync, which then loads it.
//
//   node eng/WPF-NT/wasm/lazy.js <published wwwroot>
//
// Exit code: the number of failed checks.
'use strict';

const { serve } = require('./serve.js');

const NAME = 'PresentationFramework.Luna';
let failed = 0;

function check(ok, what) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  failed += ok ? 0 : 1;
}

async function run(root, query, options) {
  const { chromium } = require('playwright');
  const server = await serve(root);
  const browser = await chromium.launch();
  const page = await (await browser.newContext({ viewport: { width: 1000, height: 700 } })).newPage();
  await page.addInitScript((o) => {
    globalThis.__wpfntNoLazyPreload = !o.background;
    if (!o.jspi) {
      delete WebAssembly.Suspending;
      delete WebAssembly.promising;
    }
  }, options);
  const logs = [];
  const lines = [];
  page.on('console', (message) => {
    lines.push(message.text());
    if (message.text().startsWith('WPFNT-LOG ')) {
      logs.push(message.text().substring(10));
    }
  });
  await page.goto(`http://127.0.0.1:${server.address().port}/?test${query ? '&' + query : ''}`);
  const start = Date.now();
  while (Date.now() - start < 90000 && !logs.some((l) => l.startsWith('loaded Hello'))) {
    await page.waitForTimeout(100);
  }

  await page.waitForTimeout(options.background ? 3000 : 300);
  const state = await page.evaluate(() => ({
    lazy: (globalThis.__wpfnt.runtime.getConfig().resources.lazyAssembly || []).length,
    downloaded: globalThis.__wpfnt.lazyFetches.size, marks: globalThis.__wpfnt.marks,
  }));
  const requested = server.stats.files.filter((f) => f.path.includes(NAME + '.')).length;
  await browser.close();
  await new Promise((resolve) => server.close(resolve));
  return { logs, lines, state, requested, started: logs.some((l) => l.startsWith('loaded Hello')) };
}

(async () => {
  const root = process.argv[2];
  if (!root) {
    console.error('usage: node lazy.js <published wwwroot>');
    process.exit(2);
  }

  let r = await run(root, '', { jspi: true, background: true });
  check(r.started && r.state.lazy > 0 && r.state.downloaded === r.state.lazy && r.state.marks['lazy-assemblies-downloaded'] > r.state.marks['runtime-ready'],
    `${r.state.lazy} assemblies are not part of the startup download and are downloaded in the background (${r.state.downloaded} done)`);

  r = await run(root, '', { jspi: true, background: false });
  check(r.started && r.state.downloaded === 0 && r.requested === 0, 'the application starts without any of them');

  r = await run(root, 'load=' + NAME, { jspi: true, background: false });
  check(r.started && r.logs.includes(`load ${NAME}: ${NAME}`) && r.requested === 1,
    'with JSPI, an assembly needed before its download is waited for and loaded');

  r = await run(root, 'load=' + NAME, { jspi: false, background: false });
  const line = r.lines.find((l) => l.includes('WPF NT: the assembly')) || '';
  check(r.started && r.logs.some((l) => l.startsWith(`load ${NAME} failed`)) && line.includes('LoadAssembliesAsync') && line.includes('WpfNtBrowserLazyAssembly'),
    'without JSPI, the load fails (FileNotFoundException), the console names LoadAssembliesAsync and the project item, and the application goes on');

  r = await run(root, `loadAsync=${NAME}&load=${NAME}`, { jspi: false, background: false });
  check(r.started && r.logs.includes(`loadAsync ${NAME}: 1`) && r.logs.includes(`load ${NAME}: ${NAME}`),
    'without JSPI, BrowserApplication.LoadAssembliesAsync downloads and loads it');

  console.log(failed === 0 ? 'Lazy assembly test passed.' : `Lazy assembly test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
