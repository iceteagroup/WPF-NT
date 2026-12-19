// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies the variant of a ChipLabel.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChipVariant.Soft" />, <see cref="ChipVariant.Filled" />, <see cref="ChipVariant.Outline" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChipVariant
{

    /// <summary>
    /// Uses the soft presentation.
    /// </summary>
    Soft,

    /// <summary>
    /// Uses the filled presentation.
    /// </summary>
    Filled,

    /// <summary>
    /// Uses the outline presentation.
    /// </summary>
    Outline
}

/// <summary>
/// Specifies the tone of a ChipLabel.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChipTone.Neutral" />, <see cref="ChipTone.Primary" />, <see cref="ChipTone.Success" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChipTone
{

    /// <summary>
    /// Uses the neutral presentation.
    /// </summary>
    Neutral,

    /// <summary>
    /// Uses the primary presentation.
    /// </summary>
    Primary,

    /// <summary>
    /// Uses the success presentation.
    /// </summary>
    Success,

    /// <summary>
    /// Uses the warning presentation.
    /// </summary>
    Warning,

    /// <summary>
    /// Uses the danger presentation.
    /// </summary>
    Danger
}

/// <summary>
/// Specifies the shape of a ChipLabel.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChipShape.Pill" />, <see cref="ChipShape.Rounded" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChipShape
{

    /// <summary>
    /// Uses the pill presentation.
    /// </summary>
    Pill,

    /// <summary>
    /// Uses the rounded presentation.
    /// </summary>
    Rounded
}

/// <summary>
/// Specifies the size of a ChipLabel.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChipSize.Small" />, <see cref="ChipSize.Medium" />, <see cref="ChipSize.Large" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChipSize
{

    /// <summary>
    /// Uses the small presentation.
    /// </summary>
    Small,

    /// <summary>
    /// Uses the medium presentation.
    /// </summary>
    Medium,

    /// <summary>
    /// Uses the large presentation.
    /// </summary>
    Large
}
