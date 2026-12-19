// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using WpfNt.Platform;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// How WPF NT picks its platform backend (PlatformServices.Select): short names in any case and WinForms-NT's aliases,
/// specific messages for a requested backend that is missing or cannot start, failing over only when a backend cannot
/// run here, and the headless platform only without a display.
/// </summary>
public sealed class PlatformSelectionTests : ModernTest
{
    private const string Source = "WPFNT_PLATFORM";

    private static Exception Fails(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new InvalidOperationException("no exception");
    }

    // A backend that cannot run here throws from its constructor; Activator wraps it as reflection does.
    private static Func<string, IPlatform?> Backends(Dictionary<string, Func<IPlatform?>> known) =>
        name => known.TryGetValue(name, out Func<IPlatform?>? make) ? make() : null;

    private static Func<IPlatform?> CannotRun(string reason) => () => throw new TargetInvocationException(new PlatformNotSupportedException(reason));

    [Test]
    public void ShortNames_AnyCase_AndWinFormsAliases()
    {
        Equal("X11", PlatformServices.CanonicalName("x11"));
        Equal("Windows", PlatformServices.CanonicalName("WIN32"));
        Equal("Windows", PlatformServices.CanonicalName("windows"));
        Equal("MacOS", PlatformServices.CanonicalName("mac"));
        Equal("Sdl", PlatformServices.CanonicalName("SDL3"));
        Equal("Wayland", PlatformServices.CanonicalName("wayland"));
        Equal("Headless", PlatformServices.CanonicalName("headless"));
        Equal("Browser", PlatformServices.CanonicalName("wasm"));
        // The remote backend (docs/REMOTE.md) only when asked for: never a candidate of its own.
        Equal("Remote", PlatformServices.CanonicalName("remote"));
        True(!PlatformServices.DefaultCandidates().Contains("Remote"), "the remote backend is never a default");
        Equal("MyCo.Platform.Foo, MyCo.Platform.Foo", PlatformServices.CanonicalName(" MyCo.Platform.Foo, MyCo.Platform.Foo "));

        var made = new List<string>();
        IPlatform platform = PlatformServices.Select("x11", Source, [], true, name =>
        {
            made.Add(name);
            return new HeadlessPlatform();
        });
        Equal("X11", made.Single());
        True(platform is HeadlessPlatform, "the factory's platform");
    }

    [Test]
    public void Requested_MissingOrFailing_SaysWhy()
    {
        Exception missing = Fails(() => PlatformServices.Select("x11", Source, [], true, _ => null));
        True(missing is InvalidOperationException && missing.Message.Contains("WPFNT_PLATFORM=x11, but WpfNt.Platform.X11.dll is not next to the application", StringComparison.Ordinal), missing.Message);

        Exception failing = Fails(() => PlatformServices.Select("Wayland", Source, [], true, Backends(new() { ["Wayland"] = CannotRun("no compositor") })));
        True(failing is InvalidOperationException && failing.Message.Contains("the Wayland platform cannot start here: no compositor", StringComparison.Ordinal), failing.Message);

        Exception type = Fails(() => PlatformServices.Select("MyCo.Foo, MyCo", Source, [], true, _ => null));
        True(type.Message.Contains("that type cannot be loaded", StringComparison.Ordinal), type.Message);
    }

    [Test]
    public void Candidates_FailOverOnlyWhenTheyCannotRunHere()
    {
        var sdl = new HeadlessPlatform();
        IPlatform chosen = PlatformServices.Select(null, Source, ["Wayland", "X11", "Sdl"], true,
            Backends(new() { ["Wayland"] = CannotRun("no compositor"), ["X11"] = CannotRun("no XWayland"), ["Sdl"] = () => sdl }));
        True(ReferenceEquals(sdl, chosen), "the first backend that starts");

        // Any other exception is a bug in the backend: it propagates instead of being skipped.
        Exception bug = Fails(() => PlatformServices.Select(null, Source, ["X11", "Sdl"], true,
            Backends(new() { ["X11"] = () => throw new TargetInvocationException(new NullReferenceException("bug")), ["Sdl"] = () => sdl })));
        True(bug is TargetInvocationException { InnerException: NullReferenceException }, bug.GetType().Name);
    }

    [Test]
    public void Headless_OnlyWithoutADisplay()
    {
        var backends = Backends(new() { ["X11"] = CannotRun("cannot open the X display ':0'") });

        // A display, and no backend can start: an error naming what was tried, not an invisible application.
        Exception none = Fails(() => PlatformServices.Select(null, Source, ["X11", "Sdl"], true, backends));
        True(none is InvalidOperationException, none.GetType().Name);
        True(none.Message.Contains("X11: cannot open the X display ':0'", StringComparison.Ordinal), none.Message);
        True(none.Message.Contains("Sdl: WpfNt.Platform.Sdl.dll is not next to the application", StringComparison.Ordinal), none.Message);
        True(none.Message.Contains("WPFNT_PLATFORM=Headless", StringComparison.Ordinal), none.Message);

        // No display (CI, SSH, a service): headless.
        True(PlatformServices.Select(null, Source, ["X11", "Sdl"], false, backends) is HeadlessPlatform, "no display: headless");
        True(PlatformServices.Select(null, Source, [], false, backends) is HeadlessPlatform, "no candidates: headless");

        // Asked for.
        True(PlatformServices.Select("Headless", Source, ["X11"], true, name => name == "Headless" ? new HeadlessPlatform() : null) is HeadlessPlatform, "requested");
    }
}
