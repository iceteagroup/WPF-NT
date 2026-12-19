// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Media;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls;

/// <summary>
/// Describes one portrait and its optional inline labels.
/// </summary>
/// <remarks>
/// Images are borrowed, never disposed. Image takes precedence over ImageSource; clearing Image reveals ImageSource.
/// An item can belong to one AvatarItemCollection at a time. Property changes update its owner automatically.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// group.Items.Add(new AvatarItem { Text = "Saoirse Kovač", Presence = AvatarPresence.Online });
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
public class AvatarItem : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs when a portrait property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the name used to derive up to two initials.
    /// </summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The name used to generate initials.")]
    public string Text
    {
        get => text;
        set { value ??= ""; Set(ref text, value); }
    }

    /// <summary>
    /// Gets or sets an image source (a file path, file URL or data URI).
    /// </summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The image URL, relative path, or theme image name.")]
    public string ImageSource
    {
        get => imageSource;
        set { value ??= ""; Set(ref imageSource, value); }
    }

    /// <summary>
    /// Gets or sets the image displayed in preference to ImageSource. The caller retains ownership.
    /// </summary>
    [DefaultValue(null), Bindable(true), Localizable(true), Category("Appearance"), Description("The image displayed in preference to ImageSource; the caller retains ownership.")]
    public ImageSource Image
    {
        get => image;
        set { Set(ref image, value); }
    }

    /// <summary>
    /// Gets or sets the outline shape.
    /// </summary>
    [DefaultValue(AvatarShape.Circle), Category("Appearance"), Description("The portrait outline: circle, rounded rectangle, or square.")]
    public AvatarShape Shape
    {
        get => shape;
        set { System.Windows.Controls.Modern.VisualProps.ValidateEnum(value); Set(ref shape, value); }
    }

    /// <summary>
    /// Gets or sets the presence indicator.
    /// </summary>
    [DefaultValue(AvatarPresence.None), Category("Appearance"), Description("The presence indicator displayed on the portrait.")]
    public AvatarPresence Presence
    {
        get => presence;
        set { System.Windows.Controls.Modern.VisualProps.ValidateEnum(value); Set(ref presence, value); }
    }

    /// <summary>
    /// Gets or sets whether a deterministic color is chosen from Text.
    /// </summary>
    [DefaultValue(true), Category("Appearance"), Description("Selects a deterministic theme color from Text.")]
    public bool AutoColor
    {
        get => autoColor;
        set { Set(ref autoColor, value); }
    }

    /// <summary>
    /// Gets or sets the primary label displayed beside the portrait.
    /// </summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The primary text displayed beside the portrait.")]
    public string Label
    {
        get => label;
        set { value ??= ""; Set(ref label, value); }
    }

    /// <summary>
    /// Gets or sets the secondary label displayed beside the portrait.
    /// </summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The secondary text displayed beside the portrait.")]
    public string SubLabel
    {
        get => subLabel;
        set { value ??= ""; Set(ref subLabel, value); }
    }

    /// <summary>
    /// Gets or sets application data retained only on the server.
    /// </summary>
    [DefaultValue(null), Bindable(true), Category("Data"), Description("Application data retained only on the server.")]
    public object Tag { get; set; }

    #endregion

    #region Implementation

    private string text = "";
    private string imageSource = "";
    private ImageSource image = null;
    private AvatarShape shape = AvatarShape.Circle;
    private AvatarPresence presence = AvatarPresence.None;
    private bool autoColor = true;
    private string label = "";
    private string subLabel = "";

    internal string Key { get; } = Guid.NewGuid().ToString("N");
    internal AvatarItemCollection Owner { get; set; }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    #endregion

}
