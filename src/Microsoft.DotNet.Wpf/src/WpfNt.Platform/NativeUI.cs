// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform;

/// <summary>Whether a feature uses the platform's own user interface or WPF NT's, drawn by WPF.</summary>
public enum NativeUIMode
{
    /// <summary>The platform's user interface where it has one, else WPF NT's.</summary>
    Native = 0,

    /// <summary>WPF NT's user interface, drawn by WPF, everywhere.</summary>
    Nt = 1,
}

/// <summary>Whose files the file dialogs of the remote backend show.</summary>
public enum NativeUIRemoteFiles
{
    /// <summary>The user's: an open dialog uploads files from the user's device, a save dialog downloads the file.</summary>
    Client = 0,

    /// <summary>The server's: WPF NT's own dialogs over the server's file system, for trusted users.</summary>
    Server = 1,
}

/// <summary>
/// The switches that choose between the platform's user interface and WPF NT's (docs/NATIVE-UI.md). WinForms-NT,
/// MAUI NT and WPF NT have the same switches. Each one is read, the first time it is used, from a property set in code,
/// else the <c>WpfNt.&lt;Feature&gt;</c> AppContext switch (a <c>RuntimeHostConfigurationOption</c> in the project),
/// else the <c>WPFNT_&lt;FEATURE&gt;</c> environment variable, else its default. The values are not case sensitive; an
/// unknown value is the default.
/// </summary>
public static class NativeUI
{
    private const string SwitchPrefix = "WpfNt.";
    private const string VariablePrefix = "WPFNT_";

    private static NativeUIMode? s_dialogs;
    private static NativeUIMode? s_dateTimePicker;
    private static NativeUIMode? s_textSelection;
    private static string? s_webView;
    private static NativeUIRemoteFiles? s_remoteFiles;
    private static bool? s_mcpNativeDialogs;
    private static bool? s_webViewSandbox;

    /// <summary>
    /// Message boxes and file dialogs outside Win32: the platform's (Windows, macOS, the XDG desktop portal on Linux,
    /// Android, iOS, the browser's file chooser in the browser and remote backends) where it has them, or WPF NT's.
    /// <c>WpfNt.Dialogs</c>, <c>WPFNT_DIALOGS</c>; <see cref="NativeUIMode.Native"/> by default.
    /// </summary>
    public static NativeUIMode Dialogs
    {
        get => s_dialogs ??= ReadMode("Dialogs");
        set => s_dialogs = value;
    }

    /// <summary>
    /// The drop-down of <c>DatePicker</c> on a phone or tablet: the system's date picker (Android, iOS) or a phone
    /// browser's own, or WPF's calendar. Desktops and desktop browsers always show the calendar.
    /// <c>WpfNt.DateTimePicker</c>, <c>WPFNT_DATETIMEPICKER</c>; <see cref="NativeUIMode.Native"/> by default.
    /// </summary>
    public static NativeUIMode DateTimePicker
    {
        get => s_dateTimePicker ??= ReadMode("DateTimePicker");
        set => s_dateTimePicker = value;
    }

    /// <summary>
    /// Text selection by touch: on Android and iOS a long press in a text editor selects with handles and the system's
    /// edit menu (Cut, Copy, Paste, Select all); in a phone or tablet browser (WebAssembly, remote) a text box gets the
    /// browser's own, on an invisible text field over it (TextMirror); or WPF's context menu. <c>WpfNt.TextSelection</c>,
    /// <c>WPFNT_TEXTSELECTION</c>; <see cref="NativeUIMode.Native"/> by default.
    /// </summary>
    public static NativeUIMode TextSelection
    {
        get => s_textSelection ??= ReadMode("TextSelection");
        set => s_textSelection = value;
    }

    /// <summary>
    /// The web engine of WPF NT's WebView2 (docs/WEBVIEW.md): <c>Native</c> (the default: the platform backend's, else
    /// the operating system's) or an engine by name: <c>WebKitGTK</c>, <c>Headless</c>, <c>None</c>, <c>System</c>.
    /// <c>WpfNt.WebView</c>, <c>WPFNT_WEBVIEW</c>.
    /// </summary>
    public static string WebView
    {
        get => s_webView ??= Read("WebView") is { Length: > 0 } engine ? engine : "Native";
        set => s_webView = string.IsNullOrEmpty(value) ? "Native" : value;
    }

    /// <summary>
    /// Whose files the file dialogs of the remote backend show: the user's (<see cref="NativeUIRemoteFiles.Client"/>, the
    /// default: an open dialog uploads files from the user's device, a save dialog downloads the file the application
    /// writes) or the server's (<see cref="NativeUIRemoteFiles.Server"/>, WPF NT's own dialogs over the server's file
    /// system, for trusted users of an internal tool). <c>WpfNt.RemoteFiles</c>, <c>WPFNT_REMOTEFILES</c>. Read when
    /// the remote platform starts.
    /// </summary>
    public static NativeUIRemoteFiles RemoteFiles
    {
        get => s_remoteFiles ??= Enum.TryParse(Read("RemoteFiles"), ignoreCase: true, out NativeUIRemoteFiles files) && Enum.IsDefined(files) ? files : NativeUIRemoteFiles.Client;
        set => s_remoteFiles = value;
    }

    /// <summary>
    /// Whether message boxes and file dialogs keep the platform's while an MCP agent or a script drives the application
    /// (docs/MCP.md): by default (<see langword="false"/>) they are WPF NT's, which an agent can work.
    /// <c>WpfNt.Mcp.NativeDialogs</c>, <c>WPFNT_MCP_NATIVEDIALOGS</c>.
    /// </summary>
    public static bool McpNativeDialogs
    {
        get => s_mcpNativeDialogs ??= Read("Mcp.NativeDialogs") is { } value && (value == "1" || bool.TryParse(value, out bool on) && on);
        set => s_mcpNativeDialogs = value;
    }

    /// <summary>
    /// Whether WebKitGTK, the web engine on Linux, runs web pages in its sandbox (bubblewrap): <see langword="false"/> by
    /// default, as WebKitGTK 4.1's own default. The sandbox needs unprivileged user namespaces, which Ubuntu 24.04 does not
    /// allow: where it cannot start, web views then fail with an error that says so (docs/WEBVIEW.md). Set it before the
    /// first web view. The system web views of Windows, macOS, iOS and Android always have their own sandbox.
    /// <c>WpfNt.WebViewSandbox</c>, <c>WPFNT_WEBVIEWSANDBOX</c>.
    /// </summary>
    public static bool WebViewSandbox
    {
        get => s_webViewSandbox ??= Read("WebViewSandbox") is { } value && (value == "1" || bool.TryParse(value, out bool on) && on);
        set => s_webViewSandbox = value;
    }

    private static NativeUIMode ReadMode(string feature)
        => Enum.TryParse(Read(feature), ignoreCase: true, out NativeUIMode mode) && Enum.IsDefined(mode) ? mode : NativeUIMode.Native;

    /// <summary>The AppContext switch of <paramref name="feature"/>, else its environment variable.</summary>
    private static string? Read(string feature)
    {
        object? data = AppContext.GetData(SwitchPrefix + feature);
        string? value = data as string ?? (data is bool flag ? (flag ? "true" : "false") : null);
        return (value ?? Environment.GetEnvironmentVariable(VariablePrefix + feature.Replace('.', '_').ToUpperInvariant()))?.Trim();
    }
}
