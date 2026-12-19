// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The key of a session (docs/REMOTE.md, "Security"), run by tests/remote/run.sh with wpf-nt serve listening on
// every address (--host 0.0.0.0 --insecure):
//
// - every message the page sends carries its signature line, and the hello its public key;
// - another browser with the session's routing id but without its key is refused (4401), with a hello of its own key
//   or none, and the page there is keeps the session (its input still reaches the application, which still draws);
// - a signed message captured from the page and sent again on a socket of its own is refused (4401);
// - a reload returns to the same instance (no second session), signing with a higher epoch;
// - a page opened at an address that is not a secure context (the computer's own IP over http) says it needs HTTPS
//   and does not connect.
// It also prints how long the page takes from a frame to its signed acknowledgement, and to sign one message.
//
//   node keys.js <url> <serve log>

const { chromium } = require('playwright');
const fs = require('fs');
const os = require('os');

const [url, serveLog] = process.argv.slice(2);
const sessionItem = 'wpf-nt-session';
let failures = 0;
let passed = 0;

function check(condition, text) {
  console.log(`${condition ? 'ok' : 'FAILED'}: ${text}`);
  if (condition) {
    passed++;
  } else {
    failures++;
  }
}

const log = () => fs.readFileSync(serveLog, 'utf8');
const count = (pattern) => (log().match(new RegExp(pattern, 'gm')) || []).length;
const SIGNED = /^(\d+)\.(\d+)\.[A-Za-z0-9_-]{86}\n\{/;

async function until(condition, timeout) {
  const end = Date.now() + timeout;
  while (Date.now() < end) {
    if (await condition()) {
      return true;
    }

    await new Promise((r) => setTimeout(r, 200));
  }

  return condition();
}

// What a page's sockets send and receive: text frames sent, binary frames received, closes, with times.
function watch(page) {
  const record = { sent: [], frames: [], acks: new Map(), received: new Map(), closed: [], sockets: 0 };
  page.on('websocket', (ws) => {
    record.sockets++;
    ws.on('framesent', (frame) => {
      if (typeof frame.payload === 'string') {
        record.sent.push(frame.payload);
        const ack = /"t":"ack","s":(\d+)/.exec(frame.payload);
        if (ack) {
          record.acks.set(Number(ack[1]), Date.now());
        }
      }
    });
    ws.on('framereceived', (frame) => {
      if (typeof frame.payload !== 'string') {
        record.frames.push(Date.now());
        record.received.set(Buffer.from(frame.payload).readUInt32LE(0), Date.now());
      }
    });
    ws.on('close', () => record.closed.push(Date.now()));
  });
  return record;
}

// In a page of the same origin: a socket of its own to the session, sends the texts in order, resolves with its close.
function intrude(page, session, texts) {
  return page.evaluate(async ({ session, texts }) => {
    const ws = new WebSocket(`${location.origin.replace(/^http/, 'ws')}/ws?session=${encodeURIComponent(session)}${location.search ? `&${location.search.slice(1)}` : ''}`);
    return new Promise((resolve) => {
      ws.onopen = () => texts.forEach((text) => ws.send(text));
      ws.onclose = (e) => resolve({ code: e.code, reason: e.reason });
      setTimeout(() => resolve({ code: -1, reason: 'no close' }), 10000);
    });
  }, { session, texts });
}

// A hello signed with a new key of the intruder's own.
function foreignHello(page) {
  return page.evaluate(async () => {
    const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, false, ['sign', 'verify']);
    const jwk = await crypto.subtle.exportKey('jwk', pair.publicKey);
    const json = JSON.stringify({ t: 'hello', v: 1, screen: [800, 600, 1, 0, 0, 0], key: { kty: jwk.kty, crv: jwk.crv, x: jwk.x, y: jwk.y } });
    const counter = `${Date.now()}.0`;
    const signature = new Uint8Array(await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, pair.privateKey, new TextEncoder().encode(`${counter}.${json}`)));
    const text = btoa(String.fromCharCode(...signature)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    return `${counter}.${text}\n${json}`;
  });
}

// The page still has the session: a resize reaches the application, which draws the page again.
async function stillDrawn(page, record, width) {
  const before = record.frames.length;
  await page.setViewportSize({ width, height: 700 });
  return until(() => record.frames.length > before, 8000);
}

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1000, height: 700 } });
    const page = await context.newPage();
    page.on('dialog', (dialog) => dialog.accept());
    const record = watch(page);
    await page.goto(url);
    check(await until(() => count('session \\d+ started') === 1, 20000), 'the application starts');
    await until(() => record.frames.length > 0, 20000);
    await page.waitForTimeout(3000);
    await page.mouse.move(300, 300);
    await page.mouse.move(320, 310);
    await page.waitForTimeout(1000);

    // 1. The wire.
    const hello = record.sent.find((text) => /"t":"hello"/.test(text));
    check(record.sent.length > 3 && record.sent.every((text) => SIGNED.test(text)), `every message carries its signature line (${record.sent.length} messages)`);
    check(hello && /"key":\{"kty":"EC","crv":"P-256","x":"[A-Za-z0-9_-]{43}","y":"[A-Za-z0-9_-]{43}"\}/.test(hello), 'the hello carries the public key');
    const input = record.sent.find((text) => /"t":"input"/.test(text));
    check(!!input, 'the page sent input');
    const epoch = Number(SIGNED.exec(hello || '')?.[1]);

    // How long a frame waits for its acknowledgement (received to sent, as Playwright sees them), and one signature.
    const latencies = [...record.received].filter(([s]) => record.acks.has(s)).map(([s, t]) => record.acks.get(s) - t).sort((a, b) => a - b);
    const signing = await page.evaluate(async () => {
      const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, false, ['sign', 'verify']);
      const data = new TextEncoder().encode('1790000000000.12.{"t":"ack","s":123}');
      const start = performance.now();
      for (let i = 0; i < 200; i++) {
        await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, pair.privateKey, data);
      }

      return (performance.now() - start) / 200;
    });
    console.log(`  frames ${record.frames.length}, acknowledged after ${latencies.length ? latencies[Math.floor(latencies.length / 2)] : '?'} ms (median), `
      + `${latencies.length ? latencies[Math.floor(latencies.length * 0.9)] : '?'} ms (90%); a signature takes ${signing.toFixed(3)} ms`);

    // 2. Another browser with the routing id, without the key (a page of the same origin that does not start a session).
    const session = await page.evaluate((item) => sessionStorage.getItem(item), sessionItem);
    check(!!session, 'the page has the routing id of its session');
    const other = await (await browser.newContext()).newPage();
    await other.goto(new URL('not-found', url).href);
    const unsigned = await intrude(other, session, [JSON.stringify({ t: 'hello', v: 1, screen: [800, 600, 1, 0, 0, 0] })]);
    check(unsigned.code === 4401, `a hello without the key is refused (${unsigned.code} ${unsigned.reason})`);
    const foreign = await intrude(other, session, [await foreignHello(other)]);
    check(foreign.code === 4401, `a hello of another key is refused (${foreign.code} ${foreign.reason})`);
    check(record.closed.length === 0 && await stillDrawn(page, record, 980), 'the page there is keeps the session: the application still answers it');

    // 3. A captured message sent again.
    const replayed = await intrude(other, session, [hello, input]);
    check(replayed.code === 4401, `the captured hello and input sent again are refused (${replayed.code} ${replayed.reason})`);
    const replayedInput = await intrude(other, session, [input]);
    check(replayedInput.code === 4401, `a captured input sent again is refused (${replayedInput.code})`);
    check(record.closed.length === 0 && await stillDrawn(page, record, 1000), 'the page there is still keeps the session');

    // 4. A reload: the same instance, a higher epoch.
    await page.mouse.click(5, 5);
    const sentBefore = record.sent.length;
    await page.reload();
    await until(() => record.sent.slice(sentBefore).some((text) => /"t":"hello"/.test(text)), 10000);
    await page.waitForTimeout(3000);
    const hello2 = record.sent.slice(sentBefore).find((text) => /"t":"hello"/.test(text));
    const epoch2 = Number(SIGNED.exec(hello2 || '')?.[1]);
    check(epoch2 > epoch, `a reload signs with a higher epoch (${epoch} then ${epoch2})`);
    check(count('session \\d+ started') === 1 && count('session \\d+ ended') === 0, 'a reload returns to the same instance');
    check(await page.evaluate(() => document.querySelectorAll('[data-wpfnt-window] canvas').length) > 0, 'a reload shows the application again');
    check(record.sent.slice(sentBefore).every((text) => SIGNED.test(text)), 'the reloaded page signs too');

    // 5. Not a secure context: the computer's own address over http.
    const ip = Object.values(os.networkInterfaces()).flat().find((a) => a && a.family === 'IPv4' && !a.internal)?.address;
    if (ip) {
      const insecure = await (await browser.newContext()).newPage();
      const insecureUrl = new URL(url);
      insecureUrl.hostname = ip;
      const sockets = watch(insecure);
      await insecure.goto(insecureUrl.href);
      const shown = await until(() => insecure.evaluate(() => document.body.innerText.includes('This application needs a secure connection (HTTPS).')), 10000);
      check(shown && sockets.sockets === 0, `a page at ${insecureUrl.host} (not a secure context) says it needs HTTPS and does not connect`);
      check(count('session \\d+ started') === 1, 'no session started for it');
    } else {
      console.log('  (no address other than loopback: the insecure page is not checked)');
    }
  } catch (e) {
    check(false, `${e.stack || e}`);
  } finally {
    await browser.close();
  }

  console.log(`keys: ${passed} passed, ${failures} failed`);
  process.exit(failures === 0 ? 0 : 1);
})();
