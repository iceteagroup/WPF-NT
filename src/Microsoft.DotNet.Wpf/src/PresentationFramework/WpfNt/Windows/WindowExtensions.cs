// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace WpfNt.Windows
{
    /// <summary>
    /// WPF NT extensions of <see cref="Window"/>. <see cref="ShowDialogAsync"/> is also an instance method of
    /// <see cref="Window"/> (which C# prefers); the extension stays for code compiled against it.
    /// </summary>
    public static class WindowExtensions
    {
        /// <summary>
        /// Shows the window as a modal dialog and returns at once: the task completes with the dialog result
        /// (<see cref="Window.DialogResult"/>, false when the window was closed without one) when the window closes.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The dialog is modal as with <see cref="Window.ShowDialog"/>: the thread's other windows take no input while
        /// it is open, setting <see cref="Window.DialogResult"/> closes it, and its owner is activated again when it
        /// closes. Unlike <see cref="Window.ShowDialog"/>, no nested dispatcher frame runs while it is open: the
        /// caller's code continues after the <c>await</c> from the dispatcher's own loop.
        /// </para>
        /// <para>
        /// Prefer it to <see cref="Window.ShowDialog"/> in asynchronous code (<c>async</c> command and event handlers),
        /// when the calling code must not be re-entered by a nested loop (state machines, code holding locks or
        /// iterating collections), with several dialogs open from different places at once, and on platforms where an
        /// application should not block (iOS, Android: WPF NT runs WPF on a thread of its own there, so
        /// <see cref="Window.ShowDialog"/> works, but a nested loop keeps the calling stack alive while the dialog is
        /// open). With Win32 windows (WPF NT on Windows), the dialog is shown with <see cref="Window.ShowDialog"/> from
        /// a dispatcher callback: the task still completes when it closes, without blocking the caller.
        /// </para>
        /// </remarks>
        /// <param name="window">The window to show.</param>
        /// <returns>A task completed with the dialog result when the window closes.</returns>
        public static Task<bool?> ShowDialogAsync(this Window window)
        {
            ArgumentNullException.ThrowIfNull(window);
            return window.ShowDialogAsync();
        }
    }
}
