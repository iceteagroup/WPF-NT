// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// No process until a page's hello, and serve does not end on an error (docs/REMOTE.md, "How serve starts a session"),
// run by tests/remote/run.sh with wpf-nt serve --max-sessions 2:
//
// - a WebSocket that names no session and says nothing is closed after about 10 s (1008 "No hello."), starts no
//   process and holds no session: with more of them open than --max-sessions, a page still gets its session;
// - a binary first message is no hello (1008); a hello without the key is refused with the application's 4401 and
//   text ("This application needs a secure connection (HTTPS)."), and so is one that is not a hello; a hello over
//   64 KB ends the connection: none of them starts a process;
// - a real page and its reload are one session, one process;
// - garbage on the port and the session's process killed from outside: serve goes on, the page learns that its
//   application has ended, and a new page gets a new session.
//
//   node hello.js <url> <serve log> <serve pid>

const { chromium } = require('playwright');
const net = require('net');
const { execSync } = require('child_process');
const { check, finish, until, serveLog, shows, ended } = require('./common');

const [url, logFile, servePid] = process.argv.slice(2);
const log = serveLog(logFile);
const wsUrl = `${url.replace(/^http/, 'ws')}ws`;
const started = () => log.count('session \\d+ started');
const children = () => {
  try {
    return execSync(`pgrep -P ${servePid}`).toString().trim().split('\n').filter(Boolean);
  } catch {
    return [];
  }
};
const alive = () => {
  try {
    process.kill(Number(servePid), 0);
    return true;
  } catch {
    return false;
  }
};

/** A WebSocket of its own (Node's): onOpen(ws) on open; resolves with its close. */
function socket(onOpen = () => {}) {
  return new Promise((resolve) => {
    const t0 = Date.now();
    const ws = new WebSocket(wsUrl);
    ws.onopen = () => onOpen(ws);
    ws.onclose = (e) => resolve({ code: e.code, reason: e.reason, ms: Date.now() - t0 });
    ws.onerror = () => {};
  });
}

function raw(bytes) {
  return new Promise((resolve) => {
    const s = net.connect(new URL(url).port, '127.0.0.1', () => s.end(bytes));
    s.on('error', resolve);
    s.on('close', resolve);
    s.resume();
    setTimeout(() => { s.destroy(); resolve(); }, 3000);
  });
}

(async () => {
  const browser = await chromium.launch();
  try {
    // 1. Silent sockets, more than --max-sessions; meanwhile a real page.
    const silent = [socket(), socket(), socket()];
    const page = await browser.newPage({ viewport: { width: 1280, height: 800 } });
    page.on('dialog', (d) => d.accept());
    await page.goto(url);
    check(await until(() => shows(page), 30000), 'with three silent sockets open (--max-sessions 2), a page gets its session');
    const closes = await Promise.all(silent);
    check(closes.every((c) => c.code === 1008 && c.reason === 'No hello.' && c.ms > 9000 && c.ms < 14000),
      `a silent WebSocket is closed after about 10 s: ${closes.map((c) => `${c.code} "${c.reason}" after ${c.ms} ms`).join(', ')}`);
    check(started() === 1 && children().length === 1, `no session or process for them (${started()} started, ${children().length} processes)`);

    // 2. First messages that are no valid hello.
    const binary = await socket((ws) => ws.send(new Uint8Array([1, 2, 3])));
    check(binary.code === 1008 && binary.reason === 'No hello.', `a binary first message is no hello (${binary.code} "${binary.reason}")`);
    const unsigned = await socket((ws) => ws.send(JSON.stringify({ t: 'hello', v: 1, screen: [1280, 800, 1, 0, 0, 0] })));
    check(unsigned.code === 4401 && unsigned.reason === 'This application needs a secure connection (HTTPS).', `a hello without the key is refused (${unsigned.code} "${unsigned.reason}")`);
    const garbage = await socket((ws) => ws.send('123456 and no line end'.repeat(10)));
    check(garbage.code === 4401, `a first message that is not a hello is refused (${garbage.code} "${garbage.reason}")`);
    const large = await socket((ws) => ws.send('x'.repeat(70 * 1024)));
    check(large.code !== 1000 && large.code !== 4401, `a hello over 64 KB ends the connection (${large.code})`);
    check(started() === 1 && children().length === 1, 'none of them started a process');

    // 3. A reload is the same session.
    await page.waitForTimeout(1500);
    await page.mouse.click(900, 400);
    await page.reload();
    check(await until(() => shows(page), 20000), 'the page comes back after a reload');
    await page.waitForTimeout(1500);
    check(started() === 1 && children().length === 1, `a page and its reload are one session, one process (${started()} started)`);

    // 4. Garbage, and the session's process killed from outside.
    await Promise.all([raw('\r\n\r\n'), raw('GET\r\n\r\n'), raw(Buffer.alloc(8192, 0xff)), raw(`GET /${'a'.repeat(100000)} HTTP/1.1\r\n\r\n`)]);
    check(alive(), 'serve goes on after garbage');
    const [pid] = children();
    process.kill(Number(pid), 'SIGKILL');
    check(await until(() => ended(page), 15000), 'the session\'s process killed from outside: the page learns that its application has ended');
    check(await until(() => log.count('session \\d+ ended') === 1, 10000) && alive(), 'serve logs the end and goes on');
    const again = await browser.newPage({ viewport: { width: 1280, height: 800 } });
    again.on('dialog', (d) => d.accept());
    await again.goto(url);
    check(await until(() => shows(again), 30000) && started() === 2, 'a new page gets a new session');
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  finish('hello');
})();
