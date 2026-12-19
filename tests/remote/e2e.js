// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The end-to-end test of the remote backend (docs/REMOTE.md), run by tests/remote/run.sh: samples/NorthwindDashboard
// served by wpf-nt serve, used in Chromium (Playwright) like a person would, and checked from the inside through the
// MCP of the application (wpf-nt mcp), which runs on the server:
//
// - the main window is the page, the application runs on the server with the remote platform and the page's screen;
// - the page shows the application's pixels (its own picture, MCP screenshot);
// - clicks in the page click the navigation buttons;
// - a reload returns to the same instance, with its state (the browser asks first);
// - the application ends (MCP terminate: it closes as a user would): the page says so.
//
//   node e2e.js <url> <results dir> <MCP name> <wpf-nt command...>

const { chromium } = require('playwright');
const fs = require('fs');
const { check, finish, until, mcpOf, shows, ended, differingPixels } = require('./common');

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
    await page.addInitScript(() => {
      const Native = WebSocket;
      window.__received = 0;
      window.WebSocket = class extends Native {
        constructor(...a) {
          super(...a);
          this.addEventListener('message', (e) => { window.__received += typeof e.data === 'string' ? e.data.length : e.data.byteLength; });
        }
      };
    });

    // 1. The page: the application's main window fills it.
    await page.goto(url);
    check(await until(() => shows(page), 30000), 'the page shows the application');
    const info = await until(() => mcp('info')?.platform === 'Remote', 30000) ? mcp('info') : null;
    check(info?.platform === 'Remote', 'the application runs on the server with the remote platform (MCP answers)');
    const bounds = info?.windows?.[0]?.bounds;
    check(bounds && bounds.width === 1280 && bounds.height === 800, `the main window is the page (${JSON.stringify(bounds)})`);
    check(await until(async () => mcp.text('titleLabel') === 'Overview', 10000), 'the overview is shown');
    await page.waitForTimeout(2500);
    const bytes = await page.evaluate(() => window.__received);
    check(bytes > 10_000 && bytes < 8_000_000, `the first page is sent in a reasonable size (${Math.round(bytes / 1024)} KB)`);

    // 2. The pixels are the application's.
    mcp('wait', 'idle');
    await page.waitForTimeout(1000);
    const shot = mcp('screenshot', '-o', `${results}/surface.png`);
    if (shot && fs.existsSync(`${results}/surface.png`)) {
      const differing = await differingPixels(page, `${results}/surface.png`);
      check(differing >= 0 && differing < 1280 * 800 * 0.02, `the page shows the application's pixels (${differing} of ${1280 * 800} differ)`);
    } else {
      check(false, 'MCP screenshot of the main window');
    }

    await page.screenshot({ path: `${results}/overview.png` });

    // 3. The mouse.
    const orders = mcp.centre('ordersButton');
    check(!!orders, 'the orders button is found');
    if (orders) {
      await page.mouse.click(orders.x, orders.y);
      check(await until(async () => mcp.text('titleLabel') === 'Orders', 10000), 'a click in the page clicks the navigation button (Orders)');
    }

    const customers = mcp.centre('customersButton');
    if (customers) {
      await page.mouse.move(customers.x, customers.y);
      await page.mouse.down();
      await page.mouse.up();
      check(await until(async () => mcp.text('titleLabel') === 'Customers', 10000), 'and another (Customers)');
    }

    await page.waitForTimeout(1000);
    await page.screenshot({ path: `${results}/customers.png` });

    // 4. A reload: the same instance, with its state.
    const pid = mcp('info')?.pid;
    await page.reload();
    check(await until(() => shows(page), 20000), 'the page comes back after a reload');
    await page.waitForTimeout(1500);
    check(mcp('info')?.pid === pid && mcp.text('titleLabel') === 'Customers', 'a reload returns to the same instance, with its state');
    check(dialogs.includes('beforeunload'), 'the browser asked before the page was reloaded');
    await page.screenshot({ path: `${results}/reloaded.png` });

    // 5. The application ends: the page says so.
    mcp('terminate');
    check(await until(() => ended(page), 20000), 'the application ends, and the page says so');
    await page.screenshot({ path: `${results}/ended.png` });
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('e2e');
})();
