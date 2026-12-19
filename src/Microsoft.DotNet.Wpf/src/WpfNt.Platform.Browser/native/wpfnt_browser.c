// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// The wait of the WPF NT dispatcher loop in a web page, for builds that link dotnet.native.wasm (AOT, or any publish
// with the wasm-tools workload installed; docs/WASM.md, "JSPI with and without a native build").
//
// The loop calls wpfnt_wait (a P/Invoke) when it has nothing to do. wpfnt_wait calls the JavaScript import
// wpfnt_js_wait (wpfnt_browser.lib.js), which wpf-nt.js wraps with WebAssembly.Suspending (JavaScript Promise
// Integration) when the module is instantiated: the import returns the armed wait's promise and the whole WebAssembly
// stack is suspended until an event, a wake-up or the timeout resolves it. Builds that use the runtime as it ships
// (the interpreter without the workload) have no such import; there wpf-nt.js wraps the import behind Console.Clear().

extern void wpfnt_js_wait(void);

void wpfnt_wait(void)
{
    wpfnt_js_wait();
}
