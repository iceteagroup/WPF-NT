# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# A native OLE drag source for windows-dnd-probe.ps1 (drops into WPF NT from another process): a Windows Forms window
# (Windows PowerShell 5.1, .NET Framework) whose label starts OLE's DoDragDrop (Control.DoDragDrop) when the mouse is
# pressed on it, with a file (FileDrop, the shell's CF_HDROP) and text, as Explorer and editors drag them. Appends
# "READY x y" (the label's center on the screen) and "DRAG RESULT effect" to -Log.
#
# Usage: powershell -STA -File dnd-source.ps1 -Log <file> -File <path> [-X <left>] [-Y <top>] [-Seconds <lifetime>]
param(
    [Parameter(Mandatory = $true)][string]$Log,
    [Parameter(Mandatory = $true)][string]$File,
    [int]$X = 0,
    [int]$Y = 400,
    [int]$Seconds = 120
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class DpiAware { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }'
[DpiAware]::SetProcessDPIAware() | Out-Null

$form = New-Object System.Windows.Forms.Form
$form.Text = 'Native drag source (Windows Forms)'
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point($X, $Y)
$form.Size = New-Object System.Drawing.Size(500, 340)
$form.TopMost = $true
$label = New-Object System.Windows.Forms.Label
$label.Dock = 'Fill'
$label.Font = New-Object System.Drawing.Font('Segoe UI', 12)
$label.TextAlign = 'MiddleCenter'
$label.BackColor = [System.Drawing.Color]::Khaki
$label.Text = "Native drag source: drag me`n$([System.IO.Path]::GetFileName($File))"
$form.Controls.Add($label)

$label.Add_MouseDown({
    param($s, $e)
    $data = New-Object System.Windows.Forms.DataObject
    $files = New-Object System.Collections.Specialized.StringCollection
    [void]$files.Add($File)
    $data.SetFileDropList($files)
    $data.SetText('Hello from a native drag source', [System.Windows.Forms.TextDataFormat]::UnicodeText)
    Add-Content -Path $Log -Value "DRAG START buttons=$([System.Windows.Forms.Control]::MouseButtons) at $([System.Windows.Forms.Cursor]::Position)"
    $script:feedback = New-Object System.Collections.Generic.List[string]
    $script:queries = 0
    $effect = $label.DoDragDrop($data, [System.Windows.Forms.DragDropEffects]::Copy)
    Add-Content -Path $Log -Value "DRAG RESULT $effect queries=$($script:queries) feedback=$($script:feedback -join '/') at $([System.Windows.Forms.Cursor]::Position)"
})

# What the drop targets answered while dragging (GiveFeedback's effect changes) and how often OLE asked to go on.
$label.Add_GiveFeedback({
    param($s, $e)
    $name = "$($e.Effect)"
    if ($script:feedback.Count -eq 0 -or $script:feedback[$script:feedback.Count - 1] -ne $name) { $script:feedback.Add($name) }
})
$label.Add_QueryContinueDrag({ param($s, $e) $script:queries++ })

$form.Add_Shown({
    $center = $label.PointToScreen((New-Object System.Drawing.Point([int]($label.Width / 2), [int]($label.Height / 2))))
    Add-Content -Path $Log -Value "READY $($center.X) $($center.Y)"
})

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $form.Close() })
$timer.Start()
[System.Windows.Forms.Application]::Run($form)
