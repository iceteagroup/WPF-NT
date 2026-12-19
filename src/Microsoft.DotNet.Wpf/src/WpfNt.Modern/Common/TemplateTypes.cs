// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The UserControl types of the template properties (<c>KanbanBoard.CardTemplate</c>, <c>OrgChart.NodeTemplate</c>):
/// validated and instantiated by type. The properties are annotated so that the trimmer keeps the public parameterless
/// constructor of a type assigned in code (<c>typeof(MyCard)</c>); a type named in XAML is an application type, kept
/// by the rooting of eng/WPF-NT/WpfNt.Trimming.targets.
/// </summary>
internal static class TemplateTypes
{
    private const string Justification =
        "Template types are application UserControls: assigned in code to the annotated template properties (the trimmer keeps "
        + "their constructor) or named in XAML (application types, rooted with all members by eng/WPF-NT/WpfNt.Trimming.targets).";

    /// <summary>The template type as the property stores it, with the annotation its setter guarantees.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2068:ReturnValueMismatch", Justification = Justification)]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    internal static Type Annotated(object value) => (Type)value;

    /// <summary>Whether a type is a concrete, non-generic UserControl with a public parameterless constructor.</summary>
    internal static bool IsValid(object value)
    {
        if (value is not Type type)
        {
            return value is null;
        }

        Type annotated = Annotated(type);
        return typeof(UserControl).IsAssignableFrom(annotated) && !annotated.IsAbstract && !annotated.ContainsGenericParameters && annotated.GetConstructor(Type.EmptyTypes) != null;
    }

    /// <summary>Creates an instance of a template type.</summary>
    internal static FrameworkElement Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type type) => (FrameworkElement)Activator.CreateInstance(type);
}
