// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// A static file server for published WPF NT browser applications (docs/WASM.md): the application/wasm type and the
// precompressed .br/.gz files the WebAssembly SDK writes next to each file.
//
//   node eng/WPF-NT/wasm/serve.js <wwwroot> [port]
//
// Also a module: require('./serve.js').serve(root, port) returns a promise of the http.Server.
'use strict';

const http = require('http');
const fs = require('fs');
const path = require('path');

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8',
  '.wasm': 'application/wasm', '.json': 'application/json', '.css': 'text/css; charset=utf-8', '.png': 'image/png',
  '.svg': 'image/svg+xml', '.ttf': 'font/ttf', '.otf': 'font/otf', '.txt': 'text/plain; charset=utf-8', '.ico': 'image/x-icon',
};

function serve(root, port = 0, options = {}) {
  root = path.resolve(root);
  const stats = { requests: 0, bytes: 0, files: [] };
  const server = http.createServer((request, response) => {
    let relative = decodeURIComponent(request.url.split('?')[0]);
    if (relative.endsWith('/')) {
      relative += 'index.html';
    }

    const file = path.join(root, relative);
    if (!file.startsWith(root)) {
      response.writeHead(403);
      response.end();
      return;
    }

    // The precompressed file when the browser accepts it (brotli first).
    const accepts = String(request.headers['accept-encoding'] || '');
    let served = file;
    let encoding = null;
    if (options.compress !== false) {
      if (/\bbr\b/.test(accepts) && fs.existsSync(file + '.br')) {
        served = file + '.br';
        encoding = 'br';
      } else if (/\bgzip\b/.test(accepts) && fs.existsSync(file + '.gz')) {
        served = file + '.gz';
        encoding = 'gzip';
      }
    }

    fs.readFile(served, (error, data) => {
      if (error) {
        response.writeHead(404, { 'Content-Type': 'text/plain' });
        response.end('Not found');
        return;
      }

      const headers = { 'Content-Type': TYPES[path.extname(file).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-cache' };
      if (encoding) {
        headers['Content-Encoding'] = encoding;
      }

      stats.requests++;
      stats.bytes += data.length;
      stats.files.push({ path: relative, bytes: data.length, raw: fs.statSync(file).size });
      response.writeHead(200, headers);
      response.end(data);
    });
  });
  server.stats = stats;
  return new Promise((resolve) => server.listen(port, '127.0.0.1', () => resolve(server)));
}

module.exports = { serve };

if (require.main === module) {
  const root = process.argv[2];
  if (!root) {
    console.error('usage: node serve.js <wwwroot> [port]');
    process.exit(2);
  }

  serve(root, Number(process.argv[3] || 8080)).then((server) => console.log(`Serving ${path.resolve(root)} at http://127.0.0.1:${server.address().port}/`));
}
