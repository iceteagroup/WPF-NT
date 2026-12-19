// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Reads the members of data items by name: the Wisej <c>DataSource</c> and <c>*Member</c> properties of the modern
/// controls (records of a KanbanBoard, tasks of a GanttView, grid cell members, chart points...). Like WPF data
/// binding (PropertyPath), the lookup goes through <see cref="TypeDescriptor"/>, so custom type descriptors
/// (<c>DataRowView</c>, <see cref="ICustomTypeDescriptor"/>) work too. This is the one place of WpfNt.Modern that
/// reflects over application types; trimming and NativeAOT keep what it needs as described in <see cref="Justification"/>.
/// </summary>
internal static class DataMembers
{
    /// <summary>Why reading data members by name is safe in trimmed and ahead-of-time compiled WPF NT applications.</summary>
    internal const string Justification =
        "Data members are read by name from the application's data items, as WPF data binding reads them. "
        + "eng/WPF-NT/WpfNt.Trimming.targets roots the application assembly (and the WPF NT assemblies) with all members, "
        + "so their item types keep their properties; items from other trimmed assemblies need the same rooting as WPF bindings to them.";

    /// <summary>The properties of a data item (its type descriptor's: custom descriptors included).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode", Justification = Justification)]
    internal static PropertyDescriptorCollection Of(object item) => TypeDescriptor.GetProperties(item);

    /// <summary>The properties of a data item type (cached lookups of plain CLR items).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode", Justification = Justification)]
    [UnconditionalSuppressMessage("Trimming", "IL2067:UnrecognizedReflectionPattern", Justification = Justification)]
    internal static PropertyDescriptorCollection OfType(Type type) => TypeDescriptor.GetProperties(type);

    /// <summary>Whether the CLR property <paramref name="name"/> of the item's class is an indexer (skipped as a data member).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075:UnrecognizedReflectionPattern", Justification = Justification)]
    internal static bool IsIndexer(object item, string name) => item.GetType().GetProperty(name)?.GetIndexParameters().Length > 0;
}
