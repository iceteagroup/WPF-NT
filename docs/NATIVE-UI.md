# Native UI switches

Some features can use the platform's own user interface (the system dialogs, the text selection of Android and iOS) or WPF NT's,
drawn by WPF. The `NativeUI` class (`WpfNt.Platform`) holds one switch per feature. WinForms-NT, MAUI NT and WPF NT have
the same switches, with the prefix `WinFormsNt`, `MauiNt` or `WpfNt`.

Each switch is read the first time it is used, from:

1. the `NativeUI` property, set in code before the feature is used;
2. else the AppContext switch `WpfNt.<Feature>` (a `RuntimeHostConfigurationOption` in the project);
3. else the environment variable `WPFNT_<FEATURE>`;
4. else the default.

Values are not case sensitive; an unknown value is the default.

| Property | AppContext switch | Environment variable | Values (default first) | What it does in WPF NT |
| --- | --- | --- | --- | --- |
| `Dialogs` | `WpfNt.Dialogs` | `WPFNT_DIALOGS` | `Native`, `Nt` | `MessageBox` and the file and folder dialogs outside Win32: the system's on Windows, macOS, Linux (the XDG desktop portal; message boxes are WPF NT's there), Android and iOS, the browser's file chooser in the browser and remote backends |
| `DateTimePicker` | `WpfNt.DateTimePicker` | `WPFNT_DATETIMEPICKER` | `Native`, `Nt` | `DatePicker`'s drop-down on a phone or tablet: the system's date picker in Android and iOS apps, and the browser's own picker in a phone or tablet browser (WASM, remote). Desktops and desktop browsers always show WPF's calendar, and so does a browser that refuses to open its picker. `Nt` keeps the calendar everywhere |
| `TextSelection` | `WpfNt.TextSelection` | `WPFNT_TEXTSELECTION` | `Native`, `Nt` | Android and iOS: a long press in a `TextBox`, `RichTextBox` or `PasswordBox` selects the word with handles in the system's accent color and the system's edit menu (Cut, Copy, Paste, Select all: Android's floating toolbar, iOS's edit menu from iOS 16). Phone and tablet browsers (WebAssembly, remote): an invisible text field lies over the focused `TextBox`, so the browser's own long press, selection handles and edit menu work; its edits and selection go to the box. `Nt` opens WPF's context menu instead |
| `WebView` | `WpfNt.WebView` | `WPFNT_WEBVIEW` | `Native`, `WebKitGTK`, `Headless`, `None`, `System` | The engine of WPF NT's WebView2 ([WEBVIEW.md](WEBVIEW.md)): `Native` is the platform backend's, else the operating system's. In the browser and remote backends the platform's engine is an iframe over the window: scripts, web messages and navigation events work in pages of the application's origin and in `NavigateToString`'s HTML; a page of another origin is only shown, as the browser allows, and custom schemes (`WebResourceRequested`) are not served |
| `WebViewSandbox` | `WpfNt.WebViewSandbox` | `WPFNT_WEBVIEWSANDBOX` | `false`, `true` | Whether WebKitGTK (Linux) runs web pages in its sandbox ([WEBVIEW.md](WEBVIEW.md), "WebKit's sandbox"). Set it before the first web view. The system web views of Windows, macOS, iOS and Android always have their own sandbox |
| `RemoteFiles` | `WpfNt.RemoteFiles` | `WPFNT_REMOTEFILES` | `Client`, `Server` | Remote backend: `Client` uploads from and downloads to the user's device; `Server` shows WPF NT's dialogs over the server's file system, for trusted users of an internal tool ([REMOTE.md](REMOTE.md)) |
| `McpNativeDialogs` | `WpfNt.Mcp.NativeDialogs` | `WPFNT_MCP_NATIVEDIALOGS` | `false`, `true` | While an MCP agent or an unattended script drives the application, message boxes and file dialogs are WPF NT's, which an agent can work; `true` keeps the system's ([MCP.md](MCP.md)). Also the `WpfNtMcpNativeDialogs` MSBuild property |

In a project file:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="WpfNt.Dialogs" Value="Nt" />
  <RuntimeHostConfigurationOption Include="WpfNt.RemoteFiles" Value="Server" />
</ItemGroup>
```

In code, before the application starts:

```csharp
WpfNt.Platform.NativeUI.TextSelection = WpfNt.Platform.NativeUIMode.Nt;
```
