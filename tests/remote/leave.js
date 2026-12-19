// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// Closing the tab and reloading it (docs/REMOTE.md), run by tests/remote/run.sh with wpf-nt serve started with
// --leave <seconds>:
//
// - a reload: the browser asks first; the same instance goes on, also after the leave time has passed;
// - closing the tab: the browser asks first; the application ends within the leave time (exit code 0).
//
//   node leave.js <url> <serve log> <leave seconds> <x> <y>    (x, y: somewhere to click in the page, harmlessly)

const { chromium } = require('playwright');
const { check, finish, until, serveLog, shows } = require('./common');

const [url, logFile, leaveText, xText, yText] = process.argv.slice(2);
const leave = Number(leaveText);
const log = serveLog(logFile);

(async () => {
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1000, height: 700 } });
  const page = await context.newPage();
  const dialogs = [];
  page.on('dialog', (dialog) => {
    dialogs.push(dialog.type());
    dialog.accept();
  });
  try {
    await page.goto(url);
    check(await until(() => log.count('session \\d+ started') === 1, 20000), 'the application starts');
    await until(() => shows(page), 30000);
    await page.waitForTimeout(3000);

    // Browsers ask only on a page the user has interacted with.
    await page.mouse.click(Number(xText), Number(yText));
    await page.waitForTimeout(500);

    await page.reload();
    check(dialogs.filter((d) => d === 'beforeunload').length === 1, 'a reload: the browser asks first');
    await page.waitForTimeout((leave + 3) * 1000);
    check(log.count('session \\d+ started') === 1 && log.count('session \\d+ ended') === 0, `a reload: the same instance goes on, also after ${leave} s`);
    check(await shows(page), 'a reload: the page shows the application again');

    await page.mouse.click(Number(xText), Number(yText));
    await page.waitForTimeout(500);
    await page.close({ runBeforeUnload: true });
    check(await until(() => dialogs.filter((d) => d === 'beforeunload').length === 2, 5000), 'closing the tab: the browser asks first');
    check(await until(() => /session \d+ ended \(exit code 0/.test(log.text()), (leave + 15) * 1000), 'closing the tab: the application ends (exit code 0)');
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('leave');
})();
