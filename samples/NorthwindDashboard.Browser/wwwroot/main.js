// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
//
// Starts the .NET runtime and WPF NT (docs/WASM.md); the query string is passed to Main as arguments.
import { dotnet } from './_framework/dotnet.js';
import * as wpfnt from './wpf-nt.js';

await wpfnt.start(dotnet, wpfnt, 'NorthwindDashboard');
