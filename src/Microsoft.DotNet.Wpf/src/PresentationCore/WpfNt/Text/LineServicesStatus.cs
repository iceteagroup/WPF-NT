// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace MS.Internal.WpfNt.Text
{
    /// <summary>
    /// Whether WPF NT's managed LineServices (docs/PLAN.md, section 5.2; MS.Internal.WpfNt.Text.LineLayout) formats
    /// the lines WPF's simple text line does not handle, as LineServices does in WPF. It is on by default; the
    /// AppContext switch <c>WpfNt.Text.DisableManagedLineServices</c> turns it off, and every line then goes through
    /// the relaxed simple text line (wrapping, collapsing, font fallback, bidi and shaping of its own; no inline
    /// objects, no OpenType features of Latin text, no justification).
    /// </summary>
    internal static class LineServicesStatus
    {
        internal static bool IsAvailable { get; } =
            !(AppContext.TryGetSwitch("WpfNt.Text.DisableManagedLineServices", out bool disabled) && disabled);
    }
}
