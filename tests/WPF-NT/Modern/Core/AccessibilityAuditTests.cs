// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>The accessibility audit: missing names, low contrast, small targets and keyboard reachability.</summary>
public sealed class AccessibilityAuditTests : ModernTest
{
    [Test]
    public void AuditFindsUnnamedLowContrastAndUnreachableElements()
    {
        var unnamed = new Button { Name = "IconButton", Width = 40, Height = 32 };
        var named = new Button { Name = "SaveButton", Content = "Save", Width = 80, Height = 32 };
        var labelled = new Button { Name = "Labelled", Width = 40, Height = 32 };
        AutomationProperties.SetName(labelled, "Delete");
        var unreachable = new Button { Name = "Skipped", Content = "Skip", Width = 80, Height = 32, IsTabStop = false };
        var faint = new TextBlock { Name = "Faint", Text = "Hard to read", Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)) };
        var clear = new TextBlock { Name = "Clear", Text = "Easy to read", Foreground = Brushes.Black };
        var panel = new StackPanel { Background = Brushes.White, Children = { unnamed, named, labelled, unreachable, faint, clear } };
        Host(panel, 320, 320);

        IReadOnlyList<AccessibilityIssue> issues = AccessibilityAudit.Run(panel);
        True(issues.Any(i => i.Rule == AccessibilityRule.MissingName && ReferenceEquals(i.Element, unnamed)), "unnamed icon button");
        True(!issues.Any(i => i.Rule == AccessibilityRule.MissingName && (ReferenceEquals(i.Element, named) || ReferenceEquals(i.Element, labelled))), "named buttons pass");
        True(issues.Any(i => i.Rule == AccessibilityRule.NotKeyboardReachable && ReferenceEquals(i.Element, unreachable)), "IsTabStop=false");
        True(issues.Any(i => i.Rule == AccessibilityRule.LowContrast && ReferenceEquals(i.Element, faint)), "faint text");
        True(!issues.Any(i => ReferenceEquals(i.Element, clear)), "black on white passes");
        True(issues.First(i => ReferenceEquals(i.Element, unnamed)).Path.EndsWith("IconButton"), "path names the element");

        // Options narrow the rules.
        IReadOnlyList<AccessibilityIssue> contrastOnly = AccessibilityAudit.Run(panel, new AccessibilityAuditOptions { Rules = new HashSet<AccessibilityRule> { AccessibilityRule.LowContrast } });
        True(contrastOnly.All(i => i.Rule == AccessibilityRule.LowContrast) && contrastOnly.Count > 0, "only contrast issues");
        CloseWindows();
    }

    [Test]
    public void ContrastRatioMatchesWcag()
    {
        Equal(21.0, Math.Round(AccessibilityAudit.ContrastRatio(Colors.Black, Colors.White), 2));
        Equal(1.0, Math.Round(AccessibilityAudit.ContrastRatio(Colors.Red, Colors.Red), 2));
        True(AccessibilityAudit.ContrastRatio(Color.FromRgb(0x76, 0x76, 0x76), Colors.White) >= 4.5, "#767676 on white is AA");
    }
}
