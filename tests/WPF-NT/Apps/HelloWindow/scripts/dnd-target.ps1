# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# A native OLE drop target for windows-dnd-probe.ps1: a Windows Forms window (Windows PowerShell 5.1, .NET Framework,
# OLE's RegisterDragDrop through Control.AllowDrop) that accepts drops with a copy and appends what they hold to -Log:
# "READY x y" (its client center on the screen), then "DROP formats=... text=... files=... html=... image=WxH custom=hex".
#
# Usage: powershell -STA -File dnd-target.ps1 -Log <file> -X <left> -Y <top> [-Seconds <lifetime>]
param(
    [Parameter(Mandatory = $true)][string]$Log,
    [int]$X = 0,
    [int]$Y = 400,
    [int]$Seconds = 120
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class DpiAware { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }'
[DpiAware]::SetProcessDPIAware() | Out-Null

$form = New-Object System.Windows.Forms.Form
$form.Text = 'Native drop target (Windows Forms)'
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point($X, $Y)
$form.Size = New-Object System.Drawing.Size(500, 340)
$form.TopMost = $true
$label = New-Object System.Windows.Forms.Label
$label.Dock = 'Fill'
$label.Font = New-Object System.Drawing.Font('Segoe UI', 12)
$label.TextAlign = 'MiddleCenter'
$label.Text = 'Native drop target: drop here'
$label.AllowDrop = $true
$form.Controls.Add($label)

$label.Add_DragEnter({ param($s, $e) $e.Effect = [System.Windows.Forms.DragDropEffects]::Copy; $label.BackColor = [System.Drawing.Color]::LightGreen })
$label.Add_DragOver({ param($s, $e) $e.Effect = [System.Windows.Forms.DragDropEffects]::Copy })
$label.Add_DragLeave({ $label.BackColor = [System.Drawing.SystemColors]::Control })
$label.Add_DragDrop({
    param($s, $e)
    $label.BackColor = [System.Drawing.SystemColors]::Control
    $data = $e.Data
    $formats = ($data.GetFormats($false)) -join ','
    $text = $data.GetData('UnicodeText')
    $files = if ($data.GetDataPresent('FileDrop')) { ($data.GetData('FileDrop')) -join '|' } else { '' }
    $html = $data.GetDataPresent('HTML Format')
    $image = 'none'
    # CF_DIB as Windows Forms reads it from OLE (a stream holding the BITMAPINFOHEADER and the pixels; Windows Forms
    # converts to a Bitmap only from CF_BITMAP, which OLE data objects do not synthesize).
    if ($data.GetDataPresent('DeviceIndependentBitmap')) {
        $dib = $data.GetData('DeviceIndependentBitmap')
        if ($dib -is [System.IO.MemoryStream]) { $bytes = $dib.ToArray(); if ($bytes.Length -ge 12) { $image = "$([BitConverter]::ToInt32($bytes, 4))x$([Math]::Abs([BitConverter]::ToInt32($bytes, 8)))" } }
    }
    $custom = ''
    if ($data.GetDataPresent('WpfNt.Probe.Custom')) {
        $c = $data.GetData('WpfNt.Probe.Custom')
        if ($c -is [System.IO.MemoryStream]) { $custom = [BitConverter]::ToString($c.ToArray()) -replace '-', '' }
    }
    $line = "DROP formats=$formats text=$text files=$files html=$html image=$image custom=$custom"
    Add-Content -Path $Log -Value $line
    $label.Text = "Dropped: $text`n$files`nimage $image"
})

$form.Add_Shown({
    $center = $label.PointToScreen((New-Object System.Drawing.Point([int]($label.Width / 2), [int]($label.Height / 2))))
    Add-Content -Path $Log -Value "READY $($center.X) $($center.Y)"
})

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $form.Close() })
$timer.Start()
[System.Windows.Forms.Application]::Run($form)
