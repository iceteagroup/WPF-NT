# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drives WPF NT applications on the native Windows backend (WPFNT_PLATFORM=Windows) with real Windows input
# (SetCursorPos, mouse_event, keybd_event) and takes screenshots of the desktop: HelloWindow with Probe.xaml (clicks,
# tooltip, typing, clipboard, combo box popup, wheel, double click, menu, modal dialog, Alt+F4), then
# NorthwindDashboard. Windows PowerShell 5.1 (System.Drawing). Writes PNGs and results.txt to -OutDir; the exit code
# is the number of failed checks.
#
# The applications run in a job object that ends them when this script ends and caps their memory and processor time,
# so a runaway application fails its checks instead of taking the runner down; their memory, handles and GDI/USER
# objects are reported at each step. -Part runs one part (Hello, Northwind or All) and keeps the other part's results.
#
# Usage: powershell -File windows-probe.ps1 -HelloDir <HelloWindow output> -NorthwindDir <Northwind output> -OutDir <dir> [-Part Hello|Northwind|All]
param(
    [string]$HelloDir,
    [string]$NorthwindDir,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [ValidateSet('Hello', 'Northwind', 'All')][string]$Part = 'All'
)

$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
if ($HelloDir -and (Test-Path $HelloDir)) { $HelloDir = (Resolve-Path $HelloDir).Path }
if ($NorthwindDir -and (Test-Path $NorthwindDir)) { $NorthwindDir = (Resolve-Path $NorthwindDir).Path }

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

public static class Probe
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobLimits info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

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

    // Kill on job close (this script ends), at most 3 GB of committed memory and 240 s of processor time per process.
    public static string Contain(IntPtr process)
    {
        if (s_job == IntPtr.Zero)
        {
            s_job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JobLimits { LimitFlags = 0x2000 | 0x100 | 0x2, ProcessMemoryLimit = new UIntPtr(3UL << 30), PerProcessUserTimeLimit = 240L * 10000000L };
            if (!SetInformationJobObject(s_job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits)))) return "limits failed: " + Marshal.GetLastWin32Error();
        }

        return AssignProcessToJobObject(s_job, process) ? "contained" : "not contained: " + Marshal.GetLastWin32Error();
    }

    public static int[] ClientOrigin(IntPtr hwnd) { var p = new POINT(); ClientToScreen(hwnd, ref p); return new[] { p.X, p.Y }; }

    public static void Move(int x, int y) { SetCursorPos(x, y); Thread.Sleep(60); }

    public static void Click(int x, int y)
    {
        Move(x, y);
        mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(30);
        mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(150);
    }

    public static void DoubleClick(int x, int y)
    {
        Move(x, y);
        for (int i = 0; i < 2; i++)
        {
            mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(20);
            mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
            Thread.Sleep(40);
        }

        Thread.Sleep(150);
    }

    public static void Wheel(int x, int y, int delta)
    {
        Move(x, y);
        mouse_event(0x0800, 0, 0, delta, IntPtr.Zero);
        Thread.Sleep(150);
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int size);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);

    // Keyboard input goes only to the application under test: keys typed into another window (the runner's console
    // is on this desktop) could select its text, which stops its output, or interrupt it.
    public static int Target;
    public static int Refused;

    public static string Title(IntPtr hwnd) { var text = new System.Text.StringBuilder(256); GetWindowText(hwnd, text, 256); return text.ToString(); }

    public static int ForegroundPid() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid; }

    public static string ForegroundInfo()
    {
        IntPtr hwnd = GetForegroundWindow();
        var name = new System.Text.StringBuilder(256);
        var text = new System.Text.StringBuilder(256);
        GetClassName(hwnd, name, 256);
        GetWindowText(hwnd, text, 256);
        return "foreground " + hwnd + " pid " + ForegroundPid() + " class " + name + " '" + text + "'";
    }

    // Whether a window answers within two seconds (WM_NULL, SMTO_ABORTIFHUNG).
    public static bool Responsive(IntPtr hwnd) { IntPtr result; return SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, 0x2, 2000, out result) != IntPtr.Zero; }

    static bool Open() { for (int i = 0; i < 20; i++) { if (OpenClipboard(IntPtr.Zero)) return true; Thread.Sleep(50); } return false; }

    // CF_UNICODETEXT through the Win32 clipboard (not OLE's), with a bounded wait to open it.
    public static string ClipboardText()
    {
        if (!Open()) return "<clipboard busy>";
        try
        {
            IntPtr data = GetClipboardData(13);
            if (data == IntPtr.Zero) return null;
            IntPtr p = GlobalLock(data);
            try { return Marshal.PtrToStringUni(p); } finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    public static bool SetClipboardText(string text)
    {
        if (!Open()) return false;
        try
        {
            EmptyClipboard();
            IntPtr memory = GlobalAlloc(0x0002, new UIntPtr((uint)((text.Length + 1) * 2)));
            IntPtr p = GlobalLock(memory);
            Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
            Marshal.WriteInt16(p, text.Length * 2, 0);
            GlobalUnlock(memory);
            return SetClipboardData(13, memory) != IntPtr.Zero;
        }
        finally { CloseClipboard(); }
    }

    public static void Key(byte vk, bool down)
    {
        if (down && Target != 0 && ForegroundPid() != Target) { Refused++; return; }
        keybd_event(vk, 0, down ? 0u : 2u, IntPtr.Zero);
        Thread.Sleep(20);
    }

    public static void Press(byte vk) { Key(vk, true); Key(vk, false); }

    public static void Chord(byte modifier, byte vk) { Key(modifier, true); Press(vk); Key(modifier, false); Thread.Sleep(100); }

    public static void Type(string text)
    {
        foreach (char c in text)
        {
            bool shift = char.IsUpper(c) || c == '!';
            byte vk = c == ' ' ? (byte)0x20 : c == '!' ? (byte)0x31 : (byte)char.ToUpperInvariant(c);
            if (shift) Key(0x10, true);
            Press(vk);
            if (shift) Key(0x10, false);
        }

        Thread.Sleep(150);
    }

    public static void Shot(string path)
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        using (var bitmap = new Bitmap(w, h))
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
            }

            bitmap.Save(path, ImageFormat.Png);
        }
    }
}
"@

[Probe]::SetProcessDPIAware() | Out-Null
$env:WPFNT_PLATFORM = 'Windows'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# Progress outside the runner (PROBE_STATUS_URL, a commit status URL, and GH_TOKEN): a run that takes the runner down
# leaves no log, but its commit statuses say how far it got.
function Crumb([string]$text) {
    Write-Host "[$((Get-Date).ToString('HH:mm:ss'))] $text"
    if (-not $env:PROBE_STATUS_URL -or -not $env:GH_TOKEN) { return }
    $body = @{ state = 'pending'; context = "windows-probe/$Part"; description = ("$((Get-Date).ToString('HH:mm:ss')) $text" -replace '\s+', ' ').Substring(0, [Math]::Min(139, ("$((Get-Date).ToString('HH:mm:ss')) $text").Length)) } | ConvertTo-Json
    try { Invoke-RestMethod -Method Post -Uri $env:PROBE_STATUS_URL -Headers @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' } -Body $body -ContentType 'application/json' -TimeoutSec 10 | Out-Null }
    catch { Write-Host "status: $($_.Exception.Message)" }
}

$results = New-Object System.Collections.Generic.List[string]
$failures = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $line = if ($ok) { "PASS $name" } else { "FAIL $name $detail" }
    if (-not $ok) { $script:failures++ }
    $script:results.Add($line)
    Add-Content (Join-Path $OutDir 'results.txt') $line
    Crumb $line
}

function Shot([string]$name) {
    $path = Join-Path $OutDir $name
    Crumb "shot $name"
    [Probe]::Shot($path)
    Write-Host "screenshot $path"
}

function Output([string]$file) { if (Test-Path $file) { Get-Content $file -Raw -ErrorAction SilentlyContinue } else { '' } }

function WaitFor([string]$file, [string]$pattern, [int]$seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $text = Output $file
        if ($text -and $text -match $pattern) { return $true }
        Start-Sleep -Milliseconds 200
    }

    return $false
}

function Count([string]$file, [string]$pattern) { ([regex]::Matches((Output $file), $pattern)).Count }

function Start-App([string]$dir, [string[]]$arguments, [string]$out, [string]$err) {
    $p = Start-Process dotnet -ArgumentList $arguments -WorkingDirectory $dir -RedirectStandardOutput $out -RedirectStandardError $err -PassThru
    $null = $p.Handle # Windows PowerShell reports ExitCode only for a process whose handle was opened while it ran.
    Crumb "started $($p.Id): $([Probe]::Contain($p.Handle))"
    [Probe]::Target = $p.Id
    return $p
}

# Memory, handles and GDI/USER objects of an application, to the log and stats.txt.
function Stats([System.Diagnostics.Process]$p, [string]$label) {
    if ($p.HasExited) { $line = "$label`: exited ($($p.ExitCode))" }
    else {
        $p.Refresh()
        $line = "{0}: working set {1:0} MB, private {2:0} MB, handles {3}, GDI {4}, USER {5}, CPU {6:0.0} s, responsive {7}" -f $label, ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB), $p.HandleCount, [Probe]::GetGuiResources($p.Handle, 0), [Probe]::GetGuiResources($p.Handle, 1), $p.TotalProcessorTime.TotalSeconds, $(if ($p.MainWindowHandle -ne [IntPtr]::Zero) { [Probe]::Responsive($p.MainWindowHandle) } else { 'no window' })
        Crumb "$label`: $([Probe]::ForegroundInfo()), keys refused $([Probe]::Refused)"
    }

    Add-Content (Join-Path $OutDir 'stats.txt') $line
    Crumb $line
}

Write-Host "Screen: $([Probe]::GetSystemMetrics(0))x$([Probe]::GetSystemMetrics(1)) at $([Probe]::GetDpiForSystem()) DPI"

# --- HelloWindow (Probe.xaml) -------------------------------------------------------------------------------------
if ($Part -ne 'Northwind' -and $HelloDir) {
Remove-Item (Join-Path $OutDir 'results.txt'), (Join-Path $OutDir 'stats.txt') -ErrorAction SilentlyContinue
$out = Join-Path $OutDir 'hello-stdout.txt'
$err = Join-Path $OutDir 'hello-stderr.txt'
$env:HELLO_XAML = 'Probe.xaml'
$env:HELLO_TRACE = '1'
$hello = Start-App $HelloDir @((Join-Path $HelloDir 'HelloWindow.dll')) $out $err
$started = WaitFor $out 'AT Banner' 90
Check 'hello: window shown and laid out' $started
Start-Sleep -Seconds 2
Shot '01-hello-start.png'
Stats $hello 'hello: started'

$at = @{}
foreach ($m in [regex]::Matches((Output $out), 'AT (\w+) (-?\d+) (-?\d+)')) { $at[$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value) }
$scale = 1.0
if ((Output $out) -match 'SCALE ([\d.]+)') { $scale = [double]$Matches[1] }
Check 'hello: on the Windows platform' ((Output $out) -match 'PLATFORM Windows')
Write-Host "Elements: $(($at.Keys | ForEach-Object { "$_=$($at[$_] -join ',')" }) -join ' ') scale=$scale"

if ($started -and $at.ContainsKey('CountButton')) {
    # Clicks.
    Crumb 'Clicks'
    $b = $at['CountButton']
    [Probe]::Click($b[0], $b[1])
    Start-Sleep -Milliseconds 400
    [Probe]::Click($b[0], $b[1])
    $deadline = (Get-Date).AddSeconds(3)
    while ((Count $out '(?m)^Click\r?$') -lt 2 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    Check 'mouse: two clicks on the button' ((Count $out '(?m)^Click\r?$') -ge 2) "($(Count $out '(?m)^Click\r?$') clicks)"

    # Tooltip (a popup window): WPF shows none after a click until the pointer leaves the button.
    Crumb 'Tooltip'
    [Probe]::Move($at['Banner'][0], $at['Banner'][1])
    Start-Sleep -Milliseconds 300
    [Probe]::Move($b[0] + 3, $b[1] + 2)
    [Probe]::Move($b[0] + 5, $b[1] + 3)
    Start-Sleep -Milliseconds 1800
    Shot '02-hello-tooltip.png'
    Stats $hello 'hello: tooltip'

    # Typing into the text box.
    Crumb 'Typing into the text box'
    $i = $at['Input']
    [Probe]::Click($i[0], $i[1])
    Stats $hello 'hello: input clicked'
    [Probe]::Chord(0x11, 0x41)
    [Probe]::Type('Hello Windows!')
    Start-Sleep -Milliseconds 500
    Check 'keyboard: typed text' (WaitFor $out 'TEXT Hello Windows!' 5)
    Shot '03-hello-typed.png'

    # Clipboard: copy out, paste in.
    Crumb 'Clipboard'
    [Probe]::Chord(0x11, 0x41)
    [Probe]::Chord(0x11, 0x43)
    Start-Sleep -Milliseconds 300
    $clip = [Probe]::ClipboardText()
    Check 'clipboard: WPF copy reaches Windows' ($clip -eq 'Hello Windows!') "(clipboard: '$clip')"
    Check 'clipboard: set by another application' ([Probe]::SetClipboardText('pasted from PowerShell'))
    Start-Sleep -Milliseconds 300
    [Probe]::Click($i[0], $i[1])
    [Probe]::Chord(0x11, 0x41)
    [Probe]::Chord(0x11, 0x56)
    Check 'clipboard: Windows text pastes into WPF' (WaitFor $out 'TEXT pasted from PowerShell' 5)

    # Check box.
    Crumb 'Check box'
    $c = $at['Check']
    [Probe]::Click($c[0], $c[1])
    Check 'mouse: check box' (WaitFor $out 'CHECK True' 3)

    # Combo box popup (a layered popup window).
    Crumb 'Combo box popup'
    $cb = $at['Combo']
    [Probe]::Click($cb[0], $cb[1])
    Start-Sleep -Milliseconds 800
    Shot '04-hello-combo-open.png'
    $itemHeight = [int](20 * $scale)
    [Probe]::Click($cb[0], $cb[1] + [int](12 * $scale) + $itemHeight + [int]($itemHeight / 2))
    Check 'popup: combo box item chosen' (WaitFor $out 'COMBO 1' 3) "($((Output $out) -split "`n" | Select-String 'COMBO|DropDown' | Select-Object -Last 3))"
    Shot '05-hello-combo-chosen.png'

    # Wheel and double click on the list.
    Crumb 'Wheel and double click on the list'
    $l = $at['List']
    [Probe]::Wheel($l[0], $l[1], -120)
    Check 'mouse: wheel' (WaitFor $out 'WHEEL -120' 3)
    [Probe]::DoubleClick($l[0], $l[1])
    Check 'mouse: double click' (WaitFor $out 'DOUBLECLICK' 3)

    # Menu (popup with a submenu).
    Crumb 'Menu'
    $f = $at['FileMenu']
    [Probe]::Click($f[0], $f[1])
    Start-Sleep -Milliseconds 700
    [Probe]::Move($f[0] + [int](30 * $scale), $f[1] + [int](48 * $scale))
    Start-Sleep -Milliseconds 900
    Shot '06-hello-menu.png'
    [Probe]::Press(0x1B)
    [Probe]::Press(0x1B)
    Start-Sleep -Milliseconds 300

    # Modal dialog: the owner takes no clicks until it closes.
    Crumb 'Modal dialog'
    $d = $at['DialogButton']
    [Probe]::Click($d[0], $d[1])
    $dialog = WaitFor $out 'DIALOG OPEN AT OK' 10
    Check 'dialog: opened' $dialog
    Start-Sleep -Milliseconds 800
    Shot '07-hello-dialog.png'
    $before = Count $out '(?m)^Click\r?$'
    [Probe]::Click($b[0], $b[1])
    Start-Sleep -Milliseconds 400
    Check 'dialog: owner disabled' ((Count $out '(?m)^Click\r?$') -eq $before)
    if ((Output $out) -match 'DIALOG OPEN AT OK (-?\d+) (-?\d+)') {
        [Probe]::Click([int]$Matches[1], [int]$Matches[2])
    }

    Check 'dialog: closed with its result' (WaitFor $out 'DIALOG RESULT True' 5)
    Start-Sleep -Milliseconds 500
    Shot '08-hello-after-dialog.png'
    Stats $hello 'hello: after the dialog'

    # Alt+F4 closes the window (Windows' own close).
    Crumb 'Alt+F4 closes the window'
    [Probe]::Click($at['Banner'][0], $at['Banner'][1])
    [Probe]::Chord(0x12, 0x73)
    Check 'keyboard: Alt+F4 closes the window' (WaitFor $out '(?m)^Closed' 10)
}

if (-not $hello.WaitForExit(15000)) {
    Check 'hello: process exits' $false
    $hello | Stop-Process -Force
} else {
    Check 'hello: process exits cleanly' ($hello.ExitCode -eq 0) "(exit code $($hello.ExitCode))"
}

Write-Host '--- HelloWindow stdout'
Get-Content $out -ErrorAction SilentlyContinue | Select-Object -First 200
Write-Host '--- HelloWindow stderr'
Get-Content $err -ErrorAction SilentlyContinue | Select-Object -First 80
}

# --- NorthwindDashboard --------------------------------------------------------------------------------------------
if ($Part -ne 'Hello' -and $NorthwindDir -and (Test-Path (Join-Path $NorthwindDir 'NorthwindDashboard.dll'))) {
    Remove-Item Env:HELLO_XAML, Env:HELLO_TRACE -ErrorAction SilentlyContinue
    $nout = Join-Path $OutDir 'northwind-stdout.txt'
    $nerr = Join-Path $OutDir 'northwind-stderr.txt'
    $northwind = Start-App $NorthwindDir @((Join-Path $NorthwindDir 'NorthwindDashboard.dll'), '--size', '1000x640') $nout $nerr
    for ($i = 0; $i -lt 6; $i++) { Start-Sleep -Seconds 5; Stats $northwind "northwind: $(5 * ($i + 1)) s" }
    Check 'northwind: running' (-not $northwind.HasExited) "(exit code $(if ($northwind.HasExited) { $northwind.ExitCode }))"
    Shot '10-northwind.png'
    if (-not $northwind.HasExited) {
        # Maximized with Windows' own window state (WindowState follows), then the Sales view from the sidebar.
        Crumb 'Maximize'
        $northwind.Refresh()
        $hwnd = $northwind.MainWindowHandle
        Write-Host "Northwind window $hwnd"
        [Probe]::ShowWindowAsync($hwnd, 3) | Out-Null
        for ($i = 0; $i -lt 8; $i++) { Start-Sleep -Milliseconds 500; Stats $northwind 'northwind: maximizing' }
        if ($northwind.HasExited) { Check 'northwind: alive after maximizing' $false "(exit code $($northwind.ExitCode))"; Shot '11-northwind-maximized.png' }
    }

    if (-not $northwind.HasExited) {
        Check 'northwind: maximized' ([Probe]::IsZoomed($hwnd))
        Shot '11-northwind-maximized.png'
        $o = [Probe]::ClientOrigin($hwnd)
        # The sidebar's second item (Sales) at 1024x768 and 96 DPI: the icon rail (the Tablet profile).
        [Probe]::Click($o[0] + 30, $o[1] + 177)
        $deadline = (Get-Date).AddSeconds(8)
        while ([Probe]::Title($hwnd) -notmatch 'Sales' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
        Check 'northwind: Sales view from the sidebar' ([Probe]::Title($hwnd) -match 'Sales') "(title '$([Probe]::Title($hwnd))')"
        Start-Sleep -Seconds 2
        Shot '12-northwind-sales.png'
        Stats $northwind 'northwind: sales'
        [Probe]::ShowWindowAsync($hwnd, 9) | Out-Null
        Start-Sleep -Seconds 3
        Shot '13-northwind-restored.png'
        Stats $northwind 'northwind: restored'

        $northwind.CloseMainWindow() | Out-Null
        if (-not $northwind.WaitForExit(15000)) { Check 'northwind: closes' $false; $northwind | Stop-Process -Force }
        else { Check 'northwind: closes cleanly' ($northwind.ExitCode -eq 0) "(exit code $($northwind.ExitCode))" }
    }

    Write-Host '--- Northwind stderr'
    Get-Content $nerr -ErrorAction SilentlyContinue | Select-Object -First 80
}

if ($env:GITHUB_STEP_SUMMARY) {
    "### Native Windows backend`n" + (($results | ForEach-Object { "- $_" }) -join "`n") | Add-Content $env:GITHUB_STEP_SUMMARY
}

Write-Host "$failures failed check(s)"
exit $failures
