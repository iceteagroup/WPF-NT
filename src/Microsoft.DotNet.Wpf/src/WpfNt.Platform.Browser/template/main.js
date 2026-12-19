// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Starts the .NET runtime and WPF NT (docs/WASM.md): wpf-nt.js installs its hooks before the WebAssembly module is
// instantiated (JavaScript Promise Integration), registers itself for [JSImport], creates the desktop and runs the
// application's Main. The WPF-NT project SDK uses this file unless the project has its own wwwroot/main.js.
import { dotnet } from './_framework/dotnet.js';
import * as wpfnt from './wpf-nt.js';

await wpfnt.start(dotnet, wpfnt);
