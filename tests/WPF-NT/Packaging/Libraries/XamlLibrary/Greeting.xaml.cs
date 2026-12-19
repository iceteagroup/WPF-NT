// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;

namespace XamlLibrary;

/// <summary>A user control compiled by the markup compiler in a class library (Greeting.xaml).</summary>
public partial class Greeting : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="Greeting"/> class.</summary>
    public Greeting() => InitializeComponent();

    /// <summary>Gets the text the control shows.</summary>
    public string Text => Message.Text;

    /// <summary>Gets the text the library's internal converter produced.</summary>
    public string ConvertedText => Converted.Text;
}
