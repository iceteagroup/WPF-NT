// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace System.Windows.Automation
{
    /// <summary>WPF NT: what an <see cref="AccessibilityAudit"/> checks.</summary>
    public enum AccessibilityRule
    {
        /// <summary>An interactive element has no accessible name (WCAG 4.1.2): a screen reader announces only its role.</summary>
        MissingName,

        /// <summary>Text has less contrast with its background than WCAG 1.4.3 (AA) asks: 4.5:1, or 3:1 for large text.</summary>
        LowContrast,

        /// <summary>A pointer target is smaller than 24 by 24 pixels and too close to another target (WCAG 2.5.8, AA).</summary>
        SmallTarget,

        /// <summary>An enabled interactive element cannot be reached with the Tab key (WCAG 2.1.1).</summary>
        NotKeyboardReachable,

        /// <summary>An image has no text alternative (WCAG 1.1.1): no automation name or help text.</summary>
        ImageWithoutText,
    }

    /// <summary>WPF NT: how serious an <see cref="AccessibilityIssue"/> is.</summary>
    public enum AccessibilitySeverity
    {
        /// <summary>Fails the WCAG criterion.</summary>
        Error,

        /// <summary>Probably fails it; check by hand (the audit cannot see every exception the criterion allows).</summary>
        Warning,
    }

    /// <summary>WPF NT: a problem an <see cref="AccessibilityAudit"/> found.</summary>
    /// <param name="Rule">The rule.</param>
    /// <param name="Severity">How serious it is.</param>
    /// <param name="Element">The element.</param>
    /// <param name="Path">The names (or types) of the element and its parents, from the window: <c>MainWindow/Grid/SaveButton</c>.</param>
    /// <param name="Message">What is wrong and how to fix it.</param>
    public sealed record AccessibilityIssue(AccessibilityRule Rule, AccessibilitySeverity Severity, object Element, string Path, string Message);

    /// <summary>WPF NT: the thresholds and rules of an <see cref="AccessibilityAudit"/>.</summary>
    public sealed class AccessibilityAuditOptions
    {
        /// <summary>The rules to check (default: all).</summary>
        public ISet<AccessibilityRule> Rules { get; init; } = new HashSet<AccessibilityRule>((AccessibilityRule[])Enum.GetValues(typeof(AccessibilityRule)));

        /// <summary>The contrast normal text needs (default 4.5, WCAG AA; 7 for AAA).</summary>
        public double MinimumContrast { get; init; } = 4.5;

        /// <summary>The contrast large text (24 px, or 18.66 px bold) needs (default 3, WCAG AA; 4.5 for AAA).</summary>
        public double MinimumLargeTextContrast { get; init; } = 3;

        /// <summary>The smallest pointer target, in device independent pixels (default 24, WCAG 2.5.8).</summary>
        public double MinimumTargetSize { get; init; } = 24;

        /// <summary>Whether elements that are not visible are checked too (default: only visible ones).</summary>
        public bool IncludeHidden { get; init; }
    }

    /// <summary>
    /// WPF NT: checks a window (or any element and the elements inside) for common accessibility problems: interactive
    /// elements without an accessible name, text with too little contrast, small pointer targets, elements the keyboard
    /// cannot reach and images without a text alternative. The same audit is the <c>audit</c> tool of MCP
    /// (docs/MCP.md), and has the same rules on WinForms-NT and MAUI NT.
    /// </summary>
    /// <remarks>
    /// Text is every <see cref="TextBlock"/> of the visual tree (control templates included), against the nearest
    /// solid background behind it. Brushes other than <see cref="SolidColorBrush"/> are skipped. An audit is a first
    /// pass, not a conformance claim.
    /// </remarks>
    public static class AccessibilityAudit
    {
        /// <summary>Checks <paramref name="root"/> and the elements inside.</summary>
        /// <param name="root">A window or an element.</param>
        /// <param name="options">The rules and thresholds (default: all rules, WCAG 2.2 AA).</param>
        /// <returns>The problems, in the order of the visual tree.</returns>
        public static IReadOnlyList<AccessibilityIssue> Run(DependencyObject root, AccessibilityAuditOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(root);
            options ??= new AccessibilityAuditOptions();
            List<AccessibilityIssue> issues = [];
            Visit(root, options, issues);
            return issues;
        }

        /// <summary>The WCAG 2 contrast ratio of two opaque colors: 1 to 21.</summary>
        /// <param name="a">The first color.</param>
        /// <param name="b">The second color.</param>
        /// <returns>The ratio.</returns>
        public static double ContrastRatio(Color a, Color b)
        {
            static double Channel(byte v)
            {
                double c = v / 255.0;
                return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            static double Luminance(Color c) => (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private static void Visit(DependencyObject node, AccessibilityAuditOptions options, List<AccessibilityIssue> issues)
        {
            if (node is UIElement { IsVisible: false } && !options.IncludeHidden)
                return;

            if (node is FrameworkElement element)
                Check(element, options, issues);

            int count = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
            for (int i = 0; i < count; i++)
                Visit(VisualTreeHelper.GetChild(node, i), options, issues);
        }

        private static void Check(FrameworkElement element, AccessibilityAuditOptions options, List<AccessibilityIssue> issues)
        {
            void Add(AccessibilityRule rule, AccessibilitySeverity severity, string message)
            {
                if (options.Rules.Contains(rule))
                    issues.Add(new AccessibilityIssue(rule, severity, element, PathOf(element), message));
            }

            // Parts of a control template are the control's own business: only the text of templates is checked.
            bool own = element.TemplatedParent is null;
            bool interactive = own && IsInteractive(element);

            if (interactive && string.IsNullOrWhiteSpace(NameOf(element)))
            {
                Add(AccessibilityRule.MissingName, AccessibilitySeverity.Error,
                    $"{element.GetType().Name} has no accessible name: set AutomationProperties.Name, give it text content, or AutomationProperties.LabeledBy a label.");
            }

            if (own && element is Image { Source: not null } && string.IsNullOrWhiteSpace(AutomationProperties.GetName(element)) && string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(element)))
            {
                Add(AccessibilityRule.ImageWithoutText, AccessibilitySeverity.Warning,
                    "The image has no text alternative: set AutomationProperties.Name (or HelpText); for a decorative image set AutomationProperties.AccessibilityView to Raw.");
            }

            if (element is TextBlock { Text.Length: > 0 } text && text.IsEnabled && options.Rules.Contains(AccessibilityRule.LowContrast)
                && text.Foreground is SolidColorBrush { Color: var foreColor } foreBrush)
            {
                Color back = BackgroundOf(text);
                Color fore = Blend(foreColor, foreBrush.Opacity * text.Opacity, back);
                double ratio = ContrastRatio(fore, back);
                bool large = text.FontSize >= 24 || (text.FontWeight.ToOpenTypeWeight() >= 700 && text.FontSize >= 18.66);
                double needed = large ? options.MinimumLargeTextContrast : options.MinimumContrast;
                if (ratio < needed)
                {
                    Add(AccessibilityRule.LowContrast, AccessibilitySeverity.Error,
                        $"Text contrast is {ratio:0.00}:1 (#{fore.R:X2}{fore.G:X2}{fore.B:X2} on #{back.R:X2}{back.G:X2}{back.B:X2}); {(large ? "large " : string.Empty)}text needs {needed:0.#}:1.");
                }
            }

            if (interactive && element.IsEnabled && element is ButtonBase or Thumb)
            {
                double min = options.MinimumTargetSize;
                if ((element.ActualWidth < min || element.ActualHeight < min) && TooClose(element, min))
                {
                    Add(AccessibilityRule.SmallTarget, AccessibilitySeverity.Warning,
                        $"The target is {element.ActualWidth:0}x{element.ActualHeight:0} and closer than {min:0} px to another one: make it at least {min:0}x{min:0} or move it apart.");
                }
            }

            if (interactive && element.IsEnabled && element is not RadioButton && (!element.Focusable || element is Control { IsTabStop: false }))
            {
                Add(AccessibilityRule.NotKeyboardReachable, AccessibilitySeverity.Warning,
                    "The element is not a tab stop (Focusable or IsTabStop is false): it cannot be reached with the keyboard.");
            }
        }

        private static bool IsInteractive(FrameworkElement element) => element is ButtonBase or TextBoxBase or PasswordBox or Selector
            or Slider or DatePicker or TreeView or Calendar;

        private static string? NameOf(FrameworkElement element)
        {
            string name = AutomationProperties.GetName(element);
            if (!string.IsNullOrWhiteSpace(name))
                return name;

            if (AutomationProperties.GetLabeledBy(element) is FrameworkElement label)
                return label is TextBlock t ? t.Text : (label as ContentControl)?.Content?.ToString();

            try
            {
                return UIElementAutomationPeer.CreatePeerForElement(element)?.GetName();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return (element as ContentControl)?.Content as string;
            }
        }

        private static bool TooClose(FrameworkElement element, double min)
        {
            if (VisualTreeHelper.GetParent(element) is not UIElement parent)
                return false;

            Rect Bounds(FrameworkElement e)
            {
                try
                {
                    return e.TransformToAncestor(parent).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                }
                catch (InvalidOperationException)
                {
                    return Rect.Empty;
                }
            }

            // WCAG 2.5.8 spacing: a 24 px square centered on the target must not overlap another target.
            Rect mine = Bounds(element);
            if (mine.IsEmpty)
                return false;

            mine.Inflate(Math.Max(0, min - mine.Width) / 2, Math.Max(0, min - mine.Height) / 2);
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is FrameworkElement sibling && sibling != element && sibling.IsVisible && IsInteractive(sibling)
                    && Bounds(sibling) is { IsEmpty: false } other && mine.IntersectsWith(other))
                    return true;
            }

            return false;
        }

        private static Color BackgroundOf(DependencyObject element)
        {
            for (DependencyObject? node = VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element); node is not null;
                node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
            {
                Brush? brush = node switch
                {
                    Panel p => p.Background,
                    Border b => b.Background,
                    Control c => c.Background,
                    TextBlock t => t.Background,
                    _ => null,
                };
                if (brush is SolidColorBrush solid && solid.Color.A > 0 && solid.Opacity > 0)
                {
                    double alpha = solid.Color.A / 255.0 * solid.Opacity;
                    return alpha >= 1 ? Color.FromRgb(solid.Color.R, solid.Color.G, solid.Color.B) : Blend(solid.Color, solid.Opacity, BackgroundOf(node));
                }
            }

            return Colors.White;
        }

        private static Color Blend(Color color, double opacity, Color under)
        {
            double a = color.A / 255.0 * opacity;
            return Color.FromRgb(
                (byte)Math.Round((color.R * a) + (under.R * (1 - a))),
                (byte)Math.Round((color.G * a) + (under.G * (1 - a))),
                (byte)Math.Round((color.B * a) + (under.B * (1 - a))));
        }

        private static string PathOf(FrameworkElement element)
        {
            List<string> names = [];
            for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
            {
                if (node is FrameworkElement fe && (fe.Parent is null || fe.Name.Length > 0 || node == element || fe is Window))
                    names.Add(fe.Name.Length > 0 ? fe.Name : fe.GetType().Name);
            }

            names.Reverse();
            return string.Join("/", names);
        }
    }
}
