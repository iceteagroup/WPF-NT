// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.ExceptionServices;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace System.Windows.Testing;

/// <summary>
/// WPF NT: runs an application's windows on the headless platform for UI tests, in any test framework: no display, no
/// window manager, the same pixels on every machine. Input goes through the platform window as a desktop delivers it,
/// so hit testing, routed events, commands, focus, bindings and rendering run as for a user.
/// </summary>
/// <remarks>
/// Start it before the application creates any WPF object, on the thread that runs the tests, which is the UI thread
/// from then on. Run the UI tests of an assembly one after the other (xUnit: <c>[assembly:
/// CollectionBehavior(DisableTestParallelization = true)]</c>). An exception a handler throws on the UI thread is thrown
/// again by the call that ran it (<see cref="Click(FrameworkElement)"/>, <see cref="DoEvents"/>...), so the test fails
/// with it.
/// </remarks>
/// <example>
/// <code>
/// using var app = HeadlessApp.Start();
/// var window = app.Show(new MainWindow());
/// app.Type("NameBox", "Linus");
/// app.Click("OkButton");
/// Assert.Equal("Hello, Linus", app.Find&lt;TextBlock&gt;("Status").Text);
/// File.WriteAllBytes("main.png", app.Screenshot(window));
/// </code>
/// </example>
public sealed class HeadlessApp : IDisposable
{
	private static HeadlessApp s_current;

	private readonly List<Window> _shown = new();
	private ExceptionDispatchInfo _exception;
	private bool _disposed;

	private HeadlessApp(HeadlessPlatform platform)
	{
		Platform = platform;
		Application.Current.DispatcherUnhandledException += OnUnhandledException;
	}

	/// <summary>The headless platform: its windows (and their frames), screens and system settings.</summary>
	public HeadlessPlatform Platform { get; }

	/// <summary>
	/// Starts the headless platform (or joins the one in use) and an <see cref="Application"/> that stays until the app is
	/// disposed, unless the process already has one.
	/// </summary>
	/// <exception cref="InvalidOperationException">Another <see cref="HeadlessApp"/> is running, or another platform is in use.</exception>
	public static HeadlessApp Start()
	{
		if (s_current is not null)
		{
			throw new InvalidOperationException("A HeadlessApp is running: dispose it first.");
		}

		HeadlessPlatform platform;
		if (Application.Current is null && Volatile.Read(ref s_platform) is null)
		{
			platform = new HeadlessPlatform();
			PlatformServices.Use(platform);
			s_platform = platform;
		}
		else
		{
			platform = PlatformServices.Current as HeadlessPlatform
				?? throw new InvalidOperationException($"The {PlatformServices.Current.Name} platform is in use: start the HeadlessApp before any WPF object is created.");
		}

		if (Application.Current is null)
		{
			_ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
		}

		return s_current = new HeadlessApp(platform);
	}

	private static HeadlessPlatform s_platform;

	/// <summary>Shows a window (not modal), lays it out and renders it; returns it.</summary>
	public T Show<T>(T window) where T : Window
	{
		ArgumentNullException.ThrowIfNull(window);
		ThrowIfDisposed();
		_shown.Add(window);
		window.Show();
		DoEvents();
		return window;
	}

	/// <summary>The shown windows, the last shown last.</summary>
	public IReadOnlyList<Window> Windows => Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToList();

	/// <summary>
	/// Runs pending work (input, layout, bindings, timers due, rendering) until every change is rendered and presented.
	/// </summary>
	public void DoEvents()
	{
		ThrowIfDisposed();
		var watch = global::System.Diagnostics.Stopwatch.StartNew();
		int stable = 0, lastFrames = -1;
		long presented = -1;
		while (watch.ElapsedMilliseconds < 10000)
		{
			var frame = new DispatcherFrame();
			Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
			Dispatcher.PushFrame(frame);
			bool idle = RenderStatus.IsIdle;
			int frames = Platform.HeadlessWindows.Windows.Sum(w => w.FrameCount);
			stable = idle && frames == lastFrames ? stable + 1 : 0;
			lastFrames = frames;
			presented = presented < 0 ? RenderStatus.PresentedFrames : presented;
			if (stable >= 2 || RenderStatus.PresentedFrames - presented >= 3)
			{
				break;
			}

			Thread.Sleep(idle ? 5 : 1);
		}

		ThrowPending();
	}

	/// <summary>
	/// Runs pending work until <paramref name="condition"/> is true (an async load finished, a timer fired), for at most
	/// <paramref name="timeout"/> (default 5 seconds).
	/// </summary>
	/// <exception cref="TimeoutException">The condition stayed false.</exception>
	public void WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
	{
		ArgumentNullException.ThrowIfNull(condition);
		var watch = global::System.Diagnostics.Stopwatch.StartNew();
		TimeSpan limit = timeout ?? TimeSpan.FromSeconds(5);
		while (!condition())
		{
			if (watch.Elapsed > limit)
			{
				throw new TimeoutException($"The condition was still false after {limit.TotalSeconds:0.#} s.");
			}

			DoEvents();
			Thread.Sleep(5);
		}
	}

	/// <summary>An element of a shown window by its x:Name or AutomationId (the newest window first).</summary>
	/// <exception cref="InvalidOperationException">No shown window has such an element.</exception>
	public FrameworkElement Find(string name) => Find<FrameworkElement>(name);

	/// <summary>An element of type <typeparamref name="T"/> of a shown window by its x:Name or AutomationId.</summary>
	/// <exception cref="InvalidOperationException">No shown window has such an element.</exception>
	public T Find<T>(string name) where T : FrameworkElement
	{
		ArgumentException.ThrowIfNullOrEmpty(name);
		foreach (Window window in Windows.Reverse())
		{
			if (Descendants(window).OfType<T>().FirstOrDefault(e => e.Name == name || AutomationProperties.GetAutomationId(e) == name) is { } found)
			{
				return found;
			}
		}

		throw new InvalidOperationException($"No shown window has a {typeof(T).Name} named '{name}'.");
	}

	/// <summary>Clicks the middle of an element (or the point <paramref name="at"/> of it).</summary>
	public void Click(FrameworkElement element, Point? at = null, PointerButton button = PointerButton.Left)
	{
		(HeadlessWindow window, Point point) = WindowPoint(element, at);
		window.Click(point.X, point.Y, button);
		DoEvents();
	}

	/// <summary>Clicks the middle of an element.</summary>
	public void Click(FrameworkElement element) => Click(element, null);

	/// <summary>Clicks the middle of the element named <paramref name="name"/>.</summary>
	public void Click(string name) => Click(Find(name));

	/// <summary>Double-clicks the middle of an element.</summary>
	public void DoubleClick(FrameworkElement element)
	{
		(HeadlessWindow window, Point point) = WindowPoint(element, null);
		window.DoubleClick(point.X, point.Y);
		DoEvents();
	}

	/// <summary>Focuses an element and types <paramref name="text"/> into it, a key at a time (\n is Enter, \t is Tab).</summary>
	public void Type(FrameworkElement element, string text)
	{
		ArgumentNullException.ThrowIfNull(element);
		ArgumentNullException.ThrowIfNull(text);
		(HeadlessWindow window, _) = WindowPoint(element, null);
		window.Activate();
		element.Focus();
		Keyboard.Focus(element);
		DoEvents();
		foreach (string run in Runs(text))
		{
			switch (run)
			{
				case "\n":
					window.Key(0x0D);
					break;
				case "\t":
					window.Key(0x09);
					break;
				default:
					window.Type(run);
					break;
			}
		}

		DoEvents();
	}

	/// <summary>Focuses the element named <paramref name="name"/> and types <paramref name="text"/> into it.</summary>
	public void Type(string name, string text) => Type(Find(name), text);

	/// <summary>
	/// Presses keys on the focused element of the active window: "Enter", "Escape", "Ctrl+S", "Alt+F4", "Shift+Tab" (the
	/// names of <see cref="Key"/>, modifiers joined by '+').
	/// </summary>
	public void Press(string keys)
	{
		ArgumentException.ThrowIfNullOrEmpty(keys);
		ThrowIfDisposed();
		KeyModifiers modifiers = KeyModifiers.None;
		Key key = System.Windows.Input.Key.None;
		foreach (string part in keys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			switch (part.ToLowerInvariant())
			{
				case "ctrl" or "control":
					modifiers |= KeyModifiers.Control;
					break;
				case "shift":
					modifiers |= KeyModifiers.Shift;
					break;
				case "alt":
					modifiers |= KeyModifiers.Alt;
					break;
				default:
					string name = part.ToLowerInvariant() switch { "esc" => "Escape", "del" => "Delete", "backspace" => "Back", _ => part };
					key = name.Length == 1 && char.IsAsciiDigit(name[0]) ? System.Windows.Input.Key.D0 + (name[0] - '0')
						: Enum.TryParse(name, ignoreCase: true, out Key parsed) ? parsed
						: throw new ArgumentException($"Unknown key '{part}' (the names of System.Windows.Input.Key: Enter, Tab, F4, A...).", nameof(keys));
					break;
			}
		}

		if (key == System.Windows.Input.Key.None)
		{
			throw new ArgumentException($"No key in '{keys}'.", nameof(keys));
		}

		Window active = Windows.LastOrDefault(w => w.IsActive) ?? Windows.LastOrDefault() ?? throw new InvalidOperationException("No window is shown.");
		HeadlessWindow window = PlatformWindowOf(active);
		window.Key(KeyInterop.VirtualKeyFromKey(key), modifiers);
		DoEvents();
	}

	/// <summary>The last frame a window presented, as a PNG file's bytes.</summary>
	public byte[] Screenshot(Window window)
	{
		ArgumentNullException.ThrowIfNull(window);
		DoEvents();
		(byte[] pixels, int width, int height) = PlatformWindowOf(window).GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");
		var bitmap = Media.Imaging.BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
		var encoder = new Media.Imaging.PngBitmapEncoder();
		encoder.Frames.Add(Media.Imaging.BitmapFrame.Create(bitmap));
		using var stream = new IO.MemoryStream();
		encoder.Save(stream);
		return stream.ToArray();
	}

	/// <summary>Closes the windows the app showed and ends it (the <see cref="Application"/> stays for the next one).</summary>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		foreach (Window window in _shown)
		{
			window.Close();
		}

		_shown.Clear();
		DoEvents();
		_disposed = true;
		if (Application.Current is { } application)
		{
			application.DispatcherUnhandledException -= OnUnhandledException;
		}

		s_current = null;
	}

	private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		_exception ??= ExceptionDispatchInfo.Capture(e.Exception);
		e.Handled = true;
	}

	private void ThrowPending()
	{
		if (_exception is { } pending)
		{
			_exception = null;
			pending.Throw();
		}
	}

	private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

	private (HeadlessWindow Window, Point Point) WindowPoint(FrameworkElement element, Point? at)
	{
		ArgumentNullException.ThrowIfNull(element);
		ThrowIfDisposed();
		if (!element.IsVisible || PresentationSource.FromVisual(element)?.RootVisual is not Visual root)
		{
			throw new InvalidOperationException($"{element.GetType().Name} '{element.Name}' is not shown.");
		}

		Point local = at ?? new Point(element.ActualWidth / 2, element.ActualHeight / 2);
		Point point = element.TransformToAncestor(root).Transform(local);
		Window window = root as Window ?? Window.GetWindow(element) ?? throw new InvalidOperationException("The element is in a popup: click it through its window.");
		return (PlatformWindowOf(window), point);
	}

	private HeadlessWindow PlatformWindowOf(Window window)
	{
		IntPtr handle = new WindowInteropHelper(window).Handle;
		return Platform.HeadlessWindows.Windows.FirstOrDefault(w => w.Handle == handle)
			?? throw new InvalidOperationException("The window is not shown on the headless platform.");
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
	{
		var seen = new HashSet<DependencyObject>();
		var stack = new Stack<DependencyObject>();
		stack.Push(root);
		while (stack.Count > 0)
		{
			DependencyObject node = stack.Pop();
			if (!seen.Add(node))
			{
				continue;
			}

			yield return node;
			if (node is Visual or System.Windows.Media.Media3D.Visual3D)
			{
				for (int i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--)
				{
					stack.Push(VisualTreeHelper.GetChild(node, i));
				}
			}

			foreach (object child in LogicalTreeHelper.GetChildren(node))
			{
				if (child is DependencyObject d)
				{
					stack.Push(d);
				}
			}
		}
	}

	private static IEnumerable<string> Runs(string text)
	{
		int start = 0;
		for (int i = 0; i < text.Length; i++)
		{
			if (text[i] is '\n' or '\t' or '\r')
			{
				if (i > start)
				{
					yield return text[start..i];
				}

				if (text[i] != '\r')
				{
					yield return text[i].ToString();
				}

				start = i + 1;
			}
		}

		if (start < text.Length)
		{
			yield return text[start..];
		}
	}
}
