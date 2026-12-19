// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Markup;

// WPF NT's attached helpers for WPF's own controls (WpfNt.Windows.Controls: Layout, TextInput) share the XML
// namespace of the modern controls (WpfNt.Modern: urn:wpf-nt:modern, prefix m), so XAML writes m:Layout.Spacing and
// m:TextInput.Placeholder next to m:AutoLayout. The CLR namespace keeps working as before
// (clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework).
[assembly: XmlnsDefinition("urn:wpf-nt:modern", "WpfNt.Windows.Controls")]
