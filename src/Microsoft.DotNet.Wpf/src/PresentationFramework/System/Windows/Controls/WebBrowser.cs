// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Navigation;

namespace System.Windows.Controls
{
    /// <summary>
    ///     WPF's Internet Explorer (ActiveX) web browser control.
    /// </summary>
    /// <remarks>
    ///     WPF NT hosts no ActiveX controls (docs/FEATURES.md): the public surface is kept so that code that references
    ///     it compiles, but creating an instance throws <see cref="PlatformNotSupportedException"/>. WPF NT's own web
    ///     engine (docs/WEBVIEW.md) shows web content.
    /// </remarks>
    [System.ComponentModel.ToolboxItem(false)]
    public sealed class WebBrowser : ActiveXHost
    {
        /// <summary>Throws <see cref="PlatformNotSupportedException"/>: WPF NT hosts no ActiveX controls.</summary>
        public WebBrowser()
        {
        }

        /// <summary>Not supported.</summary>
        public Uri Source { get => throw NotSupported(); set => throw NotSupported(); }

        /// <summary>Not supported.</summary>
        public bool CanGoBack => throw NotSupported();

        /// <summary>Not supported.</summary>
        public bool CanGoForward => throw NotSupported();

        /// <summary>Not supported.</summary>
        public object ObjectForScripting { get => throw NotSupported(); set => throw NotSupported(); }

        /// <summary>Not supported.</summary>
        public object Document => throw NotSupported();

        /// <summary>Not supported.</summary>
        public event NavigatingCancelEventHandler Navigating { add { } remove { } }

        /// <summary>Not supported.</summary>
        public event NavigatedEventHandler Navigated { add { } remove { } }

        /// <summary>Not supported.</summary>
        public event LoadCompletedEventHandler LoadCompleted { add { } remove { } }

        /// <summary>Not supported.</summary>
        public void Navigate(Uri source) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void Navigate(string source) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void Navigate(Uri source, string targetFrameName, byte[] postData, string additionalHeaders) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void Navigate(string source, string targetFrameName, byte[] postData, string additionalHeaders) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void NavigateToStream(Stream stream) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void NavigateToString(string text) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void GoBack() => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void GoForward() => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void Refresh() => throw NotSupported();

        /// <summary>Not supported.</summary>
        public void Refresh(bool noCache) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public object InvokeScript(string scriptName) => throw NotSupported();

        /// <summary>Not supported.</summary>
        public object InvokeScript(string scriptName, params object[] args) => throw NotSupported();

        /// <inheritdoc/>
        protected override bool TranslateAcceleratorCore(ref MSG msg, ModifierKeys modifiers) => false;

        /// <inheritdoc/>
        protected override bool TabIntoCore(TraversalRequest request) => false;
    }
}
