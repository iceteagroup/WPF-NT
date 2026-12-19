// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Reflection;

namespace WpfNt.Interop
{
    /// <summary>
    /// Passes the system notifications WPF receives (setting, theme, color, display, power, time and font changes) to
    /// WPF NT's <c>Microsoft.Win32.SystemEvents</c> (src/Microsoft.DotNet.Wpf/src/WpfNt.SystemEvents), which raises its
    /// events from them: applications written for Windows subscribe to <c>SystemEvents.UserPreferenceChanged</c> and
    /// friends to follow the theme. dotnet/runtime's assembly of that name (on Windows, where it listens itself) has no
    /// such entry point, and nothing happens then.
    /// </summary>
    internal static class SystemEventsBridge
    {
        private static Action<int, IntPtr>? s_onMessage;
        private static bool s_resolved;

        internal static void OnSystemMessage(int message, IntPtr wParam)
        {
            if (!s_resolved)
            {
                s_resolved = true;
                try
                {
                    Type? type = Type.GetType("Microsoft.Win32.SystemEvents, Microsoft.Win32.SystemEvents", throwOnError: false);
                    MethodInfo? method = type?.GetMethod("WpfNtOnSystemMessage", BindingFlags.NonPublic | BindingFlags.Static, [typeof(int), typeof(IntPtr)]);
                    if (method is not null)
                    {
                        s_onMessage = method.CreateDelegate<Action<int, IntPtr>>();
                    }
                }
                catch (Exception e) when (e is System.IO.IOException or BadImageFormatException or TypeLoadException)
                {
                }
            }

            s_onMessage?.Invoke(message, wParam);
        }
    }
}
