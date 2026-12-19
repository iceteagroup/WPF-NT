// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection.Metadata;
using System.Windows.Controls.Markup;
using System.Windows.Media;

[assembly: MetadataUpdateHandler(typeof(MarkupHotReload))]

namespace System.Windows.Controls.Markup;

/// <summary>
/// WPF NT: a window or user control whose content is written in fluent markup in <see cref="Build"/>, which hot reload
/// (<c>dotnet watch</c>, Visual Studio's and Rider's Hot Reload) calls again after a code change, so the change shows
/// without restarting the application.
/// </summary>
/// <example>
/// <code>
/// sealed class MainWindow : Window, IMarkupView
/// {
///     public MainWindow() =&gt; Build();
///
///     public void Build() =&gt; this.DataContext(_customer).Content(
///         new TextBox().Bind((Customer c) =&gt; c.Name));
/// }
/// </code>
/// </example>
public interface IMarkupView
{
    /// <summary>Creates the content: the elements, their bindings and handlers.</summary>
    void Build();
}

/// <summary>
/// WPF NT: hot reload of the views written in fluent markup. After a code change is applied to the running application,
/// every shown <see cref="IMarkupView"/> is rebuilt: its content is cleared and <see cref="IMarkupView.Build"/> runs again
/// on the UI thread, so a change to the layout, a style or a handler shows at once. The data (the view model) stays:
/// bindings connect to it again.
/// </summary>
public static class MarkupHotReload
{
    /// <summary>Whether hot reload can apply code changes to this process (a debug build run by a tool that supports it).</summary>
    public static bool IsSupported => MetadataUpdater.IsSupported;

    /// <summary>
    /// Raised on the UI thread after a code change was applied and the views were rebuilt; the changed types, or null when
    /// the runtime does not say.
    /// </summary>
    public static event Action<Type[]> Updated;

    /// <summary>Rebuilds a view now: clears its content and runs <see cref="IMarkupView.Build"/> again.</summary>
    public static void Rebuild(FrameworkElement view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view is not IMarkupView markup)
        {
            throw new ArgumentException($"{view.GetType().Name} is not an IMarkupView.", nameof(view));
        }

        switch (view)
        {
            case ContentControl content:
                content.Content = null;
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
            case Panel panel:
                panel.Children.Clear();
                break;
        }

        markup.Build();
        view.InvalidateMeasure();
    }

    /// <summary>The shown views to rebuild: the outermost <see cref="IMarkupView"/> of each branch of the open windows.</summary>
    internal static List<FrameworkElement> ShownViews()
    {
        var views = new List<FrameworkElement>();
        if (Application.Current is not { } application)
        {
            return views;
        }

        foreach (Window window in application.Windows.Cast<Window>().ToArray())
        {
            Collect(window, views);
        }

        return views;

        static void Collect(DependencyObject node, List<FrameworkElement> views)
        {
            if (node is IMarkupView and FrameworkElement view)
            {
                views.Add(view);
                return;
            }

            if (node is Visual or Media.Media3D.Visual3D)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                {
                    Collect(VisualTreeHelper.GetChild(node, i), views);
                }
            }
        }
    }

    /// <summary>Called by the runtime before <see cref="UpdateApplication"/>: nothing is cached.</summary>
    internal static void ClearCache(Type[] types)
    {
    }

    /// <summary>Called by the runtime after a code change was applied (on a thread of its own).</summary>
    internal static void UpdateApplication(Type[] types)
    {
        if (Application.Current?.Dispatcher is not { } dispatcher)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            Apply(types);
        }
        else
        {
            dispatcher.BeginInvoke(() => Apply(types));
        }
    }

    internal static void Apply(Type[] types)
    {
        foreach (FrameworkElement view in ShownViews())
        {
            try
            {
                Rebuild(view);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A half-typed change must not end the application: the next change rebuilds again.
                Console.Error.WriteLine($"Hot reload: rebuilding {view.GetType().Name} failed: {e.Message}");
            }
        }

        Updated?.Invoke(types);
    }
}
