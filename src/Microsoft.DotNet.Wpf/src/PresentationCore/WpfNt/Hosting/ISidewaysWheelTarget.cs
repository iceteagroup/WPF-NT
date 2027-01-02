// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// An element that scrolls sideways by the wheel (a touchpad, a tilting wheel). WPF has no event for it, and drops
    /// <c>WM_MOUSEHWHEEL</c>; a web page expects it.
    /// </summary>
    internal interface ISidewaysWheelTarget
    {
        /// <summary>The wheel turned over the element.</summary>
        /// <param name="notches">How far: positive to the right.</param>
        void OnSidewaysWheel(double notches);
    }
}
