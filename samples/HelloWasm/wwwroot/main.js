// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Starts the .NET runtime and WPF NT (docs/WASM.md): wpf-nt.js installs its hooks before the WebAssembly module is
// instantiated (JavaScript Promise Integration), registers itself for [JSImport], creates the desktop and runs Main.
// ?nojspi makes the backend behave as in a browser without JavaScript Promise Integration.
import { dotnet } from './_framework/dotnet.js';
import * as wpfnt from './wpf-nt.js';

await wpfnt.start(dotnet, wpfnt, 'HelloWasm');
