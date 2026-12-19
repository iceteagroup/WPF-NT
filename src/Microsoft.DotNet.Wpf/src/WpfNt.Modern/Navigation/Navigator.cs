// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Navigation;

namespace System.Windows.Controls.Modern;

/// <summary>Navigation by route or view type, with data in and results out (<see cref="Navigator"/>).</summary>
public interface INavigator
{
    /// <summary>Navigates to a registered route (or a view type's full name) with optional data.</summary>
    Task NavigateAsync(string route, object data = null);

    /// <summary>Navigates to a view type with optional data.</summary>
    Task NavigateAsync(Type viewType, object data = null);

    /// <summary>Goes back; <paramref name="result"/> completes the <see cref="NavigateForResultAsync{T}"/> that opened the current view.</summary>
    Task NavigateBackAsync(object result = null);

    /// <summary>Navigates to a route and completes with the result the view passes to <see cref="NavigateBackAsync"/> (default when it goes back without one).</summary>
    Task<T> NavigateForResultAsync<T>(string route, object data = null);

    /// <summary>Shows a route's view in a modal window and completes with the result it passes to <see cref="NavigateBackAsync"/>.</summary>
    Task<T> ShowDialogAsync<T>(string route, object data = null);
}

/// <summary>A view model (or view) told about navigation: the data it was opened with.</summary>
public interface INavigationAware
{
    /// <summary>Called after the view was navigated to, with the navigation's data (null without).</summary>
    void OnNavigatedTo(object data);
}

/// <summary>
/// A navigation service over a <see cref="Frame"/> (a <see cref="NavigationShell"/>'s current section by default):
/// routes (a name to a view type and an optional view model type), data passed to <see cref="INavigationAware"/>
/// views and view models, results returned by <see cref="INavigator.NavigateBackAsync"/>, modal dialogs.
/// </summary>
/// <remarks>
/// <para>
/// Views and view models are created with <see cref="ServiceProvider"/> when it is set (an application's dependency
/// injection container: register the <see cref="Navigator"/> there as a singleton, and the views and view models), else
/// with their parameterless constructors. A view model becomes the view's <see cref="FrameworkElement.DataContext"/>.
/// </para>
/// <code language="csharp"><![CDATA[
/// var navigator = new Navigator(shell);
/// navigator.Register("orders", typeof(OrdersPage), typeof(OrdersViewModel));
/// navigator.Register("order", typeof(OrderPage), typeof(OrderViewModel));
/// await navigator.NavigateAsync("orders");
/// bool saved = await navigator.NavigateForResultAsync<bool>("order", orderId);   // OrderViewModel: await navigator.NavigateBackAsync(true)
/// ]]></code>
/// </remarks>
public class Navigator : INavigator
{
    private readonly Func<Frame> _frame;
    private readonly Dictionary<string, (Type View, Type ViewModel)> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<(object View, Action<object> Complete)> _pending = new();
    private readonly Stack<(Window Window, Action<object> Complete)> _dialogs = new();

    /// <summary>Initializes a navigator over a frame.</summary>
    public Navigator(Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _frame = () => frame;
    }

    /// <summary>Initializes a navigator over a shell's current section (its frame changes with the selection).</summary>
    public Navigator(NavigationShell shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _frame = () => shell.CurrentFrame ?? throw new InvalidOperationException("The shell's selected item has no section frame (PageType or Source).");
    }

    /// <summary>Gets or sets the service provider that creates views and view models (null: their parameterless constructors). Also used by <see cref="NavigationShellItem.PageType"/>.</summary>
    public static IServiceProvider ServiceProvider { get; set; }

    /// <summary>Registers a route: a name for a view type and an optional view model type.</summary>
    public Navigator Register(string route, Type viewType, Type viewModelType = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(route);
        ArgumentNullException.ThrowIfNull(viewType);
        _routes[route] = (viewType, viewModelType);
        return this;
    }

    /// <inheritdoc />
    public Task NavigateAsync(string route, object data = null)
    {
        (Type view, Type viewModel) = Resolve(route);
        Navigate(view, viewModel, data);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task NavigateAsync(Type viewType, object data = null)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        Navigate(viewType, null, data);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task NavigateBackAsync(object result = null)
    {
        // A dialog's view: close its window with the result.
        if (_dialogs.Count > 0)
        {
            (Window window, Action<object> complete) = _dialogs.Pop();
            complete(result);
            window.Close();
            return Task.CompletedTask;
        }

        Frame frame = _frame();
        if (_pending.Count > 0 && ReferenceEquals(_pending.Peek().View, frame.Content))
        {
            _pending.Pop().Complete(result);
        }

        if (frame.CanGoBack)
        {
            frame.GoBack();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<T> NavigateForResultAsync<T>(string route, object data = null)
    {
        (Type viewType, Type viewModel) = Resolve(route);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        object view = Navigate(viewType, viewModel, data);
        _pending.Push((view, r => completion.TrySetResult(r is T t ? t : default)));

        // Going back from the view without a result (the back button) completes it with the default.
        Frame frame = _frame();
        void OnNavigating(object sender, NavigatingCancelEventArgs e)
        {
            if (e.NavigationMode == NavigationMode.Back && ReferenceEquals(frame.Content, view))
            {
                frame.Navigating -= OnNavigating;
                if (_pending.Count > 0 && ReferenceEquals(_pending.Peek().View, view))
                {
                    _pending.Pop();
                }

                completion.TrySetResult(default);
            }
        }

        frame.Navigating += OnNavigating;
        return completion.Task;
    }

    /// <inheritdoc />
    public async Task<T> ShowDialogAsync<T>(string route, object data = null)
    {
        (Type viewType, Type viewModelType) = Resolve(route);
        object view = CreateView(viewType);
        object viewModel = viewModelType is null ? null : CreateView(viewModelType);
        var window = view as Window ?? new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        if (viewModel is not null && view is FrameworkElement element)
        {
            element.DataContext = viewModel;
        }

        window.Owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
        object result = null;
        bool completed = false;
        _dialogs.Push((window, r =>
        {
            result = r;
            completed = true;
        }));
        Notify(view, viewModel, data);
        await window.ShowDialogAsync();
        if (!completed && _dialogs.Count > 0 && _dialogs.Peek().Window == window)
        {
            _dialogs.Pop();
        }

        return result is T t ? t : default;
    }

    /// <summary>Creates a view (or view model) with <see cref="ServiceProvider"/>, else its parameterless constructor.</summary>
    public static object CreateView(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return ServiceProvider?.GetService(type) ?? Activator.CreateInstance(type);
    }

    private (Type View, Type ViewModel) Resolve(string route)
    {
        ArgumentException.ThrowIfNullOrEmpty(route);
        if (_routes.TryGetValue(route, out var target))
        {
            return target;
        }

        Type byName = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(route, false)).FirstOrDefault(t => t is not null);
        return byName is not null ? (byName, null) : throw new ArgumentException($"No route '{route}' (Navigator.Register).", nameof(route));
    }

    private object Navigate(Type viewType, Type viewModelType, object data)
    {
        object view = CreateView(viewType);
        object viewModel = viewModelType is null ? null : CreateView(viewModelType);
        if (viewModel is not null && view is FrameworkElement element)
        {
            element.DataContext = viewModel;
        }

        Frame frame = _frame();
        frame.Navigate(view);
        Notify(view, viewModel, data);
        return view;
    }

    private static void Notify(object view, object viewModel, object data)
    {
        (view as INavigationAware)?.OnNavigatedTo(data);
        (viewModel as INavigationAware)?.OnNavigatedTo(data);
    }
}
