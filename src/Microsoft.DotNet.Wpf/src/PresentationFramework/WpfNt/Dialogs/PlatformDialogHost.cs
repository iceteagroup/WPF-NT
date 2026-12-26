// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using MS.Internal.WpfNt.Hosting;
using WpfNt.Platform;
using WpfNt.Platform.Dialogs;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;

namespace MS.Internal.WpfNt.Dialogs
{
    /// <summary>
    /// Shows message boxes and file dialogs outside Win32: the platform's (<see cref="IPlatformDialogs"/>), modal for
    /// the thread's windows while a nested dispatcher frame runs, or WPF NT's own drawn by WPF when the platform has none.
    /// </summary>
    internal static class PlatformDialogHost
    {
        /// <summary>
        /// Gives a dialog's element a brush of the application's theme: the Fluent theme's, light or dark, where it is on
        /// (its controls draw with them; the system colors stay the light ones), else the system color, which the other
        /// WPF NT themes define.
        /// </summary>
        internal static void SetBrush(FrameworkElement element, DependencyProperty property, string fluentKey, ResourceKey systemKey) =>
            element.SetResourceReference(property, Application.Current?.TryFindResource(fluentKey) is System.Windows.Media.Brush ? fluentKey : systemKey);

        /// <summary>The owner handle of a window for <c>MessageBox</c> and <c>CommonDialog</c>: its platform window's outside Win32.</summary>
        internal static IntPtr OwnerHandle(Window owner)
        {
            if (owner is not null)
            {
                return owner.PlatformHost?.Source?.Window?.Handle ?? IntPtr.Zero;
            }

            return new WindowInteropHelper(owner).Handle;
        }

        /// <summary>The shown platform window with a handle, or null.</summary>
        internal static IPlatformWindow WindowFromHandle(IntPtr handle) =>
            handle == IntPtr.Zero ? null : PlatformPresentationSource.FromHandle(handle) is { IsPopup: false } source ? source.Window : null;

        /// <summary>The WPF window of a platform window, or null.</summary>
        internal static Window WindowOf(IPlatformWindow window) =>
            window is null ? null : PlatformPresentationSource.FromHandle(window.Handle)?.RootVisual as Window;

        /// <summary>
        /// The platform's dialogs; none (WPF NT's own, drawn by WPF) while an AI agent or a script drives the application,
        /// which cannot work a system dialog (docs/MCP.md), unless WpfNt.Platform.NativeUI.McpNativeDialogs is set.
        /// </summary>
        private static IPlatformDialogs Dialogs => MS.Internal.WpfNt.Mcp.McpStartup.UseManagedDialogs ? null : PlatformDialogs.For(PlatformServices.Current);

        /// <summary>What <c>MessageBox.ShowCore</c> does with Win32's <c>MessageBox</c>.</summary>
        internal static MessageBoxResult ShowMessageBox(IntPtr owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options)
        {
            var request = new PlatformMessageBoxRequest
            {
                Owner = WindowFromHandle(owner),
                Title = caption ?? string.Empty,
                Text = text ?? string.Empty,
                Buttons = (PlatformMessageBoxButtons)button,
                Icon = (PlatformMessageBoxIcon)icon,
                DefaultButton = (PlatformMessageBoxButton)defaultResult,
                RightAlign = (options & MessageBoxOptions.RightAlign) != 0,
                RightToLeft = (options & MessageBoxOptions.RtlReading) != 0,
            };

            PlatformMessageBoxResult result = Dialogs is { } dialogs
                ? RunModal(request.Owner, () => dialogs.ShowMessageBoxAsync(request))
                : PlatformMessageBoxResult.Unavailable;
            if (result.Status == PlatformDialogStatus.Unavailable)
            {
                result = MessageBoxWindow.Show(request);
            }

            return (MessageBoxResult)result.Button;
        }

        /// <summary>Shows a file dialog: the platform's, or WPF NT's own.</summary>
        internal static PlatformFileDialogResult ShowFileDialog(PlatformFileDialogRequest request)
        {
            PlatformFileDialogResult result = Dialogs is { } dialogs
                ? RunModal(request.Owner, () => dialogs.ShowFileDialogAsync(request))
                : PlatformFileDialogResult.Unavailable;
            if (result.Status == PlatformDialogStatus.Unavailable)
            {
                result = FileChooserWindow.Show(request);
            }

            return result;
        }

        /// <summary><c>MessageBox.ShowAsync</c>: as <see cref="ShowMessageBox"/> without a nested dispatcher frame.</summary>
        internal static Task<MessageBoxResult> ShowMessageBoxAsync(IntPtr owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options) =>
            OnDispatcherContext(() => ShowMessageBoxCoreAsync(owner, text, caption, button, icon, defaultResult, options));

        /// <summary>
        /// Runs the synchronous part of an asynchronous method with the dispatcher's synchronization context current,
        /// so that the code after its awaits continues on the dispatcher thread also when the caller had none (code
        /// outside a dispatcher callback, such as Main before the loop runs).
        /// </summary>
        internal static Task<T> OnDispatcherContext<T>(Func<Task<T>> start)
        {
            System.Threading.SynchronizationContext old = System.Threading.SynchronizationContext.Current;
            if (old is DispatcherSynchronizationContext)
            {
                return start();
            }

            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                return start();
            }
            finally
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(old);
            }
        }

        private static async Task<MessageBoxResult> ShowMessageBoxCoreAsync(IntPtr owner, string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult, MessageBoxOptions options)
        {
            var request = new PlatformMessageBoxRequest
            {
                Owner = WindowFromHandle(owner),
                Title = caption ?? string.Empty,
                Text = text ?? string.Empty,
                Buttons = (PlatformMessageBoxButtons)button,
                Icon = (PlatformMessageBoxIcon)icon,
                DefaultButton = (PlatformMessageBoxButton)defaultResult,
                RightAlign = (options & MessageBoxOptions.RightAlign) != 0,
                RightToLeft = (options & MessageBoxOptions.RtlReading) != 0,
            };

            PlatformMessageBoxResult result = Dialogs is { } dialogs
                ? await RunModalAsync(request.Owner, () => dialogs.ShowMessageBoxAsync(request))
                : PlatformMessageBoxResult.Unavailable;
            if (result.Status == PlatformDialogStatus.Unavailable)
            {
                result = await MessageBoxWindow.ShowAsync(request);
            }

            return (MessageBoxResult)result.Button;
        }

        /// <summary>As <see cref="ShowFileDialog"/> without a nested dispatcher frame.</summary>
        internal static Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request) =>
            OnDispatcherContext(() => ShowFileDialogCoreAsync(request));

        private static async Task<PlatformFileDialogResult> ShowFileDialogCoreAsync(PlatformFileDialogRequest request)
        {
            PlatformFileDialogResult result = Dialogs is { } dialogs
                ? await RunModalAsync(request.Owner, () => dialogs.ShowFileDialogAsync(request))
                : PlatformFileDialogResult.Unavailable;
            if (result.Status == PlatformDialogStatus.Unavailable)
            {
                result = await FileChooserWindow.ShowAsync(request);
            }

            return result;
        }

        /// <summary>
        /// As <see cref="RunModal"/> without a nested dispatcher frame: the thread's windows take no input until the
        /// dialog's task completes; the caller continues from the dispatcher's own loop.
        /// </summary>
        internal static async Task<T> RunModalAsync<T>(IPlatformWindow owner, Func<Task<T>> show)
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            Task<T> task = show();
            if (task.IsCompleted)
            {
                return task.GetAwaiter().GetResult();
            }

            List<PlatformPresentationSource> disabled = PlatformPresentationSource.GetEnabledTopLevelSources();
            foreach (PlatformPresentationSource source in disabled)
            {
                source.IsInputEnabled = false;
            }

            Mouse.Capture(null);
            try
            {
                // Back on the dispatcher thread whatever thread completes the platform's task.
                var completion = new TaskCompletionSource<T>();
                _ = task.ContinueWith(
                    t => dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                    {
                        if (t.IsFaulted)
                        {
                            completion.TrySetException(t.Exception.InnerExceptions);
                        }
                        else if (t.IsCanceled)
                        {
                            completion.TrySetCanceled();
                        }
                        else
                        {
                            completion.TrySetResult(t.Result);
                        }
                    })),
                    TaskScheduler.Default);
                return await completion.Task;
            }
            finally
            {
                foreach (PlatformPresentationSource source in disabled)
                {
                    if (!source.IsDisposed)
                    {
                        source.IsInputEnabled = true;
                    }
                }

                if (task.IsCompleted && owner is not null && PlatformPresentationSource.FromHandle(owner.Handle) is { IsDisposed: false })
                {
                    owner.Show(activate: true);
                }
            }
        }

        /// <summary>
        /// Runs a platform dialog modally: the thread's windows take no input, and a nested dispatcher frame runs until
        /// the dialog's task completes (rendering, timers and the dispatcher keep running); then the windows are enabled
        /// and the owner is activated again.
        /// </summary>
        internal static T RunModal<T>(IPlatformWindow owner, Func<Task<T>> show)
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            List<PlatformPresentationSource> disabled = PlatformPresentationSource.GetEnabledTopLevelSources();
            foreach (PlatformPresentationSource source in disabled)
            {
                source.IsInputEnabled = false;
            }

            Mouse.Capture(null);
            Task<T> task = null;
            try
            {
                task = show();
                if (!task.IsCompleted)
                {
                    var frame = new DispatcherFrame();
                    task.ContinueWith(
                        _ => dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => frame.Continue = false)),
                        TaskScheduler.Default);
                    Dispatcher.PushFrame(frame);
                }

                return task.GetAwaiter().GetResult();
            }
            finally
            {
                foreach (PlatformPresentationSource source in disabled)
                {
                    if (!source.IsDisposed)
                    {
                        source.IsInputEnabled = true;
                    }
                }

                // As the owner of a closing Win32 dialog: activated again (it was disabled when the dialog closed).
                if (task is { IsCompleted: true } && owner is not null && PlatformPresentationSource.FromHandle(owner.Handle) is { IsDisposed: false })
                {
                    owner.Show(activate: true);
                }
            }
        }
    }
}
