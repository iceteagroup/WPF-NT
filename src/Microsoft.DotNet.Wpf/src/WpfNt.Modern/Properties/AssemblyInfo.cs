// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Markup;

// Default styles of the modern controls live in this assembly's Themes/Generic.xaml.
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]

// The modern controls are built-in WPF NT controls: they are in the default WPF XAML namespace, like Button and
// DataGrid. Their names must not repeat a WPF type of that namespace (tests/WPF-NT/Modern/Core/XamlNamespaceTests.cs):
// the Wisej Timeline control is ActivityTimeline here (Timeline is WPF's animation base class).
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2006/xaml/presentation", "System.Windows.Controls")]
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2006/xaml/presentation", "System.Windows.Controls.Modern")]

// The modern controls' own namespace (optional, e.g. to list only the modern controls in a XAML editor).
[assembly: XmlnsDefinition("urn:wpf-nt:modern", "System.Windows.Controls")]
[assembly: XmlnsDefinition("urn:wpf-nt:modern", "System.Windows.Controls.Modern")]
[assembly: XmlnsPrefix("urn:wpf-nt:modern", "m")]
