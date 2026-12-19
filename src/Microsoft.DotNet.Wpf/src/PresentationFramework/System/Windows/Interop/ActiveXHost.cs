// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Windows.Input;

namespace System.Windows.Interop
{
    /// <summary>
    ///     The base class of <see cref="System.Windows.Controls.WebBrowser"/>, which hosts an ActiveX control.
    /// </summary>
    /// <remarks>
    ///     WPF NT hosts no ActiveX controls (docs/FEATURES.md): the public surface is kept so that code that references
    ///     it compiles, but creating an instance throws <see cref="PlatformNotSupportedException"/>.
    /// </remarks>
    public class ActiveXHost : HwndHost
    {
        internal ActiveXHost()
        {
            throw NotSupported();
        }

        internal static PlatformNotSupportedException NotSupported()
            => new PlatformNotSupportedException("ActiveX controls (and WPF's Internet Explorer WebBrowser) are not supported by WPF NT.");

        /// <inheritdoc/>
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) => base.OnPropertyChanged(e);

        /// <inheritdoc/>
        protected override HandleRef BuildWindowCore(HandleRef hwndParent) => throw NotSupported();

        /// <inheritdoc/>
        protected override void OnWindowPositionChanged(Rect bounds)
        {
        }

        /// <inheritdoc/>
        protected override void DestroyWindowCore(HandleRef hwnd)
        {
        }

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size swConstraint) => default;

        /// <inheritdoc/>
        protected override void OnAccessKey(AccessKeyEventArgs args)
        {
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing) => base.Dispose(disposing);

        /// <summary>Gets whether the host has been disposed.</summary>
        protected bool IsDisposed => true;
    }
}
