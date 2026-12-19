// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The browser API in a remote session (docs/REMOTE.md, "The browser API"), run by tests/remote/run.sh with
// tests/remote/apps/RemoteProbe: its "Probe the browser" button runs WpfNt.Web.Browser and WpfNt.Devices.Device on the
// server and writes what they gave in a text box, read through the application's MCP and compared with the page's own
// answers: Browser.Info (user agent, address, query, languages, time zone, culture, features), EvalAsync (values,
// promises, undefined, an exception, the page's title), Storage (a key the page had before the session, a key written,
// removed, the keys), and every module of WpfNt.Devices.Device the page implements: Preferences in the page's
// localStorage (typed values, named stores), the share sheet (navigator.share), vibration and haptic feedback
// (navigator.vibrate), the location (navigator.geolocation, the context's position), the launcher (links in a new tab,
// no javascript: link, a file of the application downloaded), and the composers and the dialer and the map as links the
// page opens (sms:, mailto:, tel:, a map web page); the modules a page does not have say so. The page's share sheet,
// vibration and window.open are recorded by an init script.
//
//   node browser.js <url of the probe> <results dir> <MCP name> <wpf-nt command...>

const { chromium } = require('playwright');
const { check, finish, until, mcpOf, shows } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1024, height: 700 }, locale: 'de-AT', timezoneId: 'Europe/Vienna' });
    const path = new URL(url).pathname;
    // A key of the application in the page's localStorage before the session starts (Browser.Storage reads it at once).
    await context.addInitScript((prefix) => localStorage.setItem(prefix + 'seed', 'planted'), `wpf-nt:${path}:`);
    // What Device asks of the page, recorded: the share sheet (accepted), vibrations, and the links other than web pages
    // (mail, phone, text messages: no app here); web pages still open.
    await context.addInitScript(() => {
      window.__shared = [];
      window.__vibrations = [];
      window.__opened = [];
      navigator.share = (data) => { window.__shared.push(data); return Promise.resolve(); };
      navigator.vibrate = (pattern) => { window.__vibrations.push(pattern); return true; };
      const open = window.open.bind(window);
      window.open = (uri, ...rest) => {
        window.__opened.push(String(uri));
        return /^https?:/i.test(String(uri)) && !/google\.com\/maps/.test(String(uri)) ? open(uri, ...rest) : null;
      };
    });
    await context.grantPermissions(['geolocation']);
    await context.setGeolocation({ latitude: 48.2082, longitude: 16.3738, accuracy: 20 });
    await context.route('https://example.com/**', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: '<title>opened</title>' }));
    const page = await context.newPage();
    const address = new URL(url);
    address.search = '?probe=1&who=a+b%20c';
    await page.goto(address.href);
    check(await until(() => shows(page), 30000), 'the probe is the page');
    check(await until(() => mcp('info')?.platform === 'Remote', 30000), 'the probe runs on the server (MCP answers)');
    await page.waitForTimeout(1500);

    const button = mcp.centre('probeButton');
    check(!!button, 'the Probe button is found');
    const downloads = [];
    page.on('download', (d) => downloads.push(d.suggestedFilename()));
    const popup = context.waitForEvent('page', { timeout: 20000 }).catch(() => null);
    await page.mouse.click(button.x, button.y);
    let text = null;
    await until(() => { text = mcp.text('result'); return !!text && text.startsWith('{'); }, 20000);
    const found = text ? JSON.parse(text) : {};
    console.log(`  ${text}`);
    const own = await page.evaluate(() => ({
      ua: navigator.userAgent, url: location.href, languages: [...navigator.languages], title: document.title,
      timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, vibrate: typeof navigator.vibrate === 'function',
      share: typeof navigator.share === 'function',
    }));

    check(found.available === true, 'Browser.IsAvailable');
    check(found.ua === own.ua, 'Info.UserAgent is the page\'s');
    check(found.url === own.url, `Info.Url is the page's (${found.url})`);
    check(found.query?.probe === '1' && found.query?.who === 'a b c', `QueryParameters (${JSON.stringify(found.query)})`);
    check(JSON.stringify(found.languages) === JSON.stringify(own.languages), `Info.Languages (${found.languages})`);
    check(found.timeZone === 'Europe/Vienna' && found.timeZone === own.timeZone, `Info.TimeZone (${found.timeZone})`);
    check(found.culture === 'de-AT', `Browser.Culture (${found.culture})`);
    check(found.mobile === false && typeof found.os === 'string', `Info.IsMobile, OperatingSystem (${found.os})`);
    check(Array.isArray(found.features) && found.features.includes('geolocation') && found.features.includes('vibrate') === own.vibrate, `Info.Features (${found.features})`);
    check(found.sum === '3', `EvalAsync: a value as JSON (${found.sum})`);
    check(found.promise === '{"a":1}', `EvalAsync: a promise is awaited (${found.promise})`);
    check(found.undefined === null, 'EvalAsync: undefined is null');
    check(found.throws === 'error: boom', `EvalAsync: an exception is a BrowserScriptException (${found.throws})`);
    check(found.title === JSON.stringify(own.title), `EvalAsync: the page's title (${found.title})`);
    check(found.seed === 'planted', 'Storage: a key the page had before the session, read at once');
    check(JSON.stringify(found.keys) === JSON.stringify(['seed', 'written']), `Storage.Keys (${found.keys})`);
    const prefix = `wpf-nt:${path}:`;
    const stored = await page.evaluate((prefix) => ({
      written: localStorage.getItem(prefix + 'written'), gone: localStorage.getItem(prefix + 'gone'), theme: localStorage.getItem(prefix + 'preferences/theme'),
    }), prefix);
    check(stored.written === 'by the application', 'Storage: a key the application wrote is in the page\'s localStorage');
    check(stored.gone === null, 'Storage: a key it removed is gone from the page');
    check(found.preference === 'dark' && stored.theme === 'dark', 'Device.Preferences: in the page\'s localStorage');
    const typed = await page.evaluate((prefix) => ({ count: localStorage.getItem(prefix + 'preferences/count'), name: localStorage.getItem(prefix + 'preferences/profile/name') }), prefix);
    check(found.typed === '42 0.25 Ada' && typed.count === '42', `Device.Preferences: typed values, a named store (${found.typed})`);
    check(found.cleared === true && typed.name === null, 'Device.Preferences: Clear(sharedName) empties that store only');
    check(found.valid === true, 'Device.Valid in a page');
    check(found.vibrate === own.vibrate && found.share === own.share && found.geolocation === true, 'Device: Vibration, Sharing and Geolocation say what the browser has');
    await until(async () => downloads.length >= 2, 10000);
    check(found.download === true && downloads.includes('probe.txt'), `Browser.Download: the page downloads it (${downloads})`);
    check(found.openFile === true && downloads.includes('launched.txt'), 'Device.Launcher.OpenFileAsync: the page downloads the file');
    check(found.canOpen === 'True False', `Device.Launcher.CanOpenAsync: tel: yes, an app scheme no (${found.canOpen})`);
    const recorded = await page.evaluate(() => ({ shared: window.__shared, vibrations: window.__vibrations, opened: window.__opened }));
    console.log(`  ${JSON.stringify(recorded)}`);
    check(found.shared === true && found.sharedUri === true && recorded.shared[0]?.title === 'Probe' && recorded.shared[0]?.text === 'shared text'
      && recorded.shared[1]?.url === 'https://example.com/shared', 'Device.Sharing: the page\'s share sheet, text and link');
    check(JSON.stringify(recorded.vibrations) === '[200,50]', `Device.Vibration and HapticFeedback: navigator.vibrate (${JSON.stringify(recorded.vibrations)})`);
    check(found.location === '48.2082 16.3738' && found.lastLocation === 48.2082, `Device.Geolocation: the page\'s position (${found.location})`);
    check(found.listening === false, 'Device.Geolocation: a page does not listen');
    check(found.sms === 'True False True' && recorded.opened.includes('sms:%2B1555?body=hello%20there'), `Device.Sms: an sms: link (${found.sms})`);
    check(found.email === true && recorded.opened.includes('mailto:a@example.com?subject=Subject&body=Body'), 'Device.Email: a mailto: link');
    check(found.dialer === true && recorded.opened.includes('tel:+1555010'), 'Device.PhoneDialer: a tel: link of the digits');
    check(found.map === true && recorded.opened.some((u) => u.startsWith('https://www.google.com/maps/search/?api=1&query=41.9%2C12.5')), 'Device.Map: the map web page');
    check(found.unsupported === true, 'Device: the modules a page does not have say so');
    const opened = await popup;
    if (opened) {
      await opened.waitForLoadState().catch(() => {});
    }

    check(found.open === true && opened?.url() === 'https://example.com/opened', `Device.Launcher: a link opens in a new tab (${opened?.url()})`);
    check(found.openScript === false, 'Device.Launcher: a javascript: link is not opened');
    await context.close();
  } finally {
    await browser.close();
  }

  finish('browser');
})();
