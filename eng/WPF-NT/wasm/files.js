// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// OpenFileDialog and SaveFileDialog of samples/HelloWasm in headless Chromium (docs/WASM.md, "Files"):
// - Open: the browser's file picker (Playwright answers its file chooser); the application reads the picked file from
//   the path the dialog returned.
// - Save without a save picker (as in Firefox and Safari; here by removing showSaveFilePicker from the page): the file
//   the application writes after the dialog is downloaded under the proposed name.
// - Save with a save picker: headless Chromium cannot show the picker of the File System Access API, so the page gets
//   a stand-in with the same interface that records what is written to its handle; the real picker is not exercised.
//
//   node eng/WPF-NT/wasm/files.js <published wwwroot>
//
// Exit code: the number of failed checks.
'use strict';

const fs = require('fs');
const page = require('./page.js');

const MAIN = 'Hello, WPF NT in WebAssembly';
let failed = 0;

function check(ok, what) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  failed += ok ? 0 : 1;
}

async function start(root, init) {
  const { chromium } = require('playwright');
  // page.open has no hook before the page's scripts: the same steps here, with an init script.
  const { serve } = require('./serve.js');
  const server = await serve(root);
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1000, height: 700 }, acceptDownloads: true });
  const tab = await context.newPage();
  if (init) {
    await tab.addInitScript(init);
  }

  const session = { server, browser, page: tab, logs: [], lines: [], layouts: new Map(), errors: [], name: 'files' };
  tab.on('console', (message) => {
    const text = message.text();
    session.lines.push(text);
    if (text.startsWith('WPFNT-LOG ')) {
      session.logs.push(text.substring(10));
    } else if (text.startsWith('WPFNT-LAYOUT ')) {
      const bar = text.indexOf('|');
      const elements = new Map();
      for (const part of text.substring(bar + 1).split(';')) {
        const equals = part.indexOf('=');
        if (equals > 0) {
          const [x, y, w, h] = part.substring(equals + 1).split(',').map(Number);
          elements.set(part.substring(0, equals), { x, y, w, h });
        }
      }

      session.layouts.set(text.substring(13, bar), elements);
    } else if (message.type() === 'error') {
      session.errors.push(text);
    }
  });
  await tab.goto(`http://127.0.0.1:${server.address().port}/?test`);
  await page.log(session, 'loaded ' + MAIN, 0, 90000);
  await page.center(session, MAIN, 'OpenFile');
  await tab.waitForTimeout(300);
  return session;
}

async function open(root) {
  const session = await start(root);
  try {
    const point = await page.center(session, MAIN, 'OpenFile');
    const from = session.logs.length;
    const [chooser] = await Promise.all([session.page.waitForEvent('filechooser', { timeout: 15000 }), session.page.mouse.click(point.x, point.y)]);
    check(chooser.isMultiple(), 'OpenFileDialog opens the browser\'s file picker (Multiselect: several files)');
    const accept = await chooser.element().getAttribute('accept');
    check(accept === '', `a filter with "All files" accepts every file (accept="${accept}")`);
    await chooser.setFiles([
      { name: 'note.txt', mimeType: 'text/plain', buffer: Buffer.from('hello file\n') },
      { name: 'other.txt', mimeType: 'text/plain', buffer: Buffer.from('second') },
    ]);
    const line = await page.log(session, 'status Opened', from);
    check(line.includes('Opened 2: note.txt, 11 bytes, "hello file"'), `the application reads the picked files from the paths the dialog returned (${line.substring(7)})`);
    check(session.errors.length === 0, `no errors in the console${session.errors.length ? ': ' + session.errors[0].split('\n')[0] : ''}`);
  } catch (error) {
    check(false, 'open: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }
}

async function saveAsDownload(root) {
  const session = await start(root, () => { delete window.showSaveFilePicker; });
  try {
    const point = await page.center(session, MAIN, 'SaveFile');
    const from = session.logs.length;
    const [download] = await Promise.all([session.page.waitForEvent('download', { timeout: 20000 }), session.page.mouse.click(point.x, point.y)]);
    const text = fs.readFileSync(await download.path(), 'utf8');
    await page.log(session, 'status Saved hello.txt', from);
    check(download.suggestedFilename() === 'hello.txt' && text === 'Hello, world',
      `without a save picker, the file written after SaveFileDialog is downloaded under the proposed name (${download.suggestedFilename()}: "${text}")`);
  } catch (error) {
    check(false, 'save as a download: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }
}

async function saveWithPicker(root) {
  // A stand-in for the save picker: the interface of the File System Access API, recording what is written.
  const session = await start(root, () => {
    window.__saved = { options: null, writes: [] };
    window.showSaveFilePicker = async (options) => {
      window.__saved.options = options;
      return {
        name: 'picked.txt',
        createWritable: async () => ({
          write: async (data) => { window.__saved.writes.push(new TextDecoder().decode(data)); },
          close: async () => { window.__saved.closed = true; },
        }),
      };
    };
  });
  try {
    const from = session.logs.length;
    await page.click(session, MAIN, 'SaveFile');
    await page.log(session, 'status Saved picked.txt', from);
    const saved = await page.until(session, 'the write to the picked file', () => session.page.evaluate(() => window.__saved.closed ? window.__saved : null), 15000);
    const types = saved.options.types && saved.options.types[0];
    check(saved.options.suggestedName === 'hello.txt' && types && Object.values(types.accept)[0].join() === '.txt',
      `with a save picker (a stand-in here), SaveFileDialog asks it with the proposed name and the filter's extensions (${saved.options.suggestedName}, ${types && Object.values(types.accept)[0]})`);
    check(saved.writes.length === 1 && saved.writes[0] === 'Hello, world', `the file written after the dialog goes to the picked file ("${saved.writes[0]}")`);
  } catch (error) {
    check(false, 'save with a picker: ' + error.message.split('\n')[0]);
  } finally {
    await page.close(session);
  }
}

(async () => {
  const root = process.argv[2];
  if (!root) {
    console.error('usage: node files.js <published wwwroot>');
    process.exit(2);
  }

  await open(root);
  await saveAsDownload(root);
  await saveWithPicker(root);
  console.log(failed === 0 ? 'File dialog test passed.' : `File dialog test: ${failed} failed.`);
  process.exit(failed);
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
