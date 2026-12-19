// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The browser smoke test of samples/HelloWasm (docs/WASM.md), in headless Chromium with Playwright. It runs twice:
// with JavaScript Promise Integration (the blocking calls work: MessageBox.Show, ShowDialog, a nested PushFrame) and
// with it removed from the page (they throw PlatformNotSupportedException naming the asynchronous form); the
// asynchronous calls (RunAsync, MessageBox.ShowAsync, ShowDialogAsync) must work in both. The application is driven
// like a user: clicks and keys at the positions its ?test hook prints.
//
//   node eng/WPF-NT/wasm/smoke.js <published wwwroot> [screenshot folder] [--only jspi|nojspi] [--verbose]
//
// Exit code: the number of failed checks. Needs Node with Playwright and its Chromium.
'use strict';

const path = require('path');
const page = require('./page.js');

const MAIN = 'Hello, WPF NT in WebAssembly';

async function run(root, shots, mode, verbose) {
  const jspi = mode === 'jspi';
  const failures = [];
  const check = (ok, what) => {
    console.log(`${ok ? 'PASS' : 'FAIL'} [${mode}] ${what}`);
    if (!ok) {
      failures.push(what);
    }
  };
  const step = async (what, action) => {
    try {
      await action();
      check(true, what);
    } catch (error) {
      check(false, `${what}: ${error.message.split('\n')[0]}`);
      if (verbose) {
        console.log(error.message);
      }
    }
  };
  // Screenshots: all with JSPI; without it only what differs (the first page's text, the dialog).
  const shot = (name) => shots && (jspi || name === 'main' || name === 'dialog')
    ? page.shot(session, path.join(shots, `hello-${name}${jspi ? '' : '-nojspi'}.png`))
    : session.page.waitForTimeout(250);

  const session = await page.open(root, { query: 'test', noJspi: !jspi, name: mode, verbose });
  const keyboard = session.page.keyboard;
  try {
    await step('the application starts and shows its window', async () => {
      await page.log(session, 'loaded ' + MAIN, 0, 90000);
      await page.center(session, MAIN, 'Click');
      await page.until(session, 'the first frame', async () => (await page.state(session)).firstFrame > 0);
    });
    const state = await page.state(session);
    check(state.jspi === jspi, `JavaScript Promise Integration is ${jspi ? 'available' : 'absent'}`);
    check(jspi ? state.inLoop && !state.eventDriven : state.eventDriven && !state.inLoop,
      jspi ? 'the dispatcher loop runs suspended through JSPI' : 'the page drives the dispatcher (no loop on the stack)');
    console.log(`INFO [${mode}] runtime ready ${Math.round(state.times.runtimeReady)} ms, first frame ${Math.round(state.firstFrame)} ms after navigation`);
    await shot('main');

    await step('a button click', async () => {
      await page.click(session, MAIN, 'Click');
      await page.click(session, MAIN, 'Click');
      await page.log(session, 'status Clicked 2 times');
    });

    await step('typing in a text box', async () => {
      await page.click(session, MAIN, 'NameBox');
      await keyboard.type('Ada Lovelace', { delay: 20 });
      await page.log(session, 'echo Hello, Ada Lovelace');
      // Editing keys: select all, type over, backspace.
      await keyboard.press('Control+A');
      await keyboard.type('Grace', { delay: 20 });
      await keyboard.press('Backspace');
      await page.log(session, 'echo Hello, Grac');
      await keyboard.type('e', { delay: 20 });
      await page.log(session, 'echo Hello, Grace');
    });

    await step('a check box', async () => {
      await page.click(session, MAIN, 'Shout');
      await page.log(session, 'echo HELLO, GRACE!');
      await page.click(session, MAIN, 'Shout');
    });

    await step('a combo box drop-down (a popup window), chosen with the keyboard', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'Greeting');
      await shot('combobox');
      await keyboard.press('ArrowDown');
      await keyboard.press('Enter');
      await page.log(session, 'echo Ciao, Grace', from);
    });

    await step('a menu, and MessageBox.ShowAsync from its item', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'FileMenu');
      await page.center(session, MAIN, 'FileAbout');
      await shot('menu');
      await page.click(session, MAIN, 'FileAbout');
      await page.log(session, 'loaded Northwind', from);
      await page.center(session, 'Northwind', 'ButtonNo');
      await shot('messagebox');
      await page.click(session, 'Northwind', 'ButtonNo');
      await page.log(session, 'status MessageBox.ShowAsync: No', from);
    });

    await step('MessageBox.ShowAsync answered with the keyboard', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'MessageAsync');
      await page.log(session, 'loaded Northwind', from);
      await page.center(session, 'Northwind', 'ButtonYes');
      await keyboard.press('Enter'); // Yes is the default button
      await page.log(session, 'status MessageBox.ShowAsync: Yes', from);
    });

    await step('ShowDialogAsync: a modal dialog, its owner disabled, the dispatcher timer still ticking', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'DialogAsync');
      await page.log(session, 'loaded New order', from);
      await page.center(session, 'New order', 'Ok');
      await keyboard.type('Bob', { delay: 20 }); // the customer box has the focus, its text selected
      await page.click(session, 'New order', 'ShipVia');
      await keyboard.press('ArrowDown');
      await keyboard.press('Enter');
      await shot('dialog');
      const presents = (await page.state(session)).stats.presents;
      await page.click(session, MAIN, 'Click'); // modal: the main window takes no input
      await session.page.waitForTimeout(400);
      if (session.logs.slice(from).some((line) => line.startsWith('status Clicked'))) {
        throw new Error('the owner took a click while the dialog was open');
      }

      if ((await page.state(session)).stats.presents <= presents) {
        throw new Error('nothing was presented while the dialog was open (the progress bar is animated by a timer)');
      }

      await page.click(session, 'New order', 'Ok');
      await page.log(session, 'status ShowDialogAsync: True (Bob, 1)', from);
    });

    // The blocking calls: they work with JSPI, and throw naming the asynchronous form without it.
    await step(jspi ? 'MessageBox.Show blocks and returns its result' : 'MessageBox.Show throws, naming MessageBox.ShowAsync', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'MessageSync');
      if (jspi) {
        await page.log(session, 'loaded Northwind', from);
        await page.click(session, 'Northwind', 'ButtonYes');
        await page.log(session, 'status MessageBox.Show: Yes', from);
      } else {
        const line = await page.log(session, 'status MessageBox.Show threw', from);
        if (!line.includes('MessageBox.ShowAsync')) {
          throw new Error('the message does not name MessageBox.ShowAsync: ' + line);
        }
      }
    });

    await step(jspi ? 'Window.ShowDialog blocks; Cancel returns false' : 'Window.ShowDialog throws, naming ShowDialogAsync', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'DialogSync');
      if (jspi) {
        await page.log(session, 'loaded New order', from);
        await page.center(session, 'New order', 'Cancel');
        await shot('dialog-blocking');
        await page.click(session, 'New order', 'Cancel');
        await page.log(session, 'status ShowDialog: False', from);
      } else {
        const line = await page.log(session, 'status ShowDialog threw', from);
        if (!line.includes('ShowDialogAsync')) {
          throw new Error('the message does not name ShowDialogAsync: ' + line);
        }
      }
    });

    await step(jspi ? 'a nested Dispatcher.PushFrame runs until a timer ends it' : 'a nested Dispatcher.PushFrame throws, naming PushFrameAsync', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'FrameSync');
      if (jspi) {
        await page.log(session, 'status Nested PushFrame: returned after 5 timer ticks', from);
      } else {
        const line = await page.log(session, 'status PushFrame threw', from);
        if (!line.includes('PushFrameAsync')) {
          throw new Error('the message does not name PushFrameAsync: ' + line);
        }
      }
    });

    await step('the application still takes input afterwards', async () => {
      const from = session.logs.length;
      await page.click(session, MAIN, 'Click');
      await page.log(session, 'status Clicked 3 times', from);
    });

    const end = await page.state(session);
    check(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
    console.log(`INFO [${mode}] ${end.stats.presents} presents, ${end.stats.waits} suspended waits, ${end.stats.pumps} pumps`);
    const stats = session.server.stats;
    const framework = stats.files.filter((f) => f.path.startsWith('/_framework/'));
    console.log(`INFO [${mode}] downloaded ${stats.requests} files, ${(stats.bytes / 1048576).toFixed(1)} MB transferred`
      + ` (${(stats.files.reduce((n, f) => n + f.raw, 0) / 1048576).toFixed(1)} MB raw); _framework ${(framework.reduce((n, f) => n + f.bytes, 0) / 1048576).toFixed(1)} MB`);
  } finally {
    await page.close(session);
  }

  return failures.length;
}

// An unmodified Main (?blocking: the blocking Application.Run inside BrowserApplication.Run): it runs with JSPI, and
// without it the page shows the exception, which names Application.RunAsync.
async function runBlockingMain(root, mode, verbose) {
  const jspi = mode === 'jspi';
  let failed = 0;
  const check = (ok, what) => {
    console.log(`${ok ? 'PASS' : 'FAIL'} [${mode}, blocking Main] ${what}`);
    failed += ok ? 0 : 1;
  };
  const session = await page.open(root, { query: 'test&blocking', noJspi: !jspi, name: mode + '-blocking', verbose });
  try {
    if (jspi) {
      await page.log(session, 'loaded ' + MAIN, 0, 90000);
      await page.click(session, MAIN, 'Click');
      await page.log(session, 'status Clicked 1 time');
      const state = await page.state(session);
      check(state.inLoop && !state.eventDriven, 'Application.Run blocks inside the loop and the application takes input');
    } else {
      const text = await page.until(session, 'the failure shown on the page',
        () => session.page.evaluate(() => document.querySelector('.wpfnt-fatal')?.textContent || ''), 90000);
      check(text.includes('RunAsync') && text.includes('JavaScript Promise Integration'), 'Application.Run cannot start: the page shows the exception, which names RunAsync');
    }
  } catch (error) {
    check(false, error.message.split('\n')[0]);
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
    console.error('usage: node smoke.js <published wwwroot> [screenshot folder] [--only jspi|nojspi] [--verbose]');
    process.exit(2);
  }

  let failed = 0;
  for (const mode of ['jspi', 'nojspi']) {
    if (!only || only === mode) {
      failed += await run(positional[0], positional[1], mode, verbose);
      failed += await runBlockingMain(positional[0], mode, verbose);
    }
  }

  console.log(failed === 0 ? 'Browser smoke test passed.' : `Browser smoke test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
