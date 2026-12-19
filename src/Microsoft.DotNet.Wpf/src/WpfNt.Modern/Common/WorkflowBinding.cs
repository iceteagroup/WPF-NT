// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;

namespace System.Windows.Controls.Modern;

/// <summary>
/// List binding of the workflow controls (Timeline, ActionCardList): resolves a DataSource/DataMember pair to a list,
/// like WinForms' ListBindingHelper (IList, IListSource such as a DataTable, a member of an object or a typed list).
/// </summary>
internal static class WorkflowBinding
{
    /// <summary>Resolves <paramref name="source"/> and <paramref name="member"/> to a list (null for a null source).</summary>
    /// <exception cref="ArgumentException">They do not resolve to a list.</exception>
    internal static IList ResolveList(object source, string member)
    {
        if (source is null)
        {
            return null;
        }

        object list = source is IListSource listSource ? listSource.GetList() : source;
        if (!string.IsNullOrEmpty(member))
        {
            object value = null;
            if (list is ITypedList typed && typed.GetItemProperties(null).Find(member, true) is { } itemProperty && list is IList { Count: > 0 } items)
            {
                value = itemProperty.GetValue(items[0]);
            }
            else if (System.Windows.Controls.Modern.DataMembers.Of(source).Find(member, true) is { } property)
            {
                value = property.GetValue(source);
            }
            else
            {
                throw new ArgumentException("DataMember not found: " + member, nameof(member));
            }

            list = value is IListSource inner ? inner.GetList() : value;
        }

        return list switch
        {
            IList l => l,
            string => throw new ArgumentException("DataSource and DataMember must resolve to an IList.", nameof(source)),
            IEnumerable e => new ArrayList(e.Cast<object>().ToArray()),
            _ => throw new ArgumentException("DataSource and DataMember must resolve to an IList.", nameof(source)),
        };
    }
}
