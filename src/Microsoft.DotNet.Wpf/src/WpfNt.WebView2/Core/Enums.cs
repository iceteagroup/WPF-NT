// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Why a navigation failed.</summary>
public enum CoreWebView2WebErrorStatus
{
    Unknown = 0,
    CertificateCommonNameIsIncorrect = 1,
    CertificateExpired = 2,
    ClientCertificateContainsErrors = 3,
    CertificateRevoked = 4,
    CertificateIsInvalid = 5,
    ServerUnreachable = 6,
    Timeout = 7,
    ErrorHttpInvalidServerResponse = 8,
    ConnectionAborted = 9,
    ConnectionReset = 10,
    Disconnected = 11,
    CannotConnect = 12,
    HostNameNotResolved = 13,
    OperationCanceled = 14,
    RedirectFailed = 15,
    UnexpectedError = 16,
    ValidAuthenticationCredentialsRequired = 17,
    ValidProxyAuthenticationRequired = 18,
}

/// <summary>The kind of resource a web resource request loads.</summary>
public enum CoreWebView2WebResourceContext
{
    All = 0,
    Document = 1,
    Stylesheet = 2,
    Image = 3,
    Media = 4,
    Font = 5,
    Script = 6,
    XmlHttpRequest = 7,
    Fetch = 8,
    TextTrack = 9,
    EventSource = 10,
    Websocket = 11,
    Manifest = 12,
    SignedExchange = 13,
    Ping = 14,
    CspViolationReport = 15,
    Other = 16,
}

/// <summary>Where web resource requests come from.</summary>
[Flags]
public enum CoreWebView2WebResourceRequestSourceKinds : uint
{
    None = 0,
    Document = 1,
    SharedWorker = 2,
    ServiceWorker = 4,
    All = 0xFFFFFFFF,
}

/// <summary>The kind of a permission.</summary>
public enum CoreWebView2PermissionKind
{
    UnknownPermission = 0,
    Microphone = 1,
    Camera = 2,
    Geolocation = 3,
    Notifications = 4,
    OtherSensors = 5,
    ClipboardRead = 6,
    MultipleAutomaticDownloads = 7,
    FileReadWrite = 8,
    Autoplay = 9,
    LocalFonts = 10,
    MidiSystemExclusiveMessages = 11,
    WindowManagement = 12,
}

/// <summary>The answer to a permission request.</summary>
public enum CoreWebView2PermissionState
{
    Default = 0,
    Allow = 1,
    Deny = 2,
}

/// <summary>Which process failed.</summary>
public enum CoreWebView2ProcessFailedKind
{
    BrowserProcessExited = 0,
    RenderProcessExited = 1,
    RenderProcessUnresponsive = 2,
    FrameRenderProcessExited = 3,
    UtilityProcessExited = 4,
    SandboxHelperProcessExited = 5,
    GpuProcessExited = 6,
    PpapiPluginProcessExited = 7,
    PpapiBrokerProcessExited = 8,
    UnknownProcessExited = 9,
}

/// <summary>Why a process failed.</summary>
public enum CoreWebView2ProcessFailedReason
{
    Unexpected = 0,
    Unresponsive = 1,
    Terminated = 2,
    Crashed = 3,
    LaunchFailed = 4,
    OutOfMemory = 5,
    ProfileDeleted = 6,
}

/// <summary>A cookie's SameSite policy.</summary>
public enum CoreWebView2CookieSameSiteKind
{
    None = 0,
    Lax = 1,
    Strict = 2,
}

/// <summary>Why the focus moves into the web view.</summary>
public enum CoreWebView2MoveFocusReason
{
    Programmatic = 0,
    Next = 1,
    Previous = 2,
}

/// <summary>The kind of a key event.</summary>
public enum CoreWebView2KeyEventKind
{
    KeyDown = 0,
    KeyUp = 1,
    SystemKeyDown = 2,
    SystemKeyUp = 3,
}

/// <summary>The image format of <see cref="CoreWebView2.CapturePreviewAsync"/>.</summary>
public enum CoreWebView2CapturePreviewImageFormat
{
    Png = 0,
    Jpeg = 1,
}

/// <summary>The kind of a JavaScript dialog.</summary>
public enum CoreWebView2ScriptDialogKind
{
    Alert = 0,
    Confirm = 1,
    Prompt = 2,
    Beforeunload = 3,
}

/// <summary>How a virtual host maps to a folder.</summary>
public enum CoreWebView2HostResourceAccessKind
{
    Deny = 0,
    Allow = 1,
    DenyCors = 2,
}

/// <summary>How <see cref="CoreWebView2Controller.Bounds"/> is interpreted.</summary>
public enum CoreWebView2BoundsMode
{
    UseRawPixels = 0,
    UseRasterizationScale = 1,
}

/// <summary>The color scheme the page prefers.</summary>
public enum CoreWebView2PreferredColorScheme
{
    Auto = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>The kind of a navigation.</summary>
public enum CoreWebView2NavigationKind
{
    Reload = 0,
    BackOrForward = 1,
    NewDocument = 2,
}

/// <summary>Pointer event kinds of composition controllers.</summary>
public enum CoreWebView2PointerEventKind
{
    Activate = 587,
    Down = 582,
    Enter = 585,
    Leave = 586,
    Up = 583,
    Update = 581,
}

/// <summary>Mouse event kinds of composition controllers.</summary>
public enum CoreWebView2MouseEventKind
{
    HorizontalWheel = 526,
    LeftButtonDoubleClick = 515,
    LeftButtonDown = 513,
    LeftButtonUp = 514,
    Leave = 675,
    MiddleButtonDoubleClick = 521,
    MiddleButtonDown = 519,
    MiddleButtonUp = 520,
    Move = 512,
    RightButtonDoubleClick = 518,
    RightButtonDown = 516,
    RightButtonUp = 517,
    Wheel = 522,
    XButtonDoubleClick = 525,
    XButtonDown = 523,
    XButtonUp = 524,
    NonClientRightButtonDown = 164,
    NonClientRightButtonUp = 165,
}

/// <summary>Mouse buttons and modifier keys of mouse events.</summary>
[Flags]
public enum CoreWebView2MouseEventVirtualKeys
{
    None = 0,
    LeftButton = 1,
    RightButton = 2,
    Shift = 4,
    Control = 8,
    MiddleButton = 16,
    XButton1 = 32,
    XButton2 = 64,
}
