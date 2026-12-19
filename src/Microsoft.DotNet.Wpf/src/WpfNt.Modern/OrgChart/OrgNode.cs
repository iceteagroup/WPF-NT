// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls;

/// <summary>
/// Describes a person, department, or asset in an OrgChart hierarchy.
/// </summary>
/// <remarks>
/// Id is immutable while owned. ParentId may refer to a node added later; unknown parents
/// render as roots. Duplicate identities and cycles are rejected before mutation. Images are borrowed.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	chart.Nodes.Add(new OrgNode { Id = "lead", Text = "Nadia Delacroix" });
///	chart.Nodes.Add(new OrgNode { ParentId = "lead", Text = "Leila Costa", SubText = "Infrastructure" });
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
public class OrgNode : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a presentation or hierarchy property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the stable, nonempty, case-sensitive identity; defaults to a generated GUID.
    /// </summary>
    [Category("Data"), Description("The stable identity, immutable while the node belongs to a collection.")]
    public string Id
    {
        get => id;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Id cannot be empty.", nameof(value));
            if (value == id) return;
            if (Owner != null) throw new InvalidOperationException("Remove the node before changing its Id.");
            if (value == ParentId) throw new ArgumentException("A node cannot parent itself.", nameof(value));
            Set(ref id, value);
        }
    }

    /// <summary>
    /// Gets or sets the parent identity; empty or unknown identities display this node as a root.
    /// </summary>
    /// <remarks>
    /// Setting this property directly changes the model without raising NodeMoving or NodeMoved.
    /// Use OrgChart.MoveNode for the cancelable application workflow.
    /// </remarks>
    [DefaultValue(""), Category("Data"), Description("The parent identity; unknown or empty identities display a root.")]
    public string ParentId
    {
        get => parentId;
        set
        {
            value ??= "";
            if (value == parentId) return;
            if (value == Id) throw new ArgumentException("A node cannot parent itself.", nameof(value));
            Owner?.ValidateParent(this, value);
            Set(ref parentId, value);
        }
    }

    /// <summary>
    /// Gets or sets the plain-text primary label.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("The plain-text primary label.")]
    [Localizable(true)]
    public string Text
    {
        get => text;
        set { value ??= ""; Set(ref text, value); }
    }

    /// <summary>
    /// Gets or sets the plain-text secondary label.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("The plain-text secondary label.")]
    [Localizable(true)]
    public string SubText
    {
        get => subText;
        set { value ??= ""; Set(ref subText, value); }
    }

    /// <summary>
    /// Gets or sets the image URL or theme image used when Image is null.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("The image URL or theme name used when Image is null.")]
    [Localizable(true)]
    public string ImageSource
    {
        get => imageSource;
        set { value ??= ""; Set(ref imageSource, value); }
    }

    /// <summary>
    /// Gets or sets the borrowed portrait image; the caller retains ownership.
    /// </summary>
    [DefaultValue(null), Category("Appearance"), Description("The borrowed portrait image; the caller retains ownership.")]
    public System.Windows.Media.ImageSource Image
    {
        get => image;
        set { Set(ref image, value); }
    }

    /// <summary>
    /// Gets or sets the semantic avatar tone.
    /// </summary>
    [DefaultValue(MeterTone.Primary), Category("Appearance"), Description("The semantic avatar color.")]
    public MeterTone Tone
    {
        get => tone;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone)); Set(ref tone, value); }
    }

    /// <summary>
    /// Gets or sets application data retained only on the server.
    /// </summary>
    [DefaultValue(null), Category("Data"), Description("Application data retained only on the server.")]
    public object Tag { get; set; }

    #endregion

    #region Implementation

    private string id = Guid.NewGuid().ToString("N"), parentId = "", text = "", subText = "", imageSource = "";
    private System.Windows.Media.ImageSource image;
    private MeterTone tone = MeterTone.Primary;
    internal OrgNodeCollection Owner { get; set; }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }


    #endregion

}
