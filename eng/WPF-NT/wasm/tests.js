// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Runs the modern test suite published for the browser (tests/WPF-NT/Wasm, docs/WASM.md) in headless Chromium and
// prints its results. The filters are those of the desktop runner (substrings of "Class.Method").
//
//   node eng/WPF-NT/wasm/tests.js <published wwwroot> [filter...] [--timeout seconds] [--verbose]
//
// Exit code: the number of failed tests (1 when the run did not finish).
'use strict';

const page = require('./page.js');

(async () => {
  const positional = [];
  let verbose = false;
  let timeout = 3600 * 1000;
  for (let i = 2; i < process.argv.length; i++) {
    const arg = process.argv[i];
    if (arg === '--verbose') {
      verbose = true;
    } else if (arg === '--timeout') {
      timeout = Number(process.argv[++i]) * 1000;
    } else {
      positional.push(arg);
    }
  }

  if (positional.length === 0) {
    console.error('usage: node tests.js <published wwwroot> [filter...] [--timeout seconds] [--verbose]');
    process.exit(2);
  }

  const query = positional.slice(1).map((f) => 'filter=' + encodeURIComponent(f)).join('&');
  const session = await page.open(positional[0], { query, name: 'tests', verbose });
  let seen = 0;
  let done = null;
  const start = Date.now();
  let lastProgress = Date.now();
  try {
    while (!done && Date.now() - start < timeout) {
      await session.page.waitForTimeout(250);
      for (; seen < session.lines.length; seen++) {
        const line = session.lines[seen];
        if (/^(PASS|FAIL|SKIP) /.test(line) || /^\d+\/\d+ passed/.test(line) || (!verbose && /^\s+at /.test(line))) {
          console.log(line);
          lastProgress = Date.now();
        }

        if (line.startsWith('WPFNT-TESTS-DONE')) {
          done = line;
        }
      }

      if (session.errors.some((e) => e.startsWith('pageerror'))) {
        break;
      }
    }
  } finally {
    const passed = session.lines.filter((l) => l.startsWith('PASS ')).length;
    const failed = session.lines.filter((l) => l.startsWith('FAIL ')).length;
    const skipped = session.lines.filter((l) => l.startsWith('SKIP ')).length;
    console.log(`In the browser: ${passed} passed, ${failed} failed, ${skipped} skipped in ${((Date.now() - start) / 1000).toFixed(0)} s`
      + (done ? '' : ` — the run did not finish (${Date.now() - lastProgress} ms since the last result)`));
    if (!done) {
      console.log('  last console lines:\n    ' + session.lines.slice(-12).join('\n    '));
      console.log('  errors:\n    ' + session.errors.slice(-5).join('\n    '));
    }

    await page.close(session);
    process.exit(done ? failed : Math.max(1, failed));
  }
})().catch((error) => {
  console.error(error);
  process.exit(1);
});
