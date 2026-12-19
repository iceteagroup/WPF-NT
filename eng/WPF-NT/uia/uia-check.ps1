# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Checks the UI Automation tree of a WPF NT window (docs/ACCESSIBILITY.md) with .NET Framework's UI Automation client
# (System.Windows.Automation, as Narrator and Inspect see it): the window of the process, its WPF elements (button,
# check box, edit), and an Invoke through UI Automation. Run with Windows PowerShell (powershell.exe, .NET Framework):
#   powershell -File eng/WPF-NT/uia/uia-check.ps1 -ProcessId <HelloWindow's process id>
param([Parameter(Mandatory = $true)][int]$ProcessId, [int]$TimeoutSeconds = 60)

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$ae = [System.Windows.Automation.AutomationElement]
$failures = 0
function Check([bool]$condition, [string]$message) {
  if ($condition) { Write-Host "ok   $message" } else { Write-Host "FAIL $message"; $script:failures++ }
}

$condition = New-Object System.Windows.Automation.PropertyCondition($ae::ProcessIdProperty, $ProcessId)
$window = $null
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
while ($null -eq $window -and (Get-Date) -lt $deadline) {
  $window = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $condition)
  if ($null -eq $window) { Start-Sleep -Milliseconds 500 }
}
Check ($null -ne $window) "a top-level window of process $ProcessId"
if ($null -eq $window) { Write-Host "UIA result: FAIL (no window)"; exit 1 }

# The WPF tree appears once the window answers WM_GETOBJECT with WPF's provider.
$button = $null
while ($null -eq $button -and (Get-Date) -lt $deadline) {
  $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($e in $all) { if ($e.Current.Name -eq "Click me" -and $e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) { $button = $e } }
  if ($null -eq $button) { Start-Sleep -Milliseconds 500 }
}

Write-Host "Window: '$($window.Current.Name)' framework '$($window.Current.FrameworkId)' class '$($window.Current.ClassName)'"
foreach ($e in $all) {
  $r = $e.Current.BoundingRectangle
  Write-Host ("  {0,-12} '{1}' [{2}] {3:0},{4:0} {5:0}x{6:0}" -f $e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""), $e.Current.Name, $e.Current.ClassName, $r.X, $r.Y, $r.Width, $r.Height)
}

Check ($null -ne $button) "button 'Click me' in the tree"
Check (@($all | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::CheckBox -and $_.Current.Name -eq "Check me" }).Count -eq 1) "check box 'Check me'"
Check (@($all | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit }).Count -ge 1) "an edit"
if ($null -ne $button) {
  Check ($button.Current.BoundingRectangle.Width -gt 10) "button bounds $($button.Current.BoundingRectangle)"
  $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
  $invoke.Invoke()
  Start-Sleep -Seconds 1
  $label = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, "Clicked 1 time")))
  Check ($null -ne $label) "Invoke through UI Automation clicked the button"
}

if ($failures -eq 0) { Write-Host "UIA result: PASS" } else { Write-Host "UIA result: FAIL ($failures)" }
exit $failures
