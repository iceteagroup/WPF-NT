// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Selects the default illustration and localized explanation.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="EmptyStateKind.Empty" />, <see cref="EmptyStateKind.NoResults" />, <see cref="EmptyStateKind.Error" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum EmptyStateKind
{
    /// <summary>
    /// The view has no content yet.
    /// </summary>
    Empty,

    /// <summary>
    /// No matching content was found.
    /// </summary>
    NoResults,

    /// <summary>
    /// The operation failed.
    /// </summary>
    Error,

    /// <summary>
    /// The application is offline.
    /// </summary>
    Offline
}
