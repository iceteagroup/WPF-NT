// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies the portrait outline.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="AvatarShape.Circle" />, <see cref="AvatarShape.Rounded" />, <see cref="AvatarShape.Square" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum AvatarShape
{

    /// <summary>
    /// Uses Circle.
    /// </summary>
    Circle,

    /// <summary>
    /// Uses Rounded.
    /// </summary>
    Rounded,

    /// <summary>
    /// Uses Square.
    /// </summary>
    Square,
}

/// <summary>
/// Specifies the displayed availability indicator.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="AvatarPresence.None" />, <see cref="AvatarPresence.Online" />, <see cref="AvatarPresence.Away" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum AvatarPresence
{

    /// <summary>
    /// Uses None.
    /// </summary>
    None,

    /// <summary>
    /// Uses Online.
    /// </summary>
    Online,

    /// <summary>
    /// Uses Away.
    /// </summary>
    Away,

    /// <summary>
    /// Uses Busy.
    /// </summary>
    Busy,

    /// <summary>
    /// Uses Offline.
    /// </summary>
    Offline,
}

/// <summary>
/// Standard portrait diameters in pixels.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="AvatarSizePreset.XS" />, <see cref="AvatarSizePreset.S" />, <see cref="AvatarSizePreset.M" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum AvatarSizePreset
{

    /// <summary>
    /// Uses XS: 24.
    /// </summary>
    XS = 24,

    /// <summary>
    /// Uses S: 32.
    /// </summary>
    S = 32,

    /// <summary>
    /// Uses M: 40.
    /// </summary>
    M = 40,

    /// <summary>
    /// Uses L: 56.
    /// </summary>
    L = 56,

    /// <summary>
    /// Uses XL: 72.
    /// </summary>
    XL = 72,
}

/// <summary>
/// Identifies the authoritative server item activated in an AvatarGroup.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// group.ItemClick += (s, e) => MessageBox.Show($"{e.Index}: {e.Item.Text}");
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Item" />, <see cref="Index" /> to access the event data.
/// </para>
/// </remarks>
public class AvatarItemEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes item activation data.
    /// </summary>
    /// <param name="item">Activated server item.</param>
    /// <param name="index">Zero-based collection index.</param>
    public AvatarItemEventArgs(AvatarItem item, int index) { Item = item ?? throw new ArgumentNullException(nameof(item)); Index = index; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the activated item, including its server-only Tag.
    /// </summary>
    public AvatarItem Item { get; }

    /// <summary>
    /// Gets the zero-based collection index at activation time.
    /// </summary>
    public int Index { get; }

    #endregion

}
