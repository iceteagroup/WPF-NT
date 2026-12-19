// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using WpfNt.Platform.Diagnostics;

namespace MS.Internal.WpfNt
{
    /// <summary>
    /// Work WPF NT starts when an application starts (the <c>Application</c> constructor, or the first window of an
    /// application without one), so that it is done, on other cores, by the time the first window needs it
    /// (docs/PERFORMANCE.md, "Startup"):
    /// <list type="bullet">
    /// <item>A startup JIT profile (.NET's multicore JIT, <see cref="ProfileOptimization"/>): the methods compiled during a
    /// start are recorded in a file, and the next start compiles them on a background thread before the UI thread
    /// calls them. One file per application folder, in the user's cache folder (<c>~/.cache/wpf-nt/startup</c>,
    /// <c>%LOCALAPPDATA%\WpfNt\Startup</c>, <c>~/Library/Caches/WpfNt/Startup</c>); the runtime ignores the
    /// recording for assemblies that changed since. <c>WPFNT_STARTUP_PROFILE=0</c> or the AppContext switch
    /// <c>WpfNt.DisableStartupProfile</c> turns it off (an application that calls <see cref="ProfileOptimization"/>
    /// itself should), <c>WPFNT_STARTUP_PROFILE=&lt;folder&gt;</c> puts the files elsewhere.</item>
    /// <item>The Unicode classification tables the text stack reads for the first text formatted, and the index of the
    /// installed fonts, built on the thread pool (<c>WPFNT_STARTUP_PREFETCH=0</c> builds them where they are first
    /// needed, as before). The font index comes from the persistent cache when it is valid
    /// (<see cref="MS.Internal.WpfNt.Text.FontIndexCache"/>, <c>WPFNT_FONT_CACHE=0</c> turns it off).</item>
    /// </list>
    /// None of it changes what is computed: only where and when.
    /// </summary>
    internal static class StartupWarmup
    {
        private static int s_started;

        /// <summary>Starts the work, once per process.</summary>
        internal static void Start()
        {
            if (Interlocked.Exchange(ref s_started, 1) != 0)
            {
                return;
            }

            StartJitProfile();
            if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS() && !OperatingSystem.IsTvOS())
            {
                // System.Drawing (SDM) uses WPF NT's cached font index rather than building its own.
                MS.Internal.WpfNt.Text.FontIndexCache.ShareWithSystemDrawing();
            }

            if (Environment.GetEnvironmentVariable("WPFNT_STARTUP_PREFETCH") == "0")
            {
                return;
            }

            MS.Internal.WpfNt.Text.ClassificationTables.Prefetch();

            // Android and iOS list their fonts from the platform's directories (Factory.SystemFaces), not SDM's index.
            if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS() && !OperatingSystem.IsTvOS())
            {
                ThreadPool.UnsafeQueueUserWorkItem(static _ =>
                {
                    long start = Stopwatch.GetTimestamp();
                    _ = MS.Internal.WpfNt.Text.FontIndexCache.SystemIndex;
                    StartupTrace.AddDuration("system_font_index", start);
                }, null);
            }
        }

        private static void StartJitProfile()
        {
            // Nothing is compiled at run time with NativeAOT, and mobile applications are compiled ahead of time or
            // have no user cache folder to keep the profile in.
            if (!RuntimeFeature.IsDynamicCodeCompiled || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS())
            {
                return;
            }

            string setting = Environment.GetEnvironmentVariable("WPFNT_STARTUP_PROFILE");
            if (setting == "0" || (AppContext.TryGetSwitch("WpfNt.DisableStartupProfile", out bool disabled) && disabled))
            {
                return;
            }

            string folder = string.IsNullOrEmpty(setting) || setting == "1" ? DefaultFolder() : setting;
            if (folder is null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(folder);
                ProfileOptimization.SetProfileRoot(folder);
                ProfileOptimization.StartProfile(ProfileName());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // No profile: the JIT compiles as it would without one.
            }
        }

        private static string DefaultFolder()
        {
            if (OperatingSystem.IsWindows())
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "WpfNt", "Startup");
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            {
                return string.IsNullOrEmpty(home) ? null : Path.Combine(home, "Library", "Caches", "WpfNt", "Startup");
            }

            string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (string.IsNullOrEmpty(cache) || !Path.IsPathRooted(cache))
            {
                if (string.IsNullOrEmpty(home))
                {
                    return null;
                }

                cache = Path.Combine(home, ".cache");
            }

            return Path.Combine(cache, "wpf-nt", "startup");
        }

        // The application's name and a hash of its folder: copies of an application in other folders keep their own.
        private static string ProfileName()
        {
            string name = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "application";
            uint hash = 2166136261;
            foreach (char c in AppContext.BaseDirectory)
            {
                hash = (hash ^ c) * 16777619;
            }

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            return $"{name}-{hash:x8}.jitprofile";
        }
    }
}
