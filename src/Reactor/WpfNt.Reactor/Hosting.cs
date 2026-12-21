// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Threading;
using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>A window whose content is a tree of nodes.</summary>
public class ReactorWindow : Window
{
    /// <summary>Creates the window and shows <paramref name="content"/> in it.</summary>
    public ReactorWindow(VisualNode content)
    {
        Root = ReactorHosting.CreateRoot(Dispatcher, native => Content = native);
        Root.Render(content);
    }

    /// <summary>The root the content is rendered in.</summary>
    public ReactorRoot Root { get; }

    protected override void OnClosed(EventArgs e)
    {
        Root.Unmount();
        base.OnClosed(e);
    }
}

/// <summary>An element that shows a tree of nodes inside ordinary WPF content (a XAML window, a user control), so an
/// application can adopt NT Reactor one view at a time.</summary>
public class ReactorHost : ContentControl
{
    private ReactorRoot? _root;
    private VisualNode? _node;

    /// <summary>The node shown. Setting it renders it, reconciled with the previous one.</summary>
    public VisualNode? Node
    {
        get => _node;
        set
        {
            _node = value;
            _root ??= ReactorHosting.CreateRoot(Dispatcher, native => Content = native);
            _root.Render(value);
        }
    }

    /// <summary>The root the node is rendered in, once <see cref="Node"/> is set.</summary>
    public ReactorRoot? Root => _root;
}

/// <summary>Starting an application whose main window is a component.</summary>
public static class ReactorApp
{
    /// <summary>
    /// Runs an application whose main window shows <typeparamref name="TComponent"/>. Call it from <c>Main</c> (marked
    /// <c>[STAThread]</c>); the script, screenshot and MCP options every WPF NT application takes work as usual.
    /// </summary>
    public static int Run<TComponent>(string title, double width = 800, double height = 600, Action<Window>? configure = null)
        where TComponent : VisualNode, new()
    {
        var app = Application.Current ?? new Application();
        var window = new ReactorWindow(new TComponent()) { Title = title, Width = width, Height = height };
        configure?.Invoke(window);
        return app.Run(window);
    }
}

internal static class ReactorHosting
{
    public static ReactorRoot CreateRoot(Dispatcher dispatcher, Action<object?> setNative) =>
        new(action => dispatcher.BeginInvoke(DispatcherPriority.Normal, action), setNative);
}
