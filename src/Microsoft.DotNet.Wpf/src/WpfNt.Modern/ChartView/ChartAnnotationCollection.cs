// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Maintains observable ChartAnnotation items, rejecting nulls and duplicate instances.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var items = new ChartAnnotationCollection(); items.Add(new ChartAnnotation());
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="Collection{ChartAnnotation}" />.
/// </para>
/// </remarks>
[Description("Maintains observable ChartAnnotation items, rejecting nulls and duplicate instances.")]
public class ChartAnnotationCollection : ObservableCollection<ChartAnnotation>
{

    #region Methods

    /// <summary>
    /// Inserts an item and observes its changes.
    /// </summary>
    /// <param name="index">Collection index.</param>
    /// <param name="item">Non-null item.</param>
    protected override void InsertItem(int index, ChartAnnotation item)
    {
        Validate(item, -1); base.InsertItem(index, item); item.ModelChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces an item and transfers change observation.
    /// </summary>
    /// <param name="index">Collection index.</param>
    /// <param name="item">Non-null item.</param>
    protected override void SetItem(int index, ChartAnnotation item)
    {
        if (ReferenceEquals(this[index], item)) return; Validate(item, index); this[index].ModelChanged -= ItemChanged; base.SetItem(index, item); item.ModelChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes an item and releases change observation.
    /// </summary>
    /// <param name="index">Collection index.</param>
    protected override void RemoveItem(int index)
    {
        this[index].ModelChanged -= ItemChanged; base.RemoveItem(index); Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Clears the collection and releases change observation.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) item.ModelChanged -= ItemChanged; base.ClearItems(); Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    internal event EventHandler Changed;

    private void ItemChanged(object sender, EventArgs e) => Changed?.Invoke(this, e);

    private void Validate(ChartAnnotation item, int replacing)
    {
        ArgumentNullException.ThrowIfNull(item, nameof(item));
        for (int i = 0; i < Count; i++) if (i != replacing && ReferenceEquals(this[i], item)) throw new ArgumentException("Duplicate item.", nameof(item));
    }

    #endregion

}
