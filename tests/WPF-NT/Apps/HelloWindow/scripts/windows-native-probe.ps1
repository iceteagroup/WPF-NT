# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# The native Windows backend's window features, driven by real input with desktop screenshots (HelloWindow with
# Native.xaml, WPFNT_PLATFORM=Windows):
#   icon     Window.Icon from an SVG: WM_GETICON's big and small icons, their sizes and colors;
#   cursor   a cursor file and Cursors.Help under the mouse (GetCursorInfo: handle, size, hot spot);
#   chrome   WindowChrome: WM_NCHITTEST (caption, borders, the maximize button), moving by the title bar, resizing by
#            the border, maximizing with WPF's button and by a double click on the caption, snap layouts' flyout;
#   touch    InjectTouchInput: a tap clicks a button, one finger drags and two fingers pinch an element (manipulations);
#   uia      UI Automation events a screen reader acts on (focus, live regions) and Narrator running with the window;
#   ime      input methods through TSF (Microsoft Pinyin, the Microsoft Japanese IME): compositions in place, candidates;
#   dpi      per-monitor DPI: the display's scale changed to 125/150/200 % while the window is open (WM_DPICHANGED),
#            windows started at 150 %, maximize and restore;
#   dragmove Window.DragMove from the caption of a borderless window (DragMove.xaml): Windows' move loop, Aero Snap;
#   caption  a WPF NT window without WindowChrome against a native WS_OVERLAPPEDWINDOW (a Windows Forms form): the
#            caption's height and its buttons as DWM draws them, at 100 % and at 150 % (the system DPI stays 96 %, so a
#            process that is not per-monitor aware itself gets the caption of the wrong DPI); the processes' awareness.
#   opacity  Window.Opacity without AllowsTransparency (OpacityProbe): WS_EX_LAYERED and the layered alpha at 0.5, 0.25,
#            none at 1, the blend on the screen and the frame fading and repainted opaque, Motion's window-open and
#            window-close sampled frame by frame (the window closes after the exit), a popup's half-transparent content,
#            an AllowsTransparency window: see-through where it draws nothing, also after a resize.
# Windows PowerShell 5.1. Writes PNGs and results.txt to -OutDir; the exit code is the number of failed checks
# (checks that depend on what the runner offers, such as an input method or a display mode, are reported as SKIP).
#
# Usage: powershell -File windows-native-probe.ps1 -HelloDir <HelloWindow output> -OutDir <dir> [-Parts icon,cursor,...]
param(
    [Parameter(Mandatory = $true)][string]$HelloDir,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Parts = 'icon,cursor,chrome,touch,uia,ime,dpi,dragmove,caption,opacity'
)

$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$HelloDir = (Resolve-Path $HelloDir).Path
$scripts = Split-Path -Parent $MyInvocation.MyCommand.Path
$selected = $Parts.Split(',') | ForEach-Object { $_.Trim() }

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Native
{
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] public static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int cx, int cy, uint step, IntPtr brush, uint flags);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr obj, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobLimits info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("user32.dll")] static extern bool InitializeTouchInjection(uint maxCount, uint mode);
    [DllImport("user32.dll", SetLastError = true)] static extern bool InjectTouchInput(uint count, [In] POINTER_TOUCH_INFO[] contacts);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size; public int Flags; public IntPtr Cursor; public POINT Position; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool Icon; public int HotX; public int HotY; public IntPtr Mask; public IntPtr Color; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO
    {
        public uint PointerType, PointerId, FrameId, PointerFlags;
        public IntPtr SourceDevice, HwndTarget;
        public POINT PixelLocation, HimetricLocation, PixelLocationRaw, HimetricLocationRaw;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO Info;
        public uint TouchFlags, TouchMask;
        public RECT Contact, ContactRaw;
        public uint Orientation, Pressure;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JobLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    static IntPtr s_job;

    public static string Contain(IntPtr process)
    {
        if (s_job == IntPtr.Zero)
        {
            s_job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JobLimits { LimitFlags = 0x2000 | 0x100 | 0x2, ProcessMemoryLimit = new UIntPtr(3UL << 30), PerProcessUserTimeLimit = 300L * 10000000L };
            if (!SetInformationJobObject(s_job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits)))) return "limits failed: " + Marshal.GetLastWin32Error();
        }

        return AssignProcessToJobObject(s_job, process) ? "contained" : "not contained: " + Marshal.GetLastWin32Error();
    }

    public static void MoveTo(int x, int y)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        mouse_event(0x0001 | 0x8000, (int)((x * 65535L) / Math.Max(1, w - 1)), (int)((y * 65535L) / Math.Max(1, h - 1)), 0, IntPtr.Zero);
        Thread.Sleep(30);
    }

    public static void Down() { mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); }
    public static void Up() { mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); }
    public static void Click(int x, int y) { MoveTo(x, y); Down(); Up(); Thread.Sleep(200); }
    public static void DoubleClick(int x, int y) { MoveTo(x, y); Down(); Up(); Down(); Up(); Thread.Sleep(300); }
    public static void RightClick(int x, int y) { MoveTo(x, y); mouse_event(0x0008, 0, 0, 0, IntPtr.Zero); Thread.Sleep(40); mouse_event(0x0010, 0, 0, 0, IntPtr.Zero); Thread.Sleep(500); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string title);
    // The system menu (a #32768 popup menu window) is shown.
    public static bool MenuShown() { IntPtr menu = FindWindow("#32768", null); return menu != IntPtr.Zero && IsWindowVisible(menu); }

    public static void Drag(int x0, int y0, int x1, int y1)
    {
        MoveTo(x0, y0);
        Thread.Sleep(150);
        Down();
        int steps = 20;
        for (int i = 1; i <= steps; i++) MoveTo(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps);
        Thread.Sleep(150);
        Up();
        Thread.Sleep(400);
    }

    public static int Target;

    public static int ForegroundPid() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid; }

    // Keys only while the application's window is in the foreground (keys typed into the runner's console froze it).
    public static bool Key(byte vk, bool down)
    {
        if (down && Target != 0 && ForegroundPid() != Target) return false;
        keybd_event(vk, (byte)MapVirtualKey(vk, 0), down ? 0u : 2u, IntPtr.Zero);
        Thread.Sleep(40);
        return true;
    }

    public static bool Press(byte vk) { bool ok = Key(vk, true); Key(vk, false); Thread.Sleep(60); return ok; }

    public static bool Type(string letters)
    {
        bool ok = true;
        foreach (char c in letters.ToUpperInvariant()) ok &= Press((byte)c);
        return ok;
    }

    public static void Chord(byte modifier, byte vk) { Key(modifier, true); Key(vk, true); Key(vk, false); Key(modifier, false); Thread.Sleep(150); }

    // The visible top-level WPF NT window of a process.
    public static IntPtr WindowOf(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            var name = new StringBuilder(64);
            GetClassName(hwnd, name, 64);
            if (owner == pid && IsWindowVisible(hwnd) && name.ToString() == "WpfNtWindow") { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // Minimizes the visible top-level windows of a process (Narrator's home and "updates" windows cover the desktop).
    public static int MinimizeWindowsOf(int pid)
    {
        int count = 0;
        EnumWindows((hwnd, _) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            if (owner == pid && IsWindowVisible(hwnd)) { ShowWindow(hwnd, 6); count++; }
            return true;
        }, IntPtr.Zero);
        return count;
    }

    public static int[] WindowRect(IntPtr hwnd) { RECT r; GetWindowRect(hwnd, out r); return new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top }; }
    public static int[] ClientSize(IntPtr hwnd) { RECT r; GetClientRect(hwnd, out r); return new[] { r.Right - r.Left, r.Bottom - r.Top }; }
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    public static int[] ClientOrigin(IntPtr hwnd) { var p = new POINT(); ClientToScreen(hwnd, ref p); return new[] { p.X, p.Y }; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    // The process of the top-level window at a screen point (what a click there reaches).
    public static int PidAt(int x, int y)
    {
        IntPtr hwnd = WindowFromPoint(new POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero) return 0;
        uint pid;
        GetWindowThreadProcessId(GetAncestor(hwnd, 2 /* GA_ROOT */), out pid);
        return (int)pid;
    }

    public static int HitTest(IntPtr hwnd, int x, int y) { return (int)SendMessage(hwnd, 0x0084, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF))); }

    // An icon or cursor: "WxH hot=x,y" and, with a path, its image saved as PNG (on white) with the color at (px, py).
    public static string Describe(IntPtr icon, string path, int px, int py)
    {
        ICONINFO info;
        if (icon == IntPtr.Zero || !GetIconInfo(icon, out info)) return "none";
        BITMAP bitmap;
        IntPtr bits = info.Color != IntPtr.Zero ? info.Color : info.Mask;
        GetObject(bits, Marshal.SizeOf(typeof(BITMAP)), out bitmap);
        int width = bitmap.Width, height = info.Color != IntPtr.Zero ? bitmap.Height : bitmap.Height / 2;
        if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
        if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
        string result = width + "x" + height + " hot=" + info.HotX + "," + info.HotY;
        if (path != null)
        {
            using (var image = new Bitmap(width, height))
            {
                using (Graphics g = Graphics.FromImage(image))
                {
                    g.Clear(Color.White);
                    IntPtr hdc = g.GetHdc();
                    DrawIconEx(hdc, 0, 0, icon, width, height, 0, IntPtr.Zero, 3);
                    g.ReleaseHdc(hdc);
                }

                image.Save(path, ImageFormat.Png);
                Color c = image.GetPixel(Math.Min(width - 1, px * width / 100), Math.Min(height - 1, py * height / 100));
                result += " color=" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            }
        }

        return result;
    }

    public static IntPtr CurrentCursor() { var info = new CURSORINFO { Size = Marshal.SizeOf(typeof(CURSORINFO)) }; GetCursorInfo(ref info); return info.Cursor; }

    // A desktop screenshot with the mouse cursor drawn in.
    public static void Shot(string path)
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        using (var bitmap = new Bitmap(w, h))
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
                var info = new CURSORINFO { Size = Marshal.SizeOf(typeof(CURSORINFO)) };
                if (GetCursorInfo(ref info) && info.Cursor != IntPtr.Zero)
                {
                    ICONINFO icon;
                    int hx = 0, hy = 0;
                    if (GetIconInfo(info.Cursor, out icon)) { hx = icon.HotX; hy = icon.HotY; if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color); if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask); }
                    IntPtr hdc = g.GetHdc();
                    DrawIconEx(hdc, info.Position.X - x - hx, info.Position.Y - y - hy, info.Cursor, 0, 0, 0, IntPtr.Zero, 3);
                    g.ReleaseHdc(hdc);
                }
            }

            bitmap.Save(path, ImageFormat.Png);
        }
    }

    // Touch injection: contacts as (x, y) pairs, all in one frame.
    static bool s_touch;
    static uint s_frame;

    public static string InitTouch()
    {
        if (!s_touch) s_touch = InitializeTouchInjection(10, 2 /* TOUCH_FEEDBACK_INDIRECT */);
        return s_touch ? "ok" : "failed " + Marshal.GetLastWin32Error();
    }

    // flags: 0 down, 1 update, 2 up.
    public static bool Touch(int kind, int[] points)
    {
        int n = points.Length / 2;
        var contacts = new POINTER_TOUCH_INFO[n];
        uint flags = kind == 0 ? 0x10000u | 0x2u | 0x4u : kind == 1 ? 0x20000u | 0x2u | 0x4u : 0x40000u;
        s_frame++;
        for (int i = 0; i < n; i++)
        {
            int px = points[i * 2], py = points[i * 2 + 1];
            contacts[i].Info.PointerType = 2; // PT_TOUCH
            contacts[i].Info.PointerId = (uint)i;
            contacts[i].Info.PointerFlags = flags;
            contacts[i].Info.PixelLocation = new POINT { X = px, Y = py };
            contacts[i].TouchMask = 0x1 | 0x4; // TOUCH_MASK_CONTACTAREA | TOUCH_MASK_PRESSURE
            contacts[i].Contact = new RECT { Left = px - 2, Top = py - 2, Right = px + 2, Bottom = py + 2 };
            contacts[i].Pressure = 512;
        }

        bool ok = InjectTouchInput((uint)n, contacts);
        if (!ok)
        {
            var at = new StringBuilder();
            for (int i = 0; i < n; i++) at.Append(" " + points[i * 2] + "," + points[i * 2 + 1]);
            Console.WriteLine("InjectTouchInput failed: " + Marshal.GetLastWin32Error() + " (frame " + s_frame + ", kind " + kind + ", contacts" + at + ")");
        }
        Thread.Sleep(16);
        return ok;
    }

    public static bool Tap(int x, int y) { bool ok = Touch(0, new[] { x, y }); Thread.Sleep(60); ok &= Touch(2, new[] { x, y }); Thread.Sleep(300); return ok; }

    public static bool TouchDrag(int x0, int y0, int x1, int y1)
    {
        bool ok = Touch(0, new[] { x0, y0 });
        for (int i = 1; i <= 20; i++) ok &= Touch(1, new[] { x0 + (x1 - x0) * i / 20, y0 + (y1 - y0) * i / 20 });
        ok &= Touch(2, new[] { x1, y1 });
        Thread.Sleep(300);
        return ok;
    }

    // Two fingers move apart horizontally around (cx, cy) from distance d0 to d1.
    public static bool Pinch(int cx, int cy, int d0, int d1)
    {
        bool ok = Touch(0, new[] { cx - d0 / 2, cy, cx + d0 / 2, cy });
        for (int i = 1; i <= 20; i++) { int d = d0 + (d1 - d0) * i / 20; ok &= Touch(1, new[] { cx - d / 2, cy, cx + d / 2, cy }); }
        ok &= Touch(2, new[] { cx - d1 / 2, cy, cx + d1 / 2, cy });
        Thread.Sleep(300);
        return ok;
    }
}
"@

# Per-monitor aware (v2): every position here is in physical pixels, as the backend's.
[Native]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$results = New-Object System.Collections.Generic.List[string]
$failures = 0
Remove-Item (Join-Path $OutDir 'results.txt') -ErrorAction SilentlyContinue

function Check([string]$name, [bool]$ok, [string]$detail = '', [switch]$Optional) {
    $line = if ($ok) { "PASS $name $detail" } elseif ($Optional) { "SKIP $name $detail" } else { "FAIL $name $detail" }
    if (-not $ok -and -not $Optional) { $script:failures++ }
    $script:results.Add($line)
    Add-Content (Join-Path $OutDir 'results.txt') $line
    Write-Host "[$((Get-Date).ToString('HH:mm:ss'))] $line"
}

function Shot([string]$name) { $path = Join-Path $OutDir $name; [Native]::Shot($path); Write-Host "screenshot $path" }
function Output([string]$file) { if (Test-Path $file) { Get-Content $file -Raw -ErrorAction SilentlyContinue } else { '' } }
function WaitFor([string]$file, [string]$pattern, [int]$seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if ((Output $file) -match $pattern) { return $true }; Start-Sleep -Milliseconds 200 }
    return $false
}
function Count([string]$file, [string]$pattern) { ([regex]::Matches((Output $file), $pattern)).Count }
function LastMatch([string]$file, [string]$pattern) { $m = [regex]::Matches((Output $file), $pattern); if ($m.Count -gt 0) { $m[$m.Count - 1].Value.Trim() } else { '' } }
function Positions([string]$file) {
    $at = @{}
    foreach ($m in [regex]::Matches((Output $file), 'AT (\w+) (-?\d+) (-?\d+)')) { $at[$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value) }
    return $at
}

$apps = New-Object System.Collections.Generic.List[object]
function Start-Hello([string]$name, [hashtable]$environment = @{}, [string]$ready = 'AT ImeBox') {
    $env:WPFNT_PLATFORM = 'Windows'
    $env:HELLO_XAML = 'Native.xaml'
    $env:WPFNT_TRACE_IME = '1'
    foreach ($k in @('HELLO_KEYBOARD_LAYOUT', 'HELLO_POSITION')) { Remove-Item "env:$k" -ErrorAction SilentlyContinue }
    foreach ($k in $environment.Keys) { Set-Item "env:$k" $environment[$k] }
    $out = Join-Path $OutDir "$name-stdout.txt"
    $err = Join-Path $OutDir "$name-stderr.txt"
    $p = Start-Process dotnet -ArgumentList @((Join-Path $HelloDir 'HelloWindow.dll'), '--exit-after', '300000') -WorkingDirectory $HelloDir -RedirectStandardOutput $out -RedirectStandardError $err -PassThru
    $null = $p.Handle
    Write-Host "started $name $($p.Id): $([Native]::Contain($p.Handle))"
    $app = @{ Name = $name; Process = $p; Out = $out; Err = $err; Hwnd = [IntPtr]::Zero }
    $apps.Add($app)
    if (WaitFor $out $ready 90) {
        for ($k = 0; $k -lt 40 -and $app.Hwnd -eq [IntPtr]::Zero; $k++) { $app.Hwnd = [Native]::WindowOf($p.Id); if ($app.Hwnd -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 250 } }
    }

    return $app
}
function Stop-Hello($app) {
    if ($null -eq $app) { return }
    if (-not $app.Process.HasExited) { $app.Process | Stop-Process -Force -ErrorAction SilentlyContinue }
    Write-Host "--- $($app.Name) stdout (last lines)"
    Get-Content $app.Out -ErrorAction SilentlyContinue | Select-Object -Last 30
    Write-Host "--- $($app.Name) stderr"
    Get-Content $app.Err -ErrorAction SilentlyContinue | Select-Object -First 60
}
function Focus($app) {
    [Native]::Target = $app.Process.Id
    [Native]::SetForegroundWindow($app.Hwnd) | Out-Null
    Start-Sleep -Milliseconds 400
}

Write-Host "Screen: $([Native]::GetSystemMetrics(0))x$([Native]::GetSystemMetrics(1)); parts: $($selected -join ',')"
Write-Host "OS: $((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version)"

$a = $null
if ($selected | Where-Object { $_ -in @('icon', 'cursor', 'chrome', 'touch', 'uia') }) {
    $a = Start-Hello 'native' @{ WPFNT_TRACE_TOUCH = '1' }
    Check 'native probe window shown' ($a.Hwnd -ne [IntPtr]::Zero) "(hwnd $($a.Hwnd))"
    Start-Sleep -Seconds 1
    Shot '01-native-window.png'
}

$at = if ($null -ne $a) { Positions $a.Out } else { @{} }

# Window.Icon from an SVG: the big and small icons are the SVG (blue square, orange circle) at the icon sizes.
if ('icon' -in $selected -and $a.Hwnd -ne [IntPtr]::Zero) {
    $big = [Native]::SendMessage($a.Hwnd, 0x007F, [IntPtr]1, [IntPtr]::Zero)
    $small = [Native]::SendMessage($a.Hwnd, 0x007F, [IntPtr]0, [IntPtr]::Zero)
    $bigInfo = [Native]::Describe($big, (Join-Path $OutDir 'icon-big.png'), 50, 50)
    $bigCorner = [Native]::Describe($big, $null, 0, 0)
    $smallInfo = [Native]::Describe($small, (Join-Path $OutDir 'icon-small.png'), 50, 50)
    $edge = [Native]::Describe($big, (Join-Path $OutDir 'icon-big-edge.png'), 12, 50)
    $sizeBig = [Native]::GetSystemMetrics(11); $sizeSmall = [Native]::GetSystemMetrics(49)
    Check 'icon: WM_GETICON big at SM_CXICON' ($bigInfo -match "^${sizeBig}x${sizeBig}") "($bigInfo)"
    Check 'icon: WM_GETICON small at SM_CXSMICON' ($smallInfo -match "^${sizeSmall}x${sizeSmall}") "($smallInfo)"
    Check 'icon: the SVG drawn (orange circle in the middle)' ($bigInfo -match 'color=F[A-F0-9]9[0-9A-F]0[0-9A-F]') "($bigInfo)"
    Check 'icon: the SVG drawn (blue square at the edge)' ($edge -match 'color=1[0-9A-F]6[0-9A-F]C[0-9A-F]') "($edge)"
    Write-Host "ICON corner $bigCorner"
}

# Cursors: a cursor file over CursorArea (32x32, hot spot 7,9 at 96 DPI) and Cursors.Help over HelpArea.
if ('cursor' -in $selected -and $at['CursorArea']) {
    Focus $a
    $arrow = [Native]::LoadCursor([IntPtr]::Zero, [IntPtr]32512)
    $help = [Native]::LoadCursor([IntPtr]::Zero, [IntPtr]32651)
    [Native]::MoveTo($at['CursorArea'][0], $at['CursorArea'][1]); [Native]::MoveTo($at['CursorArea'][0] + 3, $at['CursorArea'][1] + 2)
    Start-Sleep -Milliseconds 500
    $custom = [Native]::CurrentCursor()
    $customInfo = [Native]::Describe($custom, (Join-Path $OutDir 'cursor-custom.png'), 50, 50)
    Shot '02-cursor-file.png'
    Check 'cursor: a cursor file over CursorArea' ($custom -ne [IntPtr]::Zero -and $custom -ne $arrow -and $custom -ne $help) "(handle $custom, $customInfo)"
    Check 'cursor: its hot spot and image' ($customInfo -match 'hot=7,9' -and $customInfo -match 'color=FF00FF') "($customInfo)"
    [Native]::MoveTo($at['HelpArea'][0], $at['HelpArea'][1]); [Native]::MoveTo($at['HelpArea'][0] + 3, $at['HelpArea'][1] + 2)
    Start-Sleep -Milliseconds 500
    $now = [Native]::CurrentCursor()
    Shot '03-cursor-help.png'
    Check 'cursor: Cursors.Help over HelpArea' ($now -eq $help) "(handle $now, help $help)"
}

# WindowChrome: hit tests, moving, resizing, maximizing (WPF's button, the caption) and snap layouts.
if ('chrome' -in $selected -and $at['MaxButton']) {
    Focus $a
    $hwnd = $a.Hwnd
    $r = [Native]::WindowRect($hwnd)
    $client = [Native]::ClientSize($hwnd)
    Write-Host "window $($r -join ',') client $($client -join 'x')"
    Check 'chrome: the client area covers the window (no system frame)' ([Math]::Abs($client[0] - $r[2]) -le 2 -and [Math]::Abs($client[1] - $r[3]) -le 2) "(window $($r[2])x$($r[3]), client $($client -join 'x'))"
    $title = $at['TitleBar']; $max = $at['MaxButton']; $close = $at['CloseButton']
    $caption = [Native]::HitTest($hwnd, $r[0] + 200, $title[1])
    Check 'chrome: WM_NCHITTEST caption over the title bar' ($caption -eq 2) "($caption)"
    $maxHit = [Native]::HitTest($hwnd, $max[0], $max[1])
    Check 'chrome: WM_NCHITTEST HTMAXBUTTON over the maximize button' ($maxHit -eq 9) "($maxHit)"
    $closeHit = [Native]::HitTest($hwnd, $close[0], $close[1])
    Check 'chrome: WM_NCHITTEST client over the close button' ($closeHit -eq 1) "($closeHit)"
    $left = [Native]::HitTest($hwnd, $r[0] + 2, $r[1] + 200)
    $bottomRight = [Native]::HitTest($hwnd, $r[0] + $r[2] - 2, $r[1] + $r[3] - 2)
    $top = [Native]::HitTest($hwnd, $r[0] + 300, $r[1] + 2)
    $inside = [Native]::HitTest($hwnd, $r[0] + 300, $r[1] + 250)
    Check 'chrome: WM_NCHITTEST borders (left, bottom-right, top) and client' ($left -eq 10 -and $bottomRight -eq 17 -and $top -eq 12 -and $inside -eq 1) "($left $bottomRight $top $inside)"

    # Moved by its title bar (the system's move loop).
    [Native]::Drag($r[0] + 200, $title[1], $r[0] + 260, $title[1] + 40)
    $moved = [Native]::WindowRect($hwnd)
    Check 'chrome: dragging the title bar moves the window' ($moved[0] - $r[0] -ge 50 -and $moved[1] - $r[1] -ge 30) "($($r[0]),$($r[1]) -> $($moved[0]),$($moved[1]))"
    Check 'chrome: WPF told of the move' (WaitFor $a.Out 'MOVED' 3)
    Shot '04-chrome-moved.png'

    # Resized by its right border.
    [Native]::Drag($moved[0] + $moved[2] - 2, $moved[1] + 200, $moved[0] + $moved[2] + 80, $moved[1] + 200)
    $resized = [Native]::WindowRect($hwnd)
    Check 'chrome: dragging the right border resizes the window' ($resized[2] - $moved[2] -ge 60) "($($moved[2]) -> $($resized[2]))"
    $sizes = LastMatch $a.Out 'SIZE \d+ \d+'
    Check 'chrome: WPF laid out at the new size' ($sizes -match "SIZE $($resized[2] - 0)|SIZE $($resized[2] - 1)|SIZE $($resized[2] + 1)") "($sizes, window $($resized[2]))"
    Shot '05-chrome-resized.png'

    # Snap layouts: the pointer rests on WPF's maximize button (HTMAXBUTTON). The buttons are 46 wide at the window's
    # right edge, the title bar 36 high (logical units).
    $scale = [double](LastMatch $a.Out 'SCALE [\d.]+').Split(' ')[1]
    $rr = [Native]::WindowRect($hwnd)
    $maxNow = @(($rr[0] + $rr[2] - [int](69 * $scale)), ($rr[1] + [int](18 * $scale)))
    [Native]::MoveTo($maxNow[0] - 5, $maxNow[1]); [Native]::MoveTo($maxNow[0], $maxNow[1])
    Start-Sleep -Seconds 2
    Shot '06-chrome-snap-layouts.png'
    Check 'chrome: HTMAXBUTTON where the maximize button is now' ([Native]::HitTest($hwnd, $maxNow[0], $maxNow[1]) -eq 9) "($([Native]::HitTest($hwnd, $maxNow[0], $maxNow[1])) at $($maxNow -join ','))"

    # Maximized and restored with WPF's button (its command), then with a double click on the caption.
    [Native]::Click($maxNow[0], $maxNow[1])
    Start-Sleep -Milliseconds 800
    Check 'chrome: the maximize button maximizes (its click reaches WPF)' ([Native]::IsZoomed($hwnd) -and (WaitFor $a.Out 'STATE Maximized' 3)) "(zoomed $([Native]::IsZoomed($hwnd)); $(LastMatch $a.Out 'MAXBUTTON CLICK|STATE \w+'))"
    Shot '07-chrome-maximized.png'
    $mr = [Native]::WindowRect($hwnd)
    $restoreAt = @(($mr[0] + $mr[2] - [int](69 * $scale)), ($mr[1] + [int](18 * $scale) + [Math]::Max(0, -$mr[1])))
    [Native]::Click($restoreAt[0], $restoreAt[1])
    Start-Sleep -Milliseconds 800
    $restored = [Native]::WindowRect($hwnd)
    Check 'chrome: the button restores (restore bounds kept)' (-not [Native]::IsZoomed($hwnd) -and [Math]::Abs($restored[0] - $resized[0]) -le 2 -and [Math]::Abs($restored[2] - $resized[2]) -le 2) "($($resized -join ',') -> $($restored -join ','))"
    [Native]::DoubleClick($restored[0] + 200, $restored[1] + 18)
    Start-Sleep -Milliseconds 800
    Check 'chrome: a double click on the caption maximizes' ([Native]::IsZoomed($hwnd)) "(zoomed $([Native]::IsZoomed($hwnd)))"
    $mr = [Native]::WindowRect($hwnd)
    [Native]::DoubleClick($mr[0] + 300, [Math]::Max($mr[1], 0) + 18)
    Start-Sleep -Milliseconds 800
    Check 'chrome: and again restores' (-not [Native]::IsZoomed($hwnd))
    Shot '08-chrome-restored.png'

    # The system menu: a right click on the caption, and Alt+Space.
    $rr = [Native]::WindowRect($hwnd)
    [Native]::RightClick($rr[0] + 200, $rr[1] + 18)
    $menu = [Native]::MenuShown()
    Shot '09-chrome-system-menu.png'
    [void][Native]::Press(0x1B); Start-Sleep -Milliseconds 300
    Check 'chrome: a right click on the caption shows the system menu' $menu
    Focus $a
    [Native]::Chord(0x12, 0x20); Start-Sleep -Milliseconds 500
    $menu = [Native]::MenuShown()
    [void][Native]::Press(0x1B); Start-Sleep -Milliseconds 300
    Check 'chrome: Alt+Space shows the system menu' $menu
    $at = Positions $a.Out
}

# Touch: InjectTouchInput (WM_POINTER touch) as WPF touch events, promoted to the mouse, and manipulations.
if ('touch' -in $selected -and $a.Hwnd -ne [IntPtr]::Zero) {
    Focus $a
    $init = [Native]::InitTouch()
    Check 'touch: InitializeTouchInjection' ($init -eq 'ok') "($init)" -Optional
    if ($init -eq 'ok') {
        $a.Process.Refresh()
        Start-Sleep -Milliseconds 500
        $at = @{}
        foreach ($m in [regex]::Matches((Output $a.Out), 'AT (\w+) (-?\d+) (-?\d+)')) { $at[$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value) }
        # Positions are printed at startup; the chrome part moved the window: offset by the window's move.
        $origin = [regex]::Matches((Output $a.Out), 'ORIGIN (-?\d+) (-?\d+)')
        $first = $origin[0]
        $wr = [Native]::WindowRect($a.Hwnd)
        $dx = $wr[0] - [int]$first.Groups[1].Value; $dy = $wr[1] - [int]$first.Groups[2].Value
        $tap = @(($at['TapButton'][0] + $dx), ($at['TapButton'][1] + $dy))
        $ok = [Native]::Tap($tap[0], $tap[1])
        Check 'touch: a tap is a TouchDown on the button' (WaitFor $a.Out 'TOUCHDOWN TapButton' 5) "(injected $ok; $(LastMatch $a.Out 'TOUCH\w+ TapButton.*'))"
        Check 'touch: and clicks it (the primary finger promoted to the mouse)' (WaitFor $a.Out 'TAP CLICK 1' 5) "($(LastMatch $a.Out 'TAP CLICK.*'))"
        Shot '09-touch-tap.png'
        $target = @(($at['TouchTarget'][0] + $dx), ($at['TouchTarget'][1] + $dy))
        $ok = [Native]::TouchDrag($target[0], $target[1], $target[0] + 150, $target[1] + 40)
        $done = WaitFor $a.Out 'MANIPULATION COMPLETED' 6
        $manip = LastMatch $a.Out 'MANIPULATION COMPLETED.*'
        Check 'touch: one finger drags the element (manipulation)' ($done -and $manip -match 'dx=(1[2-9]\d|[2-9]\d\d)') "(injected $ok; $manip)"
        Shot '10-touch-drag.png'
        $before = Count $a.Out 'MANIPULATION COMPLETED'
        # The element's center after the drag (inertia moves it further): both fingers go down on it. The probe prints it
        # in the window's client area (device pixels), placed on the screen where the window is now.
        Start-Sleep -Milliseconds 500
        $now = LastMatch $a.Out 'TARGETCLIENT -?\d+ -?\d+'
        $clientOrigin = [Native]::ClientOrigin($a.Hwnd)
        # (Not $parts: PowerShell names are case-insensitive, and the script's [string]$Parts parameter would turn the
        # split back into a string, so $parts[1] was its second character.)
        $pinchAt = if ($now) { $xy = $now.Split(' '); @(([int]$xy[1] + $clientOrigin[0]), ([int]$xy[2] + $clientOrigin[1])) } else { @(($target[0] + 150), ($target[1] + 40)) }
        Write-Host "pinch at $($pinchAt -join ',') ($now, client origin $($clientOrigin -join ','); $(LastMatch $a.Out 'TARGET -?\d+ -?\d+'))"
        $downsBefore = Count $a.Out 'TOUCHDOWN TouchTarget'
        $ok = [Native]::Pinch($pinchAt[0], $pinchAt[1], 40, 160)
        $deadline = (Get-Date).AddSeconds(6)
        while ((Get-Date) -lt $deadline -and (Count $a.Out 'MANIPULATION COMPLETED') -le $before) { Start-Sleep -Milliseconds 200 }
        $manip = LastMatch $a.Out 'MANIPULATION COMPLETED.*'
        $downs = (Count $a.Out 'TOUCHDOWN TouchTarget') - $downsBefore
        Check 'touch: two fingers pinch it (scale)' ((Count $a.Out 'MANIPULATION COMPLETED') -gt $before -and $manip -match 'scale=([2-9]\.|1\.[3-9])') "(injected $ok; fingers on the element: $downs; $manip)"
        Shot '11-touch-pinch.png'
    }
}

# UI Automation events for screen readers, then Narrator itself.
if ('uia' -in $selected -and $a.Hwnd -ne [IntPtr]::Zero) {
    $uiaLog = Join-Path $OutDir 'uia-events.txt'
    Remove-Item $uiaLog -ErrorAction SilentlyContinue
    $listener = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $scripts 'uia-events.ps1'), '-Log', $uiaLog, '-Seconds', '120') -PassThru -WindowStyle Hidden
    if (WaitFor $uiaLog 'READY' 30) {
        Write-Host (Output $uiaLog)
        Focus $a
        $wr = [Native]::WindowRect($a.Hwnd)
        $origin = [regex]::Matches((Output $a.Out), 'ORIGIN (-?\d+) (-?\d+)')[0]
        $dx = $wr[0] - [int]$origin.Groups[1].Value; $dy = $wr[1] - [int]$origin.Groups[2].Value
        $box = @(($at['ImeBox'][0] + $dx), ($at['ImeBox'][1] + $dy))
        $live = @(($at['LiveButton'][0] + $dx), ($at['LiveButton'][1] + $dy))
        [Native]::Click($box[0], $box[1])
        $pid0 = $a.Process.Id
        Check 'uia: focus changed event for the text box (Edit, its name)' (WaitFor $uiaLog "FOCUS Edit 'Input method text' pid=$pid0" 8) "($(LastMatch $uiaLog 'FOCUS.*'))"
        [Native]::Click($live[0], $live[1])
        Check 'uia: focus changed event for the button' (WaitFor $uiaLog "FOCUS Button 'Announce' pid=$pid0" 8) "($(LastMatch $uiaLog 'FOCUS.*'))"
        Check 'uia: live region changed event (name, polite)' (WaitFor $uiaLog "LIVE 'Live status' setting=(1|Polite) pid=$pid0" 8) "($(LastMatch $uiaLog 'LIVE.*'); app: $(LastMatch $a.Out 'LIVE \d+.*'))"

        # Narrator: started with the window open, it reads the focused elements; the application stays responsive.
        $narratorExe = Join-Path $env:WINDIR 'System32\Narrator.exe'
        if (Test-Path $narratorExe) {
            Start-Process $narratorExe -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 8
            $narrator = Get-Process Narrator -ErrorAction SilentlyContinue
            Shot '12-narrator-started.png'
            # Narrator's own windows (its home, a "what's new" dialog) out of the way; Narrator keeps running.
            foreach ($n in @(Get-Process Narrator -ErrorAction SilentlyContinue)) { Write-Host "narrator windows minimized: $([Native]::MinimizeWindowsOf($n.Id))" }
            Start-Sleep -Seconds 1
            Focus $a
            # Narrator's QuickStart runs in a process of its own and covers the desktop: whatever covers the points the
            # probe clicks (other than the shell) is minimized too.
            for ($i = 0; $i -lt 3; $i++) {
                $cover = @([Native]::PidAt($box[0], $box[1]), [Native]::PidAt($live[0], $live[1])) | Where-Object { $_ -ne 0 -and $_ -ne $pid0 } | Select-Object -Unique
                if (-not $cover) { break }
                foreach ($c in $cover) {
                    $name = (Get-Process -Id $c -ErrorAction SilentlyContinue).ProcessName
                    if ($name -and $name -ne 'explorer') { Write-Host "covering window of $name ($c) minimized: $([Native]::MinimizeWindowsOf($c))" } else { Write-Host "covered by $name ($c)" }
                }
                Start-Sleep -Seconds 1
                Focus $a
            }
            Write-Host "click targets: box $($box -join ',') -> pid $([Native]::PidAt($box[0], $box[1])), live $($live -join ',') -> pid $([Native]::PidAt($live[0], $live[1])) (application $pid0)"
            [Native]::Click($box[0], $box[1])
            Start-Sleep -Seconds 2
            [Native]::Click($live[0], $live[1])
            Start-Sleep -Seconds 2
            Shot '13-narrator-reading.png'
            $narratorAlive = $null -ne (Get-Process Narrator -ErrorAction SilentlyContinue)
            Check 'narrator: runs with the WPF NT window' ($null -ne $narrator -and $narratorAlive) "(started $($null -ne $narrator), still running $narratorAlive)" -Optional
            Check 'narrator: the application stays responsive (live region announced again)' (WaitFor $a.Out 'LIVE [2-9]' 5) "($(LastMatch $a.Out 'LIVE \d+.*'))"
            Check 'narrator: the application is still running' (-not $a.Process.HasExited)
            Get-Process Narrator -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        } else {
            Check 'narrator' $false '(Narrator.exe is not on this runner)' -Optional
        }
    } else {
        Check 'uia: event listener ready' $false "($(Output $uiaLog))"
    }

    if (-not $listener.HasExited) { $listener | Stop-Process -Force -ErrorAction SilentlyContinue }
    Write-Host '--- UI Automation events'
    Get-Content $uiaLog -ErrorAction SilentlyContinue | Select-Object -First 60
}

Stop-Hello $a

# Input methods through TSF: Microsoft Pinyin (Chinese) and the Microsoft IME (Japanese), when the runner has them.
if ('ime' -in $selected) {
    Write-Host '--- input methods on this runner'
    Get-ChildItem (Join-Path $env:WINDIR 'System32\IME') -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  IME folder: $($_.Name)" }
    try {
        $list = Get-WinUserLanguageList
        foreach ($tag in @('zh-CN', 'ja-JP')) { if (-not ($list | Where-Object { $_.LanguageTag -eq $tag })) { $list.Add($tag) } }
        Set-WinUserLanguageList $list -Force -WarningAction SilentlyContinue
        Get-WinUserLanguageList | ForEach-Object { Write-Host "  language $($_.LanguageTag): $($_.InputMethodTips -join ', ')" }
    } catch { Write-Host "Set-WinUserLanguageList failed: $($_.Exception.Message)" }

    $ime = @(
        @{ Name = 'pinyin'; Layout = '00000804'; Keys = 'nihao'; Expect = 'U\+4F60 U\+597D'; Commit = 0x20; Candidates = $true },
        # Microsoft IME (Japanese): the first Space converts to the first candidate, a second one would move to the next.
        @{ Name = 'japanese'; Layout = '00000411'; Keys = 'nihongo'; Expect = 'U\+65E5 U\+672C U\+8A9E'; Commit = 0x20; Candidates = $false }
    )
    foreach ($m in $ime) {
        $app = Start-Hello "ime-$($m.Name)" @{ HELLO_KEYBOARD_LAYOUT = $m.Layout }
        if ($app.Hwnd -eq [IntPtr]::Zero) { Check "ime $($m.Name): window shown" $false; Stop-Hello $app; continue }
        $p = Positions $app.Out
        Focus $app
        [Native]::Click($p['ImeBox'][0], $p['ImeBox'][1])
        Start-Sleep -Milliseconds 500
        $layout = LastMatch $app.Out 'LAYOUT.*'
        $typed = [Native]::Type($m.Keys)
        Start-Sleep -Seconds 1
        $composing = WaitFor $app.Out 'IME UPDATE' 3
        if (-not $composing -and $m.Name -eq 'japanese') {
            # The Japanese IME may start in direct input: Alt+` turns it on.
            [Native]::Chord(0x12, 0xC0)
            Start-Sleep -Milliseconds 500
            $typed = [Native]::Type($m.Keys)
            Start-Sleep -Seconds 1
            $composing = WaitFor $app.Out 'IME UPDATE' 3
        }

        $update = LastMatch $app.Out "IME UPDATE.*"
        $tsf = (Get-Content $app.Err -ErrorAction SilentlyContinue | Select-String 'WPF NT TSF' | Select-Object -First 3) -join ' | '
        Check "ime $($m.Name): composition shown in place ($($m.Keys))" $composing "(layout: $layout; typed $typed; $update; $tsf)" -Optional
        Shot "20-ime-$($m.Name)-composing.png"
        if ($composing) {
            # Space converts (the candidate window opens at the caret), then Enter commits.
            [Native]::Press(0x20) | Out-Null
            Start-Sleep -Seconds 1
            Shot "21-ime-$($m.Name)-converted.png"
            if ($m.Candidates) {
                [Native]::Press(0x20) | Out-Null
                Start-Sleep -Seconds 1
                Shot "22-ime-$($m.Name)-candidates.png"
            }

            [Native]::Press(0x0D) | Out-Null
            Start-Sleep -Seconds 1
            $box = LastMatch $app.Out 'IMEBOX.*'
            Check "ime $($m.Name): the conversion committed into the text box" ($box -match $m.Expect) "($box)"
            Check "ime $($m.Name): through TSF (the text store's composition)" ((Output $app.Err) -match 'WPF NT TSF: (Update|Commit)') "($tsf)"
            Shot "23-ime-$($m.Name)-committed.png"
        }

        Stop-Hello $app
    }
}

# Per-monitor DPI: the display's scale changes while a window is open (WM_DPICHANGED), new windows start at it.
if ('dpi' -in $selected -or 'caption' -in $selected) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class DisplayScale
{
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct HEADER { public int Type; public int Size; public LUID Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct GET_SCALE { public HEADER Header; public int Min; public int Current; public int Max; }
    [StructLayout(LayoutKind.Sequential)] struct SET_SCALE { public HEADER Header; public int Scale; }
    [StructLayout(LayoutKind.Sequential)] struct PATH_SOURCE { public LUID Adapter; public uint Id; public uint ModeIndex; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct PATH_TARGET { public LUID Adapter; public uint Id; public uint ModeIndex; public int Tech; public int Rotation; public int Scaling; public uint RefreshN; public uint RefreshD; public int Ordering; public int Available; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct PATH { public PATH_SOURCE Source; public PATH_TARGET Target; public uint Flags; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] struct MODE { [FieldOffset(0)] public int Type; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PATH[] pathArray, ref uint modes, [Out] MODE[] modeArray, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref GET_SCALE info);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SET_SCALE info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(ref DEVMODE devMode, uint flags);

    public static readonly int[] Scales = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    static bool Source(out HEADER header)
    {
        header = new HEADER();
        uint paths, modes;
        if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out paths, out modes) != 0) return false;
        var pathArray = new PATH[paths];
        var modeArray = new MODE[modes];
        if (QueryDisplayConfig(2, ref paths, pathArray, ref modes, modeArray, IntPtr.Zero) != 0 || paths == 0) return false;
        header.Adapter = pathArray[0].Source.Adapter;
        header.Id = pathArray[0].Source.Id;
        return true;
    }

    // "min cur max" in percent, or an error.
    public static string Get()
    {
        HEADER header;
        if (!Source(out header)) return "no display path";
        var get = new GET_SCALE { Header = header };
        get.Header.Type = -3;
        get.Header.Size = Marshal.SizeOf(typeof(GET_SCALE));
        int error = DisplayConfigGetDeviceInfo(ref get);
        if (error != 0) return "get failed " + error;
        int recommended = -get.Min;
        Func<int, int> percent = rel => Scales[Math.Max(0, Math.Min(Scales.Length - 1, recommended + rel))];
        return percent(get.Min) + " " + percent(get.Current) + " " + percent(get.Max);
    }

    public static string Set(int percentValue)
    {
        HEADER header;
        if (!Source(out header)) return "no display path";
        var get = new GET_SCALE { Header = header };
        get.Header.Type = -3;
        get.Header.Size = Marshal.SizeOf(typeof(GET_SCALE));
        if (DisplayConfigGetDeviceInfo(ref get) != 0) return "get failed";
        int recommended = -get.Min;
        int index = Array.IndexOf(Scales, percentValue);
        int rel = index - recommended;
        if (index < 0 || rel < get.Min || rel > get.Max) return "out of range (" + Get() + ")";
        var set = new SET_SCALE { Header = header, Scale = rel };
        set.Header.Type = -4;
        set.Header.Size = Marshal.SizeOf(typeof(SET_SCALE));
        int error = DisplayConfigSetDeviceInfo(ref set);
        return error == 0 ? "ok" : "set failed " + error;
    }

    public static string Modes()
    {
        var list = new System.Collections.Generic.List<string>();
        var mode = new DEVMODE { Size = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
        for (int i = 0; EnumDisplaySettings(null, i, ref mode); i++)
        {
            string m = mode.PelsWidth + "x" + mode.PelsHeight;
            if (!list.Contains(m)) list.Add(m);
        }

        return string.Join(" ", list);
    }

    public static string Resolution(int width, int height)
    {
        var mode = new DEVMODE { Size = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
        if (!EnumDisplaySettings(null, -1, ref mode)) return "no current mode";
        mode.PelsWidth = (uint)width;
        mode.PelsHeight = (uint)height;
        mode.Fields = 0x80000 | 0x100000; // DM_PELSWIDTH | DM_PELSHEIGHT
        int result = ChangeDisplaySettings(ref mode, 0);
        return result == 0 ? "ok" : "failed " + result;
    }
}
"@
}

if ('dpi' -in $selected) {
    $w0 = [Native]::GetSystemMetrics(0); $h0 = [Native]::GetSystemMetrics(1)
    Write-Host "display modes: $([DisplayScale]::Modes())"
    Write-Host "scale (min current max): $([DisplayScale]::Get())"
    foreach ($res in @(@(1920, 1080), @(1600, 1200), @(1680, 1050), @(1280, 1024))) {
        if ($res[0] -le $w0) { continue }
        $r = [DisplayScale]::Resolution($res[0], $res[1])
        Write-Host "resolution $($res -join 'x'): $r"
        if ($r -eq 'ok') { break }
    }

    Start-Sleep -Seconds 2
    Write-Host "screen now $([Native]::GetSystemMetrics(0))x$([Native]::GetSystemMetrics(1)); scale (min current max): $([DisplayScale]::Get())"
    $d = Start-Hello 'dpi'
    if ($d.Hwnd -ne [IntPtr]::Zero) {
        $scale0 = LastMatch $d.Out 'SCALE [\d.]+'
        $client0 = [Native]::ClientSize($d.Hwnd)
        Write-Host "at start: $scale0, client $($client0 -join 'x'), dpi $([Native]::GetDpiForWindow($d.Hwnd))"
        Shot '30-dpi-start.png'
        $steps = @(150, 200, 125)
        foreach ($percent in $steps) {
            $set = [DisplayScale]::Set($percent)
            Write-Host "set $percent %: $set"
            if ($set -ne 'ok') { Check "dpi: display scale $percent %" $false "($set)" -Optional; continue }
            Start-Sleep -Seconds 3
            $dpi = [Native]::GetDpiForWindow($d.Hwnd)
            $client = [Native]::ClientSize($d.Hwnd)
            $changed = LastMatch $d.Out 'DPICHANGED.*'
            $expected = [Math]::Round($client0[0] * $percent / ([double]$scale0.Split(' ')[1] * 100))
            Check "dpi: $percent % while open (WM_DPICHANGED, the window keeps its logical size)" ($dpi -eq [Math]::Round(96 * $percent / 100) -and [Math]::Abs($client[0] - $expected) -le 3 -and $changed -match " $([Math]::Round($percent / 100.0, 2))`$") "(dpi $dpi, client $($client -join 'x'), expected width $expected, $changed)"
            Shot "31-dpi-$percent.png"
            if ($percent -eq 150) {
                # A window started at 150 %, maximized and restored.
                $e = Start-Hello 'dpi-150-new'
                if ($e.Hwnd -ne [IntPtr]::Zero) {
                    $scale = LastMatch $e.Out 'SCALE [\d.]+'
                    Check 'dpi: a window started at 150 % has scale 1.5' ($scale -eq 'SCALE 1.5') "($scale, dpi $([Native]::GetDpiForWindow($e.Hwnd)))"
                    Shot '32-dpi-150-new-window.png'
                    $before = [Native]::WindowRect($e.Hwnd)
                    [Native]::ShowWindow($e.Hwnd, 3) | Out-Null
                    Start-Sleep -Milliseconds 800
                    Shot '33-dpi-150-maximized.png'
                    [Native]::ShowWindow($e.Hwnd, 9) | Out-Null
                    Start-Sleep -Milliseconds 800
                    $after = [Native]::WindowRect($e.Hwnd)
                    Check 'dpi: maximized and restored at 150 % to the same bounds' (($before -join ',') -eq ($after -join ',')) "($($before -join ',') -> $($after -join ','))"
                }

                Stop-Hello $e
            }
        }

        $reset = [DisplayScale]::Set(100)
        Write-Host "back to 100 %: $reset"
        Start-Sleep -Seconds 2
        $client = [Native]::ClientSize($d.Hwnd)
        Check 'dpi: back at 100 % the window has its first size again' ([Math]::Abs($client[0] - $client0[0]) -le 3 -and [Math]::Abs($client[1] - $client0[1]) -le 3) "($($client0 -join 'x') -> $($client -join 'x'))" -Optional
        Shot '34-dpi-back.png'
    }

    Stop-Hello $d
}

# Window.DragMove: a borderless window (OrderDialog's caption) moved by Windows' move loop.
if ('dragmove' -in $selected) {
    $m = Start-Hello 'dragmove' @{ HELLO_XAML = 'DragMove.xaml' } 'AT MoveCaption'
    if ($m.Hwnd -ne [IntPtr]::Zero) {
        Focus $m
        $r0 = [Native]::WindowRect($m.Hwnd)
        $cap = (Positions $m.Out)['MoveCaption']
        Shot '40-dragmove.png'
        [Native]::Drag($cap[0], $cap[1], $cap[0] + 180, $cap[1] + 120)
        Start-Sleep -Milliseconds 500
        $r1 = [Native]::WindowRect($m.Hwnd)
        Check 'dragmove: dragging the caption moves the window (DragMove)' ([Math]::Abs($r1[0] - $r0[0] - 180) -le 4 -and [Math]::Abs($r1[1] - $r0[1] - 120) -le 4) "($($r0[0]),$($r0[1]) -> $($r1[0]),$($r1[1]); $(LastMatch $m.Out 'DRAGMOVE RETURNED.*'))"
        Check 'dragmove: WPF told of the move (Left, Top)' (WaitFor $m.Out 'MOVED' 3) "($(LastMatch $m.Out 'MOVED.*'))"
        Check 'dragmove: DragMove returns after the move loop, the button released' (WaitFor $m.Out 'DRAGMOVE RETURNED .* left=Released' 3) "($(LastMatch $m.Out 'DRAGMOVE RETURNED.*'))"
        Shot '41-dragmove-moved.png'
        # Aero Snap: the caption dragged to the screen's left edge snaps the window to the left half.
        $cap1 = @(($cap[0] + $r1[0] - $r0[0]), ($cap[1] + $r1[1] - $r0[1]))
        [Native]::Drag($cap1[0], $cap1[1], 0, [int]([Native]::GetSystemMetrics(1) / 2))
        Start-Sleep -Seconds 1
        $r2 = [Native]::WindowRect($m.Hwnd)
        Shot '42-dragmove-snapped.png'
        Check 'dragmove: dragged to the left edge, Windows snaps it (Aero Snap)' ($r2[0] -le 8 -and $r2[3] -ge [Native]::GetSystemMetrics(1) - 120) "($($r2 -join ','))" -Optional
        [Native]::SendMessage($m.Hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    } else {
        Check 'dragmove: window shown' $false
    }

    Stop-Hello $m
}

# A WPF NT window without WindowChrome looks as a native window: DWM draws its caption at the window's DPI.
if ('caption' -in $selected) {
    Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public static class Caption
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetDpiAwarenessContextForProcess(IntPtr process);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetDpiFromDpiAwarenessContext(IntPtr context);

    // The visible frame (DWMWA_EXTENDED_FRAME_BOUNDS) to the client area's top, the caption buttons' size
    // (DWMWA_CAPTION_BUTTON_BOUNDS), the window's DPI and the visible frame's width.
    public static int[] Measure(IntPtr hwnd)
    {
        RECT frame;
        if (DwmGetWindowAttribute(hwnd, 9, out frame, 16) != 0) GetWindowRect(hwnd, out frame);
        RECT buttons;
        bool hasButtons = DwmGetWindowAttribute(hwnd, 5, out buttons, 16) == 0;
        var origin = new POINT();
        ClientToScreen(hwnd, ref origin);
        return new[] { origin.Y - frame.Top, hasButtons ? buttons.Right - buttons.Left : -1, hasButtons ? buttons.Bottom - buttons.Top : -1, (int)GetDpiForWindow(hwnd), frame.Right - frame.Left };
    }

    static string Describe(IntPtr context)
    {
        if (context == IntPtr.Zero) return "unknown";
        if (AreDpiAwarenessContextsEqual(context, new IntPtr(-4))) return "per-monitor v2";
        int awareness = GetAwarenessFromDpiAwarenessContext(context);
        return awareness == 2 ? "per-monitor" : awareness == 1 ? "system (" + GetDpiFromDpiAwarenessContext(context) + ")" : "unaware";
    }

    public static string Awareness(IntPtr hwnd, IntPtr process)
    {
        IntPtr processContext = IntPtr.Zero;
        try { processContext = GetDpiAwarenessContextForProcess(process); } catch (EntryPointNotFoundException) { }
        return "window " + Describe(GetWindowDpiAwarenessContext(hwnd)) + ", process " + Describe(processContext);
    }

    static Form s_form;

    public static IntPtr ShowNative(int x, int y)
    {
        s_form = new Form { Text = "Native reference", StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(x, y), Size = new System.Drawing.Size(520, 320) };
        s_form.Show();
        Application.DoEvents();
        return s_form.Handle;
    }

    public static void Pump() { for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(25); } }

    public static void CloseNative() { if (s_form != null) { s_form.Close(); s_form.Dispose(); s_form = null; } }
}
"@
    $n = [Caption]::ShowNative(700, 120)
    $c = Start-Hello 'caption' @{ HELLO_XAML = 'Probe.xaml'; HELLO_POSITION = '60,120' } 'AT Banner'
    if ($c.Hwnd -ne [IntPtr]::Zero) {
        $awareness = [Caption]::Awareness($c.Hwnd, $c.Process.Handle)
        Write-Host "WPF NT DPI awareness: $awareness"
        Check 'caption: the WPF NT process is per-monitor aware (v2), as the window' ($awareness -eq 'window per-monitor v2, process per-monitor v2') "($awareness)"
        foreach ($percent in @(100, 150, 125)) {
            if ($percent -ne 100) {
                $set = [DisplayScale]::Set($percent)
                Write-Host "set $percent %: $set"
                if ($set -ne 'ok') { Check "caption: display scale $percent %" $false "($set)" -Optional; continue }
                Start-Sleep -Seconds 3
            }

            [Caption]::Pump()
            Focus $c
            [Caption]::Pump()
            $wpf = [Caption]::Measure($c.Hwnd)
            $native = [Caption]::Measure($n)
            Write-Host "caption at $percent % (frame top to client, buttons width x height, dpi, frame width): WPF NT $($wpf -join ','); native $($native -join ',')"
            Shot "50-caption-$percent.png"
            Check "caption: at $percent % the title bar is as high as a native window's" ($wpf[3] -eq $native[3] -and [Math]::Abs($wpf[0] - $native[0]) -le 1) "(WPF NT $($wpf[0]) px at dpi $($wpf[3]), native $($native[0]) px at dpi $($native[3]))"
            Check "caption: at $percent % the caption buttons are a native window's" ($wpf[1] -eq $native[1] -and $wpf[2] -eq $native[2]) "(WPF NT $($wpf[1])x$($wpf[2]), native $($native[1])x$($native[2]))"
        }

        $reset = [DisplayScale]::Set(100)
        Write-Host "back to 100 %: $reset"
        Start-Sleep -Seconds 2
    } else {
        Check 'caption: window shown' $false
    }

    [Caption]::CloseNative()
    Stop-Hello $c
}

# Whole-window opacity (HelloWindow's OpacityProbe, HELLO_OPACITY): a red backdrop window, a blue window with its frame
# at Opacity 0.5, 0.25, 1 and 0.5 over it (WS_EX_LAYERED with GetLayeredWindowAttributes' alpha, and the screen's
# blend), Motion's window-open and window-close stretched to 3 seconds (the alpha sampled frame by frame; layered no
# more once opaque; the window closes after the exit) and a popup with half-transparent content (per-pixel alpha).
if ('opacity' -in $selected) {
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

public static class Opacity
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint rop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string title);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    // The window the pointer meets at a screen point.
    public static IntPtr WindowAt(int x, int y) { return WindowFromPoint(new POINT { X = x, Y = y }); }

    public static bool Layered(IntPtr hwnd) { return ((long)GetWindowLongPtr(hwnd, -20) & 0x00080000) != 0; }

    // The constant alpha of a layered window (-1: not layered, or no LWA_ALPHA).
    public static int Alpha(IntPtr hwnd)
    {
        uint key, flags;
        byte alpha;
        if (!Layered(hwnd) || !GetLayeredWindowAttributes(hwnd, out key, out alpha, out flags) || (flags & 2) == 0) return -1;
        return alpha;
    }

    public static int[] Rect(IntPtr hwnd) { RECT r; GetWindowRect(hwnd, out r); return new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top }; }

    // The screen's pixels, layered windows included: BitBlt from the screen with SRCCOPY | CAPTUREBLT (CopyFromScreen
    // rejects that combination: its CopyPixelOperation validation accepts CaptureBlt only alone).
    static Bitmap Capture(int x, int y, int w, int h)
    {
        var bitmap = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            IntPtr dest = g.GetHdc();
            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                if (!BitBlt(dest, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000)) throw new Win32Exception();
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                g.ReleaseHdc(dest);
            }
        }

        return bitmap;
    }

    // The screen's color at a point (r, g, b).
    public static int[] Pixel(int x, int y)
    {
        using (Bitmap bitmap = Capture(x, y, 1, 1))
        {
            Color c = bitmap.GetPixel(0, 0);
            return new[] { (int)c.R, (int)c.G, (int)c.B };
        }
    }

    public static void Shot(string path, int x, int y, int w, int h)
    {
        using (Bitmap bitmap = Capture(x, y, w, h))
        {
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
"@
    # No pixel (a failed read) is never near anything: a check cannot pass without a color.
    function Near([int[]]$c, [int[]]$e, [int]$tolerance = 24) { if ($null -eq $c -or $c.Count -lt 3) { return $false }; for ($i = 0; $i -lt 3; $i++) { if ([Math]::Abs($c[$i] - $e[$i]) -gt $tolerance) { return $false } }; return $true }
    function Blend([double]$alpha) { @([int][Math]::Round(255 * (1 - $alpha)), 0, [int][Math]::Round(255 * $alpha)) }
    function Fmt([int[]]$c) { if ($null -eq $c -or $c.Count -lt 3) { '(none)' } else { "($($c -join ','))" } }
    # The phases are synchronized: the application holds each one (WAIT name) until its name is appended here.
    $osync = Join-Path $OutDir 'opacity-sync.txt'
    Set-Content $osync ''
    # The application reads the file every 30 ms; a write that meets a read is tried again.
    function Go([string]$name) { for ($i = 0; $i -lt 50; $i++) { try { [IO.File]::AppendAllText($osync, "$name`r`n"); return } catch { Start-Sleep -Milliseconds 20 } } }

    $env:WPFNT_PLATFORM = 'Windows'
    $env:HELLO_OPACITY = '1'
    $env:HELLO_OPACITY_SYNC = $osync
    $env:HELLO_OPACITY_TRANSPARENT = '1'
    $oout = Join-Path $OutDir 'opacity-stdout.txt'
    $oerr = Join-Path $OutDir 'opacity-stderr.txt'
    $op = Start-Process dotnet -ArgumentList @((Join-Path $HelloDir 'HelloWindow.dll')) -WorkingDirectory $HelloDir -RedirectStandardOutput $oout -RedirectStandardError $oerr -PassThru
    $null = $op.Handle
    Remove-Item env:HELLO_OPACITY
    Remove-Item env:HELLO_OPACITY_SYNC
    Remove-Item env:HELLO_OPACITY_TRANSPARENT
    Write-Host "started opacity $($op.Id): $([Native]::Contain($op.Handle))"
    $apps.Add(@{ Name = 'opacity'; Process = $op; Out = $oout; Err = $oerr; Hwnd = [IntPtr]::Zero })
    $ready = WaitFor $oout 'AT ProbeCenter' 90
    Check 'opacity: probe windows shown' $ready
    if ($ready) {
        $at = Positions $oout
        $center = $at['ProbeCenter']; $back = $at['Backdrop']
        $probe = [Opacity]::FindWindow('WpfNtWindow', 'WPF NT opacity probe')
        $rect = [Opacity]::Rect($probe)
        # The screenshot box: the window and the backdrop around it. The caption point: between the title and the buttons.
        $box = @([Math]::Max(0, $rect[0] - 120), [Math]::Max(0, $rect[1] - 120), ($rect[2] + 240), ($rect[3] + 240))
        $caption = @(($rect[0] + [int]($rect[2] * 0.58)), ($rect[1] + 14))
        Start-Sleep -Milliseconds 800
        Check 'opacity: backdrop red' (Near ([Opacity]::Pixel($back[0], $back[1])) @(255, 0, 0)) (Fmt ([Opacity]::Pixel($back[0], $back[1])))

        function Phase([string]$name, [double]$alpha, [string]$label) {
            $a = [Opacity]::Alpha($probe)
            if ($alpha -ge 1) {
                Check "opacity: $label`: not a layered window" (-not [Opacity]::Layered($probe)) "(layered $([Opacity]::Layered($probe)), alpha $a)"
            } else {
                $want = [int][Math]::Round($alpha * 255, [MidpointRounding]::ToEven)
                Check "opacity: $label`: WS_EX_LAYERED, LWA_ALPHA $want" ($a -eq $want) "(alpha $a)"
            }
            $seen = [Opacity]::Pixel($center[0], $center[1])
            Check "opacity: $label`: screen $(Fmt (Blend $alpha))" (Near $seen (Blend $alpha)) "(pixel $(Fmt $seen))"
            # The frame fades with the content: a caption over red turns red; opaque again, it is grey (DWM's caption).
            $cap = [Opacity]::Pixel($caption[0], $caption[1])
            $hasCap = $null -ne $cap -and $cap.Count -ge 3
            if ($alpha -ge 1) {
                Check "opacity: $label`: caption opaque (frame repainted)" ($hasCap -and [Math]::Abs($cap[0] - $cap[1]) -le 20 -and [Math]::Abs($cap[1] - $cap[2]) -le 20) "(caption pixel $(Fmt $cap))"
            } else {
                Check "opacity: $label`: caption blended with the backdrop" ($hasCap -and ($cap[0] - $cap[1]) -gt 40) "(caption pixel $(Fmt $cap))"
            }
            [Opacity]::Shot((Join-Path $OutDir "opacity-$name.png"), $box[0], $box[1], $box[2], $box[3])
        }

        # Each phase: wait until the application holds it (WAIT name), let the desktop compose a frame, measure, then
        # let the application go on.
        Phase 'half' 0.5 '0.5'; Go 'half'
        Check 'opacity: quarter phase' (WaitFor $oout 'WAIT quarter' 10); Start-Sleep -Milliseconds 500
        Phase 'quarter' 0.25 '0.25'; Go 'quarter'
        Check 'opacity: opaque phase' (WaitFor $oout 'WAIT opaque' 10); Start-Sleep -Milliseconds 500
        Phase 'opaque' 1 '1 (opaque again)'; Go 'opaque'
        Check 'opacity: translucent again' (WaitFor $oout 'WAIT translucent-again' 10); Start-Sleep -Milliseconds 500
        Phase 'half-again' 0.5 '0.5 again'; Go 'translucent-again'
        $null = WaitFor $oout 'WAIT probe-closed' 10
        Check 'opacity: closed: backdrop shows again' (Near ([Opacity]::Pixel($center[0], $center[1])) @(255, 0, 0)) (Fmt ([Opacity]::Pixel($center[0], $center[1])))

        function Sample([IntPtr]$hwnd, [string]$end, [string]$shot) {
            $samples = New-Object System.Collections.Generic.List[object]
            $taken = $false
            $deadline = (Get-Date).AddSeconds(15)
            while ((Get-Date) -lt $deadline -and -not ((Output $oout) -match $end)) {
                $a = [Opacity]::Alpha($hwnd)
                $samples.Add(@($a, ([Opacity]::Pixel($center[0], $center[1]))))
                if (-not $taken -and $a -gt 80 -and $a -lt 200) { [Opacity]::Shot((Join-Path $OutDir $shot), $box[0], $box[1], $box[2], $box[3]); $taken = $true }
                Start-Sleep -Milliseconds 40
            }
            return ,$samples
        }

        # Motion's window-open: the alpha rises; at the end the window is not layered any more. The window opens as soon as
        # the application reads 'probe-closed': sampling starts right away.
        Go 'probe-closed'
        Check 'opacity: window-open started' (WaitFor $oout 'PHASE opening' 10)
        $motion = [IntPtr]::Zero
        for ($k = 0; $k -lt 20 -and $motion -eq [IntPtr]::Zero; $k++) { $motion = [Opacity]::FindWindow('WpfNtWindow', 'WPF NT opacity motion'); if ($motion -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 50 } }
        $samples = Sample $motion 'PHASE opened' 'opacity-window-open.png'
        $alphas = @($samples | ForEach-Object { $_[0] } | Where-Object { $_ -gt 0 -and $_ -lt 255 })
        Check 'opacity: window-open: several intermediate alphas' ((@($alphas | Select-Object -Unique)).Count -ge 3) "($($samples.Count) samples: $(($samples | ForEach-Object { $_[0] }) -join ' '))"
        $rising = $alphas.Count -ge 2; for ($i = 1; $i -lt $alphas.Count; $i++) { if ($alphas[$i] -lt $alphas[$i - 1]) { $rising = $false } }
        Check 'opacity: window-open: rising' $rising
        $reds = @($samples | Where-Object { $_[0] -gt 25 -and $_[0] -lt 230 -and $null -ne $_[1] } | ForEach-Object { $_[1][0] })
        Check 'opacity: window-open: the screen fades from red to blue' ($reds.Count -ge 2 -and (($reds | Measure-Object -Maximum).Maximum - ($reds | Measure-Object -Minimum).Minimum) -gt 40) "(red channel $($reds -join ' '))"
        Start-Sleep -Milliseconds 600
        $seen = [Opacity]::Pixel($center[0], $center[1])
        Check 'opacity: window-open: opaque at the end (not layered)' ((-not [Opacity]::Layered($motion)) -and (Near $seen @(0, 0, 255))) "(layered $([Opacity]::Layered($motion)), pixel $(Fmt $seen); $(LastMatch $oout 'OPENED .*'))"
        $mrect = [Opacity]::Rect($motion)
        $cap = [Opacity]::Pixel(($mrect[0] + [int]($mrect[2] * 0.58)), ($mrect[1] + 14))
        Check 'opacity: window-open: caption opaque at the end' ($null -ne $cap -and [Math]::Abs($cap[0] - $cap[1]) -le 20 -and [Math]::Abs($cap[1] - $cap[2]) -le 20) "(caption pixel $(Fmt $cap))"
        [Opacity]::Shot((Join-Path $OutDir 'opacity-window-opened.png'), $box[0], $box[1], $box[2], $box[3])
        $null = WaitFor $oout 'WAIT opened' 10
        Go 'opened'

        # window-close: the alpha falls; the window closes after the exit.
        Check 'opacity: window-close started' (WaitFor $oout 'PHASE closing' 10)
        $samples = Sample $motion 'PHASE motion-closed' 'opacity-window-close.png'
        $alphas = @($samples | ForEach-Object { $_[0] } | Where-Object { $_ -gt 0 -and $_ -lt 255 })
        Check 'opacity: window-close: several intermediate alphas' ((@($alphas | Select-Object -Unique)).Count -ge 3) "($($samples.Count) samples: $(($samples | ForEach-Object { $_[0] }) -join ' '))"
        $falling = $alphas.Count -ge 2; for ($i = 1; $i -lt $alphas.Count; $i++) { if ($alphas[$i] -gt $alphas[$i - 1]) { $falling = $false } }
        Check 'opacity: window-close: falling' $falling
        Check 'opacity: window-close: the window closes after the exit' (WaitFor $oout 'PHASE motion-closed' 10)
        Start-Sleep -Milliseconds 600
        $seen = [Opacity]::Pixel($center[0], $center[1])
        Check 'opacity: window-close: window gone, backdrop shows' ((-not [Opacity]::IsWindow($motion) -or -not [Opacity]::IsWindowVisible($motion)) -and (Near $seen @(255, 0, 0))) "(pixel $(Fmt $seen))"
        $null = WaitFor $oout 'WAIT motion-closed' 10
        Go 'motion-closed'

        # A popup with half-transparent content: per-pixel alpha (UpdateLayeredWindow), blended over the backdrop.
        if (WaitFor $oout 'AT PopupCenter' 10) {
            Start-Sleep -Milliseconds 500
            $pc = (Positions $oout)['PopupCenter']
            $seen = [Opacity]::Pixel($pc[0], $pc[1])
            [Opacity]::Shot((Join-Path $OutDir 'opacity-popup.png'), $box[0], $box[1], $box[2], $box[3])
            Check 'opacity: popup content at opacity 0.5 blended' (Near $seen (Blend 0.5)) "(pixel $(Fmt $seen))"
            Go 'popup'
        } else {
            Check 'opacity: popup shown' $false
        }

        # AllowsTransparency: per-pixel alpha of a top-level window, before and after a resize.
        foreach ($step in @(@('transparent', ''), @('transparent-resized', 'Resized'))) {
            $name = $step[0]
            if (-not (WaitFor $oout "WAIT $name\s" 15)) { Check "opacity: $name`: window shown" $false; continue }
            Start-Sleep -Milliseconds 500
            $at = Positions $oout
            $hwnd = [Opacity]::FindWindow('WpfNtWindow', 'WPF NT opacity transparent')
            $empty = $at["TransparentEmpty$($step[1])"]; $halfAt = $at["TransparentHalf$($step[1])"]; $solid = $at["TransparentOpaque$($step[1])"]
            Check "opacity: $name`: WS_EX_LAYERED" ([Opacity]::Layered($hwnd))
            $seen = [Opacity]::Pixel($empty[0], $empty[1])
            Check "opacity: $name`: the backdrop shows where nothing is drawn" (Near $seen @(255, 0, 0)) "(pixel $(Fmt $seen))"
            $seen = [Opacity]::Pixel($halfAt[0], $halfAt[1])
            Check "opacity: $name`: content at opacity 0.5 blended" (Near $seen (Blend 0.5)) "(pixel $(Fmt $seen))"
            $seen = [Opacity]::Pixel($solid[0], $solid[1])
            Check "opacity: $name`: opaque content" (Near $seen @(0, 0, 255)) "(pixel $(Fmt $seen))"
            Check "opacity: $name`: the pointer meets the window on its content only" (([Opacity]::WindowAt($solid[0], $solid[1]) -eq $hwnd) -and ([Opacity]::WindowAt($empty[0], $empty[1]) -ne $hwnd))
            [Opacity]::Shot((Join-Path $OutDir "opacity-$name.png"), $box[0], $box[1], $box[2], $box[3])
            Go $name
        }

        Check 'opacity: application exits after the phases' (WaitFor $oout 'PHASE done' 15)
    }

    Stop-Hello @{ Name = 'opacity'; Process = $op; Out = $oout; Err = $oerr }
}

foreach ($app in $apps) { if (-not $app.Process.HasExited) { $app.Process | Stop-Process -Force -ErrorAction SilentlyContinue } }

if ($env:GITHUB_STEP_SUMMARY) {
    "### Native Windows backend: window features`n" + (($results | ForEach-Object { "- $_" }) -join "`n") | Add-Content $env:GITHUB_STEP_SUMMARY
}

Write-Host "$failures failed check(s)"
exit $failures
