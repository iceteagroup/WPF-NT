// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The browser API in a WebAssembly page (docs/WASM.md, "The page: Browser and Device") with samples/HelloWasm in
// headless Chromium: opened with ?test&browserApi, the application runs WpfNt.Web.Browser and WpfNt.Devices.Device
// before its window and logs what they gave ("WPFNT-LOG browser-api {...}"); checked against the page's own answers.
// The remote backend's side is tests/remote/browser.js.
//
//   node eng/WPF-NT/wasm/browser-api.js <published wwwroot>
//
// Exit code: the number of failed checks.
'use strict';

const { serve } = require('./serve.js');

let failed = 0;

function check(ok, what) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  failed += ok ? 0 : 1;
}

(async () => {
  const { chromium } = require('playwright');
  const server = await serve(process.argv[2]);
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1000, height: 700 }, locale: 'de-AT', timezoneId: 'Europe/Vienna' });
  // The share sheet, recorded (accepted); the position the page's navigator.geolocation gives.
  await context.addInitScript(() => {
    window.__shared = [];
    navigator.share = (data) => { window.__shared.push(data); return Promise.resolve(); };
  });
  await context.grantPermissions(['geolocation']);
  await context.setGeolocation({ latitude: 48.2082, longitude: 16.3738, accuracy: 20 });
  const page = await context.newPage();
  let line = null;
  page.on('console', (message) => {
    if (process.env.TRACE) console.log('console:', message.text().slice(0, 300));
    if (message.text().startsWith('WPFNT-LOG browser-api ')) {
      line = message.text().substring('WPFNT-LOG browser-api '.length);
    }
  });
  await page.goto(`http://127.0.0.1:${server.address().port}/?test&browserApi&who=a+b`);
  const start = Date.now();
  while (Date.now() - start < 120000 && !line) {
    await page.waitForTimeout(200);
  }

  console.log(line);
  const found = line ? JSON.parse(line) : {};
  const own = await page.evaluate(() => ({
    ua: navigator.userAgent, url: location.href, languages: [...navigator.languages],
    written: localStorage.getItem(`wpf-nt:${location.pathname}:written`), theme: localStorage.getItem(`wpf-nt:${location.pathname}:preferences/theme`),
    count: localStorage.getItem(`wpf-nt:${location.pathname}:preferences/count`), shared: window.__shared,
  }));
  check(found.available === true, 'Browser.IsAvailable');
  check(found.ua === own.ua && found.url === own.url, 'Info: the user agent and the address are the page\'s');
  check(found.query?.who === 'a b', `QueryParameters (${JSON.stringify(found.query)})`);
  check(JSON.stringify(found.languages) === JSON.stringify(own.languages) && found.timeZone === 'Europe/Vienna', 'Info: the languages and the time zone');
  check(found.sum === '3' && found.promise === '{"a":1}', 'EvalAsync: values as JSON, a promise awaited');
  check(found.throws === 'error: boom', `EvalAsync: an exception is a BrowserScriptException (${found.throws})`);
  check(found.stored === 'by the application' && own.written === 'by the application' && found.keys?.includes('written'), 'Storage: in the page\'s localStorage');
  check(found.preference === 'dark' && own.theme === 'dark', 'Device.Preferences: in the page\'s localStorage');
  check(found.geolocation === true, 'Device.Geolocation.IsSupported');
  check(found.valid === true && found.count === '42' && own.count === '42', 'Device.Valid; Device.Preferences: a typed value');
  check(found.canOpen === true, 'Device.Launcher.CanOpenAsync: tel: yes, an app scheme no');
  check(found.location === '48.2082 16.3738', `Device.Geolocation.GetLocationAsync: the page's position (${found.location})`);
  check(found.shared === true && own.shared?.[0]?.text === 'shared text', 'Device.Sharing: the page\'s share sheet');
  await browser.close();
  await new Promise((resolve) => server.close(resolve));
  console.log(`browser-api: ${failed} failed`);
  process.exit(failed);
})();
