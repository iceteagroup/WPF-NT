// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Emscripten library (linked with --js-library): the import that suspends the WebAssembly stack (wpfnt_browser.c).
// The marker lets wpf-nt.js find the function among the imports, whatever their names are after the link, and wrap it
// with WebAssembly.Suspending before the module is instantiated.
mergeInto(LibraryManager.library, {
  wpfnt_js_wait: function () {
    return globalThis.__wpfntWait ? globalThis.__wpfntWait() : undefined;
  },
  wpfnt_js_wait__postset: '_wpfnt_js_wait.__wpfntSuspending = true;',
});
