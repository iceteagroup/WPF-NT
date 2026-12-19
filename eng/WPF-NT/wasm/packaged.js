// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Runs tests/WPF-NT/Packaging/BrowserApp (an application built outside the repository's build, against the packed
// WPF-NT package; docs/PACKAGING.md "Browser") in headless Chromium, with and without JavaScript Promise Integration:
// the page from the package starts the application through the generated entry point, the main window is the page,
// the fonts of the package draw its text, and a click reaches its button.
//
//   node eng/WPF-NT/wasm/packaged.js <published wwwroot> [screenshot folder]
//
// Exit code: the number of failed checks.
'use strict';

const path = require('path');
const page = require('./page.js');

async function run(root, shots, jspi) {
  const mode = jspi ? 'jspi' : 'nojspi';
  let failed = 0;
  const check = (ok, what) => {
    console.log(`${ok ? 'PASS' : 'FAIL'} [${mode}] ${what}`);
    failed += ok ? 0 : 1;
  };
  const session = await page.open(root, { noJspi: !jspi, name: mode, viewport: { width: 800, height: 500 } });
  try {
    const rendered = await page.until(session, 'the window', () => session.lines.find((l) => l.startsWith('BROWSERAPP rendered')), 120000);
    const match = /rendered (\d+)x(\d+) button ([\d.]+),([\d.]+)/.exec(rendered);
    check(match && match[1] === '800' && match[2] === '500', `the application starts from the generated entry point; its main window is the page (${match && match[1]}x${match && match[2]})`);
    const state = await page.state(session);
    check(jspi ? state.inLoop : state.eventDriven, jspi ? 'the loop runs suspended through JSPI' : 'the page drives the dispatcher');
    await page.until(session, 'the first frame', async () => (await page.state(session)).firstFrame > 0);
    await session.page.waitForTimeout(500);
    // Text was drawn: the title's accent color is on the canvas (the fonts of the package were loaded).
    const accent = await session.page.evaluate(() => {
      const canvas = document.querySelector('.wpfnt-window canvas');
      const data = canvas.getContext('2d').getImageData(0, 0, canvas.width, 80).data;
      let n = 0;
      for (let i = 0; i < data.length; i += 4) {
        if (data[i] < 90 && data[i + 1] > 70 && data[i + 1] < 140 && data[i + 2] > 200) {
          n++;
        }
      }

      return n;
    });
    check(accent > 200, `the heading is drawn with the fonts of the package (${accent} accent pixels)`);
    await session.page.mouse.click(Number(match[3]), Number(match[4]));
    await session.page.mouse.click(Number(match[3]), Number(match[4]));
    await page.until(session, 'the clicks', () => session.lines.includes('BROWSERAPP Clicked 2 times'), 20000);
    check(true, 'the button takes clicks');
    check(await session.page.title() === 'WPF NT from the WPF-NT package', 'the tab title is the window title');
    if (shots && jspi) {
      await page.shot(session, path.join(shots, 'packaged-browserapp.png'));
    }

    check(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } catch (error) {
    check(false, error.message.split('\n').slice(0, 6).join(' | '));
  } finally {
    await page.close(session);
  }

  return failed;
}

(async () => {
  const positional = process.argv.slice(2).filter((a) => !a.startsWith('--'));
  if (positional.length === 0) {
    console.error('usage: node packaged.js <published wwwroot> [screenshot folder]');
    process.exit(2);
  }

  const failed = await run(positional[0], positional[1], true) + await run(positional[0], positional[1], false);
  console.log(failed === 0 ? 'Packaged browser application test passed.' : `Packaged browser application test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
