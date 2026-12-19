// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.CodeAnalysis;

namespace WpfNt.Import.Analyzers;

/// <summary>The diagnostics: differences between WPF and WinUI or selector-style XAML frameworks that a build does not report.</summary>
public static class Rules
{
    private const string Category = "WpfNt.Migration";
    private const string Help = "https://wpf-nt.org/docs/MIGRATION.md#analyzers";

    /// <summary>WPFNT1001: a TextBox's Text binding updates its source when the focus leaves.</summary>
    public static readonly DiagnosticDescriptor TextBindingTrigger = Rule("WPFNT1001", "TextBox.Text binding updates on focus loss",
        "The TextBox's Text binding updates its source when the focus leaves (WPF's default); set UpdateSourceTrigger=PropertyChanged to update on every change");

    /// <summary>WPFNT1002: a Slider without Maximum ranges 0 to 10.</summary>
    public static readonly DiagnosticDescriptor SliderMaximum = Rule("WPFNT1002", "Slider without Maximum",
        "The Slider has no Maximum: WPF's default range is 0 to 10 (100 in WinUI and other XAML frameworks); set Maximum");

    /// <summary>WPFNT1003: StringFormat on a binding whose target is not a string is ignored.</summary>
    public static readonly DiagnosticDescriptor ContentStringFormat = Rule("WPFNT1003", "StringFormat on a Content binding",
        "StringFormat is ignored on {0} (its type is object, not string): use {0}StringFormat on the element instead");

    /// <summary>WPFNT1004: an ElementName binding in a menu, tooltip or popup does not resolve.</summary>
    public static readonly DiagnosticDescriptor PopupElementName = Rule("WPFNT1004", "ElementName binding in a popup",
        "ElementName={0} inside a {1} does not resolve (menus, tooltips and popups are not in the window's name scope): bind through a BindingProxy resource (m:BindingProxy)");

    /// <summary>WPFNT1005: a list with a WrapPanel scrolls horizontally, so its items do not wrap.</summary>
    public static readonly DiagnosticDescriptor WrapPanelScroll = Rule("WPFNT1005", "Wrapping list scrolls horizontally",
        "The {0} lays out its items in a WrapPanel but scrolls horizontally, so they do not wrap: set ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\"");

    /// <summary>WPFNT1006: PasswordBox.Password cannot be bound.</summary>
    public static readonly DiagnosticDescriptor PasswordBinding = Rule("WPFNT1006", "PasswordBox.Password bound",
        "PasswordBox.Password is not a dependency property in WPF and cannot be bound: handle PasswordChanged, or pass the PasswordBox to the view model", DiagnosticSeverity.Error);

    /// <summary>WPFNT1007: an icon Path with a size does not scale its data.</summary>
    public static readonly DiagnosticDescriptor PathStretch = Rule("WPFNT1007", "Sized Path without Stretch",
        "The Path has a Width or Height but no Stretch: WPF draws its data at its own size (Stretch=\"None\"); set Stretch=\"Uniform\" to scale it to the icon");

    /// <summary>WPFNT2001: a TextBox.Text binding in code updates on focus loss.</summary>
    public static readonly DiagnosticDescriptor CodeTextBindingTrigger = Rule("WPFNT2001", "TextBox.Text binding in code updates on focus loss",
        "The binding of TextBox.TextProperty updates its source when the focus leaves (WPF's default); set UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged");

    /// <summary>WPFNT2002: a Slider created in code without Maximum.</summary>
    public static readonly DiagnosticDescriptor CodeSliderMaximum = Rule("WPFNT2002", "Slider created without Maximum",
        "The Slider is created without Maximum: WPF's default range is 0 to 10; set Maximum");

    /// <summary>WPFNT2003: StringFormat on a binding of ContentProperty in code.</summary>
    public static readonly DiagnosticDescriptor CodeContentStringFormat = Rule("WPFNT2003", "StringFormat on a Content binding in code",
        "StringFormat is ignored on ContentProperty (its type is object): set ContentStringFormat on the element instead");

    private static DiagnosticDescriptor Rule(string id, string title, string message, DiagnosticSeverity severity = DiagnosticSeverity.Warning) =>
        new(id, title, message, Category, severity, isEnabledByDefault: true, helpLinkUri: Help);
}
