param([string]$Exe, [string]$OutDir)
New-Item -ItemType Directory -Force $OutDir | Out-Null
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
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class N {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr c);
  [DllImport("shcore.dll")] public static extern int GetProcessDpiAwareness(IntPtr p, out int a);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
"@
[N]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
[N]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null
Add-Type -AssemblyName System.Drawing
Write-Host "resolution: $([DisplayScale]::Resolution(1920, 1080)); scale $([DisplayScale]::Get())"
foreach ($case in '100', '150', '150 unaware') {
  $percent = [int]$case.Split(' ')[0]; $extra = @{}; if ($case -match 'unaware') { $extra = @{ ArgumentList = 'unaware' } }
  Write-Host "CASE $case"
  Write-Host "=== $percent %: $([DisplayScale]::Set($percent))"; Start-Sleep 3
  Write-Host "screen $([N]::GetSystemMetrics(0))x$([N]::GetSystemMetrics(1)), scale $([DisplayScale]::Get())"
  $p = Start-Process $Exe @extra -PassThru -NoNewWindow -RedirectStandardOutput "$OutDir/out-$case.txt" -RedirectStandardError "$OutDir/err-$case.txt"
  $null = $p.Handle; $watch = [Diagnostics.Stopwatch]::StartNew(); $last = ''; $shot = 0
  while (-not $p.HasExited -and $watch.Elapsed.TotalSeconds -lt 40) {
    $h = [N]::FindWindow('SplashScreen', [NullString]::Value); $state = 'no splash window'
    if ($h -ne [IntPtr]::Zero) {
      $r = New-Object N+RECT; [N]::GetWindowRect($h, [ref]$r) | Out-Null; $a = -1; [N]::GetProcessDpiAwareness($p.Handle, [ref]$a) | Out-Null
      $state = "rect $($r.L),$($r.T) $($r.R - $r.L)x$($r.B - $r.T) center $(($r.L + $r.R) / 2),$(($r.T + $r.B) / 2) windowAwareness $([N]::GetAwarenessFromDpiAwarenessContext([N]::GetWindowDpiAwarenessContext($h))) processAwareness $a"
    }
    $phase = (Get-Content "$OutDir/out-$case.txt" -ErrorAction SilentlyContinue | Select-Object -Last 1)
    if ("$state|$phase" -ne $last) {
      $last = "$state|$phase"; Write-Host ("{0,6:n0} ms [{1}] {2}" -f $watch.ElapsedMilliseconds, $phase, $state); Start-Sleep -Milliseconds 700
      $b = New-Object Drawing.Bitmap ([N]::GetSystemMetrics(0)), ([N]::GetSystemMetrics(1)); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
      # The extent of the green picture on the real screen.
      $minX = 99999; $maxX = -1; $minY = 99999; $maxY = -1
      for ($y = 0; $y -lt $b.Height; $y += 4) { for ($x = 0; $x -lt $b.Width; $x += 4) { $c = $b.GetPixel($x, $y); if ($c.R -lt 12 -and [Math]::Abs($c.G - 120) -lt 12 -and [Math]::Abs($c.B - 60) -lt 12) { if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }; if ($y -lt $minY) { $minY = $y }; if ($y -gt $maxY) { $maxY = $y } } } }
      Write-Host "        on screen: x $minX-$maxX y $minY-$maxY"
      $b.Save("$OutDir/$case-$shot.png"); $shot++; $g.Dispose(); $b.Dispose()
    }
    Start-Sleep -Milliseconds 40
  }
  if (-not $p.HasExited) { $p.Kill() }
  Get-Content "$OutDir/err-$case.txt"
}
[DisplayScale]::Set(100) | Out-Null
