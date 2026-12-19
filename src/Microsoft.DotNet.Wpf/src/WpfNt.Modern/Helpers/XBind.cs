// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Data;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The timing of WinUI's <c>x:Bind</c> for bindings converted to <c>{Binding Path, ElementName=root}</c>: x:Bind reads
/// its bindings when the page loads, after its constructor set the properties they read (properties that need not
/// notify changes); a WPF binding reads them when it is created, in <c>InitializeComponent</c>.
/// <c>XBind.Initialize(this)</c> after <c>InitializeComponent()</c> reads them again when the element loads.
/// </summary>
/// <remarks>
/// Only the bindings whose <see cref="Binding.ElementName"/> is the root's name are read again, in the root's logical
/// tree (the elements of its content and of its items' containers that are realized); bindings in data templates are
/// relative to their item and not affected. wpf-nt-import writes the call in converted code-behind
/// (docs/MIGRATION.md, "From WinUI 3").
/// </remarks>
public static class XBind
{
    /// <summary>Reads the root's x:Bind bindings again when it loads (the first time).</summary>
    public static void Initialize(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.IsLoaded)
        {
            Refresh(root);
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            root.Loaded -= OnLoaded;
            Refresh(root);
        }

        root.Loaded += OnLoaded;
    }

    /// <summary>Reads the bindings to the root (by its name) of the root's logical tree again.</summary>
    public static void Refresh(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrEmpty(root.Name))
        {
            return;
        }

        Refresh(root, root.Name, 0);
    }

    private static void Refresh(DependencyObject element, string name, int depth)
    {
        if (depth > 256)
        {
            return;
        }

        LocalValueEnumerator values = element.GetLocalValueEnumerator();
        var expressions = new List<BindingExpression>();
        while (values.MoveNext())
        {
            if (values.Current.Value is BindingExpression expression && expression.ParentBinding.ElementName == name)
            {
                expressions.Add(expression);
            }
        }

        foreach (BindingExpression expression in expressions)
        {
            expression.UpdateTarget();
        }

        foreach (object child in LogicalTreeHelper.GetChildren(element))
        {
            if (child is DependencyObject d)
            {
                Refresh(d, name, depth + 1);
            }
        }
    }
}
