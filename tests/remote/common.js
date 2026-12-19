// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// What the end-to-end tests of tests/remote share: checks, waiting, the serve log, the application's MCP
// (wpf-nt mcp --app <name>), the page's windows.

const { execFileSync } = require('child_process');
const fs = require('fs');

let failures = 0;
let passed = 0;

function check(condition, text) {
  console.log(`${condition ? 'ok' : 'FAILED'}: ${text}`);
  if (condition) {
    passed++;
  } else {
    failures++;
  }

  return condition;
}

/** Prints the result and exits (0: every check passed). */
function finish(name) {
  console.log(`${name}: ${passed} passed, ${failures} failed`);
  process.exit(failures === 0 ? 0 : 1);
}

async function until(condition, timeout = 8000) {
  const end = Date.now() + timeout;
  while (Date.now() < end) {
    if (await condition()) {
      return true;
    }

    await new Promise((r) => setTimeout(r, 150));
  }

  return !!(await condition());
}

/** The serve log, and how many lines match a pattern. */
function serveLog(file) {
  const text = () => fs.readFileSync(file, 'utf8');
  return { text, count: (pattern) => (text().match(new RegExp(pattern, 'gm')) || []).length };
}

/** wpf-nt mcp of one application: mcp(...args) is the JSON result (null when it failed). */
function mcpOf(runner, app) {
  const mcp = (...args) => {
    try {
      const out = execFileSync(runner[0], [...runner.slice(1), 'mcp', ...args, '--app', app, '--raw'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], timeout: 60000 });
      return JSON.parse(out);
    } catch (e) {
      console.log(`  (mcp ${args.join(' ')}: ${(e.stderr || e.message || '').toString().trim().split('\n')[0]})`);
      return null;
    }
  };
  mcp.text = (target, path = 'Text') => mcp('get', target, path)?.values?.[path]?.value ?? null;
  // The centre of an element, in CSS pixels of the page (the main window is the page, at 0, 0 of the screen).
  mcp.centre = (target) => {
    const b = mcp('find', target)?.matches?.[0]?.bounds;
    return b ? { x: b.x + (b.width / 2), y: b.y + (b.height / 2) } : null;
  };
  return mcp;
}

/** Whether the page shows a window of the application (its canvas). */
const shows = (page) => page.evaluate(() => document.querySelectorAll('[data-wpfnt-window] canvas').length > 0).catch(() => false);

/** Whether the page shows its end ("The application has ended", or why it did not start). */
const ended = (page) => page.evaluate(() => !!document.getElementById('wpf-nt-ended')).catch(() => false);

/**
 * Compares the page's main window canvas with the application's own picture of it (MCP screenshot): returns the
 * number of differing pixels, -1 when the picture is smaller than the canvas.
 */
async function differingPixels(page, png) {
  const data = fs.readFileSync(png).toString('base64');
  return page.evaluate(async (base64) => {
    const canvas = [...document.querySelectorAll('[data-wpfnt-window] canvas')].sort((a, b) => b.width * b.height - a.width * a.height)[0];
    const image = new Image();
    image.src = `data:image/png;base64,${base64}`;
    await image.decode();
    if (image.width < canvas.width || image.height < canvas.height) {
      return -1;
    }

    // The application's picture of a maximized window has its frame around the page (MCP screenshot of the surface):
    // the page is its middle.
    const reference = new OffscreenCanvas(image.width, image.height).getContext('2d');
    reference.drawImage(image, 0, 0);
    const a = reference.getImageData((image.width - canvas.width) >> 1, (image.height - canvas.height) >> 1, canvas.width, canvas.height).data;
    const b = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
    let differing = 0;
    for (let i = 0; i < a.length; i += 4) {
      if (Math.abs(a[i] - b[i]) > 2 || Math.abs(a[i + 1] - b[i + 1]) > 2 || Math.abs(a[i + 2] - b[i + 2]) > 2) {
        differing++;
      }
    }

    return differing;
  }, data);
}

module.exports = { check, finish, until, serveLog, mcpOf, shows, ended, differingPixels };
