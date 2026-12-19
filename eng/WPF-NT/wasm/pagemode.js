// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// "The main window is the page" (docs/WASM.md) with samples/HelloWasm in headless Chromium: the application's main
// window (WindowStyle=SingleBorderWindow, WindowState=Normal, 900x600 in its XAML) fills the viewport without a frame
// and follows its size; a dialog opens above it; Alt+F4, Hide(), WindowState=Minimized and the system commands change
// nothing; a canceled Closing keeps it and makes the browser ask before the tab is left (beforeunload); Close() closes
// a tab that a script opened, and shows the end page (or goes to the exit URL) in a tab opened directly; ?windowed
// (BrowserApplication.MainWindowIsPage = false) shows the main window as a framed window on the page's desktop.
//
//   node eng/WPF-NT/wasm/pagemode.js <published wwwroot> [screenshot folder] [--verbose]
//
// Exit code: the number of failed checks.
'use strict';

const path = require('path');
const page = require('./page.js');

const MAIN = 'Hello, WPF NT in WebAssembly';
let failed = 0;

function check(ok, what) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  failed += ok ? 0 : 1;
}

// The windows of the page: element bounds, frame, visibility, stacking.
function windows(session) {
  return session.page.evaluate(() => [...document.querySelectorAll('.wpfnt-window')].filter((e) => !e.classList.contains('wpfnt-popup')).map((e) => {
    const r = e.getBoundingClientRect();
    return { id: Number(e.dataset.wpfntWindow), x: r.x, y: r.y, w: r.width, h: r.height, framed: !!e.querySelector('.wpfnt-titlebar'), shown: e.style.display !== 'none', z: Number(e.style.zIndex || 0) };
  }));
}

async function start(root, query, verbose, viewport) {
  const session = await page.open(root, { query: 'test' + (query ? '&' + query : ''), name: query || 'page', verbose, viewport: viewport || { width: 1000, height: 700 } });
  await page.log(session, 'loaded ' + MAIN, 0, 90000);
  await page.center(session, MAIN, 'Click');
  await session.page.waitForTimeout(400);
  return session;
}

async function status(session, button, text) {
  const from = session.logs.length;
  await page.click(session, MAIN, button);
  return page.log(session, 'status ' + text, from);
}

async function step(what, action) {
  try {
    await action();
  } catch (error) {
    check(false, `${what}: ${error.message.split('\n')[0]}`);
  }
}

async function pageMode(root, shots, verbose) {
  const session = await start(root, '', verbose);
  try {
    await step('the main window is the page', async () => {
      const [main, ...others] = await windows(session);
      check(others.length === 0 && main.x === 0 && main.y === 0 && main.w === 1000 && main.h === 700, `the main window fills the viewport (${main.w}x${main.h} at ${main.x},${main.y})`);
      check(!main.framed, 'it has no title bar or frame, although WindowStyle is SingleBorderWindow');
      check(await session.page.title() === MAIN, 'the tab title is the window title');
      if (shots) {
        await page.shot(session, path.join(shots, 'pagemode-main.png'));
      }
    });

    await step('the viewport is resized', async () => {
      const from = session.lines.length;
      await session.page.setViewportSize({ width: 1180, height: 620 });
      await page.until(session, 'the window to follow', async () => {
        const [main] = await windows(session);
        return main.w === 1180 && main.h === 620;
      }, 10000);
      await page.until(session, 'the layout to follow', () => session.lines.slice(from).some((l) => l.startsWith('WPFNT-LAYOUT ' + MAIN) && l.includes('MainMenu=0,0,1180')), 10000);
      check(true, 'the main window follows the viewport (1180x620) and lays out again');
      await session.page.setViewportSize({ width: 1000, height: 700 });
      await session.page.waitForTimeout(600);
    });

    await step('Hide(), Minimized, the system commands and Alt+F4', async () => {
      let line = await status(session, 'HideMain', 'Hide:');
      check(line.includes('IsVisible=True'), `Hide() leaves the window visible (${line.substring(7)})`);
      line = await status(session, 'MinimizeMain', 'Minimized:');
      check(line.includes('WindowState=Maximized') && line.includes('size=1000x700') && line.includes('WindowStyle=SingleBorderWindow'), `WindowState = Minimized changes nothing; WindowState reports Maximized (${line.substring(7)})`);
      line = await status(session, 'SystemClose', 'SystemCommands:');
      check(line.includes('IsVisible=True') && line.includes('WindowState=Maximized'), 'SystemCommands.MinimizeWindow and CloseWindow do nothing');
      const from = session.logs.length;
      await session.page.keyboard.press('Alt+F4');
      await session.page.waitForTimeout(400);
      const [main] = await windows(session);
      check(main.shown && main.w === 1000 && !session.logs.slice(from).some((l) => l.startsWith('closing')), 'Alt+F4 does nothing');
      await status(session, 'Click', 'Clicked');
      check(true, 'the window still takes input');
    });

    await step('a dialog', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'DialogAsync');
      await page.log(session, 'loaded New order', from);
      await page.center(session, 'New order', 'Cancel');
      const all = await windows(session);
      const dialog = all.find((w) => w.framed);
      const main = all.find((w) => !w.framed);
      check(all.length === 2 && dialog && dialog.z > main.z && dialog.w < main.w, 'a dialog is a framed window above the page');
      await page.click(session, 'New order', 'Cancel');
      await page.until(session, 'the dialog to close', async () => (await windows(session)).length === 1, 10000);
    });

    await step('a canceled Closing', async () => {
      await page.click(session, MAIN, 'CancelClose');
      const from = session.logs.length;
      await page.click(session, MAIN, 'CloseMain');
      await page.log(session, 'closing cancel=True', from);
      await session.page.waitForTimeout(300);
      check((await windows(session)).length === 1, 'Close() with a canceling Closing handler keeps the page');

      // The user closes the tab: Closing is raised from beforeunload, and the browser asks.
      let asked = null;
      session.page.once('dialog', async (dialog) => {
        asked = dialog.type();
        await dialog.dismiss();
      });
      const before = session.logs.length;
      await session.page.close({ runBeforeUnload: true });
      await session.page.waitForTimeout(1000);
      check(asked === 'beforeunload' && session.logs.slice(before).some((l) => l === 'closing cancel=True'), `closing the tab raises Closing; canceled, the browser asks before leaving (${asked})`);
      check(!session.page.isClosed(), 'the tab stays when the user stays');
      await page.click(session, MAIN, 'CancelClose');
    });

    await step('Close() in a tab opened directly', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'CloseMain');
      await page.log(session, 'exit 0', from);
      const text = await page.until(session, 'the end page', () => session.page.evaluate(() => document.getElementById('wpf-nt-ended')?.textContent || ''), 10000);
      const left = await session.page.evaluate(() => document.querySelectorAll('.wpfnt-window, #wpf-nt-desktop').length);
      check(text === 'The application has ended. You can close this tab.' && left === 0, `Close() ends the application; the tab cannot be closed, so the end page replaces the canvases ("${text}")`);
      if (shots) {
        await page.shot(session, path.join(shots, 'pagemode-ended.png'));
      }
    });
    check(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } finally {
    await page.close(session);
  }
}

async function endOptions(root, verbose) {
  let session = await start(root, 'endText=' + encodeURIComponent('Bye.'), verbose);
  try {
    await page.click(session, MAIN, 'CloseMain');
    const text = await page.until(session, 'the end page', () => session.page.evaluate(() => document.getElementById('wpf-nt-ended')?.textContent || ''), 10000);
    check(text === 'Bye.', 'BrowserApplication.EndPageText is the text of the end page');
  } catch (error) {
    check(false, 'the end page text: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }

  session = await start(root, 'exitUrl=' + encodeURIComponent('fonts/LICENSE-Liberation.txt'), verbose);
  try {
    await page.click(session, MAIN, 'CloseMain');
    await page.until(session, 'the exit URL', () => session.page.url().endsWith('/fonts/LICENSE-Liberation.txt'), 10000);
    check(true, 'BrowserApplication.ExitUrl: the page goes there when the application has ended');
  } catch (error) {
    check(false, 'the exit URL: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }
}

// A tab that a script opened: Close() closes it.
async function openedByScript(root, verbose) {
  const session = await start(root, '', verbose);
  try {
    const [popup] = await Promise.all([
      session.page.context().waitForEvent('page'),
      session.page.evaluate((url) => { window.open(url, '_blank'); }, session.url),
    ]);
    const logs = [];
    const layout = {};
    popup.on('console', (message) => {
      const text = message.text();
      logs.push(text);
      const match = /^WPFNT-LAYOUT [^|]*\|.*CloseMain=([\d.]+),([\d.]+),([\d.]+),([\d.]+)/.exec(text);
      if (match) {
        layout.x = Number(match[1]) + Number(match[3]) / 2;
        layout.y = Number(match[2]) + Number(match[4]) / 2;
      }
    });
    await page.until(session, 'the opened tab to start', () => layout.x > 0, 90000);
    await popup.waitForTimeout(500);
    const closed = popup.waitForEvent('close', { timeout: 15000 });
    await popup.bringToFront();
    await popup.mouse.click(layout.x, layout.y);
    await closed;
    check(popup.isClosed(), 'Close() closes a tab that a script opened (window.close)');
  } catch (error) {
    check(false, 'a tab opened by a script: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }
}

async function windowed(root, shots, verbose) {
  const session = await start(root, 'windowed', verbose);
  try {
    const [main] = await windows(session);
    check(main.framed && main.w === 900 && main.h === 600, `?windowed (MainWindowIsPage = false): the main window is a framed window of its own size (${main.w}x${main.h})`);
    if (shots) {
      await page.shot(session, path.join(shots, 'pagemode-windowed.png'));
    }

    const line = await status(session, 'MinimizeMain', 'Minimized:');
    check(line.includes('WindowState=Minimized'), 'WindowState = Minimized is the window\'s state there');
  } catch (error) {
    check(false, 'the windowed mode: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }

  // The same switch as an environment variable of the page.
  const env = await start(root, 'env.WPFNT_BROWSER_PAGE_MODE=0', verbose);
  try {
    const [main] = await windows(env);
    check(main.framed && main.w === 900, 'WPFNT_BROWSER_PAGE_MODE=0 does the same');
    const from = env.logs.length;
    await env.page.mouse.click(main.x + main.w - 22, main.y - 15); // the title bar's close button
    await page.log(env, 'exit 0', from);
    check(true, 'the title bar\'s close button closes it');
  } catch (error) {
    check(false, 'the windowed mode by environment variable: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(env);
  }
}

(async () => {
  const args = process.argv.slice(2);
  const verbose = args.includes('--verbose');
  const positional = args.filter((a) => !a.startsWith('--'));
  if (positional.length === 0) {
    console.error('usage: node pagemode.js <published wwwroot> [screenshot folder] [--verbose]');
    process.exit(2);
  }

  await pageMode(positional[0], positional[1], verbose);
  await endOptions(positional[0], verbose);
  await openedByScript(positional[0], verbose);
  await windowed(positional[0], positional[1], verbose);
  console.log(failed === 0 ? 'Page mode test passed.' : `Page mode test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
