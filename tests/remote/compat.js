// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// An unmodified Windows build served to a browser, run by tests/remote/run.sh: tests/remote/apps/WindowsBuild
// (net10.0-windows, compiled against Microsoft's reference assemblies, its WindowsBuild.exe named), served by
// wpf-nt serve, which starts it through wpf-nt run on the WPF NT desktop runtime and its remote backend. Used in
// Chromium like a person would, and checked from the inside through the application's MCP (wpf-nt mcp; the desktop
// runtime's WPF NT has it):
//
// - the main window is the page and the application runs with the remote platform;
// - a click in the page clicks a button; typing (umlauts included) types in the text box, and the button reads it;
// - a reload returns to the same instance, with its state;
// - its Exit button ends the application (exit code 0) and the page says so.
//
//   node compat.js <url> <results dir> <MCP name> <wpf-nt command...>

const { chromium } = require('playwright');
const { check, finish, until, mcpOf, shows, ended } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);

(async () => {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 800 } });
    const dialogs = [];
    page.on('dialog', (dialog) => {
      dialogs.push(dialog.type());
      dialog.accept();
    });
    page.on('pageerror', (e) => check(false, `page error: ${e.message}`));
    await page.goto(url);
    check(await until(() => shows(page), 60000), 'the page shows the Windows build');
    check(await until(() => mcp('info')?.platform === 'Remote', 30000), 'it runs on the server with the remote platform (MCP answers)');
    check(await until(async () => mcp.text('status') === 'Ready', 10000), 'its window is ready');
    await page.waitForTimeout(1500);
    await page.screenshot({ path: `${results}/compat.png` });

    const count = mcp.centre('countButton');
    check(!!count, 'its button is found');
    if (count) {
      await page.mouse.click(count.x, count.y);
      await page.mouse.click(count.x, count.y);
      check(await until(async () => mcp.text('status') === 'Clicked 2 times', 10000), 'clicks in the page click the button');
    }

    const box = mcp.centre('nameBox');
    const greet = mcp.centre('greetButton');
    if (box && greet) {
      await page.mouse.click(box.x, box.y);
      await page.keyboard.type('Grüße aus dem Browser');
      check(await until(async () => mcp.text('nameBox') === 'Grüße aus dem Browser', 10000), 'typing in the page types in the text box (umlauts included)');
      await page.mouse.click(greet.x, greet.y);
      check(await until(async () => mcp.text('status') === 'Hello, Grüße aus dem Browser!', 10000), 'and the application reads it');
    } else {
      check(false, 'the text box and its button are found');
    }

    const pid = mcp('info')?.pid;
    await page.reload();
    check(await until(() => shows(page), 20000), 'the page comes back after a reload');
    await page.waitForTimeout(1500);
    check(mcp('info')?.pid === pid && mcp.text('status') === 'Hello, Grüße aus dem Browser!', 'a reload returns to the same instance, with its state');
    check(dialogs.includes('beforeunload'), 'the browser asked before the page was reloaded');
    await page.screenshot({ path: `${results}/compat-reloaded.png` });

    const exit = mcp.centre('exitButton');
    if (exit) {
      await page.mouse.click(exit.x, exit.y);
      check(await until(() => ended(page), 20000), 'its Exit button ends the application, and the page says so');
    } else {
      check(false, 'the Exit button is found');
    }
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('compat');
})();
