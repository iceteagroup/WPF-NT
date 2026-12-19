// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// Several applications on one port (wpf-nt serve --app /northwind=... --app /relaycrm=...; docs/REMOTE.md), run by
// tests/remote/run.sh, and samples/RelayCrm in the page:
//
// - the root lists the applications; /relaycrm goes to /relaycrm/;
// - Relay CRM is the page; a click in the page answers its sign-in dialog (a modal window) and opens its contacts;
//   typing in the page types in their search box (umlauts included), Ctrl+A and Backspace clear it;
// - Northwind at the same time in another tab, a session of its own;
// - at an iPhone 13's size, the sign-in dialog fits the page: its caption, its list and both buttons on screen; its
//   canvas shows its pixels (not black: a window resized while its frames were on their way stayed black), also after
//   the page was made narrower and wider again quickly (the dialog resized to its own size again).
//
//   node features.js <url of the root> <results dir> <MCP name of Relay CRM> <wpf-nt command...>

const { chromium, devices } = require('playwright');
const http = require('http');
const { check, finish, until, mcpOf, shows } = require('./common');

const [url, results, name, ...runner] = process.argv.slice(2);
const mcp = mcpOf(runner, name);

function get(address) {
  return new Promise((resolve) => {
    http.get(address, (response) => {
      let body = '';
      response.on('data', (d) => { body += d; });
      response.on('end', () => resolve({ status: response.statusCode, location: response.headers.location, body }));
    }).on('error', (e) => resolve({ status: 0, body: String(e) }));
  });
}

(async () => {
  const browser = await chromium.launch();
  try {
    const root = await get(url);
    check(root.status === 200 && root.body.includes('href="/northwind/"') && root.body.includes('href="/relaycrm/"'), 'the root lists the applications');
    const bare = await get(new URL('relaycrm', url).href);
    check(bare.status === 308 && bare.location === '/relaycrm/', `/relaycrm goes to /relaycrm/ (${bare.status} ${bare.location})`);

    const page = await browser.newPage({ viewport: { width: 1280, height: 800 } });
    page.on('dialog', (d) => d.accept());
    await page.goto(new URL('relaycrm/', url).href);
    check(await until(() => shows(page), 30000), 'Relay CRM is the page');
    check(await until(() => mcp('info')?.platform === 'Remote', 30000), 'Relay CRM runs on the server (MCP answers)');
    await page.waitForTimeout(2000);

    // Its sign-in dialog, a modal window over the page: a click on its button in the page answers it.
    check(await until(() => mcp('windows')?.windows?.some((w) => w.modal || w.kind === 'dialog'), 30000), 'the sign-in dialog is shown');
    await page.waitForTimeout(1000);
    await page.screenshot({ path: `${results}/relaycrm-sign-in.png` });
    const signIn = mcp('find', 'Sign in', '--all')?.matches?.find((m) => m.type === 'Button')?.bounds;
    check(!!signIn, 'its Sign in button is found');
    if (signIn) {
      await page.mouse.click(signIn.x + (signIn.width / 2), signIn.y + (signIn.height / 2));
      check(await until(() => !mcp('windows')?.windows?.some((w) => w.modal || w.kind === 'dialog'), 10000), 'a click in the page signs in (the dialog closes)');
    }

    // The search box of the top bar opens the command palette; the contacts' own search box filters them.
    const contacts = mcp('find', 'Contacts', '--all')?.matches?.find((m) => m.type === 'Button')?.bounds;
    check(!!contacts, 'the Contacts button is found');
    if (contacts) {
      await page.mouse.click(contacts.x + (contacts.width / 2), contacts.y + (contacts.height / 2));
      check(await until(async () => mcp.text('titleLabel') === 'Contacts', 10000), 'a click in the page opens the contacts');
    }

    const box = await until(() => (mcp('find', 'searchBox', '--all')?.matches?.length ?? 0) > 1, 10000)
      ? mcp('find', 'searchBox', '--all').matches.find((m) => m.bounds.y > 60) : null;
    check(!!box, 'their search box is found');
    if (box) {
      const target = `#${box.id}`;
      await page.mouse.click(box.bounds.x + (box.bounds.width / 2), box.bounds.y + (box.bounds.height / 2));
      await page.waitForTimeout(300);
      await page.keyboard.type('Grüße');
      check(await until(async () => mcp.text(target) === 'Grüße', 10000), `typing in the page types in the search box (${JSON.stringify(mcp.text(target))})`);
      await page.keyboard.press('Control+A');
      await page.keyboard.press('Backspace');
      check(await until(async () => mcp.text(target) === '', 10000), 'Ctrl+A and Backspace clear it');
    }

    await page.screenshot({ path: `${results}/relaycrm.png` });

    // Northwind in another tab: a session of its own.
    const other = await browser.newPage({ viewport: { width: 1280, height: 800 } });
    other.on('dialog', (d) => d.accept());
    await other.goto(new URL('northwind/', url).href);
    check(await until(() => shows(other), 30000), 'Northwind at the same time, in another tab');
    await other.waitForTimeout(1500);
    await other.screenshot({ path: `${results}/northwind-mounted.png` });

    // At a phone's size (an iPhone 13): the sign-in dialog, 560 wide, is kept on the page, no wider than it
    // ("Dialogs and other windows"): its caption, its list and both buttons are on screen.
    // The sessions of both tabs end (both applications inherit the MCP name): the name is the phone's next.
    await page.close();
    await other.close();
    await until(() => !mcp('info'), 15000);
    const phone = await browser.newContext({ ...devices['iPhone 13'] });
    const small = await phone.newPage();
    small.on('dialog', (d) => d.accept());
    await small.goto(new URL('relaycrm/', url).href);
    check(await until(() => shows(small), 30000), 'Relay CRM at a phone\'s size');
    const width = await small.evaluate(() => innerWidth), height = await small.evaluate(() => innerHeight);
    const dialogOf = () => mcp('windows')?.windows?.find((w) => w.modal || w.kind === 'dialog');
    check(await until(() => !!dialogOf(), 30000), 'the sign-in dialog is shown on the phone');
    await small.waitForTimeout(1500);
    await small.screenshot({ path: `${results}/relaycrm-sign-in-phone.png` });
    const inside = (b) => !!b && b.x >= 0 && b.y >= 0 && b.x + b.width <= width + 1 && b.y + b.height <= height + 1;
    const dialog = dialogOf()?.bounds;
    check(inside(dialog), `the dialog fits the ${width}x${height} page (${JSON.stringify(dialog)})`);
    for (const [text, type] of [['Relay CRM', 'TextBlock'], ['Sign in', 'Button'], ['Exit', 'Button'], ['Users', null]]) {
      const found = mcp('find', text, '--all')?.matches?.filter((m) => !type || m.type === type).map((m) => m.bounds);
      check(found?.some(inside), `its ${text} ${type ?? 'list'} is on screen (${JSON.stringify(found)})`);
    }

    // The dialog's canvas (the top window) shows the dialog: its pixels are mostly not black (an opaque canvas shows
    // what the page never drew as black).
    const blackShare = () => small.evaluate(() => {
      const shown = [...document.querySelectorAll('[data-wpfnt-window]')].filter((e) => e.style.display !== 'none');
      const top = shown.sort((a, b) => (+b.style.zIndex || 0) - (+a.style.zIndex || 0))[0]?.querySelector('canvas');
      if (!top || !top.width) {
        return 1;
      }

      const d = top.getContext('2d').getImageData(0, 0, top.width, top.height).data;
      let black = 0;
      for (let i = 0; i < d.length; i += 4) {
        black += d[i] < 16 && d[i + 1] < 16 && d[i + 2] < 16 ? 1 : 0;
      }

      return black / (d.length / 4);
    });
    let share = 1;
    check(await until(async () => (share = await blackShare()) < 0.2, 10000), `the dialog's canvas shows it (${(share * 100).toFixed(1)}% black)`);
    for (let i = 0; i < 6; i++) {
      await small.setViewportSize({ width: width - 30, height });
      await small.waitForTimeout(i * 10);
      await small.setViewportSize({ width, height });
      await small.waitForTimeout(i * 30);
    }

    check(await until(async () => (share = await blackShare()) < 0.2, 10000), `and after the page was made narrower and wider again quickly (${(share * 100).toFixed(1)}% black)`);
    await phone.close();
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('features');
})();
