// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Specifies the arrangement of old and new field values.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="DiffViewerMode.SideBySide" />, <see cref="DiffViewerMode.Inline" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum DiffViewerMode
    {

        /// <summary>
        /// Places old and new values in aligned columns.
        /// </summary>
        SideBySide,

        /// <summary>
        /// Places old and new values together beneath each field label.
        /// </summary>
        Inline
    }
}
