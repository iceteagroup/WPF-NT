# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drag and drop out of WPF NT windows on the native Windows backend (OLE DoDragDrop), driven by real mouse input
# (mouse_event, as SendInput) with desktop screenshots. Two HelloWindow processes show DragDrop.xaml side by side:
#   1. DragSource (text, HTML, a file, an image, a custom format) into the other process's DropTarget;
#   2. a text box's selected text into the other process's text box (TextBox's own drag and drop);
#   3. DragSource into a native OLE target (a Windows Forms window, dnd-target.ps1);
#   4. DragSource into Notepad (it opens the dragged file);
#   5. DragSource into an Explorer folder window (it copies the dragged file);
#   6. drops into WPF NT from another process's OLE drag source (Windows Forms' DoDragDrop: a file and text,
#      dnd-source.ps1);
#   7. a file dragged out of an Explorer folder window (found with UI Automation) into WPF NT.
# Windows PowerShell 5.1. Writes PNGs and results.txt to -OutDir; the exit code is the number of failed checks
# (Notepad and Explorer are reported but not counted when the runner has no such window).
#
# Usage: powershell -File windows-dnd-probe.ps1 -HelloDir <HelloWindow output> -OutDir <dir>
param(
    [Parameter(Mandatory = $true)][string]$HelloDir,
    [Parameter(Mandatory = $true)][string]$OutDir
)

$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$HelloDir = (Resolve-Path $HelloDir).Path
$scripts = Split-Path -Parent $MyInvocation.MyCommand.Path

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Dnd
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hwnd, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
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

    // Absolute mouse moves (MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE), as SendInput delivers them.
    public static void MoveTo(int x, int y)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        mouse_event(0x0001 | 0x8000, (int)((x * 65535L) / Math.Max(1, w - 1)), (int)((y * 65535L) / Math.Max(1, h - 1)), 0, IntPtr.Zero);
        Thread.Sleep(35);
    }

    public static void Click(int x, int y)
    {
        MoveTo(x, y);
        mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(40);
        mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(200);
    }

    // Presses at (x0, y0), moves past the drag distance, then in steps to (x1, y1), lingers (OLE's DragOver), takes a
    // screenshot while the button is down, and releases.
    public static void Drag(int x0, int y0, int x1, int y1, string shot)
    {
        MoveTo(x0, y0);
        Thread.Sleep(200);
        mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(150);
        for (int i = 1; i <= 6; i++) MoveTo(x0 + i * 3, y0 + i);
        Thread.Sleep(300);
        int steps = 24;
        for (int i = 1; i <= steps; i++) MoveTo(x0 + 18 + (x1 - x0 - 18) * i / steps, y0 + 6 + (y1 - y0 - 6) * i / steps);
        for (int i = 0; i < 6; i++) { MoveTo(x1 + (i % 2) * 3, y1 + (i % 3)); Thread.Sleep(80); }
        if (!string.IsNullOrEmpty(shot)) Shot(shot);
        mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(800);
    }

    public static int Target;

    public static int ForegroundPid() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid; }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    // The top-level window at a screen point (what a drag or click there reaches): its process, class and title.
    public static string At(int x, int y)
    {
        IntPtr hwnd = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2 /* GA_ROOT */);
        if (hwnd == IntPtr.Zero) return "none";
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        var name = new StringBuilder(64);
        GetClassName(hwnd, name, 64);
        return "pid " + pid + " " + name + " '" + Title(hwnd) + "'";
    }

    // Makes the window of a process the one at a screen point: other top-level windows over it (the console window a
    // helper PowerShell opens, which covered WPF NT's drop target in run 44643707781) are moved below the screen.
    public static string Uncover(int x, int y, int pid)
    {
        string moved = "";
        for (int i = 0; i < 6; i++)
        {
            IntPtr hwnd = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2 /* GA_ROOT */);
            if (hwnd == IntPtr.Zero) break;
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            if ((int)owner == pid) return moved + "uncovered";
            var name = new StringBuilder(64);
            GetClassName(hwnd, name, 64);
            string cls = name.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") break;
            RECT r;
            GetWindowRect(hwnd, out r);
            MoveWindow(hwnd, r.Left, GetSystemMetrics(1) + 100, r.Right - r.Left, r.Bottom - r.Top, true);
            moved += "moved away pid " + owner + " " + cls + " '" + Title(hwnd) + "'; ";
            Thread.Sleep(300);
        }

        return moved + "still covered by " + At(x, y);
    }

    public static void Key(byte vk, bool down)
    {
        if (down && Target != 0 && ForegroundPid() != Target) return;
        keybd_event(vk, 0, down ? 0u : 2u, IntPtr.Zero);
        Thread.Sleep(25);
    }

    public static void Chord(byte modifier, byte vk) { Key(modifier, true); Key(vk, true); Key(vk, false); Key(modifier, false); Thread.Sleep(120); }

    public static string Title(IntPtr hwnd) { var text = new StringBuilder(512); GetWindowText(hwnd, text, 512); return text.ToString(); }

    // The first visible top-level window whose title contains the text (and, when given, of the class).
    public static IntPtr FindWindow(string titlePart, string className)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, 256);
            if (Title(hwnd).IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) >= 0 && (className == null || name.ToString() == className)) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static void Shot(string path)
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        using (var bitmap = new Bitmap(w, h))
        {
            using (Graphics g = Graphics.FromImage(bitmap)) g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
            bitmap.Save(path, ImageFormat.Png);
        }
    }
}
"@

[Dnd]::SetProcessDPIAware() | Out-Null
$results = New-Object System.Collections.Generic.List[string]
$failures = 0
Remove-Item (Join-Path $OutDir 'results.txt') -ErrorAction SilentlyContinue

function Check([string]$name, [bool]$ok, [string]$detail = '', [switch]$Optional) {
    $line = if ($ok) { "PASS $name" } elseif ($Optional) { "SKIP $name $detail" } else { "FAIL $name $detail" }
    if (-not $ok -and -not $Optional) { $script:failures++ }
    $script:results.Add($line)
    Add-Content (Join-Path $OutDir 'results.txt') $line
    Write-Host "[$((Get-Date).ToString('HH:mm:ss'))] $line"
}

function Shot([string]$name) { $path = Join-Path $OutDir $name; [Dnd]::Shot($path); Write-Host "screenshot $path" }
function Output([string]$file) { if (Test-Path $file) { Get-Content $file -Raw -ErrorAction SilentlyContinue } else { '' } }
function WaitFor([string]$file, [string]$pattern, [int]$seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if ((Output $file) -match $pattern) { return $true }; Start-Sleep -Milliseconds 200 }
    return $false
}
function LastMatch([string]$file, [string]$pattern) { $m = [regex]::Matches((Output $file), $pattern); if ($m.Count -gt 0) { $m[$m.Count - 1].Value.Trim() } else { '' } }
function Positions([string]$file) {
    $at = @{}
    foreach ($m in [regex]::Matches((Output $file), 'AT (\w+) (-?\d+) (-?\d+)')) { $at[$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value) }
    return $at
}

function Start-Hello([string]$name, [string]$position) {
    $env:WPFNT_PLATFORM = 'Windows'
    $env:HELLO_XAML = 'DragDrop.xaml'
    $env:HELLO_TRACE = '1'
    $env:HELLO_POSITION = $position
    $out = Join-Path $OutDir "$name-stdout.txt"
    $err = Join-Path $OutDir "$name-stderr.txt"
    $p = Start-Process dotnet -ArgumentList @((Join-Path $HelloDir 'HelloWindow.dll'), '--exit-after', '240000') -WorkingDirectory $HelloDir -RedirectStandardOutput $out -RedirectStandardError $err -PassThru
    $null = $p.Handle
    Write-Host "started $name $($p.Id): $([Dnd]::Contain($p.Handle))"
    return @{ Process = $p; Out = $out; Err = $err }
}

Write-Host "Screen: $([Dnd]::GetSystemMetrics(0))x$([Dnd]::GetSystemMetrics(1))"

# Folders the drags use: the dragged file is written by the source to %TEMP%\wpfnt-dnd; Explorer drops into $dropDir.
$dropDir = Join-Path $env:TEMP 'wpfnt-dnd-drop'
Remove-Item -Recurse -Force $dropDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dropDir | Out-Null

$a = Start-Hello 'source' '0,0'
$b = Start-Hello 'target' '512,0'
$shown = (WaitFor $a.Out 'AT DropTarget' 90) -and (WaitFor $b.Out 'AT DropTarget' 60)
Check 'two WPF NT processes shown' $shown
Start-Sleep -Seconds 1
Shot '01-two-windows.png'
$atA = Positions $a.Out
$atB = Positions $b.Out
Write-Host "source: $(($atA.Keys | ForEach-Object { "$_=$($atA[$_] -join ',')" }) -join ' ')"
Write-Host "target: $(($atB.Keys | ForEach-Object { "$_=$($atB[$_] -join ',')" }) -join ' ')"

if ($shown) {
    # 1. DragSource into the other process's DropTarget (OLE between two WPF NT processes).
    $s = $atA['DragSource']; $t = $atB['DropTarget']
    [Dnd]::Drag($s[0], $s[1], $t[0], $t[1], (Join-Path $OutDir '02-drag-over-wpfnt-target.png'))
    $dropped = WaitFor $b.Out 'DROP formats=' 8
    $drop = LastMatch $b.Out 'DROP formats=.*'
    Check 'wpf nt -> wpf nt: dropped' $dropped "($drop)"
    Check 'wpf nt -> wpf nt: text' ($drop -match 'text=Hello from a WPF NT drag') "($drop)"
    Check 'wpf nt -> wpf nt: file' ($drop -match 'files=\S*wpfnt-dragged\.txt') "($drop)"
    Check 'wpf nt -> wpf nt: html' ($drop -match 'html=True') "($drop)"
    Check 'wpf nt -> wpf nt: image' ($drop -match 'image=48x32') "($drop)"
    Check 'wpf nt -> wpf nt: custom format' ($drop -match 'custom=5750464E54') "($drop)"
    Check 'wpf nt -> wpf nt: allowed effects of the source' ($drop -match 'allowed=Copy') "($drop)"
    $result = LastMatch $a.Out 'DRAG RESULT.*'
    Check 'wpf nt -> wpf nt: source result Copy' (WaitFor $a.Out 'DRAG RESULT Copy' 5) "($result)"
    Check 'wpf nt -> wpf nt: QueryContinueDrag and GiveFeedback raised' ($result -match 'queries=[1-9]\d* feedback=[1-9]') "($result)"
    Shot '03-dropped-wpfnt.png'

    # 2. Selected text of a text box into the other process's text box (moved).
    $i = $atA['Input']; $j = $atB['Input']
    if ($i -and $j) {
        [Dnd]::Target = $a.Process.Id
        [Dnd]::Click($i[0], $i[1])
        [Dnd]::Chord(0x11, 0x41)
        Start-Sleep -Milliseconds 300
        # Pressed on the selected text (it starts at the box's left edge, 234 pixels left of its center).
        [Dnd]::Drag($i[0] - 190, $i[1], $j[0], $j[1], (Join-Path $OutDir '04-drag-text.png'))
        Check 'text box -> text box: text dropped into the other process' (WaitFor $b.Out 'TEXT .*drag this text' 8) "($(LastMatch $b.Out 'TEXT .*'))"
        Check 'text box -> text box: moved out of the source' (WaitFor $a.Out '(?m)^TEXT \r?$' 5) "($(LastMatch $a.Out 'TEXT .*'))"
        Shot '05-dropped-text.png'
    }

    # 3. A native OLE target (Windows Forms).
    $formsLog = Join-Path $OutDir 'winforms-target.txt'
    Remove-Item $formsLog -ErrorAction SilentlyContinue
    $forms = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $scripts 'dnd-target.ps1'), '-Log', $formsLog, '-X', '0', '-Y', '400') -PassThru
    $null = $forms.Handle
    Write-Host "Windows Forms target $($forms.Id): $([Dnd]::Contain($forms.Handle))"
    if (WaitFor $formsLog 'READY' 40) {
        Start-Sleep -Seconds 1
        $f = [regex]::Match((Output $formsLog), 'READY (-?\d+) (-?\d+)')
        Write-Host "windows forms target: $([Dnd]::Uncover([int]$f.Groups[1].Value, [int]$f.Groups[2].Value, $forms.Id))"
        [Dnd]::Drag($s[0], $s[1], [int]$f.Groups[1].Value, [int]$f.Groups[2].Value, (Join-Path $OutDir '06-drag-over-winforms.png'))
        $formsDrop = LastMatch $formsLog 'DROP formats=.*'
        Check 'wpf nt -> windows forms: dropped' (WaitFor $formsLog 'DROP formats=' 8) "($formsDrop)"
        $formsDrop = LastMatch $formsLog 'DROP formats=.*'
        Check 'wpf nt -> windows forms: text' ($formsDrop -match 'text=Hello from a WPF NT drag') "($formsDrop)"
        Check 'wpf nt -> windows forms: file' ($formsDrop -match 'files=\S*wpfnt-dragged\.txt') "($formsDrop)"
        Check 'wpf nt -> windows forms: html' ($formsDrop -match 'html=True') "($formsDrop)"
        Check 'wpf nt -> windows forms: image (CF_DIB read back)' ($formsDrop -match 'image=48x32') "($formsDrop)"
        Check 'wpf nt -> windows forms: custom format' ($formsDrop -match 'custom=5750464E54') "($formsDrop)"
        Shot '07-dropped-winforms.png'
    } else {
        Check 'windows forms target shown' $false
    }

    if (-not $forms.HasExited) { $forms | Stop-Process -Force -ErrorAction SilentlyContinue }

    # 4. Notepad: a dropped file is opened.
    $notepad = Start-Process notepad.exe -PassThru -ErrorAction SilentlyContinue
    $hwnd = [IntPtr]::Zero
    for ($k = 0; $k -lt 40 -and $hwnd -eq [IntPtr]::Zero; $k++) { Start-Sleep -Milliseconds 250; $hwnd = [Dnd]::FindWindow('Notepad', $null) }
    if ($hwnd -ne [IntPtr]::Zero) {
        [Dnd]::MoveWindow($hwnd, 0, 400, 500, 340, $true) | Out-Null
        Start-Sleep -Milliseconds 800
        [Dnd]::Drag($s[0], $s[1], 250, 600, (Join-Path $OutDir '08-drag-over-notepad.png'))
        $deadline = (Get-Date).AddSeconds(8)
        $title = ''
        while ((Get-Date) -lt $deadline) { $w = [Dnd]::FindWindow('wpfnt-dragged', $null); if ($w -ne [IntPtr]::Zero) { $title = [Dnd]::Title($w); break }; Start-Sleep -Milliseconds 250 }
        Check 'wpf nt -> notepad: the dragged file is opened' ($title -ne '') "(title '$([Dnd]::Title($hwnd))')" -Optional
        Shot '09-dropped-notepad.png'
    } else {
        Check 'wpf nt -> notepad' $false '(no Notepad window on this runner)' -Optional
    }

    Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    # 5. Explorer: a dropped file is copied into the folder.
    Start-Process explorer.exe -ArgumentList $dropDir -ErrorAction SilentlyContinue
    $hwnd = [IntPtr]::Zero
    for ($k = 0; $k -lt 60 -and $hwnd -eq [IntPtr]::Zero; $k++) { Start-Sleep -Milliseconds 250; $hwnd = [Dnd]::FindWindow('wpfnt-dnd-drop', 'CabinetWClass') }
    if ($hwnd -ne [IntPtr]::Zero) {
        [Dnd]::MoveWindow($hwnd, 0, 400, 500, 340, $true) | Out-Null
        Start-Sleep -Seconds 1
        [Dnd]::Drag($s[0], $s[1], 250, 620, (Join-Path $OutDir '10-drag-over-explorer.png'))
        $copied = Join-Path $dropDir 'wpfnt-dragged.txt'
        $deadline = (Get-Date).AddSeconds(10)
        while (-not (Test-Path $copied) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
        Check 'wpf nt -> explorer: the dragged file is copied' (Test-Path $copied) "(folder: $((Get-ChildItem $dropDir | ForEach-Object Name) -join ','); source: $(LastMatch $a.Out 'DRAG RESULT.*'))" -Optional
        Start-Sleep -Seconds 1
        Shot '11-dropped-explorer.png'
    } else {
        Check 'wpf nt -> explorer' $false '(no Explorer window on this runner)' -Optional
    }

    Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -like '*wpfnt-dnd-drop*' } | ForEach-Object { [Dnd]::MoveWindow($_.MainWindowHandle, 0, 900, 10, 10, $true) | Out-Null }
    # The folder window is usually hosted by the shell's process, whose main window is not it: moved by its handle.
    $folder = [Dnd]::FindWindow('wpfnt-dnd-drop', 'CabinetWClass')
    if ($folder -ne [IntPtr]::Zero) { [Dnd]::MoveWindow($folder, 0, 900, 10, 10, $true) | Out-Null }

    # 6. Into WPF NT from another process's OLE drag source (Windows Forms' DoDragDrop: a file and text).
    $t = $atB['DropTarget']
    $sourceDir = Join-Path $env:TEMP 'wpfnt-dnd-source'
    Remove-Item -Recurse -Force $sourceDir -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $sourceDir | Out-Null
    $nativeFile = Join-Path $sourceDir 'native-source.txt'
    Set-Content -Path $nativeFile -Value 'dragged by a native OLE drag source'
    $sourceLog = Join-Path $OutDir 'winforms-source.txt'
    Remove-Item $sourceLog -ErrorAction SilentlyContinue
    $nativeSource = Start-Process powershell.exe -ArgumentList @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $scripts 'dnd-source.ps1'), '-Log', $sourceLog, '-File', $nativeFile, '-X', '0', '-Y', '400') -PassThru
    $null = $nativeSource.Handle
    Write-Host "Windows Forms source $($nativeSource.Id): $([Dnd]::Contain($nativeSource.Handle))"
    if (WaitFor $sourceLog 'READY' 40) {
        Start-Sleep -Seconds 1
        $f = [regex]::Match((Output $sourceLog), 'READY (-?\d+) (-?\d+)')
        $before = ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count
        # The helper's console window opens over the screen's top right, where WPF NT's drop target is.
        Write-Host "windows forms source: $([Dnd]::Uncover([int]$f.Groups[1].Value, [int]$f.Groups[2].Value, $nativeSource.Id))"
        Write-Host "wpf nt target: $([Dnd]::Uncover($t[0], $t[1], $b.Process.Id))"
        Write-Host "drag from $($f.Groups[1].Value),$($f.Groups[2].Value): $([Dnd]::At([int]$f.Groups[1].Value, [int]$f.Groups[2].Value)); to $($t[0]),$($t[1]): $([Dnd]::At($t[0], $t[1]))"
        [Dnd]::Drag([int]$f.Groups[1].Value, [int]$f.Groups[2].Value, $t[0], $t[1], (Join-Path $OutDir '12-drag-from-winforms.png'))
        $deadline = (Get-Date).AddSeconds(8)
        while ((Get-Date) -lt $deadline -and ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count -le $before) { Start-Sleep -Milliseconds 200 }
        $newDrop = ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count -gt $before
        # Only a drop of this drag counts (the last DROP line is otherwise the first drag's).
        $drop = if ($newDrop) { LastMatch $b.Out 'DROP formats=.*' } else { "no new DROP in WPF NT; window at the drop point: $([Dnd]::At($t[0], $t[1]))" }
        Check 'windows forms -> wpf nt: dropped' $newDrop "($drop)"
        Check 'windows forms -> wpf nt: file' ($drop -match 'files=\S*native-source\.txt') "($drop)"
        Check 'windows forms -> wpf nt: text' ($drop -match 'text=Hello from a native drag source') "($drop)"
        Check 'windows forms -> wpf nt: source told Copy' (WaitFor $sourceLog 'DRAG RESULT Copy' 5) "($(LastMatch $sourceLog 'DRAG RESULT.*'))"
        Shot '13-dropped-from-winforms.png'
        Write-Host "--- Windows Forms source log"
        Write-Host (Output $sourceLog)
    } else {
        Check 'windows forms source shown' $false
    }

    if (-not $nativeSource.HasExited) { $nativeSource | Stop-Process -Force -ErrorAction SilentlyContinue }

    # 7. From Explorer: a file of an Explorer folder window (found with UI Automation) dragged into WPF NT.
    $explorerDir = Join-Path $env:TEMP 'wpfnt-explorer-source'
    Remove-Item -Recurse -Force $explorerDir -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $explorerDir | Out-Null
    Set-Content -Path (Join-Path $explorerDir 'explorer-source.txt') -Value 'dragged out of Explorer'
    Start-Process explorer.exe -ArgumentList $explorerDir -ErrorAction SilentlyContinue
    $hwnd = [IntPtr]::Zero
    for ($k = 0; $k -lt 60 -and $hwnd -eq [IntPtr]::Zero; $k++) { Start-Sleep -Milliseconds 250; $hwnd = [Dnd]::FindWindow('wpfnt-explorer-source', 'CabinetWClass') }
    if ($hwnd -ne [IntPtr]::Zero) {
        [Dnd]::MoveWindow($hwnd, 0, 400, 500, 340, $true) | Out-Null
        [Dnd]::SetForegroundWindow($hwnd) | Out-Null
        Start-Sleep -Seconds 2
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $ae = [System.Windows.Automation.AutomationElement]
        $explorerElement = $ae::FromHandle($hwnd)
        $item = $null
        $deadline = (Get-Date).AddSeconds(15)
        while ($null -eq $item -and (Get-Date) -lt $deadline) {
            $items = $explorerElement.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
            foreach ($i in $items) { if ($i.Current.Name -like 'explorer-source*') { $item = $i } }
            if ($null -eq $item) { Start-Sleep -Milliseconds 500 }
        }
        Shot '14-explorer-source.png'
        if ($null -ne $item) {
            $r = $item.Current.BoundingRectangle
            $x0 = [int]($r.X + [Math]::Min(30, $r.Width / 2)); $y0 = [int]($r.Y + $r.Height / 2)
            Write-Host "Explorer item '$($item.Current.Name)' at $r"
            $before = ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count
            Write-Host "wpf nt target: $([Dnd]::Uncover($t[0], $t[1], $b.Process.Id))"
            [Dnd]::Drag($x0, $y0, $t[0], $t[1], (Join-Path $OutDir '15-drag-from-explorer.png'))
            $deadline = (Get-Date).AddSeconds(8)
            while ((Get-Date) -lt $deadline -and ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count -le $before) { Start-Sleep -Milliseconds 200 }
            $newDrop = ([regex]::Matches((Output $b.Out), 'DROP formats=')).Count -gt $before
            $drop = if ($newDrop) { LastMatch $b.Out 'DROP formats=.*' } else { "no new DROP in WPF NT; window at the drop point: $([Dnd]::At($t[0], $t[1]))" }
            Check 'explorer -> wpf nt: dropped' $newDrop "($drop)"
            Check 'explorer -> wpf nt: the file' ($drop -match 'files=\S*explorer-source\.txt') "($drop)"
            Shot '16-dropped-from-explorer.png'
        } else {
            Check 'explorer -> wpf nt: the file found in the Explorer window' $false '(no list item through UI Automation)'
        }
    } else {
        Check 'explorer -> wpf nt' $false '(no Explorer window on this runner)' -Optional
    }
}

foreach ($app in @($a, $b)) { if (-not $app.Process.HasExited) { $app.Process | Stop-Process -Force -ErrorAction SilentlyContinue } }
Write-Host '--- source stdout'
Get-Content $a.Out -ErrorAction SilentlyContinue | Select-Object -Last 40
Write-Host '--- source stderr'
Get-Content $a.Err -ErrorAction SilentlyContinue | Select-Object -First 60
Write-Host '--- target stdout'
Get-Content $b.Out -ErrorAction SilentlyContinue | Select-Object -Last 40
Write-Host '--- target stderr'
Get-Content $b.Err -ErrorAction SilentlyContinue | Select-Object -First 60

if ($env:GITHUB_STEP_SUMMARY) {
    "### Drag and drop out of WPF NT windows (native Windows backend)`n" + (($results | ForEach-Object { "- $_" }) -join "`n") | Add-Content $env:GITHUB_STEP_SUMMARY
}

Write-Host "$failures failed check(s)"
exit $failures
