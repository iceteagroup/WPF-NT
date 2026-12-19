// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Runs the modern tests in the page (docs/WASM.md): the results are console lines, shown on the page too.
import { dotnet } from './_framework/dotnet.js';
import * as wpfnt from './wpf-nt.js';

const log = document.getElementById('log');
const write = console.log;
console.log = (...args) => {
  write.apply(console, args);
  const text = args.join(' ');
  if (/^(PASS|FAIL|SKIP|WPFNT-TESTS-DONE|\d+\/\d+ passed)/.test(text)) {
    log.textContent += text + '\n';
    window.scrollTo(0, document.body.scrollHeight);
  }
};

await wpfnt.start(dotnet, wpfnt, 'WpfNt.Modern.Tests');
